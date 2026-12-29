using Godot;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Saves;

namespace SpireShuffle;

// One prerecorded CC0 cue per tier. No audio is fetched or written at runtime.
// This is a local UI effect. Save data, game RNG and the lobby are untouched.
internal static class RevealAudio
{
    private static readonly string[] names = ["poor", "normal", "fine", "epic", "legendary", "mythic"];
    private static readonly AudioStreamWav?[] clips = new AudioStreamWav?[names.Length];
    private static readonly bool[] failed = new bool[names.Length];

    internal static string Resource(int tier) => "SpireShuffle.Sounds." + names[tier] + ".wav";

    // The native FMOD volume controls square each slider's linear value.
    // Our Godot player also respects the engine's Master bus and mute.
    internal static float Gain(Options options, float master, float effects)
    {
        if (!options.RevealSounds || options.RevealVolume <= 0 ||
            !float.IsFinite(master) || !float.IsFinite(effects)) return 0;
        float level = Math.Clamp(master, 0, 1) * Math.Clamp(effects, 0, 1);
        return level * level * (options.RevealVolume / 100f);
    }

    private static AudioStreamWav Clip(int tier)
    {
        if (clips[tier] is { } clip && GodotObject.IsInstanceValid(clip)) return clip;
        string key = Resource(tier);
        using var data = typeof(RevealAudio).Assembly.GetManifestResourceStream(key)
            ?? throw new InvalidDataException(key);
        byte[] bytes = new byte[checked((int)data.Length)];
        data.ReadExactly(bytes);
        var stream = AudioStreamWav.LoadFromBuffer(bytes) ?? throw new InvalidDataException(key);
        stream.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        return clips[tier] = stream;
    }

    // Called only on the false -> true reveal edge. Advancing the tween by
    // clicking also passes this edge. Disposing the overlay ends the sound.
    internal static void Play(Control owner, int tier)
    {
        if ((uint)tier >= names.Length || failed[tier] || !ModEntry.Config.RevealSounds) return;
        try
        {
            if (SaveManager.Instance?.SettingsSave is not { } settings) return;
            float gain = Gain(ModEntry.Config, settings.VolumeMaster, settings.VolumeSfx);
            if (gain <= 0 || AudioServer.IsBusMute(0)) return;
            var player = new AudioStreamPlayer
            {
                Name = "SpireShuffleRevealSound", Stream = Clip(tier), VolumeDb = Mathf.LinearToDb(gain)
            };
            owner.AddChild(player);
            player.Play();
        }
        catch (Exception ex)
        {
            // Even a missing audio API on an older game must not disable
            // pickup, change the chosen card or abort the visual reveal.
            failed[tier] = true;
            Log.Warn($"[SpireShuffle] Skipped {names[tier]} reveal sound. {ex.GetBaseException().Message}");
        }
    }
}
