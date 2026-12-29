using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireShuffle;
using static Program;

internal static class HealthChecks
{
    private static readonly System.Reflection.MethodInfo SetConfig =
        AccessTools.PropertySetter(typeof(ModEntry), nameof(ModEntry.Config));

    private static void Configure(Options options) => SetConfig.Invoke(null, [options]);

    private static List<Creature> Spawn(CombatRoom room, RunState run)
    {
        run.PushRoom(room);
        try
        {
            var enemies = BattleChecks.Spawn(room, run);
            Check(enemies.Count > 0 && enemies.All(e => e.CurrentHp == e.MaxHp), $"bad starting HP in {room.Encounter.Id}");
            return enemies;
        }
        finally { run.PopCurrentRoom(); }
    }

    private static List<Creature> Spawn<T>(RunState run, RoomType kind) where T : EncounterModel
    {
        var room = new CombatRoom(ModelDb.Encounter<T>().ToMutable(), run);
        MapBattle.Register(room, kind);
        return Spawn(room, run);
    }

    private static void CheckHp(Creature enemy, int min, int max)
        => Check(enemy.MaxHp >= min && enemy.MaxHp <= max,
            $"{enemy.Monster!.Id} has {enemy.MaxHp} HP, expected {min} to {max}");

    private static void DamageCaps(int colonyHp, int exoskeletonHp)
    {
        var run = NewRun("HPSHELLS");
        run.AddVisitedMapCoord(new MapCoord(2, 1));
        var colony = Spawn<SkulkingColonyElite>(run, RoomType.Elite).Single(e => e.Monster is SkulkingColony);
        var exoskeletons = Spawn<ExoskeletonsWeak>(run, RoomType.Monster);
        Check(exoskeletons.Count >= 2 && exoskeletons.All(e => e.Monster is Exoskeleton), "missing exoskeletons");
        CheckHp(colony, colonyHp, colonyHp);
        foreach (var e in exoskeletons) CheckHp(e, exoskeletonHp, exoskeletonHp);
    }

    private static RunState CheckActBosses((int Min, int Max)[] ranges)
    {
        var run = NewRun("HPBOSSRANGES");
        BattleChecks.Connect(run);
        for (int act = 0; act < ranges.Length; ++act)
        {
            run.CurrentActIndex = act;
            run.AddVisitedMapCoord(new MapCoord(2, 1));
            var boss = Spawn<AeonglassBoss>(run, RoomType.Boss).Single();
            CheckHp(boss, ranges[act].Min, ranges[act].Max);
        }
        return run;
    }

    private static int[] CompareBossRoles(int bossMin, int bossMax)
    {
        var run = NewRun("HPBOSSROLES");
        BattleChecks.Connect(run);
        run.CurrentActIndex = 2;
        run.AddVisitedMapCoord(new MapCoord(2, 1));
        var queen = Spawn<QueenBoss>(run, RoomType.Boss);
        CheckHp(queen.Single(e => e.Monster is not TorchHeadAmalgam), bossMin, bossMax);
        var torch = queen.Single(e => e.Monster is TorchHeadAmalgam);
        var kin = Spawn<TheKinBoss>(run, RoomType.Boss);
        CheckHp(kin.Single(e => e.Monster is not KinFollower), bossMin, bossMax);
        var followers = kin.Where(e => e.Monster is KinFollower).ToArray();
        Check(followers.Length == 2, "missing Kin followers");

        var challenge = NewRun("QUQUQU");
        BattleChecks.Connect(challenge);
        challenge.CurrentActIndex = 2;
        challenge.AddVisitedMapCoord(new MapCoord(2, 1));
        var finale = BattleChecks.CreateRoom(RoomType.Boss, MapPointType.Boss);
        Check(finale.RoomType == RoomType.Boss && finale.Encounter is PhrogParasiteElite, "elite finale lost its room or encounter type");
        var parasite = Spawn(finale, challenge).Single();
        return [torch.MaxHp, ..followers.Select(e => e.MaxHp), parasite.MaxHp];
    }

