using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using SpireShuffle;
using static Program;

internal static class LootChecks
{
    internal static RewardsSet Generate(Player player, CombatRoom room)
        => RewardsCmd.GenerateForRoomEnd(player, room).GetAwaiter().GetResult();

    public static void Test(int count)
    {
        var playerTypes = ModelDb.AllCharacters.ToArray();
        var dropped = new HashSet<ModelId>();
        var tiers = new HashSet<RelicRarity>();
        var cardPools = new HashSet<ModelId>();
        var potionPools = new HashSet<ModelId>();
        var shops = new HashSet<ModelId>();
        var chests = new HashSet<ModelId>();
        int openings = 0, prepared = 0, runs = 0;
        foreach (var character in playerTypes)
        {
            var run = RunState.CreateForTest([Player.CreateForNewRun(character, UnlockState.all, 1)], seed: "SETUP");
            BattleChecks.Connect(run);
            run.Map = Hook.ModifyGeneratedMap(run, StandardActMap.CreateFor(run, false), 0);
            run.AddVisitedMapCoord(run.Map.GetPointsInRow(1).First().coord);
            var p = run.Players[0];
            var room = BattleChecks.CreateRoom(RoomType.Monster, MapPointType.Monster);
            run.PushRoom(room);
            run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, room.ModelId);
            foreach (var relic in Relics.All.Where(r => Relics.Eligible(r, p)))
            {
                try
                {
                    var item = Relics.Prepare(relic, p, new Rng(342));
                    Check(item != null && item.Id == relic.Id && item.IsMutable && !relic.IsMutable,
                        "cannot prepare " + relic.Id);
                    if (item is DustyTome tome) Check(tome.AncientCard != null, "unconfigured Tome");
                    if (item is SeaGlass glass) Check(glass.CharacterId != null, "unconfigured Glass");
                    if (item is ArchaicTooth tooth) Check(tooth.StarterCard != null && tooth.AncientCard != null, "unconfigured tooth");
                    if (item is TouchOfOrobas touch) Check(touch.StarterRelic != null && touch.UpgradedRelic != null, "unconfigured Touch");
                    if (item is Wuppy pet) Check(pet.MaxHp == 60 && pet.CurrentHp == 60, "unconfigured Wuppy");
                    ++prepared;
                }
                catch (Exception e) { throw new Exception($"PREPARE {character.Id} {relic.Id}", e); }
            }
        }
        Console.WriteLine($"PREPARE PASS characters={playerTypes.Length} prepared={prepared}");
        for (int i = 0; i < count; i++)
        {
            int total = i % 5 == 0 ? 2 : 1;
            var members = Enumerable.Range(0, total).Select(n => Player.CreateForNewRun(
                playerTypes[(i+n) % playerTypes.Length], UnlockState.all, (ulong)n+1)).ToArray();
            var run = RunState.CreateForTest(members, seed: $"L00T{i}");
            BattleChecks.Connect(run);
            run.CurrentActIndex = (i/3) % 3;
            run.Map = Hook.ModifyGeneratedMap(run, StandardActMap.CreateFor(run, false), run.CurrentActIndex);
            run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
            foreach (var player in members) player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            var category = (i%3) switch { 0=>RoomType.Monster, 1=>RoomType.Elite, _=>RoomType.Boss };
            var pointType = (i%3) switch { 0=>MapPointType.Monster, 1=>MapPointType.Elite, _=>MapPointType.Boss };
            var coord = category == RoomType.Boss ? run.Map.BossMapPoint.coord : run.Map.GetPointsInRow(1).First().coord;
            run.AddVisitedMapCoord(coord);
            var room = BattleChecks.CreateRoom(category, pointType);
            run.PushRoom(room);
            run.AppendToMapPointHistory(pointType, category, room.ModelId);
            var player0 = members[0];
            var protectedGold = new GoldReward(777, player0, true);
            if (i%4 == 0 && category != RoomType.Boss) room.AddExtraReward(player0, protectedGold);
            foreach (var player in run.Players)
            {
                var result = Generate(player, room);
                Check(result.Rewards.All(r => r.IsPopulated), "unpopulated reward");
                if (run.CurrentActIndex == run.Acts.Count - 1 && category == RoomType.Boss)
                {
                    Check(result.Rewards.Count == 0, "extra rewards on victory");
                    continue;
                }
                Check(result.Rewards.OfType<GoldReward>().Any(r => r != protectedGold && r.Amount is >= 1 and <= 9999), "gold roll");
                if (i%4 == 0 && category != RoomType.Boss && player == player0)
                    Check(result.Rewards.Contains(protectedGold) && protectedGold.Amount == 777, "stolen gold lost");
                var relic = result.Rewards.OfType<RelicReward>().Single().Relic!;
                Check(relic.IsMutable && relic.Rarity != RelicRarity.None && player.GetRelicById(relic.Id) == null, "relic collision");
                var replica = BattleChecks.RestoreRoom(room, run);
                var restored = Generate(player, replica);
                Check(restored.Rewards.OfType<RelicReward>().Single().Relic!.Id == relic.Id, "relic changed on load");
                dropped.Add(relic.Id);
                tiers.Add(relic.Rarity);
                var cards = result.Rewards.OfType<CardReward>().Single().Cards.ToArray();
                Check(cards.Length == 3 && cards.DistinctBy(c => c.Id).Count() == 3, "card draw");
                foreach (var card in cards)
                {
                    Check(card.Owner == player && MixedCards.Standard(card), "bad reward card");
                    cardPools.Add(card.Pool.Id);
                }
                foreach (var potion in result.Rewards.OfType<PotionReward>())
                    potionPools.Add(potion.Potion!.Pool.Id);
                ++runs;
            }
            run.PopCurrentRoom();
            var shop = MerchantInventory.CreateForNormalMerchant(player0);
            Check(shop.RelicEntries.Count == 3 && shop.RelicEntries.Select(r => r.Model!.Id).Distinct().Count() == 3, "merchant duplicate");
            Check(shop.RelicEntries.All(r => r.Cost > 0 && r.Cost < 10000 && r.Model!.IsAllowedInShops), "merchant prices");
            Check(shop.CardEntries.Count()==7 && shop.PotionEntries.Count==3, "merchant inventory");
            foreach (var relic in shop.RelicEntries) shops.Add(relic.Model!.Id);
            var chest = new TreasureRoomRelicSynchronizer(run, 1, null!, run.SharedRelicGrabBag, run.Rng.TreasureRoomRelics);
            chest.BeginRelicPicking();
            Check(OpenChest.Active == null, "chest context leaked");
            Check(chest.CurrentRelics?.Count == members.Length, "incorrect treasure count");
            Check(chest.CurrentRelics!.DistinctBy(r => r.Id).Count()==members.Length, "chest duplicate");
            foreach (var relic in chest.CurrentRelics!)
            {
                Check(!relic.IsMutable && members.All(m=>Relics.Eligible(relic, m, true)), "bad treasure");
                chests.Add(relic.Id);
            }
            ++openings;
        }
        if (count >= 200)
        {
            Check(tiers.Count == 7, "missing relic tiers");
            Check(cardPools.Count >= 7 && potionPools.Count >= 3, "pools not mixed");
        }
        Console.WriteLine($"LOOT PASS rewards={runs} distinctRelics={dropped.Count} tiers={string.Join(',',tiers.Order())} cardPools={cardPools.Count} potionPools={potionPools.Count} shops={openings} shopRelics={shops.Count} chests={openings} chestRelics={chests.Count}");
    }
}
