using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using SpireShuffle;
using static Program;

internal static class ExampleSeeds
{
    public static void Test()
    {
        const string seed = "20HP00000738";
        foreach (var act in new ActModel[] { ModelDb.Act<Overgrowth>(), ModelDb.Act<Underdocks>() })
        {
            var run = ChallengeChecks.Custom(seed, act);
            RunHealth.Remember(run, 100000 + act.Id.Entry.Length);
            run.Map = Hook.ModifyGeneratedMap(run, StandardActMap.CreateFor(run, false), 0);
            var p = run.Map.GetPointsInRow(1).OrderBy(point => point.coord.col).First();
            Check(p.coord.col == 0, "demo route moved");
            run.AddVisitedMapCoord(run.Map.StartingMapPoint.coord);
            run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, run.Act.Ancient.Id);
            run.AddVisitedMapCoord(p.coord);
            var room = BattleChecks.CreateRoom(RoomType.Monster, p.PointType);
            run.PushRoom(room);
            run.AppendToMapPointHistory(p.PointType, room.RoomType, room.ModelId);
            var enemy = BattleChecks.Spawn(room, run).Single();
            Check(room.RoomType == RoomType.Monster && room.Encounter is AeonglassBoss &&
                enemy.CurrentHp == 20 && enemy.MaxHp == 20, "example mismatch");
            var rewards = LootChecks.Generate(run.Players[0], room).Rewards;
            var relic = rewards.OfType<RelicReward>().Single().Relic!;
            Console.WriteLine($"EXAMPLE PASS seed={seed} act={act.Id.Entry} col={p.coord.col} encounter={room.Encounter.Id.Entry} hp={enemy.CurrentHp} relic={relic.Id.Entry} rarity={relic.Rarity} gold={rewards.OfType<GoldReward>().Single().Amount}");
        }
    }
}
