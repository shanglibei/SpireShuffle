using System;
using System.IO;
using Godot;

namespace SpireShuffle;

// Engine-native nodes only. A visible card needs one non-interactive sprite
// for a soft aura, and at most one more for the animated light layer.
// No global callbacks, custom Godot scripts, timers, RNGs or input handlers.
internal sealed class FrameCanvas
{
    internal const int Width = 384, Height = 528, Count = 120, Columns = 12, Fps = 30;
    internal static bool HasFrame(int rank) => rank is 0 or 2 or 3 or 4 or 5;
    internal static bool HasMotion(int rank) => HasFrame(rank);
    internal static int CellWidth(int rank) => rank switch { 0 => 96, 2 or 3 => 144, 4 => 192, 5 => 288, _ => 0 };
    internal static int CellHeight(int rank) => CellWidth(rank) * Height / Width;
    internal static string Key(int rank, bool motion) =>
        "SpireShuffle.Frames." + (motion ? "light" : "glow") + rank.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png";

    private static readonly ImageTexture?[] stills = new ImageTexture?[6];
    private static readonly SpriteFrames?[] loops = new SpriteFrames?[6];
    private Node2D? layer;
    private Sprite2D? halo;
    private AnimatedSprite2D? motion;
    private int lastRank = -1;
    private int lastPhase = -1;

    private static ImageTexture Decode(int rank, bool animated, int width, int height)
    {
        string key = Key(rank, animated);
        using var stream = typeof(FrameCanvas).Assembly.GetManifestResourceStream(key) ??
            throw new FileNotFoundException("Missing frame layer", key);
        var png = new byte[checked((int)stream.Length)];
        stream.ReadExactly(png);
        using var image = new Image();
        if (image.LoadPngFromBuffer(png) != Error.Ok || image.GetWidth() != width || image.GetHeight() != height)
            throw new InvalidDataException("Unexpected card overlay " + key);
        // Effects sheets use transparent gutters and linear filtering.
        // Full-size diffuse auras can be minified in the card library.
        if (!animated) image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    private static SpriteFrames Loop(int rank)
    {
        if (loops[rank] is { } cached) return cached;
        int w = CellWidth(rank), h = CellHeight(rank);
        var sheet = Decode(rank, true, Columns * w, Count / Columns * h);
        var frames = new SpriteFrames();
        frames.SetAnimationLoop("default", true);
        frames.SetAnimationSpeed("default", Fps);
        for (int i = 0; i < Count; ++i)
        {
            var cell = new AtlasTexture
            {
                Atlas = sheet, Region = new Rect2(i % Columns * w, i / Columns * h, w, h),
                FilterClip = true
            };
            frames.AddFrame("default", cell);
        }
        return loops[rank] = frames;
    }

    internal void Show(Control body, Control nativeFrame, int rank, bool animate, int phase)
    {
        if (!HasFrame(rank) || nativeFrame.GetParent() != body || !nativeFrame.Visible ||
            nativeFrame.Size.X <= 0 || nativeFrame.Size.Y <= 0)
        {
            Clear();
            return;
        }
        var texture = stills[rank] ??= Decode(rank, false, Width, Height);
        if (!GodotObject.IsInstanceValid(layer))
        {
            layer = new Node2D { Name = "SpireShuffleFX", Visible = false };
            halo = new Sprite2D { Name = "Halo", Scale = Vector2.One,
                TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps };
            motion = new AnimatedSprite2D { Name = "Motion", Visible = false,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear };
            layer.AddChild(halo);
            layer.AddChild(motion);
            body.AddChild(layer);
            lastRank = lastPhase = -1;
        }

        // Use the native frame's centre. The Ancient slot letterboxes its
        // texture, so preserve the illustration aspect instead of stretching.
        var size = nativeFrame.Size;
        float scale = Math.Min(size.X / 300f, size.Y / 422f);
        layer!.Position = nativeFrame.Position + size * 0.5f;
        layer.Scale = Vector2.One * scale;
        int current = layer.GetIndex(), anchor = nativeFrame.GetIndex();
        if (current != anchor + 1) body.MoveChild(layer, current < anchor ? anchor : anchor + 1);
        if (lastRank != rank) halo!.Texture = texture;
        layer.Visible = true;
        var light = motion!;
        if (animate && HasMotion(rank))
        {
            int start = Math.Clamp(phase % Count, 0, Count - 1);
            if (lastRank != rank || lastPhase != start || !light.Visible || !light.IsPlaying())
            {
                light.SpriteFrames = Loop(rank);
                light.Scale = Vector2.One * ((float)Width / CellWidth(rank));
                light.Visible = true;
                light.Play("default");
                light.Frame = start;
            }
            lastPhase = start;
        }
        else if (light.Visible)
        {
            light.Stop();
            light.Visible = false;
        }
        lastRank = rank;
    }

    internal void Clear()
    {
        if (!GodotObject.IsInstanceValid(layer)) return;
        layer!.Visible = false;
        if (motion!.Visible)
        {
            motion.Stop();
            motion.Visible = false;
        }
        lastRank = lastPhase = -1;
    }
}
