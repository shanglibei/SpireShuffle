using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Multiplayer.Game;

namespace SpireShuffle;

// InitializeShared receives the original start time again when a save or
// replay is loaded. This gives each new playthrough its own HP rolls
// without creating files, writing extra save fields or touching other RNGs.
[HarmonyPatch(typeof(RunManager), "InitializeShared")]
internal static class RunHealth
{
    private sealed record Session(long Start);
    private static readonly ConditionalWeakTable<IRunState, Session> sessions = new();

    [HarmonyPrefix]
    private static void Before(RunManager __instance, ref long __4)
    {
        // The host's time is written into the native StartTime save field
        // on every peer. No custom fields or sidecar files are required.
        if (__instance.DebugOnlyGetState() is { } run && sessions.TryGetValue(run, out var session))
            __4 = session.Start;
    }

    [HarmonyPostfix]
    private static void After(RunManager __instance, INetGameService __0, long __4)
    {
        if (__instance.DebugOnlyGetState() is { } run)
            Remember(run, __4, ModEntry.SharedTimeActive &&
                __0.Type is NetGameType.Host or NetGameType.Client or NetGameType.Replay);
    }

    internal static void Remember(IRunState run, long started, bool shared = false)
    {
        if ((run.Players.Count == 1 || shared) && started > 0)
            sessions.AddOrUpdate(run, new Session(started));
        if (ModEntry.QualityActive || ModEntry.RelicValuesActive || ModEntry.PotionValuesActive) RunValues.Start(run);
    }

    internal static bool IsDemo(IRunState run, string monster, uint id) =>
        run.Rng.StringSeed == "20HP00000738" && run.CurrentActIndex == 0 &&
        run.CurrentMapCoord is { col: 0, row: 1 } && monster == "AEONGLASS" && id == 1;

    internal static string Vary(IRunState run, string key) => sessions.TryGetValue(run, out var session)
        ? FormattableString.Invariant($"{key}/run/{session.Start}")
        : key;

    internal static string Domain(IRunState run, string monster, uint id, Options options)
    {
        string key = FormattableString.Invariant($"hp/{id}/{monster}");
        return options.FreshHpEachRun ? Vary(run, key) : key;
    }
}
