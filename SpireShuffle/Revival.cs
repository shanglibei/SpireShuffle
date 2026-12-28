using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

// The Test Subject revives on the same Creature, bypassing CreateCreature.
// Use the native HP and heal commands with one roll per form. This also
// prevents the multiplayer scaling step from going beyond the upper limit.
[HarmonyPatch(typeof(TestSubject), "Revive")]
internal static class SubsequentForms
{
    [HarmonyPrefix]
    private static bool Before(TestSubject __instance, int __0, ref Task __result)
    {
        if (!ModEntry.Config.RandomHp || __instance.Creature.CombatState is not { } state ||
            !MapBattle.Contains(state) || state.RunState is not RunState run ||
            run.CurrentMapCoord == null || __instance.Creature.CombatId is not uint id) return true;
        var key = FormattableString.Invariant($"{__instance.Id.Entry}/form/{__0}");
        __result = Refill(__instance.Creature, Encounters.Hp(run, key, id, ModEntry.Config));
        return false;
    }

    private static async Task Refill(Creature actor, int hp)
    {
        await CreatureCmd.SetMaxHp(actor, hp);
        await CreatureCmd.Heal(actor, hp);
    }
}

// These are the only two vanilla non-terminal transformations that call
// SetMaxAndCurrentHp. Do not touch scripted deaths (e.g. Waterfall Giant).
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.SetMaxAndCurrentHp))]
internal static class SecondaryHp
{
    [HarmonyPrefix]
    private static void Before(Creature __0, ref decimal __1)
    {
        if (!ModEntry.Config.RandomHp || __0.Monster is not (ToughEgg or DecimillipedeSegment) ||
            !__0.IsEnemy || __0.CombatState is not { } state || !MapBattle.Contains(state) ||
            state.RunState is not RunState run || __0.CombatId is not uint id) return;
        string key = __0.Monster.Id.Entry + (__0.Monster is ToughEgg ? "/hatch" : "");
        __1 = Encounters.Hp(run, key, id, ModEntry.Config);
    }
}
