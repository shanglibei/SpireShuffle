using HarmonyLib;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.TestSupport;
using static Program;

// Exercise the real discovery/manifest/version/assembly/initializer path
// with a read-only filesystem rooted in a disposable copy of the test build.
internal sealed class LoaderChecks : IModManagerFileIo
{
    private static readonly string root = Path.GetFullPath(AppContext.BaseDirectory);
    private static string Safe(string file)
    {
        var full = Path.GetFullPath(file);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("unexpected fixture path");
        return full;
    }

    public string[] GetFilesAt(string path) => Directory.GetFiles(Safe(path)).Select(p => Path.GetFileName(p)!).ToArray();
    public string[] GetDirectoriesAt(string path) => Directory.GetDirectories(Safe(path)).Select(p => Path.GetFileName(p)!).ToArray();
    public bool FileExists(string path) => File.Exists(Safe(path));
    public bool DirectoryExists(string path) => Directory.Exists(Safe(path));
    public Stream OpenStream(string path, Godot.FileAccess.ModeFlags mode) =>
        mode == Godot.FileAccess.ModeFlags.Read ? File.OpenRead(Safe(path)) : throw new NotSupportedException();
    public void MakeDirRecursive(string path) => throw new NotSupportedException();
    public Godot.Error CopyFile(string source, string target) => throw new NotSupportedException();

    private static bool Exe(ref string __result)
    {
        __result = Path.Combine(root, "SlayTheSpire2.exe");
        return false;
    }
    private static bool False(ref bool __result) { __result = false; return false; }

    public static void Run(Harmony shim)
    {
        const string id = "SpireShuffle";
        var packagedDll = Path.Combine(root, "mods", id, id + ".dll");
        Check(File.Exists(packagedDll), "stage the package with verify.py before running Verify.dll");
        Check(!File.Exists(Path.Combine(root, id + ".dll")), "unexpected loose copy of the mod DLL");

        // In-memory settings only. No persistent game settings or profile.
        var settings = new ModSettings
        {
            PlayerAgreedToModLoading = true,
            ModList = [new SettingsSaveMod { Id = id, Source = ModSource.ModsDirectory, IsEnabled = true }]
        };
        shim.Patch(AccessTools.Method(typeof(Godot.OS), "GetExecutablePath"), prefix: new HarmonyMethod(typeof(LoaderChecks), nameof(Exe)));
        shim.Patch(AccessTools.Method(typeof(Godot.OS), "IsDebugBuild"), prefix: new HarmonyMethod(typeof(LoaderChecks), nameof(False)));
        shim.Patch(AccessTools.Method(typeof(CommandLineHelper), "HasArg"), prefix: new HarmonyMethod(typeof(LoaderChecks), nameof(False)));
        Check(SemanticVersion.TryFromString(Program.GameVersion, out var version), "semantic version");
        // TestMode otherwise substitutes delegates instead of loading the
        // actual DLL. Return to TestMode before initializing any game models.
        TestMode.IsOn = false;
        try { ModManager.Initialize(new LoaderChecks(), settings, version).GetAwaiter().GetResult(); }
        finally { TestMode.IsOn = true; }
        var loaded = ModManager.GetLoadedMods().ToList();
        Check(loaded.Count == 1 && ModManager.State == ModManagerState.Initialized, "mod count");
        var mod = loaded.Single(m => m.manifest?.id == id);
        Check(mod.assemblies.Count == 1 && mod.version != null && (mod.errors == null || mod.errors.Count == 0), "load errors " + id);
        Check(Path.GetFullPath(mod.assemblies[0].Location) == packagedDll, "loaded DLL did not match the package");
        Console.WriteLine("LOADER PASS label=" + Program.GameVersion + " " + string.Join(" ", ModManager.GetGameplayRelevantModNameList()!));
    }
}
