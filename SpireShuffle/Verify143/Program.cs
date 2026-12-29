using HarmonyLib;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Unlocks;

internal static class Program
{
    // Version labels in the isolated loader follow the selected installation.
    // STS2_TEST_VERSION is used only for manifest compatibility checks.
    internal static string GameVersion
    {
        get
        {
            var manual = Environment.GetEnvironmentVariable("STS2_TEST_VERSION");
            if (!string.IsNullOrWhiteSpace(manual)) return manual;
            var root = Environment.GetEnvironmentVariable("STS2_GAME_DIR");
            if (!string.IsNullOrWhiteSpace(root))
            {
                var path = Path.Combine(root, "release_info.json");
                if (File.Exists(path))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.TryGetProperty("version", out var value) && value.GetString() is string version)
                        return version;
                }
            }
            return "v" + typeof(ModelDb).Assembly.GetName().Version!.ToString(3);
        }
    }

    private static bool Args(ref string[] __result) { __result = ["--headless"]; return false; }
    private static bool Off(ref bool __result) { __result = false; return false; }

    private static bool Sink(string __1) { Console.WriteLine(__1); return false; }

    private static bool Skip() => false;
    private static bool NoHotkeys(ref IReadOnlyList<MegaCrit.Sts2.Core.Entities.CardRewardAlternatives.CardRewardAlternative> __result)
    {
        __result = [];
        return false;
    }
    private static bool NoTips(ref IEnumerable<MegaCrit.Sts2.Core.HoverTips.IHoverTip> __result)
    {
        __result = [];
        return false;
    }
    private static bool Label(MegaCrit.Sts2.Core.Localization.LocString __instance, ref string __result)
    {
        __result = __instance.LocEntryKey;
        return false;
    }

    internal static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    internal static RunState NewRun(string seed, int players = 1, IReadOnlyList<ActModel>? acts = null)
    {
        var party = Enumerable.Range(1, players)
            .Select(n => Player.CreateForNewRun<Ironclad>(UnlockState.all, (ulong)n)).ToList();
        return RunState.CreateForTest(players: party, acts: acts, seed: seed);
    }

    public static int Main(string[] args)
    {
        try
        {
            TestMode.IsOn = true;
            Console.WriteLine("managed entry");
            var shim = new Harmony("sts2.tests.nographics");
            shim.Patch(AccessTools.Method(typeof(Godot.OS), nameof(Godot.OS.GetCmdlineArgs)), prefix: new HarmonyMethod(typeof(Program), nameof(Args)));
            shim.Patch(AccessTools.Method(typeof(Godot.OS), nameof(Godot.OS.HasFeature)), prefix: new HarmonyMethod(typeof(Program), nameof(Off)));
            shim.Patch(AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Audio.Debug.NDebugAudioManager), "Instance"),
                prefix: new HarmonyMethod(typeof(Program), nameof(Skip)));
            var printer = typeof(ModelDb).Assembly.GetType("MegaCrit.Sts2.Core.Logging.ConsoleLogPrinter", true)!;
            shim.Patch(AccessTools.Method(printer, "Print"), prefix: new HarmonyMethod(typeof(Program), nameof(Sink)));
            Console.WriteLine("OS fixtures installed");
            bool quality = args.Contains("--quality");
            bool adapters = args.Contains("--adapters");
            bool lifecycle = args.Contains("--lifecycle");
            bool examples = args.Contains("--examples");
            args = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
            LoaderChecks.Run(shim);
            MegaCrit.Sts2.Core.Modding.AssemblyInfo.Init();
            ModelDb.Init();
            MegaCrit.Sts2.Core.Multiplayer.Serialization.ModelIdSerializationCache.Init();
            ModelDb.InitIds();
            Console.WriteLine("models " + ModelDb.All.Count());
            SaveManager.MockInstanceForTesting((SaveManager)RuntimeHelpers.GetUninitializedObject(typeof(SaveManager)));
            shim.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.MarkRelicAsSeen)), prefix: new HarmonyMethod(typeof(Program), nameof(Skip)));
            foreach (var mark in new[] {nameof(SaveManager.MarkPotionAsSeen), nameof(SaveManager.MarkCardAsSeen)})
                shim.Patch(AccessTools.Method(typeof(SaveManager), mark), prefix: new HarmonyMethod(typeof(Program), nameof(Skip)));
            foreach (Type type in new[] { typeof(CardModel), typeof(RelicModel), typeof(PowerModel) })
                shim.Patch(AccessTools.PropertyGetter(type, "HoverTips"), prefix: new HarmonyMethod(typeof(Program), nameof(NoTips)));
            shim.Patch(AccessTools.Method(typeof(MegaCrit.Sts2.Core.Entities.CardRewardAlternatives.CardRewardAlternative), "Generate"),
                prefix: new HarmonyMethod(typeof(Program), nameof(NoHotkeys)));
            var loc = typeof(MegaCrit.Sts2.Core.Localization.LocString);
            foreach (var method in new[] { "GetFormattedText", "GetRawText" })
                shim.Patch(AccessTools.Method(loc, method), prefix: new HarmonyMethod(typeof(Program), nameof(Label)));
            shim.Patch(AccessTools.Method(loc, "Exists", [typeof(string), typeof(string)]), prefix: new HarmonyMethod(typeof(Program), nameof(Off)));
            AccessTools.PropertySetter(typeof(RunManager), nameof(RunManager.NetService)).Invoke(RunManager.Instance,
                [RuntimeHelpers.GetUninitializedObject(typeof(MegaCrit.Sts2.Core.Multiplayer.NetSingleplayerGameService))]);
            if (quality)
            {
                QualityChecks.Test();
                FrameChecks.Test();
                return 0;
            }
            if (adapters)
            {
                var mod = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "SpireShuffle");
                AdapterChecks.Test(mod);
                return 0;
            }
            if (lifecycle)
            {
                Lifecycle.Run(shim, args.Length == 0 ? ["QUQUQU", "QUQUQU2", "20HP00000738", "ALLBOSS", "ALLELITE"] : args);
                return 0;
            }
            int battles = args.Length > 0 ? int.Parse(args[0]) : 10;
            int rewards = args.Length > 1 ? int.Parse(args[1]) : 10;
            HealthChecks.Test();
            PotionPersistenceChecks.Test();
            ItemValueChecks.Test();
            BattleChecks.Test(battles);
            ChallengeChecks.Test();
            EnergyChecks.Test();
            AttackChecks.Test();
            OptionChecks.Test();
            OptionChecks.Cards();
            QualityChecks.Test();
            FrameChecks.Test();
            SessionChecks.RangeAndDecks();
            ClaimChecks.Test(rewards >= 100);
            LootChecks.Test(rewards);
            if (examples) ExampleSeeds.Test();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
