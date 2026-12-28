using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;

namespace RuntimeBridge;

// Compiled into each mod. No extra runtime DLL and no game-version whitelist.
// A feature is installed atomically. Roll back only our own failed feature.
internal sealed class PatchPlan(string mod)
{
    internal readonly List<string> Active = new();
    internal readonly List<string> Skipped = new();

    internal bool Install(string group, params Type[] classes)
    {
        var patcher = new Harmony("codex.sts2." + mod + "." + group);
        try
        {
            foreach (var type in classes)
            {
                var methods = patcher.CreateClassProcessor(type).Patch();
                if (methods == null || methods.Count == 0)
                    throw new MissingMethodException("No target for " + type.Name);
            }
            Active.Add(group);
            return true;
        }
        catch (Exception error)
        {
            patcher.UnpatchAll(patcher.Id);
            Skipped.Add(group);
            Log.Warn($"[{mod}] Disabled {group}. {error.GetBaseException().Message}");
            return false;
        }
    }

    internal void Report()
    {
        if (Active.Count == 0)
            throw new NotSupportedException(mod + " found no usable game interfaces.");
        Log.Info($"[{mod}] Enabled {string.Join(", ", Active)}. Skipped {Skipped.Count}.");
    }
}

internal static class GameApi
{
    internal static Type? Find(string name) =>
        typeof(MapPoint).Assembly.GetType("MegaCrit.Sts2.Core." + name, throwOnError: false);

    // The same helpers were private on some branches and public on others.
    private const BindingFlags Icons = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly Type? mapIcon = Find("Nodes.Screens.Map.NNormalMapPoint");
    internal static bool Paths(MapPointType point, out string front, out string border)
    {
        front = border = string.Empty;
        if (mapIcon?.GetMethod("IconName", Icons, [typeof(MapPointType)])?.Invoke(null, [point]) is not string key ||
            mapIcon.GetMethod("IconPath", Icons, [typeof(string)])?.Invoke(null, [key]) is not string face ||
            mapIcon.GetMethod("OutlinePath", Icons, [typeof(string)])?.Invoke(null, [key]) is not string outline)
            return false;
        front = face;
        border = outline;
        return true;
    }

    internal static readonly Type? BlitzIcon = Find("Nodes.CommonUi.NBlitzTopBarMapPoint");
    internal static readonly PropertyInfo? Point = BlitzIcon?.GetProperty("Point");
    internal static MethodBase? IconUpdate() => Point?.PropertyType == typeof(MapPoint)
        ? BlitzIcon?.GetMethod("UpdateIcon", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
        : null;
}
