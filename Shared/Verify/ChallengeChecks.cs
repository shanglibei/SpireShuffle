using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using SpireShuffle;
using static Program;

internal static class ChallengeChecks
{
    public static RunState Custom(string raw, ActModel first, int ascension = 0, int playerCount = 1)
    {
        var acts = ActModel.GetDefaultList().ToArray();
        acts[0] = first;
        var party = Enumerable.Range(1, playerCount)
            .Select(n => Player.CreateForNewRun<Ironclad>(UnlockState.all, (ulong)n)).ToArray();
        var run = RunState.CreateForNewRun(party, acts.Select(a => a.ToMutable()).ToArray(), [],
            GameMode.Standard, true, ascension, SeedHelper.CanonicalizeSeed(raw));
        BattleChecks.Connect(run, ascension);
        return run;
    }

    public static void Test()
    {
        Check(Challenges.For(NewRun("ALLBOSSX")) == Challenge.None, "near match hijacked");
        var pairs = new (string input, Challenge mode)[] {
            ("ALLBOSS", Challenge.Bosses), ("ALLELITE", Challenge.Elites),
            ("QUQUQU", Challenge.Parasite), ("QUQUQU2", Challenge.ParasiteWithBrood) };
        foreach (var (input, mode) in pairs)
        {
            int rooms = 0, bosses = 0, spawns = 0;
            string? sample = null;
            var models = new HashSet<ModelId>();
            foreach (var first in new ActModel[] {ModelDb.Act<Overgrowth>(), ModelDb.Act<Underdocks>()})
            foreach (int asc in new[] {0, 10})
            for (int index = 0; index < 3; ++index)
            {
                var run = Custom(" " + input.ToLowerInvariant() + " ", first, asc, asc == 0 ? 1 : 2);
                Check(Challenges.For(run) == mode, "seed normalization " + input);
                run.CurrentActIndex = index;
                run.Map = Hook.ModifyGeneratedMap(run, StandardActMap.CreateFor(run, false), index);
                var points = run.Map.GetAllMapPoints().Append(run.Map.BossMapPoint).ToList();
                if (run.Map.SecondBossMapPoint is { } second) points.Add(second);
                bool spawned = false;
                foreach (var p in points.DistinctBy(p => p.coord).OrderBy(p => p.coord.row).ThenBy(p => p.coord.col))
                {
                    if (p.PointType is not (MapPointType.Monster or MapPointType.Elite or MapPointType.Unknown or MapPointType.Boss)) continue;
                    run.ClearVisitedMapCoordsDebug();
                    run.AddVisitedMapCoord(p.coord);
                    var kind = p.PointType switch
                    {
                        MapPointType.Elite => RoomType.Elite,
                        MapPointType.Boss => RoomType.Boss,
                        _ => RoomType.Monster
                    };
                    var room = BattleChecks.CreateRoom(kind, p.PointType);
                    var encounter = room.Encounter;
                    Check(room.RoomType == kind, "room progression tier");
                    Check(mode switch
                    {
                        Challenge.Bosses => encounter.RoomType == RoomType.Boss,
                        Challenge.Elites => encounter.RoomType == RoomType.Elite,
                        _ => encounter is PhrogParasiteElite
                    }, "unexpected group " + input + " " + encounter.Id);
                    models.Add(encounter.Id);
                    run.PushRoom(room);
                    run.AppendToMapPointHistory(p.PointType, kind, encounter.Id);
                    if (!spawned)
                    {
                        var actors = BattleChecks.Spawn(room, run);
                        sample ??= $"{encounter.Id.Entry}/{string.Join('+', actors.Select(e => e.CurrentHp))}";
                        if (mode is Challenge.Parasite or Challenge.ParasiteWithBrood)
                        {
                            var enemy = actors.Single();
                            Check(enemy.Monster is PhrogParasite, "wrong parasite");
                            enemy.Monster!.AfterAddedToRoom().GetAwaiter().GetResult();
                            Check(enemy.HasPower<InfestedPower>() == (mode == Challenge.ParasiteWithBrood), "brood mode");
                        }
                        spawned = true;
                        ++spawns;
                    }
                    if (kind == RoomType.Boss)
                    {
                        ++bosses;
                        if (mode == Challenge.Bosses)
                            Check(encounter.Id == run.Act.PullNextEncounter(kind).Id, "boss icon mismatch");
                        else
                        {
                            Check(Challenges.Select(mode, run, kind, p.coord)!.Id == encounter.Id, "elite preview mismatch");
                            Check(ImageHelper.GetRoomIconPath(p.PointType, kind, encounter.Id)!.EndsWith("/elite.png") &&
                                ImageHelper.GetRoomIconOutlinePath(p.PointType, kind, encounter.Id)!.EndsWith("/elite_outline.png"),
                                "missing elite history icon");
                        }
                        run.Act.MarkRoomVisited(kind);
                    }
                    BattleChecks.RestoreRoom(room, run);
                    run.PopCurrentRoom();
                    rooms++;
                }
                for (int k = 0; k < 5; k++)
                {
                    var e = run.Act.PullNextEvent(run);
                    Check(!Challenges.IsScriptedBattle(e), "scripted encounter in challenge");
                    run.Act.MarkRoomVisited(RoomType.Event);
                }
            }
            Check(bosses == 14 && spawns == 12, "missing act bosses or spawns " + bosses);
            if (mode is Challenge.Bosses or Challenge.Elites) Check(models.Count == 12, "pool coverage");
            Console.WriteLine($"CHALLENGE PASS input={input} normalized={SeedHelper.CanonicalizeSeed(input)} rooms={rooms} bosses={bosses} spawns={spawns} encounters={models.Count} first={sample}");
        }
    }
}
