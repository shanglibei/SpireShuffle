using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

internal enum Challenge { None, Bosses, Elites, Parasite, ParasiteWithBrood }

internal static class Challenges
{
    // The lobby maps O -> 0 and I -> 1, including in saved custom seeds.
    // Never trigger on a hash collision with an unrelated run.
    internal static Challenge For(IRunState run)
    {
        if (!ModEntry.ChallengesActive || ApiVariants.Dread(run)) return Challenge.None;
        return SeedHelper.CanonicalizeSeed(run.Rng.StringSeed) switch
        {
            "ALLB0SS" => Challenge.Bosses,
            "ALLEL1TE" => Challenge.Elites,
            "QUQUQU" => Challenge.Parasite,
            "QUQUQU2" => Challenge.ParasiteWithBrood,
            _ => Challenge.None
        };
    }

    internal static bool UsesEliteFinale(IRunState run) =>
        For(run) is Challenge.Elites or Challenge.Parasite or Challenge.ParasiteWithBrood;

    internal static EncounterModel? Select(Challenge challenge, IRunState run, RoomType original, MapCoord? preview = null)
    {
        if (challenge is Challenge.Parasite or Challenge.ParasiteWithBrood)
            return ModelDb.Encounter<PhrogParasiteElite>();
        // The game has already chosen and displayed the real act bosses.
        if (challenge == Challenge.Bosses && original == RoomType.Boss) return null;
        var tier = challenge == Challenge.Bosses ? RoomType.Boss : RoomType.Elite;
        var rng = Streams.Room(run, FormattableString.Invariant($"challenge/{(int)challenge}"), preview);
        return rng.Pick(Encounters.Pool(tier));
    }

    // Avoid events with scripted targets, timers or follow-up scripts. Do
    // not replace their actors mid-script or rewrite a quest's saved state.
    internal static bool IsScriptedBattle(EventModel e) =>
        e is BattlewornDummy or DenseVegetation or FakeMerchant or PunchOff or TheLanternKey;
}

// This monster's original entry hook only applies Infested. Do not give it
// that power in the solo-parasite challenge. Skipping its death trigger alone
// would leave a power that deliberately stops the combat from ending.
[HarmonyPatch(typeof(PhrogParasite), nameof(PhrogParasite.AfterAddedToRoom))]
internal static class SoloParasite
{
    [HarmonyPrefix]
    private static bool Before(PhrogParasite __instance, ref Task __result)
    {
        if (__instance.Creature.CombatState is not { } state || !MapBattle.Contains(state) ||
            Challenges.For(state.RunState) != Challenge.Parasite) return true;
        __result = Task.CompletedTask;
        return false;
    }
}

// The original elite phase cue throws outside an elite room. In particular
// that exception would stop the parasite's four babies from becoming visible.
// Leave the original map music alone whenever such a group was moved.
[HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.TriggerEliteSecondPhase))]
internal static class ElitePhaseCue
{
    [HarmonyPrefix]
    private static bool Before()
    {
        var room = RunManager.Instance.DebugOnlyGetState()?.CurrentRoom;
        return room is not CombatRoom fight || !MapBattle.TryGet(fight, out _) || room.RoomType == RoomType.Elite;
    }
}

// The game only loads the current act's sound bank. Keep its background
// track instead of requesting assets from another act's bank.
[HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.HasBgm), MethodType.Getter)]
internal static class LocalMusic
{
    [HarmonyPostfix]
    private static void After(EncounterModel __instance, ref bool __result)
    {
        if (!__result || __instance.RoomType != RoomType.Boss ||
            RunManager.Instance.DebugOnlyGetState() is not { } run ||
            run.CurrentRoom is not CombatRoom room || !ReferenceEquals(room.Encounter, __instance) ||
            !MapBattle.TryGet(room, out _)) return;
        __result = run.Act.AllBossEncounters.Any(b => b.Id == __instance.Id);
    }
}