    private static void BossRanges(bool weighted)
    {
        string[] settings = [$"WeightedHp={weighted}", "MinHp=35", "FreshHpEachRun=false",
            "Act1MaxHp=36", "Act2MaxHp=91", "Act3MaxHp=201",
            "Act1BossMinHp=41", "Act2BossMinHp=90"];
        Configure(Options.Parse([..settings, "Act3BossMinHp=200", "BossMaxHp=201"]));
        var run = CheckActBosses([(41, 201), (90, 201), (200, 201)]);
        Configure(Options.Parse([..settings, "Act3MaxHp=35", "Act3BossMinHp=200", "BossMaxHp=201"]));
        foreach (var kind in new[] { RoomType.Monster, RoomType.Elite, RoomType.Boss })
        {
            var crab = Spawn<KaiserCrabBoss>(run, kind);
            int floor = kind == RoomType.Boss ? 200 : 35;
            int cap = kind == RoomType.Boss ? 201 : 35;
            CheckHp(crab.Single(e => e.Monster is Crusher), floor, cap);
            CheckHp(crab.Single(e => e.Monster is Rocket), floor, cap);
        }

        Configure(Options.Parse([..settings, "Act3BossMinHp=200", "BossMaxHp=201"]));
        var others = CompareBossRoles(200, 201);
        Configure(Options.Parse([..settings, "Act3BossMinHp=1", "BossMaxHp=70"]));
        Check(others.SequenceEqual(CompareBossRoles(35, 70)), $"boss HP range changed a follower or elite (weighted={weighted})");
        Check(others.All(hp => hp is >= 35 and <= 201), "follower or elite outside the act HP range");

        Configure(Options.Parse([..settings, "Act3BossMinHp=1", "BossMaxHp=36"]));
        CheckActBosses([(36, 36), (36, 36), (35, 36)]);
        Configure(Options.Parse([..settings, "MinHp=80", "BossMaxHp=55"]));
        CheckActBosses([(55, 55), (55, 55), (55, 55)]);
    }

    private static void CheckDoubleFinale()
    {
        Configure(Options.Parse(["MinHp=64", "Act3MaxHp=64", "Act3BossMinHp=1500", "FreshHpEachRun=false"]));
        var run = ChallengeChecks.Custom("ALLBOSS", ModelDb.Act<Overgrowth>(), ascension: 10);
        run.CurrentActIndex = 2;
        run.Map = StandardActMap.CreateFor(run, false);
        var path = run.Map.GetPointsInRow(1).First();
        run.AddVisitedMapCoord(path.coord);
        var randomBoss = BattleChecks.CreateRoom(RoomType.Monster, path.PointType);
        Check(randomBoss.Encounter.RoomType == RoomType.Boss, "missing ALLBOSS route encounter");
        foreach (var enemy in Spawn(BattleChecks.RestoreRoom(randomBoss, run), run)) CheckHp(enemy, 64, 64);

        var first = run.Map.BossMapPoint;
        var second = run.Map.SecondBossMapPoint;
        Check(second is not null, "missing second act boss node");
        foreach (var point in new[] { first, second! })
        {
            run.AddVisitedMapCoord(point.coord);
            var room = BattleChecks.CreateRoom(RoomType.Boss, point.PointType);
            Check(room.RoomType == RoomType.Boss && room.Encounter.RoomType == RoomType.Boss &&
                room.Encounter.Id == run.Act.PullNextEncounter(RoomType.Boss).Id, "wrong act boss on a finale node");
            var enemies = Spawn(BattleChecks.RestoreRoom(room, run), run);
            Check(enemies.Any(e => e.MaxHp == 1500), "act boss lost its range after restore");
            foreach (var enemy in enemies)
            {
                int hp = enemy.Monster is TorchHeadAmalgam or KinFollower ? 64 : 1500;
                CheckHp(enemy, hp, hp);
            }
            run.Act.MarkRoomVisited(RoomType.Boss);
        }
    }

