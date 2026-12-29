using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using SpireShuffle;
using static Program;

internal static class QualityChecks
{
    internal static string Fingerprint(CardModel card) =>
        $"{card.Id.Entry}.{card.CurrentUpgradeLevel}:{CardQuality.Of(card)?.Ticket}/{card.EnergyCost.GetWithModifiers(CostModifiers.None)}/{card.EnergyCost.CostsX}/{card.BaseStarCost}/" +
        string.Join(";", card.DynamicVars.Select(p => p.Key + "=" + p.Value.BaseValue));

    internal static CardModel Wire(CardModel card)
    {
        var save = card.ToSerializable();
        var writer = new PacketWriter();
        save.Serialize(writer);
        var reader = new PacketReader();
        reader.Reset(writer.Buffer);
        var decoded = new SerializableCard();
        decoded.Deserialize(reader);
        Check(reader.BitPosition == writer.BitPosition, "card packet length");
        return CardModel.FromSerializable(decoded);
    }

    private static void Same(CardModel a, CardModel b, string action)
    {
        Check(Fingerprint(a) == Fingerprint(b), action + " " + Fingerprint(a) + " versus " + Fingerprint(b));
    }

    private static T Forced<T>(int ticket) where T : CardModel
    {
        var copy = (T)ModelDb.Card<T>().ToMutable();
        CardQuality.Apply(copy, ticket);
        return copy;
    }

    private static bool ForceTriple(ref List<IReadOnlyList<CardModel>> __result)
    {
        var card = ModelDb.Card<Claw>();
        __result = [[card,card,card], [card,card,card]];
        return false;
    }
    private static int[]? lastBundle;
    private static CardModel[]? hiddenBundle;
    private static bool InspectBundle(IReadOnlyList<IReadOnlyList<CardModel>> __1, ref Task<IEnumerable<CardModel>> __result)
    {
        var cards = __1.SelectMany(c => c).ToArray();
        Check(cards.Length == 6 && cards.All(c => c is Claw), "triple claw fixture");
        if (ModEntry.Config.QualityOnPickup)
        {
            Check(cards.All(c => CardQuality.Of(c) == null), "bundle preview shows roll");
            hiddenBundle = cards;
            __result = Task.FromResult<IEnumerable<CardModel>>(__1[0]);
            return false;
        }
        var ids = cards.Select(c => CardQuality.Of(c)!.Ticket).ToArray();
        Check(ids.Distinct().Count() == 6 && (lastBundle == null || lastBundle.SequenceEqual(ids)),
            "bundle copies collide or repeated preview changed");
        lastBundle = ids;
        __result = Task.FromResult<IEnumerable<CardModel>>([]);
        return false;
    }

