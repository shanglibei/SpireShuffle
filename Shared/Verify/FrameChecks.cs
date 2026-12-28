using System.Buffers.Binary;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Cards;
using SpireShuffle;
using static Program;

// Inspect the same assembly the game loaded. This portion works without
// creating engine objects or touching the graphics or audio driver.
internal static class FrameChecks
{
    public static void Test()
    {
        var asm = typeof(FrameCanvas).Assembly;
        var expected = new HashSet<string>();
        foreach (string name in new[] { "Reload", "OnFreedToPool", "OnReturnedFromPool" })
        {
            var method = AccessTools.Method(typeof(NCard), name);
            Check(method != null && Harmony.GetPatchInfo(method)?.Owners
                  .Contains("codex.sts2.SpireShuffle.quality-effects") == true, "missing effect patch " + name);
        }
        int[] tickets = [1, 11, 56, 81, 96, 100];
        Check(ModLanguage.UseEnglish("eng") && ModLanguage.UseEnglish("en-US") &&
            !ModLanguage.UseEnglish("zhs") && !ModLanguage.UseEnglish("zht") && !ModLanguage.UseEnglish(null),
            "selected game locale");
        string[] english = ["Poor", "Normal", "Fine", "Epic", "Legendary", "Mythic"];
        string[] ranks = ["劣质", "普通", "优良", "史诗", "传说", "神话"];
        for (int i = 0; i < 6; ++i)
        {
            var roll = new QualityRoll(tickets[i]);
            Check(ModLanguage.Tier(i, true) == english[i] && ModLanguage.Tier(i, false) == ranks[i], "tier localization");
            Check(QualityColor.Caption(roll, "打击") == ranks[i] + "·打击", "short title");
            Check(QualityColor.Caption(roll, "岿然不动+") == ranks[i] + "·岿然不动+", "upgrade title");
            Check(QualityColor.Caption(roll, "2x 打击+", "打击+") == "2x " + ranks[i] + "·打击+", "history stack");
            Check(FrameCanvas.HasFrame(i) == (i != 1), "ordinary rank unchanged");
            Check(FrameCanvas.HasMotion(i) == (i != 1), "motion rank");
            if (i == 1) continue;
            Header(FrameCanvas.Key(i, false), FrameCanvas.Width, FrameCanvas.Height);
            if (FrameCanvas.HasMotion(i))
                Header(FrameCanvas.Key(i, true), FrameCanvas.CellWidth(i) * FrameCanvas.Columns,
                    FrameCanvas.CellHeight(i) * (FrameCanvas.Count / FrameCanvas.Columns));
        }
        Check(expected.SetEquals(asm.GetManifestResourceNames()
            .Where(x => x.StartsWith("SpireShuffle.Frames.", StringComparison.Ordinal))), "unexpected overlay");
        Check(expected.Count == 10 && FrameCanvas.Count == 120 && FrameCanvas.Fps == 30, "effect sheet metadata");
        Console.WriteLine("FX PASS native-hooks=3 still=5 motion=5x120 ordinary=unchanged");
        void Header(string key, int w, int h)
        {
            Check(expected.Add(key), "duplicate " + key);
            using var stream = asm.GetManifestResourceStream(key) ?? throw new FileNotFoundException(key);
            Span<byte> header = stackalloc byte[26];
            stream.ReadExactly(header);
            Check(BinaryPrimitives.ReadUInt64BigEndian(header) == 0x89504E470D0A1A0AUL &&
                BinaryPrimitives.ReadInt32BigEndian(header[16..]) == w &&
                BinaryPrimitives.ReadInt32BigEndian(header[20..]) == h &&
                header[24] == 8 && header[25] == 6, "bad RGBA PNG " + key);
        }
    }
}
