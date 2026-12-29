using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireShuffle;

// The original ticket keeps its exact format. ValueSeed==0 identifies an
// unmodified v1.3 snapshot. Ticket==0 is a public base value with no tier.
internal sealed record QualityRoll(int Ticket, int ValueSeed = 0, bool LegacyRange = false)
{
    internal bool Graded => Ticket > 0;
    // 0 = pre-v1.4 ticket, 1 = v1.4 with value randomization off.
    // Each field has its own stream, independent of enumeration or UI order.
    internal int Rate(string field) => RunValues.Rate(ValueSeed, field, LegacyRange);
    internal const int Maximum = 1_000_000_000;
    private static readonly int[] Bounds = [50, 80, 120, 160, 220, 300, 500];
    internal int Rank => ((Ticket - 1) % 100) switch
    {
        < 10 => 0, < 55 => 1, < 80 => 2, < 95 => 3, < 99 => 4, _ => 5
    };
    internal string Name => ModLanguage.Tier(Rank, ModLanguage.English);
    internal int Percent => Bounds[Rank] +
        ((Ticket - 1) / 100 % 1000) * (Bounds[Rank + 1] - Bounds[Rank]) / 999;
    internal int CostRoll => (Ticket - 1) / 100_000 % 100;
    internal int Secondary => (Ticket - 1) / 10_000_000;
}

internal static class CardQuality
{
    internal const string Key = nameof(PropertySlot.SpireShuffleQualityV1);
    internal const string LegacyValueKey = nameof(PropertySlot.SpireShuffleValuesV2);
    internal const string ValueKey = nameof(PropertySlot.SpireShuffleValuesV3);
    internal sealed class PropertySlot
    {
        [SavedProperty] public int SpireShuffleQualityV1 { get; set; }
        [SavedProperty] public int SpireShuffleValuesV2 { get; set; }
        [SavedProperty] public int SpireShuffleValuesV3 { get; set; }
    }
    private static readonly ConditionalWeakTable<CardModel, QualityRoll> rolls = new();
    private static readonly ConditionalWeakTable<CardModel, object> ungradedCopies = new();
    private static readonly object ungraded = new();
    internal static QualityRoll? State(CardModel card) => rolls.TryGetValue(card, out var roll) ? roll : null;
    internal static QualityRoll? Of(CardModel card) => State(card) is { Graded: true } q ? q : null;

    // Share the safety checks between normal cards and generated tokens.
    // In particular, SovereignBlade is a token with a persistent counter.
    private static bool NumericCard(CardModel card) => card.IsMutable &&
        card.GetType().Assembly == typeof(CardModel).Assembly &&
        card.Type is CardType.Attack or CardType.Skill or CardType.Power &&
        card.GetType().Name is not ("MadScience" or "GeneticAlgorithm" or "TheScythe" or "ShowOff" or "SovereignBlade") &&
        CardStats.CanImprove(card);

    internal static bool Supported(CardModel card) =>
        card.Rarity is CardRarity.Basic or CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare
            or CardRarity.Ancient or CardRarity.Event && NumericCard(card);

    internal static void Apply(CardModel card, int ticket)
    {
        if (!Supported(card)) return;
        Restore(card, ticket);
    }

    internal static bool CanScale(CardModel card) =>
        Supported(card) || (card.Rarity == CardRarity.Token && NumericCard(card));

    internal static bool Active => ModEntry.QualityActive &&
        (ModEntry.Config.CardQuality || ModEntry.Config.RandomCardValues);

    internal static void Preview(IRunState run, Player owner, CardModel card, string? source = null,
        MegaCrit.Sts2.Core.Combat.CombatState? combat = null)
    {
        if (!Active || !ModEntry.Config.RandomCardValues || !card.IsMutable || State(card) != null) return;
        Restore(card, 0, RunValues.New(run, owner, card, source, combat));
    }

