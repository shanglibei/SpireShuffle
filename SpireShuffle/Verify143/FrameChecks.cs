using System.Buffers.Binary;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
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
        Reveal(tickets);
        Sounds();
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

    private static void Sounds()
    {
        var assembly = typeof(RevealAudio).Assembly;
        var resources = assembly.GetManifestResourceNames().Where(x =>
            x.StartsWith("SpireShuffle.Sounds.", StringComparison.Ordinal)).ToHashSet();
        Check(resources.Count == 6, "unexpected sound resources");
        string[] tiers = ["poor", "normal", "fine", "epic", "legendary", "mythic"];
        for (int i = 0; i < tiers.Length; i++)
        {
            string name = RevealAudio.Resource(i);
            Check(name == $"SpireShuffle.Sounds.{tiers[i]}.wav" && resources.Remove(name), "tier sound " + i);
            using var stream = assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
            byte[] wav = new byte[checked((int)stream.Length)];
            stream.ReadExactly(wav);
            int bytes = wav.Length - 44;
            Check(bytes > 0 && bytes % 4 == 0 && wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                wav.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8) && wav.AsSpan(36, 4).SequenceEqual("data"u8) &&
                BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)) == wav.Length - 8 &&
                BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(16)) == 16 &&
                BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20)) == 1 &&
                BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) == 2 &&
                BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)) == 48000 &&
                BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34)) == 16 &&
                BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)) == bytes &&
                wav.AsSpan(44).IndexOfAnyExcept((byte)0) >= 0, "bad PCM clip " + name);
            Check(bytes / 192000d < .72 * (RevealMotion.Duration(i) - RevealMotion.Impact),
                "cue would be cut off in a batch " + name);
        }
        Console.WriteLine("REVEAL AUDIO PASS tiers=6 pcm=48kHz stereo=16bit batch=fit");
    }

    private static void Reveal(int[] tickets)
    {
        Check(QualityReveal.Enabled(new Options()), "missing reveal by default");
        foreach (string key in new[] { "ShowQualityReveal", "CardQuality", "QualityOnPickup", "CardEffects",
                                       "AnimateCardEffects" })
            Check(!QualityReveal.Enabled(Options.Parse([$"{key}=false"])), "ignored reveal switch " + key);
        foreach (var brush in Enum.GetValues<LightShape>())
        {
            int n = RevealLight.Side(brush);
            var data = RevealLight.Mask(brush);
            Check(data.Length == 4*n*n && Enumerable.Range(0, n*n).Any(i => data[4*i+3] > 64),
                "invalid reveal mask " + brush);
        }
        var noise = RevealFire.NoiseBytes();
        Check(noise.Length == 256 * 256 * 4 && noise.AsSpan().SequenceEqual(RevealFire.NoiseBytes()) &&
            noise.Distinct().Count() == 256, "invalid flame noise");
        var half = new Godot.Vector2(960, 540);
        LightMark[]? gathering = null;
        for (int rank = 0; rank < tickets.Length; rank++)
        {
            var own = ModelDb.Card<IronWave>().ToMutable();
            CardQuality.Restore(own, 0, 73628);
            var before = QualityReveal.Snapshot(own);
            int damage = before.DynamicVars.Damage.IntValue;
            CardQuality.Restore(own, tickets[rank], 73628);
            var after = QualityReveal.Snapshot(own);
            Check(before.DynamicVars.Damage.IntValue == damage && CardQuality.Of(before) == null &&
                CardQuality.Of(after)?.Rank == rank && CardQuality.Of(own) == CardQuality.Of(after) &&
                !ReferenceEquals(own.DynamicVars, after.DynamicVars), "reveal clone changed a card");
            // Fix the animation phase to prove that the build-up cannot leak a tier.
            var art = new RevealMotion(rank, 55196);
            Check(art.Sample(0, half, 55).Opacity == 0, "reveal starts visible");
            var pull = art.Sample(.52f, half, 55);
            gathering ??= art.Behind.ToArray();
            Check(pull.Title == 0 && art.Behind.SequenceEqual(gathering) &&
                gathering.Count(m => m.Shape == LightShape.Spark) > 100, "tier leaked during particle pull");
            const float hit = RevealMotion.Impact;
            var ready = art.Sample(hit - .001f, half, 55);
            Check(ready.Scale is > .82f and < .86f && ready.Title == 0 && art.Wisps.Count == 0,
                "missing shared anticipation or early reveal");
            var snap = art.Sample(hit + .08f, half, 55);
            Check(snap.Scale > 1.10f && snap.Scale - ready.Scale > .26f &&
                art.Sample(hit + .225f, half, 55).Scale < .98f, "weak reveal impulse");
            var pose = art.Sample(hit + .47f, half, 55);
            Check(pose.Title == 1 && pose.Opacity == 1 && MathF.Abs(pose.Scale - 1) < .001f,
                "incorrect reveal for tier " + rank);
            if (rank >= 4)
            {
                Check(snap.Title > .98f && RevealMotion.LetterScale(.10f) >= 1.20f &&
                    MathF.Abs(RevealMotion.LetterScale(.38f)-1) < .001f, "lettering impact");
                Check(art.Wisps.Count > 12 && art.Wisps.Any(w => w.At.X < -253) &&
                    art.Wisps.Any(w => w.At.X > 253), "flames failed to detach from both sides");
                var wisps = art.Wisps.ToArray();
                art.Sample(hit + .47f, half, 55);
                Check(wisps.SequenceEqual(art.Wisps), "nondeterministic flame positions on skip");
                for (int frame = 0; frame < (RevealMotion.Duration(rank)-hit)*60; ++frame)
                {
                    art.Sample(hit + frame/60f, half, 146);
                    Check(art.InFront.Count == 0 && art.Behind.TrueForAll(m =>
                        m.Shape is LightShape.Ember or LightShape.Haze), "decorative shapes or foreground over fire");
                    Check(art.Wisps.Count <= 48 && art.Wisps.TrueForAll(w =>
                        w.At.IsFinite() && float.IsFinite(w.Angle) && w.Size.IsFinite() &&
                        w.Size.X > 0 && w.Size.Y > 0 && w.Age is >= 0 and <= 1 && w.Alpha is > 0 and <= 1 &&
                        !(w.At.Y >= 327 && MathF.Abs(w.At.X) < 152)), "invalid flame or obscured label");
                }
                Check(art.Wisps.Count == 0, "flames persisted until close");
            }
            else Check(art.Wisps.Count == 0 && art.Behind.Any(m => m.Shape == LightShape.Ring),
                "changed lower-tier effect");
            Check(art.Behind.Concat(art.InFront).All(m => m.At.IsFinite() && m.Size.IsFinite() &&
                float.IsFinite(m.Angle) && m.Tint.A is > 0 and <= 1), "invalid reveal geometry");
            Check(art.Sample(RevealMotion.Duration(rank), half, 55).Opacity == 0, "reveal did not fade");
        }
        Console.WriteLine("REVEAL PASS tiers=6 masks=7 switches=5 private previews, impact, flame paths, title motion");
    }
}
