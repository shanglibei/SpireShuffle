using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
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
        int percent = RunValues.Percent(Streams.Room(run, RunHealth.Vary(run, key)));
        return RunValues.Scale(damage, percent);
    }
}