    internal static void Restore(CardModel card, int ticket, int valueSeed = 0, bool legacy = false)
    {
        if (ticket is < 0 or > QualityRoll.Maximum || !card.IsMutable) return;
        if (valueSeed is < 0 or > QualityRoll.Maximum) return;
        if (ticket == 0 && valueSeed < 2) return;
        var prior = State(card);
        if (prior != null && (prior.Graded || ticket == 0)) return;
        var roll = new QualityRoll(ticket, valueSeed, legacy || prior is { LegacyRange: true });
        CardStats.Apply(card, roll, prior);
        rolls.AddOrUpdate(card, roll);
    }

    internal static void Inherit(CardModel source, CardModel copy)
    {
        // DeepCloneFields already copied the adjusted values, local modifiers
        // and upgrade state. Share only the immutable ticket, never rescale.
        if (!copy.IsMutable) return;
        if (State(source) is { } roll) rolls.AddOrUpdate(copy, roll);
        if (Of(source) == null && source.RunState != null && (source.Owner.Deck.Cards.Contains(source) ||
            ungradedCopies.TryGetValue(source, out _))) ungradedCopies.AddOrUpdate(copy, ungraded);
    }

    internal static void Offer(IRunState run, Player owner, CardModel card, int? openingSlot = null, string? fixedSource = null)
    {
        if (!Active || Of(card) != null) return;
        if (ungradedCopies.TryGetValue(card, out _) && !openingSlot.HasValue) return;
        Preview(run, owner, card, openingSlot is int i ? FormattableString.Invariant($"opening/{i}") : fixedSource);
        if (!Enabled) return;
        if (ModEntry.Config.QualityOnPickup)
        {
            // Opening cards already belong to their deck here. All other
            // candidates wait for the actual insertion, including Maul.
            if (!openingSlot.HasValue || !owner.Deck.Cards.Contains(card)) return;
        }
        // No process-wide counter. Different clients may open previews in a
        // different order. Observe native counters without consuming a roll.
        string source;
        if (fixedSource != null) source = fixedSource;
        else if (openingSlot is int slot)
            source = FormattableString.Invariant($"opening/{slot}");
        else
        {
            var history = run.CurrentMapPointHistoryEntry?.GetEntry(owner.NetId);
            var rng = owner.PlayerRng;
            int copies = owner.Deck.Cards.Count(c => c.Id == card.Id);
            source = FormattableString.Invariant($"offer/{copies}/{history?.CardsGained.Count ?? 0}/{history?.CardsTransformed.Count ?? 0}/{rng.Rewards.ToSerializable().counter}/{rng.Shops.ToSerializable().counter}/{rng.Transformations.ToSerializable().counter}");
        }
        Roll(run, owner, card, source, !openingSlot.HasValue || ModEntry.Config.FreshDeckEachRun);
    }

    internal static bool Enabled => ModEntry.QualityActive && ModEntry.Config.CardQuality;

    internal static void Roll(IRunState run, Player owner, CardModel card, string source, bool vary = true)
    {
        if (!Active || !card.IsMutable || Of(card) != null) return;
        if (!Enabled) { Preview(run, owner, card, source); return; }
        int player = run.GetPlayerSlotIndex(owner);
        if (player < 0) return;
        string key = FormattableString.Invariant($"quality/{player}/{owner.Character.Id.Entry}/{card.Id.Entry}/{source}");
        if (vary) key = RunHealth.Vary(run, key);
        Restore(card, Streams.Room(run, key).NextInt(1, QualityRoll.Maximum + 1),
            State(card)?.ValueSeed ?? RunValues.New(run, owner, card, source));
    }
}

[HarmonyPatch(typeof(ModelIdSerializationCache), nameof(ModelIdSerializationCache.Init))]
internal static class RegisterQuality
{
    // Register before native Init computes property bit widths. Do this even
    // when generation is disabled, so existing runs remain readable.
    [HarmonyPrefix]
    private static void Before() => ModelIdSerializationCache.CacheSavedPropertiesForTypeDebug(typeof(CardQuality.PropertySlot));
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.ToSerializable))]
internal static class SaveQuality
{
    [HarmonyPostfix]
    private static void After(CardModel __instance, SerializableCard __result)
    {
        PickupJournal.Remember(__instance, __result);
        if (CardQuality.State(__instance) is { } roll) Stamp(__result, roll);
    }

