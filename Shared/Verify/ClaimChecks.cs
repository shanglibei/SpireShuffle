using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireShuffle;
using static Program;

internal static class ClaimChecks
{
    internal static (Player player, CombatRoom room) Start(string seed = "CLAIMS", RoomType type = RoomType.Monster)
    {
        var run = NewRun(seed);
        BattleChecks.Connect(run);
        var player = run.Players[0];
        run.Map = Hook.ModifyGeneratedMap(run, StandardActMap.CreateFor(run, false), 0);
        run.AddVisitedMapCoord(run.Map.GetPointsInRow(1).First().coord);
        run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
        player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
        var point = type == RoomType.Elite ? MapPointType.Elite : MapPointType.Monster;
        var room = BattleChecks.CreateRoom(type, point);
        run.PushRoom(room);
        run.AppendToMapPointHistory(point, type, room.ModelId);
        return (player, room);
    }

    private static RelicReward Offer<T>(Player p) where T : RelicModel
    {
        var tray = new List<Reward>();
        var item = Relics.Prepare(ModelDb.Relic<T>(), p, new Rng(1))!;
        var reward = ClaimGuard.Offer(item, p, tray, 1);
        tray.Add(reward);
        return reward;
    }

    private static RelicModel Click(RelicReward reward)
    {
        var player = reward.Player;
        int count = player.Relics.Count;
        Check(reward.SelectUnsynchronized().GetAwaiter().GetResult() && reward.SuccessfullySelected, "rejected " + reward.Relic!.Id);
        var claimed = reward.ClaimedRelic!;
        Check(reward.Relic == claimed && player.Relics.Contains(claimed) && player.Relics.Count == count + 1, "claim inventory");
        Check(player.RunState.CurrentMapPointHistoryEntry!.GetEntry(player.NetId).RelicChoices.Any(c => c.choice == claimed.Id && c.wasPicked), "claim history");
        return claimed;
    }

    public static void Test(bool thorough)
    {
        var (p, _) = Start();
        var tooth = Offer<ArchaicTooth>(p);
        p.Deck.RemoveInternal(p.Deck.Cards.First(c => c is Bash));
        var replacement = Click(tooth);
        Check(replacement is not ArchaicTooth && Relics.Passive(replacement), "invalid tooth left in tray");
        var (p2, _) = Start();
        var tooth2 = Offer<ArchaicTooth>(p2);
        p2.Deck.RemoveInternal(p2.Deck.Cards.First(c => c is Bash));
        Check(Click(tooth2).Id == replacement.Id, "replacement not deterministic");

        var touch = Offer<TouchOfOrobas>(p);
        p.AddRelicInternal(ModelDb.Relic<BlackBlood>().ToMutable());
        Check(Click(touch) is not TouchOfOrobas && p.Relics.OfType<BlackBlood>().Count() == 1, "upgrade duplicated");
        var (p3, _) = Start();
        var vajra = Offer<Vajra>(p3);
        Check(!p3.RelicGrabBag.Contains(ModelDb.Relic<Vajra>()), "missing bag reservation");
        p3.AddRelicInternal(ModelDb.Relic<Vajra>().ToMutable());
        Check(Click(vajra) is not Vajra && p3.Relics.OfType<Vajra>().Count() == 1, "duplicate claim");
        var pet = Offer<Wuppy>(p3);
        Check(Click(pet) is Wuppy { MaxHp:60, CurrentHp:60 }, "post-combat pet");
        Check(!Relics.Eligible(ModelDb.Relic<PaelsLegion>(), p3), "two pets");
        Check(!Relics.Eligible(ModelDb.Relic<CallingBell>(), p3, true), "async chest reward");
        Check(!Relics.Eligible(ModelDb.Relic<GoldenCompass>(), p3), "current map can be discarded");

        var (owner, room) = Start("BLACKSTAR", RoomType.Elite);
        owner.AddRelicInternal(ModelDb.Relic<BlackStar>().ToMutable());
        var slots = LootChecks.Generate(owner, room).Rewards.OfType<RelicReward>().ToList();
        Check(slots.Count == 2 && slots[0].IsPopulated && slots[1].IsPopulated && slots[0].Relic!.Id != slots[1].Relic!.Id,
            "Black Star slots");

        int acquired = 0;
        if (thorough)
        {
            foreach (var model in Relics.All.Where(r => Relics.Eligible(r, owner, shared:true)))
            {
                var (person, _) = Start();
                if (!Relics.Eligible(model, person, shared:true)) continue;
                var reward = ClaimGuard.Offer(model.ToMutable(), person, [], 1);
                try { Check(Click(reward).Id == model.Id, "passive changed"); ++acquired; }
                catch (Exception ex) { throw new InvalidOperationException("obtain " + model.Id, ex); }
            }
        }
        Console.WriteLine($"CLAIM PASS invalidated=4 wuppy=1 blackStar=2 passives={acquired}");
    }
}
