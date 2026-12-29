using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Saves.Runs;
using SpireShuffle;
using static Program;

internal static class DelayedEdgeChecks
{
    private static CardModel? blockedCard;

    private static CardModel Fresh<T>(Player owner) where T : CardModel
    {
        var card = owner.RunState.CreateCard<T>(owner);
        Check(CardQuality.Supported(card) && CardQuality.Of(card) == null, "pickup fixture must start ungraded");
        return card;
    }

    private static List<SerializableCard> Gains(Player owner) =>
        owner.RunState.CurrentMapPointHistoryEntry!.GetEntry(owner.NetId).CardsGained;

    private static int? SavedTicket(SerializableCard snapshot) => snapshot.Props?.ints
        ?.Where(property => property.name == CardQuality.Key)
        .Select(property => (int?)property.value).SingleOrDefault();

    private static bool PreventPickup(CardModel __1, ref AbstractModel? __2, ref bool __result)
    {
        if (!ReferenceEquals(__1, blockedCard)) return true;
        __2 = __1.Owner.Relics.OfType<BurningBlood>().Single();
        __result = false;
        return false;
    }

    private static void TestBlocked()
    {
        var (owner, _) = ClaimChecks.Start("QUALITYBLOCKED");
        var card = Fresh<PommelStrike>(owner);
        var gains = Gains(owner);
        int gainCount = gains.Count;
        int deckCount = owner.Deck.Cards.Count;
        var harmony = new Harmony("sts2.tests.quality.blocked");
        try
        {
            blockedCard = card;
            harmony.Patch(AccessTools.Method(typeof(Hook), nameof(Hook.ShouldAddToDeck)),
                prefix: new HarmonyMethod(typeof(DelayedEdgeChecks), nameof(PreventPickup)));
            var result = CardPileCmd.Add(card, PileType.Deck, skipVisuals: true).GetAwaiter().GetResult();
            Check(!result.success && !owner.Deck.Cards.Contains(card) && owner.Deck.Cards.Count == deckCount,
                "blocked pickup entered the deck");
            Check(CardQuality.Of(card) == null && gains.Count == gainCount, "blocked pickup left a ticket or history entry");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            blockedCard = null;
        }
    }

    private static void TestReplacement()
    {
        var (owner, _) = ClaimChecks.Start("QUALITYEGG");
        var egg = ModelDb.Relic<MoltenEgg>().ToMutable();
        owner.AddRelicInternal(egg, silent: true);
        var original = Fresh<TwinStrike>(owner);
        var gains = Gains(owner);
        int gainCount = gains.Count;
        var observed = new List<(CardModel Card, int? Ticket)>();
        void Observe(CardModel card) => observed.Add((card, CardQuality.Of(card)?.Ticket));

        CardPileAddResult result;
        owner.Deck.CardAdded += Observe;
        try { result = CardPileCmd.Add(original, PileType.Deck, skipVisuals: true).GetAwaiter().GetResult(); }
        finally { owner.Deck.CardAdded -= Observe; }

        var final = result.cardAdded;
        Check(result.success && result.modifyingModels?.Contains(egg) == true && !ReferenceEquals(original, final) &&
            final is TwinStrike { CurrentUpgradeLevel: 1 } && owner.Deck.Cards.Contains(final) &&
            !owner.Deck.Cards.Contains(original), "Molten Egg did not replace the acquired attack");
        int? ticket = CardQuality.Of(final)?.Ticket;
        Check(ticket.HasValue && CardQuality.Of(original) == null, "pickup graded the discarded instance or skipped its replacement");
        Check(gains.Count == gainCount + 1 && gains[gainCount].Id == final.Id && SavedTicket(gains[gainCount]) == ticket,
            "history did not record the replacement ticket");
        Check(observed.SequenceEqual([(final, ticket)]), "CardAdded did not see the graded replacement");
    }

    private static void TestSameIdBatch()
    {
        var (owner, _) = ClaimChecks.Start("QUALITYTRIPLE");
        var cards = Enumerable.Range(0, 3).Select(_ => Fresh<Claw>(owner)).ToArray();
        var gains = Gains(owner);
        int gainCount = gains.Count;
        var results = CardPileCmd.Add(cards, PileType.Deck, skipVisuals: true).GetAwaiter().GetResult();
        Check(results.Count == cards.Length && results.All(result => result.success) &&
            results.Select(result => result.cardAdded).SequenceEqual(cards) &&
            owner.Deck.Cards.TakeLast(cards.Length).SequenceEqual(cards),
            "same-ID batch did not enter the deck in order");

        var tickets = cards.Select(card => CardQuality.Of(card)?.Ticket).ToArray();
        Check(tickets.All(ticket => ticket.HasValue) && tickets.Distinct().Count() == cards.Length,
            "same-ID batch shared or missed tickets");
        var snapshots = gains.Skip(gainCount).ToArray();
        Check(snapshots.Length == cards.Length && snapshots.All(snapshot => snapshot.Id == cards[0].Id) &&
            snapshots.Select(SavedTicket).SequenceEqual(tickets), "same-ID batch history ticket order");
    }

    internal static void Test()
    {
        TestBlocked();
        TestReplacement();
        TestSameIdBatch();
        Console.WriteLine("PICKUP EDGE PASS blocked=1 replacement=1 sameIdBatch=3");
    }
}
