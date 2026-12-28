using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using SpireShuffle;
using static Program;

internal static class AttackChecks
{
    private const int originalDamage = 50;

    public static void Test()
    {
        var odds = new[] { new[] {15, 35, 35, 13, 2}, new[] {10, 25, 45, 16, 4}, new[] {8, 22, 43, 21, 6} };
        for (int act = 0; act < odds.Length; ++act)
        {
            var counted = Enumerable.Range(0, 100).GroupBy(roll => EnemyAttack.Percent(act, roll)).Select(group => group.Count());
            Check(counted.SequenceEqual(odds[act]), "attack distribution changed for act " + act);
        }

        var set = AccessTools.PropertySetter(typeof(ModEntry), "Config");
        var previous = ModEntry.Config;
        ulong? local = LocalContext.NetId;
        var manager = RunManager.Instance;
        var previousRun = manager.DebugOnlyGetState();
        var previousAscension = manager.AscensionManager;
        try
        {
            set.Invoke(null, [Options.Parse(["RandomEnemyAttack=true", "RandomHp=false"])]);
            var (room, enemy) = Arena();
            var state = room.CombatState;
            var players = state.PlayerCreatures.ToArray();
            var codec = JsonSerializationUtility.GetTypeInfo<SerializableRoom>();
            var savedRoom = JsonSerializer.Deserialize(JsonSerializer.Serialize(room.ToSerializable(), codec), codec)!;
            var (reload, restoredEnemy) = Arena(savedRoom: savedRoom);
            Check(MapBattle.Contains(reload.CombatState) && reload.RoomType == RoomType.Monster,
                "restored encounter does not participate in attack randomization");
            Check(EnemyAttack.BaseCap(state) == 12 && EnemyAttack.BaseCap(Arena(floor: 5).Room.CombatState) == 20 &&
                EnemyAttack.BaseCap(Arena(act: 1).Room.CombatState) == 32 && EnemyAttack.BaseCap(Arena(act: 2).Room.CombatState) == 45,
                "attack caps do not follow the act and floor");

            var multi = new MultiAttackIntent(originalDamage, 3);
            var observed = new HashSet<int>();
            int criticalRound = 0;
            for (int round = 1; round <= 256; ++round)
            {
                state.RoundNumber = reload.CombatState.RoundNumber = round;
                int one = Preview(multi, enemy, players[0]);
                Check(one == Preview(multi, enemy, players[0]) && one == Preview(multi, enemy, players[1]) &&
                    one == Preview(multi, restoredEnemy, reload.CombatState.PlayerCreatures[0]), "attack drift after preview, peer, or reconstruction");
                observed.Add(one);
                if (one == 14) criticalRound = round;
            }
            Check(observed.SetEquals([5, 7, 9, 11, 14]), "attack did not produce its low and critical rolls");

            // Take three actual hits on both players during a critical roll.
            state.RoundNumber = criticalRound;
            foreach (var player in players)
            {
                player.SetMaxHpInternal(200);
                player.SetCurrentHpInternal(200);
            }
            int perHit = Preview(multi, enemy, players[0]);
            LocalContext.NetId = players[0].Player!.NetId;
            Check(multi.GetTotalDamage(players, enemy) == perHit * 3, "multi attack intent total");
            for (int hit = 0; hit < multi.Repeats; ++hit)
            {
                var results = Hit(enemy, players);
                Check(results.Count == 2 && results.All(r => r.UnblockedDamage == perHit), "critical hit does not match preview");
            }
            Check(players.All(p => p.CurrentHp == 200 - perHit * 3), "AOE/multi damage changed on one peer");

            var strength = ModelDb.Power<StrengthPower>().ToMutable();
            var weak = ModelDb.Power<WeakPower>().ToMutable();
            var vulnerable = ModelDb.Power<VulnerablePower>().ToMutable();
            strength.ApplyInternal(enemy, 7, silent: true);
            weak.ApplyInternal(enemy, 2, silent: true);
            vulnerable.ApplyInternal(players[1], 2, silent: true);
            int adjusted = Preview(multi, enemy, players[0]);
            int withVulnerable = Preview(multi, enemy, players[1]);
            Check(adjusted == (int)((perHit + 7m) * 0.75m) && withVulnerable == (int)((perHit + 7m) * 0.75m * 1.5m),
                "strength, weak, or vulnerable applied out of order");
            players[0].GainBlockInternal(100);
            var afterBlock = Hit(enemy, players);
            Check(afterBlock[0].BlockedDamage == adjusted && afterBlock[0].UnblockedDamage == 0 &&
                afterBlock[1].UnblockedDamage == withVulnerable, "different targets did not take the shown damage");

            var intangible = ModelDb.Power<IntangiblePower>().ToMutable();
            intangible.ApplyInternal(players[0], 1, silent: true);
            Check(Preview(multi, enemy, players[0]) == 1, "native cap skipped");
            intangible.RemoveInternal();
            vulnerable.RemoveInternal();
            weak.RemoveInternal();
            strength.RemoveInternal();

            var pet = state.CreateCreature(ModelDb.Monster<Osty>().ToMutable(), CombatSide.Player, null);
            state.AddCreature(pet);
            Check(Damage(state, players[0], enemy, ValueProp.Move | ValueProp.Unpowered) == originalDamage &&
                Damage(state, players[0], enemy, ValueProp.Move | ValueProp.Unblockable) == originalDamage &&
                Damage(state, players[0], enemy, ValueProp.Move, ModifyDamageHookType.Cap) == originalDamage &&
                Damage(state, players[0], enemy, ValueProp.Move, card: ModelDb.Card<StrikeIronclad>()) == originalDamage &&
                Damage(state, enemy, pet, ValueProp.Move) == originalDamage &&
                Damage(state, enemy, enemy, ValueProp.Move) == originalDamage,
                "excluded damage has been randomized");

            var (scripted, scriptedEnemy) = Arena(register: false);
            Check(Preview(multi, scriptedEnemy, scripted.CombatState.PlayerCreatures[0]) == originalDamage,
                "scripted encounter damage changed");

            set.Invoke(null, [Options.Parse(["RandomEnemyAttack=false"])]);
            Check(Preview(multi, enemy, players[0]) == originalDamage, "attack toggle ignored");
            Console.WriteLine("ATTACK PASS acts=3 critical=3-hit peers=2 restored=1 powers=4 block=1 exclusions=8");
        }
        finally
        {
            LocalContext.NetId = local;
            set.Invoke(null, [previous]);
            AccessTools.PropertySetter(typeof(RunManager), "State").Invoke(manager, [previousRun]);
            AccessTools.PropertySetter(typeof(RunManager), nameof(RunManager.AscensionManager)).Invoke(manager, [previousAscension]);
        }
    }

