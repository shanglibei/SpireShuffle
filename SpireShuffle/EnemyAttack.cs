using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.ValueProps;

namespace SpireShuffle;

// Both AttackIntent and CreatureCmd pass the unmodified hit to this hook.
// Roll once logically per enemy and round, before vanilla powers and caps.
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
internal static class EnemyAttack
{
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void Before(ICombatState? __1, Creature? __2, Creature? __3, ref decimal __4,
        ValueProp __5, CardModel? __6, CardPlay? __7, ModifyDamageHookType __8)
    {
        const ValueProp attackFlags = ValueProp.Move | ValueProp.Unpowered | ValueProp.Unblockable;
        if (!ModEntry.Config.RandomEnemyAttack || __4 <= 0m || (__5 & attackFlags) != ValueProp.Move ||
            __6 != null || __7 != null || __8 != ModifyDamageHookType.All ||
            __1 == null || __1.RunState.CurrentMapCoord == null || !MapBattle.Contains(__1) ||
            __2 is not { Side: CombatSide.Player } ||
            __3 is not { IsEnemy: true, Monster: { } monster, CombatId: uint id } ||
            !ReferenceEquals(__3.CombatState, __1)) return;

        __4 = BaseDamage(__1, monster.Id.Entry, id, __4);
    }

    private static decimal BaseDamage(ICombatState combat, string monster, uint combatId, decimal damage)
    {
        var run = combat.RunState;
        string key = FormattableString.Invariant($"enemy-attack/{combatId}/{monster}/{combat.RoundNumber}");
        int percent = Percent(run.CurrentActIndex, Streams.Room(run, RunHealth.Vary(run, key)).NextInt(100));
        int cap = BaseCap(combat);
        return Math.Max(1m, Math.Round(Math.Min(damage, cap) * percent / 100m, 0,
            MidpointRounding.AwayFromZero));
    }

    internal static int BaseCap(ICombatState combat)
    {
        var run = combat.RunState;
        if (run.CurrentActIndex == 0 && run.ActFloor <= 4 &&
            combat.Encounter is { RoomType: RoomType.Boss } boss &&
            !run.Act.AllBossEncounters.Any(e => e.Id == boss.Id)) return 12;

        return run.CurrentActIndex switch { 0 => 20, 1 => 32, _ => 45 };
    }

    // The last bucket is a rare high roll. Native Strength, Weak, Vulnerable,
    // Intangible and block are applied afterwards on every target separately.
    internal static int Percent(int act, int roll) => act switch
    {
        0 => roll switch { < 15 => 45, < 50 => 60, < 85 => 75, < 98 => 90, _ => 115 },
        1 => roll switch { < 10 => 60, < 35 => 75, < 80 => 90, < 96 => 105, _ => 130 },
        _ => roll switch { < 8 => 75, < 30 => 90, < 73 => 100, < 94 => 115, _ => 140 }
    };
}