    internal static void Stamp(SerializableCard card, QualityRoll roll)
    {
        var props = card.Props ??= new SavedProperties();
        var saved = props.ints ??= [];
        if (roll.Graded && !saved.Any(p => p.name == CardQuality.Key))
            saved.Add(new SavedProperties.SavedProperty<int>(CardQuality.Key, roll.Ticket));
        string key = roll.LegacyRange ? CardQuality.LegacyValueKey : CardQuality.ValueKey;
        if (roll.ValueSeed != 0 && !saved.Any(p => p.name == key))
            saved.Add(new SavedProperties.SavedProperty<int>(key, roll.ValueSeed));
    }
}

[HarmonyPatch(typeof(SavedProperties), nameof(SavedProperties.Fill))]
internal static class LoadQuality
{
    // Fill occurs before native enchantment and upgrade replay. Never assign
    // new rolls to an old, untagged save just because a player loaded it.
    [HarmonyPostfix]
    private static void After(SavedProperties __instance, AbstractModel __0)
    {
        if (__0 is not CardModel card || __instance.ints == null) return;
        int ticket = 0, valueSeed = 0, oldSeed = 0;
        foreach (var prop in __instance.ints)
        {
            if (prop.name == CardQuality.Key) ticket = prop.value;
            else if (prop.name == CardQuality.ValueKey) valueSeed = prop.value;
            else if (prop.name == CardQuality.LegacyValueKey) oldSeed = prop.value;
        }
        CardQuality.Restore(card, ticket, valueSeed != 0 ? valueSeed : oldSeed, valueSeed == 0 && oldSeed > 0);
    }
}

[HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
internal static class CopyQuality
{
    [HarmonyPostfix]
    private static void After(AbstractModel __instance, AbstractModel __result)
    {
        if (__instance is not CardModel source || __result is not CardModel clone) return;
        if (source.IsCanonical) MaulQuality.Assign(clone);
        else CardQuality.Inherit(source, clone);
    }
}

[HarmonyPatch(typeof(CardModel), "AfterDowngraded")]
internal static class DowngradeQuality
{
    [HarmonyPrefix]
    private static void Before(CardModel __instance)
    {
        if (!CardStats.HasNativeGrowth(__instance) && CardQuality.State(__instance) is { } roll)
            CardStats.Apply(__instance, roll);
    }
}

[HarmonyPatch(typeof(RunState), nameof(RunState.CreateCard), [typeof(CardModel), typeof(Player)])]
internal static class OfferQuality
{
    // Rewards, shops and out-of-combat transforms create a mutable card
    // here, before the UI can show it or native upgrades are rolled.
    [HarmonyPostfix]
    private static void After(RunState __instance, Player __1, CardModel __result)
    {
        if (__instance.CurrentMapCoord == null) return;
        CardQuality.Offer(__instance, __1, __result, fixedSource: BundleQuality.Source(__1));
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ShouldAddToDeck))]
internal static class AcquiredQuality
{
    [HarmonyPostfix]
    private static void After(IRunState __0, CardModel __1, bool __result)
    {
        if (!__result || !CardQuality.Active || !__1.IsMutable || __1.Owner is not { } owner) return;
        if (ModEntry.Config.QualityOnPickup) PickupJournal.Begin(__1);
        else CardQuality.Offer(__0, owner, __1);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardBeingAddedToDeck))]
internal static class TransformQuality
{
    // Native upgrade hooks may reassign the card parameter in-place.
    // Preserve the original object that owns the pre-add history entry.
    [HarmonyPrefix]
    private static void Before(CardModel __1, out CardModel __state) => __state = __1;

    [HarmonyPostfix]
    private static void After(IRunState __0, CardModel __state, CardModel __result)
    {
        if (!CardQuality.Active || __result is not { IsMutable: true, Owner: { } owner }) return;
        if (ModEntry.Config.QualityOnPickup) PickupJournal.Forward(__state, __result);
        else CardQuality.Offer(__0, owner, __result);
    }
}
