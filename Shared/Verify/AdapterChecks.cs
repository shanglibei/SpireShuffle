using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using static Program;

// Simulate one disappearing interface using local test methods only.
// The surviving group must remain active and the failed one must roll back.
internal static class AdapterChecks
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Stable() => 4;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Revert() => 7;

    [HarmonyPatch(typeof(AdapterChecks), nameof(Stable))]
    private static class Keep
    {
        [HarmonyPostfix] private static void After(ref int __result) => __result++;
    }

    [HarmonyPatch(typeof(AdapterChecks), nameof(Revert))]
    private static class Partial
    {
        [HarmonyPostfix] private static void After(ref int __result) => __result++;
    }

    [HarmonyPatch(typeof(AdapterChecks), "NoLongerAvailable")]
    private static class Missing
    {
        [HarmonyPostfix] private static void After() { }
    }

    internal static void Test(Assembly mod)
    {
        var planType = mod.GetType("RuntimeBridge.PatchPlan", true)!;
        string id = "Test" + mod.GetName().Name;
        object plan = Activator.CreateInstance(planType, BindingFlags.Instance | BindingFlags.Public |
            BindingFlags.NonPublic, null, [id], null)!;
        bool Try(string label, params Type[] targets) =>
            (bool)AccessTools.Method(planType, "Install").Invoke(plan, [label, targets])!;
        try
        {
            Check(Stable() == 4 && Revert() == 7, "stale stub");
            Check(Try("survives", typeof(Keep)), "working patch rejected");
            Check(!Try("optional", typeof(Partial), typeof(Missing)), "bad patch accepted");
            Check(Stable() == 5 && Revert() == 7, "failure leaked into independent group");
            object?[] args = [MapPointType.Unknown, null, null];
            Check((bool)AccessTools.Method(mod.GetType("RuntimeBridge.GameApi", true)!, "Paths")
                .Invoke(null, args)! && args[1] is string {Length: > 0} && args[2] is string {Length: > 0}, "icon paths");
        }
        finally
        {
            var patcher = new Harmony("codex.sts2." + id + ".survives");
            patcher.UnpatchAll(patcher.Id);
        }
        Check(Stable() == 4, "fixture not cleared");
        Console.WriteLine("ADAPTER PASS " + mod.GetName().Name + " optionalFailureIsolated=1 rollback=1 iconPaths=2");
    }
}