    internal static void TestBatch(MegaCrit.Sts2.Core.Entities.Players.Player owner, RunState run)
    {
        var claws = (Claws)ModelDb.Relic<Claws>().ToMutable();
        owner.AddRelicInternal(claws, silent:true);
        var convert = AccessTools.Method(typeof(Claws), "CreateMaulFromOriginal");
        var seen = new HashSet<int>();
        foreach (var c in owner.Deck.Cards.OfType<StrikeIronclad>().Take(3).ToList())
        {
            if (seen.Count == 1) { c.UpgradeInternal(); c.FinalizeUpgradeInternal(); }
            if (seen.Count == 2) CardCmd.Enchant<Sharp>(c, 2);
            var first = (CardModel)convert.Invoke(claws, [c, true])!;
            var repeated = (CardModel)convert.Invoke(claws, [c, true])!;
            var item = (CardModel)convert.Invoke(claws, [c, false])!;
            Same(first, repeated, "maul preview repeated");
            Same(first, item, "maul preview versus actual");
            Same(item, Wire(item), "maul save");
            if (ModEntry.Config.QualityOnPickup)
            {
                Check(CardQuality.Of(first) == null && CardQuality.Of(item) == null, "maul revealed before transform");
                CardCmd.Transform(c, item).GetAwaiter().GetResult();
                Check(owner.Deck.Cards.Contains(item), "maul not added");
                Same(item, Wire(item), "maul pickup changed after load");
            }
            Check(seen.Add(CardQuality.Of(item)!.Ticket), "maul duplicates");
        }
        Check(seen.Count == 3, "maul fixtures");
        var boxes = (ScrollBoxes)ModelDb.Relic<ScrollBoxes>().ToMutable();
        owner.AddRelicInternal(boxes, silent:true);
        var harmony = new Harmony("sts2.tests.quality.bundles");
        try
        {
            harmony.Patch(AccessTools.Method(typeof(ScrollBoxes), nameof(ScrollBoxes.GenerateRandomBundles)),
                prefix:new HarmonyMethod(typeof(QualityChecks), nameof(ForceTriple)));
            harmony.Patch(AccessTools.Method(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseABundleScreen)),
                prefix:new HarmonyMethod(typeof(QualityChecks), nameof(InspectBundle)));
            lastBundle = null;
            for (int k = 0; k < 2; ++k)
            {
                hiddenBundle = null;
                boxes.AfterObtained().GetAwaiter().GetResult();
                if (ModEntry.Config.QualityOnPickup)
                {
                    Check(hiddenBundle != null && hiddenBundle.Take(3).All(c =>
                        owner.Deck.Cards.Contains(c) && CardQuality.Of(c) != null) &&
                        hiddenBundle.Take(3).Select(c => CardQuality.Of(c)!.Ticket).Distinct().Count() == 3 &&
                        hiddenBundle.Skip(3).All(c => !owner.Deck.Cards.Contains(c) && CardQuality.Of(c) == null),
                        "bundle entered the wrong deck state");
                }
                else Check(lastBundle != null, "missing early rolls");
                Check(BundleQuality.Source(owner) == null, "bundle scope leaked");
            }
            hiddenBundle = null;
        }
        finally { harmony.UnpatchAll(harmony.Id); }
        Console.WriteLine("BATCH PASS maul=3 tripleClaw=6 repeated=2");
    }

    public static void Test()
    {
        Check(ModEntry.QualityActive, "quality patch group not loaded");
        var tickets = new[] { 1, 50011, 60556, 7081, 80096, 100000 };
        var tiers = Enumerable.Range(1, 100).GroupBy(n => new QualityRoll(n).Rank).Select(group => group.Count());
        Check(tiers.SequenceEqual([10,45,25,15,4,1]), "tier distribution");
        Check(new QualityRoll(1).Percent == 50 && new QualityRoll(100000).Percent == 500, "quality bounds");
        int netId = ModelIdSerializationCache.GetNetIdForPropertyName(CardQuality.Key);
        Check(ModelIdSerializationCache.GetPropertyNameForNetId(netId) == CardQuality.Key &&
            netId < (1 << ModelIdSerializationCache.PropertyIdBitSize), "quality wire key");

        var top = Forced<StrikeIronclad>(100000);
        var bottom = Forced<StrikeIronclad>(1);
        Check(top.DynamicVars.Damage.IntValue == 30 && top.EnergyCost.GetWithModifiers(CostModifiers.None) == 0 &&
            bottom.DynamicVars.Damage.IntValue == 3 && bottom.EnergyCost.GetWithModifiers(CostModifiers.None) == 2 &&
            QualityColor.Caption(CardQuality.Of(top)!, "打击+") == "神话·打击+", "strike boundaries");
        var ungraded = ModelDb.Card<StrikeIronclad>().ToMutable().ToSerializable();
        var mixed = new[] { top.ToSerializable(), bottom.ToSerializable(), top.ToSerializable(), ungraded, ungraded };
        Check(QualityHistory.GroupCards(mixed, x => x).Select(g => g.Count()).SequenceEqual([2,1,2]), "history grouping");
        bottom.EnergyCost.SetThisTurn(0);
        Check(bottom.EnergyCost.GetWithModifiers(CostModifiers.Local) == 0, "temporary free card changed");
        var pair = Forced<TwinStrike>(100000);
        Check(pair.DynamicVars.HitCount.IntValue == 3 && pair.DynamicVars.Damage.IntValue == 17, "multi-hit budget");
        var free = Forced<Adrenaline>(100000);
        var paid = Forced<PommelStrike>(100000);
        Check(free.DynamicVars.Energy.IntValue == 1 && free.DynamicVars.Cards.IntValue == 2 &&
            paid.EnergyCost.GetWithModifiers(CostModifiers.None) == 1 && paid.DynamicVars.Cards.IntValue == 2, "resource guard");
        Check(Forced<Whirlwind>(100000).EnergyCost.CostsX, "X cost lost");
        Check(Forced<DefendIronclad>(100000).DynamicVars.Block.IntValue == 25, "defend quality");
        Check(Forced<DeadlyPoison>(100000).DynamicVars["PoisonPower"].IntValue ==
            2 * ModelDb.Card<DeadlyPoison>().DynamicVars["PoisonPower"].IntValue, "poison cap");
        Check(Forced<Inflame>(100000).DynamicVars["StrengthPower"].IntValue == 3, "strength cap");
        Check(Forced<Offering>(100000).DynamicVars.HpLoss.IntValue == 3, "self loss floor");
        Check(Forced<Friendship>(100000).DynamicVars["StrengthPower"].IntValue == 1 &&
            Forced<Friendship>(1).DynamicVars["StrengthPower"].IntValue == 3, "self strength loss inverted");

        int count = 0, upgrades = 0, protectedCards = 0, changed = 0, tokenModels = 0, metadataTests = 0;
        foreach (var canonical in ModelDb.AllCards.DistinctBy(c => c.Id))
        {
            var clean = canonical.ToMutable();
            string before = Fingerprint(clean);
            if (!CardQuality.Supported(clean))
            {
                CardQuality.Apply(clean, 100000);
                Check(before == Fingerprint(clean), "protected card changed");
                ++protectedCards;
                if (CardQuality.CanScale(clean)) ++tokenModels;
                else
                {
                    foreach (int value in tickets)
                    {
                        var label = canonical.ToMutable();
                        CardQuality.Restore(label, value);
                        Check(Fingerprint(label) == before.Replace(":/", ":" + value + "/"),
                            "metadata changed card " + canonical.Id);
                        Same(label, Wire(label), "metadata packet");
                        Same(label, (CardModel)label.MutableClone(), "metadata copy");
                        ++metadataTests;
                    }
                    Check(before == Fingerprint(canonical.ToMutable()), "metadata library pollution " + canonical.Id);
                    continue;
                }
            }
            foreach (var ticket in tickets)
            {
                try
                {
                    var c = canonical.ToMutable();
                    CardQuality.Restore(c, ticket);
                    var fresh = Fingerprint(c);
                    Check(CardQuality.Of(c)?.Ticket == ticket && CardQuality.Of(canonical) == null, "missing/bleeding quality");
                    if (ticket == 100000 && before.Replace(":/", ":100000/") != fresh) ++changed;
                    else if (ticket == 100000) throw new InvalidOperationException("empty mythic " + before);
                    CardQuality.Restore(c, ticket + 1000);
                    Check(Fingerprint(c) == fresh, "rerolled existing card");
                    Check(c.ToSerializable().Props!.ints!.Count(p => p.name == CardQuality.Key) == 1, "duplicate quality property");
                    Same(c, Wire(c), "packet");
                    Same(c, (CardModel)c.MutableClone(), "mutable clone");
                    if (c.IsUpgradable)
                    {
                        c.UpgradeInternal();
                        c.FinalizeUpgradeInternal();
                        Same(c, Wire(c), "upgraded packet");
                        var late = canonical.ToMutable();
                        late.UpgradeInternal();
                        late.FinalizeUpgradeInternal();
                        CardQuality.Restore(late, ticket);
                        Same(c, late, "grade after upgrade");
                        c.DowngradeInternal();
                        Check(Fingerprint(c) == fresh, "downgrade " + fresh + " versus " + Fingerprint(c));
                        ++upgrades;
                    }
                    ++count;
                }
                catch (Exception error)
                {
                    throw new InvalidOperationException($"Failed for {canonical.Id.Entry} ticket={ticket}", error);
                }
            }
            Check(before == Fingerprint(canonical.ToMutable()), "library pollution " + canonical.Id);
        }
        Check(count > 1000 && changed > 200 && protectedCards > 0, "card coverage");
        Console.WriteLine($"QUALITY PASS models={count/6} modifiedAtMax={changed} protected={protectedCards-tokenModels} tokens={tokenModels} labels={metadataTests} packets={count + metadataTests} upgrades={upgrades} tiers=6");

        RunValueChecks.Test();
        StatusChecks.Catalog();
        PickupChecks.Test();
        DelayedEdgeChecks.Test();
        var early = AccessTools.PropertySetter(typeof(ModEntry), "Config");
        var current = ModEntry.Config;
        try
        {
            early.Invoke(null, [Options.Parse(["QualityOnPickup=false"])]);
            TestLegacy(top);
        }
        finally { early.Invoke(null, [current]); }
    }

    private static void TestLegacy(CardModel top)
    {
        var (owner, room) = ClaimChecks.Start("CARDQUALITY");
        var run = (RunState)owner.RunState;
        run.AddCard(top, owner);
        Same(top, run.CloneCard(top), "deck copy");
        Same(top, room.CombatState.CloneCard(top), "battle copy");
        CardCmd.Enchant<Sharp>(top, 4);
        top.UpgradeInternal();
        top.FinalizeUpgradeInternal();
        var enchanted = Wire(top);
        Same(enchanted, top, "enchanted upgrade");
        Check(enchanted.Enchantment?.Amount == 4 && enchanted.DynamicVars.Damage.IntValue == 33, "enchantment replay");
        var codec = JsonSerializationUtility.GetTypeInfo<SerializableCard>();
        var saved = JsonSerializer.Serialize(top.ToSerializable(), codec);
        Same(CardModel.FromSerializable(JsonSerializer.Deserialize(saved, codec)!), top, "card JSON");

        var reward = new CardReward(CardCreationOptions.ForRoom(owner, RoomType.Monster), 3, owner);
        reward.Populate();
        var offers = reward.Cards.ToArray();
        var shop = MerchantInventory.CreateForNormalMerchant(owner).CardEntries.Select(c => c.CreationResult!.Card).ToArray();
        var candidates = offers.Concat(shop).Where(CardQuality.Supported).ToArray();
        Check(candidates.Length >= 8 && candidates.All(c => CardQuality.Of(c) != null), "ungraded offer");
        foreach (var offer in candidates) Same(offer, Wire(offer), "offer wire");
        var picked = offers.First(CardQuality.Supported);
        var offerFingerprint = Fingerprint(picked);
        CardPileCmd.Add(picked, PileType.Deck, skipVisuals:true).GetAwaiter().GetResult();
        Check(owner.Deck.Cards.Contains(picked) && Fingerprint(picked) == offerFingerprint, "offer changed on pickup");
        var savedPick = run.CurrentMapPointHistoryEntry!.GetEntry(owner.NetId).CardsGained.Last();
        Check(Fingerprint(CardModel.FromSerializable(savedPick)) == offerFingerprint, "wrong reward history");
        var replacement = run.CreateCard<TwinStrike>(owner);
        int expected = CardQuality.Of(replacement)!.Ticket;
        CardCmd.Transform(picked, replacement).GetAwaiter().GetResult();
        Check(owner.Deck.Cards.Contains(replacement) && CardQuality.Of(replacement)?.Ticket == expected, "transform reroll");

        TestBatch(owner, run);
        var setter = AccessTools.PropertySetter(typeof(ModEntry), "Config");
        var previous = ModEntry.Config;
        try
        {
            setter.Invoke(null, [Options.Parse(["CardQuality=false"])]);
            var plain = run.CreateCard<StrikeIronclad>(owner);
            Check(CardQuality.Of(plain) == null && CardQuality.Of(Wire(plain)) == null, "quality switch");
            Same(top, Wire(top), "disabled rolls still load");
            setter.Invoke(null, [Options.Parse(["ShuffleStartingDeck=false", "QualityOnPickup=false"])]);
            var match = NewRun("DUPES");
            OpeningDeck.Apply(match);
            var strikes = match.Players[0].Deck.Cards.OfType<StrikeIronclad>().ToList();
            Check(strikes.Count > 1 && strikes.Select(c => CardQuality.Of(c)!.Ticket).Distinct().Count() == strikes.Count,
                "same-name cards shared tickets");
            var old = ModelDb.Card<StrikeIronclad>().ToMutable();
            Check(CardQuality.Of(Wire(old)) == null, "old save rerolled");
            run.AddCard(old, owner);
            owner.Deck.AddInternal(old, silent: true);
            CardCmd.Enchant<TezcatarasEmber>(old, 1);
            var ungradedCopy = run.CloneCard(old);
            CardPileCmd.Add(ungradedCopy, PileType.Deck, skipVisuals:true).GetAwaiter().GetResult();
            Check(CardQuality.Of(ungradedCopy) == null, "old ungraded copy received a quality");
            Same(ungradedCopy, Wire(ungradedCopy), "legacy zero-cost copy");
            CardQuality.Apply(old, 1);
            Check(old.EnergyCost.GetWithModifiers(CostModifiers.None) == 0, "enchanted cost overwritten");
            Same(old, Wire(old), "permanent free card");
        }
        finally { setter.Invoke(null, [previous]); }
        Console.WriteLine($"QUALITY FLOW PASS copies=2 cards={offers.Length} shop={shop.Length} pickup=1 transform=1 json=1 old=1");
    }
}
