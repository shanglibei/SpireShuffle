using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireShuffle;
using static Program;
using static QualityChecks;

internal static class PickupChecks
{
    internal static void Plain(CardModel card, string context)
    {
        Check(CardQuality.Of(card) == null &&
            (card.ToSerializable().Props?.ints?.All(p => p.name != CardQuality.Key) ?? true), context + " leaked");
        Check(Fingerprint(card) == Fingerprint(Wire(card)), context + " changed values");
    }

    internal static void Test()
    {
        Check(ModEntry.Config.QualityOnPickup && ModEntry.Config.CardQuality, "default reveal settings");
        var (owner, room) = ClaimChecks.Start("DEFERRED");
        var run = (RunState)owner.RunState;
        var payout = new CardReward(CardCreationOptions.ForRoom(owner, RoomType.Monster), 3, owner);
        payout.Populate();
        var offers = payout.Cards.ToList();
        var store = MerchantInventory.CreateForNormalMerchant(owner);
        var shops = store.CardEntries.ToList();
        Check(offers.Count == 3 && shops.Count >= 5, "native offer fixture");
        foreach (var candidate in offers.Concat(shops.Select(e => e.CreationResult!.Card)))
        {
            Plain(candidate, "reward/shop");
            Plain((CardModel)candidate.MutableClone(), "inspect");
        }
        var picked = offers.First(CardQuality.Supported);
        var preview = picked.ToSerializable();
        CardPileCmd.Add(picked, PileType.Deck, skipVisuals:true).GetAwaiter().GetResult();
        Check(owner.Deck.Cards.Contains(picked) && CardQuality.Of(picked) != null, "reward did not reveal");
        Plain(CardModel.FromSerializable(preview), "unrelated serialized preview");
        foreach (var c in offers.Where(c => c != picked)) Plain(c, "unchosen");
        var h = run.CurrentMapPointHistoryEntry!.GetEntry(owner.NetId);
        Check(Fingerprint(picked) == Fingerprint(CardModel.FromSerializable(h.CardsGained.Last())), "gain snapshot");
        var stored = Fingerprint(picked);
        Check(stored == Fingerprint(Wire(picked)) && stored == Fingerprint(room.CombatState.CloneCard(picked)),
            "grade not preserved in deck or combat");
        var entry = shops.First(e => CardQuality.Supported(e.CreationResult!.Card));
        var item = entry.CreationResult!.Card;
        Check(entry.OnTryPurchaseUnsynchronized(store, ignoreCost:true).GetAwaiter().GetResult(), "purchase refused");
        Check(owner.Deck.Cards.Contains(item) && CardQuality.Of(item) != null, "shop pickup missing quality");
        foreach (var other in shops.Where(e => e != entry)) Plain(other.CreationResult!.Card, "left on shelf");
        var replacement = run.CreateCard<TwinStrike>(owner);
        Plain(replacement, "transform candidate");
        CardCmd.Transform(picked, replacement).GetAwaiter().GetResult();
        Check(owner.Deck.Cards.Contains(replacement) && CardQuality.Of(replacement) != null, "transform missing quality");
        var history = h.CardsTransformed.Last();
        Check(Fingerprint(CardModel.FromSerializable(history.OriginalCard)) == stored &&
              Fingerprint(CardModel.FromSerializable(history.FinalCard)) == Fingerprint(replacement), "transform snapshot");
        var curse = run.CreateCard<AscendersBane>(owner);
        Plain(curse, "curse");
        string before = Fingerprint(curse);
        CardPileCmd.Add(curse, PileType.Deck, skipVisuals:true).GetAwaiter().GetResult();
        Check(CardQuality.Of(curse) is { } q && !CardQuality.CanScale(curse) &&
            Fingerprint(curse) == before.Replace(":/", ":"+q.Ticket+"/") &&
            Fingerprint(Wire(curse)) == Fingerprint(curse), "scripted card metadata");
        var clean = run.CreateCard<StrikeIronclad>(owner);
        owner.Deck.AddInternal(clean, silent:true);
        Plain(clean, "synchronized old deck");
        var clone = run.CloneCard(clean);
        Plain(clone, "copied legacy card before adding");
        CardPileCmd.Add(clone, PileType.Deck, skipVisuals:true).GetAwaiter().GetResult();
        Check(CardQuality.Of(clone) != null && CardQuality.Of(clean) == null, "new permanent duplicate ungraded");
        var (test, _) = ClaimChecks.Start("DEFERREDBATCH");
        TestBatch(test,(RunState)test.RunState);
        var option = AccessTools.PropertySetter(typeof(ModEntry), "Config");
        var old = ModEntry.Config;
        try
        {
            option.Invoke(null, [Options.Parse(["CardQuality=false"])]);
            var disabled = run.CreateCard<StrikeIronclad>(owner);
            CardPileCmd.Add(disabled, PileType.Deck, skipVisuals:true).GetAwaiter().GetResult();
            Plain(disabled, "master switch");
            Check(Fingerprint(curse) == Fingerprint(Wire(curse)), "protected metadata not restored");
        }
        finally { option.Invoke(null, [old]); }
        Console.WriteLine($"DELAYED PASS rewards={offers.Count} shops={shops.Count} purchase=1 transform=1 " +
            "scripted=1 hiddenClones=1 oldSave=1 masterOff=1");
    }
}