    private static (CombatRoom Room, Creature Enemy) Arena(bool register = true, int act = 0, int floor = 2,
        SerializableRoom? savedRoom = null)
    {
        var run = NewRun("ATTACKWEIGHT", 2);
        BattleChecks.Connect(run);
        run.CurrentActIndex = act;
        run.AddVisitedMapCoord(new MapCoord(0, 1));
        run.ActFloor = floor;
        var room = savedRoom == null ? new CombatRoom(ModelDb.Encounter<AeonglassBoss>().ToMutable(), run) :
            CombatRoom.FromSerializable(savedRoom, run);
        if (register && savedRoom == null) MapBattle.Register(room, RoomType.Monster);
        foreach (var member in run.Players) room.CombatState.AddPlayer(member);
        var enemy = room.CombatState.CreateCreature(ModelDb.Monster<Aeonglass>().ToMutable(), CombatSide.Enemy, null);
        room.CombatState.AddCreature(enemy);
        return (room, enemy);
    }

    private static int Preview(AttackIntent intent, Creature enemy, Creature player)
    {
        LocalContext.NetId = player.Player!.NetId;
        return intent.GetSingleDamage([player], enemy);
    }

    private static List<DamageResult> Hit(Creature enemy, Creature[] targets)
    {
        // Suppress the local vignette and empty test-scene hit animation.
        LocalContext.NetId = null;
        return CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), targets, originalDamage,
            ValueProp.Move | ValueProp.SkipHurtAnim, enemy).GetAwaiter().GetResult().ToList();
    }

    private static decimal Damage(ICombatState state, Creature target, Creature dealer, ValueProp props,
        ModifyDamageHookType kind = ModifyDamageHookType.All, CardModel? card = null) => Hook.ModifyDamage(state.RunState,
            state, target, dealer, originalDamage, props, card, null, kind, CardPreviewMode.None, out _);
}