    private static void SampleDefaultRolls(bool weighted)
    {
        var run = NewRun("HPDISTRIBUTION");
        var options = Options.Parse([$"WeightedHp={weighted}"]);
        var boss = ModelDb.Encounter<AeonglassBoss>();
        int[] floors = [200, 300, 600];
        double[] lowShares = [.50, .45, .40];
        double[] highShares = [.05, .10, .15];
        for (int act = 0; act < floors.Length; act++)
        {
            run.CurrentActIndex = act;
            run.AddVisitedMapCoord(new MapCoord(2, 1));
            int floor = floors[act];
            var coral = new HashSet<int>();
            var bugs = new HashSet<int>();
            int lowest = 1500, highest = 0, low = 0, high = 0;
            const int count = 65536;
            for (uint id = 1; id <= count; id++)
            {
                if (id <= 4096)
                {
                    coral.Add(Encounters.Hp(run, "SKULKING_COLONY", id, options, null));
                    bugs.Add(Encounters.Hp(run, "EXOSKELETON", id, options, null));
                }
                int hp = Encounters.Hp(run, "AEONGLASS", id, options, boss, RoomType.Boss);
                Check(hp >= floor && hp <= 1500, "boss outside act range");
                lowest = Math.Min(lowest, hp);
                highest = Math.Max(highest, hp);
                if (hp <= floor + 150) low++;
                if (hp >= 1000) high++;
            }
            Check(coral.SetEquals(Enumerable.Range(1, 60)) && bugs.SetEquals(Enumerable.Range(1, 27)),
                "special caps must still allow all lower HP values");
            Check(lowest == floor && highest == 1500, $"lost a boss HP endpoint: {lowest} to {highest}");
            double lowShare = (double)low / count, highShare = (double)high / count;
            double expectedLow = weighted ? lowShares[act] : 151d / (1501 - floor);
            double expectedHigh = weighted ? highShares[act] : 501d / (1501 - floor);
            Check(Math.Abs(lowShare - expectedLow) < .02 && Math.Abs(highShare - expectedHigh) < .02,
                $"unexpected boss HP distribution: low={lowShare:P1} high={highShare:P1}");
            Console.WriteLine($"HP SAMPLE PASS act={act+1} weighted={weighted} n={count} boss={lowest}-{highest} low={lowShare:P1} high={highShare:P1}");
        }
    }

    public static void Test()
    {
        var previous = ModEntry.Config;
        try
        {
            var legacy = Options.Parse(["MinHp=80"]);
            Check(legacy is { SkulkingColonyMaxHp: 60, ExoskeletonMaxHp: 27,
                Act1BossMinHp: 200, Act2BossMinHp: 300, Act3BossMinHp: 600, BossMaxHp: 1500 }, "old HP config lost new defaults");
            Configure(legacy);
            DamageCaps(60, 27);
            Configure(Options.Parse(["MinHp=80", "SkulkingColonyMaxHp=56", "ExoskeletonMaxHp=39"]));
            DamageCaps(56, 39);
            Configure(Options.Parse(["MinHp=18", "Act1MaxHp=18", "SkulkingColonyMaxHp=56", "ExoskeletonMaxHp=39"]));
            DamageCaps(18, 18);

            BossRanges(weighted: true);
            BossRanges(weighted: false);
            SampleDefaultRolls(weighted: true);
            SampleDefaultRolls(weighted: false);

            Configure(new Options());
            CheckActBosses([(200, 1500), (300, 1500), (600, 1500)]);
            var demo = ChallengeChecks.Custom("20HP00000738", ModelDb.Act<Overgrowth>());
            RunHealth.Remember(demo, 1750000000);
            demo.AddVisitedMapCoord(new MapCoord(0, 1));
            var opening = BattleChecks.CreateRoom(RoomType.Monster, MapPointType.Monster);
            Check(opening.RoomType == RoomType.Monster && opening.Encounter is AeonglassBoss, "demo encounter changed");
            CheckHp(Spawn(opening, demo).Single(), 20, 20);
            CheckDoubleFinale();
        }
        finally { Configure(previous); }
        Console.WriteLine("HEALTH PASS damage caps, act boss ranges, encounter roles, legacy cfg, weighted and uniform rolls, demo");
    }
}
