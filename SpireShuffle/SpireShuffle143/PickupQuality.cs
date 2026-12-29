using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireShuffle;

// The native commands serialize gains and transformations BEFORE inserting
// cards. Keep the snapshot identities, never a quality roll or a deck index.
// Identical cards in one reward can have several snapshots at the same time.
internal static class PickupJournal
{
    private sealed class Pending
    {
        internal readonly List<SerializableCard> Snapshots = [];
    }

    private static readonly ConditionalWeakTable<CardModel, Pending> pending = new();

    internal static void Begin(CardModel card) => pending.AddOrUpdate(card, new Pending());

    internal static void Forward(CardModel original, CardModel final)
    {
        if (!pending.TryGetValue(original, out var entry)) entry = new Pending();
        else if (!ReferenceEquals(original, final)) pending.Remove(original);
        pending.AddOrUpdate(final, entry);
    }

    internal static void Remember(CardModel card, SerializableCard snapshot)
    {
        if (pending.TryGetValue(card, out var entry)) entry.Snapshots.Add(snapshot);
    }

    internal static void Finish(CardModel card, PlayerMapPointHistoryEntry? history)
    {
        if (!pending.TryGetValue(card, out var entry)) return;
        pending.Remove(card);
        if (history == null || CardQuality.State(card) is not { } quality) return;
        foreach (var saved in entry.Snapshots)
        {
            if (saved.Id != card.Id) continue;
            bool actual = history.CardsGained.Any(c => ReferenceEquals(c, saved)) ||
                history.CardsTransformed.Any(t => ReferenceEquals(t.FinalCard, saved));
            if (actual) SaveQuality.Stamp(saved, quality);
        }
    }
}

// A registered model is not necessarily a card the player has picked. Both
// combat discovery and the shop register candidates that may never be taken.
[HarmonyPatch(typeof(CardPile), nameof(CardPile.AddInternal))]
internal static class PickupQuality
{
    private sealed class CombatSequence { internal int Next; }
    private static readonly ConditionalWeakTable<object, CombatSequence> combat = new();
    private static bool insertedEarly;

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> AfterInsert(IEnumerable<CodeInstruction> source)
    {
        var il = source.ToList();
        // Inject only after the list write has succeeded, before CardAdded
        // and ContentsChanged build UI. A changed game body uses the postfix.
        static bool WritesCard(CodeInstruction op) =>
            (op.opcode == OpCodes.Callvirt || op.opcode == OpCodes.Call) &&
            op.operand is MethodInfo method && method.DeclaringType == typeof(List<CardModel>) &&
            method.Name is nameof(List<CardModel>.Add) or nameof(List<CardModel>.Insert);
        var writes = il.Where(WritesCard).ToArray();
        insertedEarly = writes.Length == 2 &&
            writes.Select(x => ((MethodInfo)x.operand).Name).Distinct().Count() == 2;
        if (!insertedEarly) return il;
        var callback = AccessTools.Method(typeof(PickupQuality), nameof(Inserted));
        var result = new List<CodeInstruction>(il.Count + 8);
        foreach (var op in il)
        {
            result.Add(op);
            if (!WritesCard(op)) continue;
            result.Add(new CodeInstruction(OpCodes.Ldarg_0));
            result.Add(new CodeInstruction(OpCodes.Ldarg_1));
            result.Add(new CodeInstruction(OpCodes.Ldarg_3));
            result.Add(new CodeInstruction(OpCodes.Call, callback));
        }
        return result;
    }

    [HarmonyPostfix]
    private static void After(CardPile __instance, CardModel __0, bool __2)
    {
        if (!insertedEarly) Inserted(__instance, __0, __2);
    }

    private static void Inserted(CardPile pile, CardModel card, bool silent)
    {
        if (!CardQuality.Active || !card.IsMutable || card.Owner is not { } owner ||
            owner.RunState is not RunState run) return;
        if (pile.Type == PileType.Deck)
        {
            // Player initialization, sync and save restoration populate
            // whole decks. OpeningDeck handles the new-game case separately.
            if (silent || !ModEntry.Config.QualityOnPickup || !ReferenceEquals(owner.Deck, pile)) return;
            var history = run.CurrentMapPointHistoryEntry?.GetEntry(owner.NetId);
            if (CardQuality.Of(card) == null)
            {
                var preview = QualityReveal.Capture(card, owner, run);
                var key = FormattableString.Invariant($"pickup/{pile.Cards.Count}/{history?.CardsGained.Count ?? 0}/{history?.CardsTransformed.Count ?? 0}");
                CardQuality.Roll(run, owner, card, key);
                if (preview != null) QualityReveal.Enqueue(preview, card);
            }
            PickupJournal.Finish(card, history);
            return;
        }

        // Drawing a deck card, moving a card between piles or replaying a
        // clone must not scale a second time. Only newly materialized combat
        // cards use this per-player, per-fight sequence. No gameplay RNG is
        // consumed by previews, discarded alternatives or layout updates.
        if (!pile.IsCombatPile || card.DeckVersion != null || CardQuality.Of(card) != null ||
            owner.PlayerCombatState == null || owner.Creature.CombatState == null ||
            !ReferenceEquals(CardPile.Get(pile.Type, owner), pile)) return;
        Generated(card);
    }

    // Some special status choices resolve immediately without entering a pile.
    internal static void Generated(CardModel card)
    {
        if (!CardQuality.Active || !card.IsMutable || CardQuality.Of(card) != null ||
            card.Owner is not { PlayerCombatState: { } battle, RunState: RunState run } owner ||
            owner.Creature.CombatState is not { } state) return;
        var cursor = combat.GetValue(battle, static _ => new CombatSequence());
        var source = FormattableString.Invariant($"temporary/{state.RoundNumber}/{cursor.Next++}");
        CardQuality.Roll(run, owner, card, source);
    }
}
