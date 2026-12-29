using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using SpireShuffle;
using static Program;

internal static class BattleChecks
{
    static readonly System.Reflection.MethodInfo Create = AccessTools.Method(typeof(RunManager), "CreateRoom");

    public static void Connect(RunState run, int ascension = 0)
    {
        var mgr = RunManager.Instance;
        AccessTools.PropertySetter(typeof(RunManager), "State").Invoke(mgr, [run]);
        AccessTools.PropertySetter(typeof(RunManager), nameof(RunManager.AscensionManager)).Invoke(mgr, [new AscensionManager(run.GameMode, ascension)]);
        foreach (var model in run.RunModels) model.OnRunCreated(run);
        mgr.GenerateRooms();
    }

    public static CombatRoom CreateRoom(RoomType kind, MapPointType point, EncounterModel? forced = null)
        => (CombatRoom)Create.Invoke(RunManager.Instance, [kind, point, forced])!;

    public static List<Creature> Spawn(CombatRoom room, RunState run)
    {
        var list = new List<Creature>();
        foreach (var member in run.Players)
        {
            room.CombatState.AddPlayer(member);
            member.ResetCombatState();
        }
        room.Encounter.GenerateMonstersWithSlots(run);
        foreach (var (monster, slot) in room.Encounter.MonstersWithSlots)
        {
            var actor = room.CombatState.CreateCreature(monster, CombatSide.Enemy, slot);
            room.CombatState.AddCreature(actor);
            var options = ModEntry.Config;
            int hp = Encounters.Hp(run, monster.Id.Entry, actor.CombatId!.Value, options, room.Encounter, room.RoomType);
            int cap = Encounters.IsActBoss(room.RoomType, room.Encounter, monster.Id.Entry)
                ? options.BossMaxHp : options.HpCap(run.CurrentActIndex);
            Check(actor.MaxHp == hp && actor.CurrentHp == hp && hp >= 1 && hp <= cap, $"bad hp {monster.Id} {actor.MaxHp}/{hp}");
            list.Add(actor);
        }
        return list;
    }

    public static CombatRoom RestoreRoom(CombatRoom room, RunState run)
    {
        room.MarkPreFinished();
        var codec = JsonSerializationUtility.GetTypeInfo<SerializableRoom>();
        string json = JsonSerializer.Serialize(room.ToSerializable(), codec);
        var data = JsonSerializer.Deserialize(json, codec)!;
        var restored = CombatRoom.FromSerializable(data, run);
        Check(room.RoomType == data.RoomType && restored.RoomType == room.RoomType && MapBattle.KindOf(restored.CombatState) == room.RoomType &&
            restored.Encounter.Id == room.Encounter.Id && restored.IsPreFinished, "combat save round-trip");
        return restored;
    }

    public static void Test(int count)
    {
        var mgr = RunManager.Instance;
        var bossIds = new HashSet<ModelId>();
        var encounterIds = new HashSet<ModelId>();
        int enemies = 0, bossHits = 0, eliteHits = 0, eventCount = 0;
        var events = new HashSet<ModelId>();
        Console.WriteLine("POOLS " + string.Join(", ", new[] {RoomType.Monster,RoomType.Elite,RoomType.Boss}
            .Select(t => $"{t}={Encounters.Pool(t).Length}")));
        for (int i = 0; i < count; i++)
        {
            var run = NewRun($"ARENA{i}", i % 4 == 1 ? 2 : 1);
            Connect(run, i % 2 == 0 ? 10 : 0);
            foreach (var act in run.Acts)
            {
                Check(act.BossEncounter.RoomType == RoomType.Boss, "wrong boss type");
                Check(act.SecondBossEncounter?.Id != act.BossEncounter.Id, "boss repeated");
                var copy = ActModel.FromSave(act.ToSave());
                Check(copy.BossEncounter.Id == act.BossEncounter.Id && copy.SecondBossEncounter?.Id == act.SecondBossEncounter?.Id, "act save");
                bossIds.Add(act.BossEncounter.Id);
            }
            Check(run.Acts[^1].HasSecondBoss == (i % 2 == 0), "second boss settings");
            run.CurrentActIndex = i % 3;
            run.Map = Hook.ModifyGeneratedMap(run, StandardActMap.CreateFor(run, false), run.CurrentActIndex);
            var point = run.Map.GetPointsInRow(1).First();
            run.AddVisitedMapCoord(point.coord);
            var kind = i % 3 == 1 ? RoomType.Elite : RoomType.Monster;
            var type = i % 3 == 0 ? MapPointType.Unknown : i % 3 == 1 ? MapPointType.Elite : MapPointType.Monster;
            var room = CreateRoom(kind, type);
            Check(room.RoomType == kind, "map category changed");
            Check(room.Encounter.Id == CreateRoom(kind, type).Encounter.Id, "rerolled the same coordinate");
            var forced = run.Act.AllWeakEncounters.First().ToMutable();
            Check(CreateRoom(RoomType.Monster, type, forced).Encounter == forced, "explicit encounter replaced");
            if (room.Encounter.RoomType == RoomType.Boss) ++bossHits;
            if (room.Encounter.RoomType == RoomType.Elite) ++eliteHits;
            encounterIds.Add(room.Encounter.Id);
            run.AppendToMapPointHistory(type, room.RoomType, room.ModelId);
            run.Act.MarkRoomVisited(room.RoomType);
            Check(run.Act.PullNextEncounter(RoomType.Boss).Id == run.Act.BossEncounter.Id, "regular encounter consumed a boss");
            var group = Spawn(room, run);
            Check(group.Count > 0, "empty encounter");
            enemies += group.Count;
            RestoreRoom(room, run);
            var actual = CreateRoom(RoomType.Boss, MapPointType.Boss);
            Check(actual.RoomType == RoomType.Boss && actual.Encounter.Id == run.Act.BossEncounter.Id, "map icon mismatch");
            run.Act.MarkRoomVisited(actual.RoomType);
            if (run.Act.HasSecondBoss)
                Check(CreateRoom(RoomType.Boss, MapPointType.Boss).Encounter.Id == run.Act.SecondBossEncounter!.Id, "second boss lost");
            var evt = run.Act.PullNextEvent(run);
            Check(run.VisitedEventIds.Contains(evt.Id) && evt.IsAllowed(run) && evt is not AncientEventModel, "invalid event");
            events.Add(evt.Id);
            eventCount++;
        }

        Console.WriteLine($"BATTLE PASS battles={count} roomsRestored={count} enemies={enemies} encounters={encounterIds.Count} actBossPool={bossIds.Count} rolledBoss={bossHits} rolledElite={eliteHits} events={eventCount} uniqueEvents={events.Count}");
        var starter = NewRun("ALLENEMY");
        Connect(starter);
        starter.AddVisitedMapCoord(new MapCoord(3, 1));
        int total = 0;
        foreach (var kind in new[] { RoomType.Monster, RoomType.Elite, RoomType.Boss })
        foreach (var model in Encounters.Pool(kind))
        {
            var run = NewRun("ALLENEMY");
            run.AddVisitedMapCoord(new MapCoord(3, 1));
            var room = new CombatRoom(model.ToMutable(), run);
            MapBattle.Register(room, kind);
            var enemiesInRoom = Spawn(room, run);
            Check(enemiesInRoom.Count > 0, "empty full-pool encounter");
            total += enemiesInRoom.Count;
        }
        Console.WriteLine($"FULL POOL PASS enemies={total}");
    }
}
