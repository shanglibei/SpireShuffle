using Godot;
using static System.MathF;

namespace SpireShuffle;

// Positions are relative to the centre of the actual viewport, in 1080p
// design units. No scene, game RNG or wall clock is consulted by the artist.
internal enum LightShape { Haze, Spark, Trail, Shard, Ring, Ember, Star }
internal readonly record struct LightMark(LightShape Shape, Vector2 At, Vector2 Size, float Angle, Color Tint);
internal readonly record struct FlameWisp(Vector2 At, Vector2 Size, float Angle, float Variation, float Age, float Alpha);
internal readonly record struct RevealPose(float Opacity, float Scale, float Brightness, float Title, float Lift);

internal sealed class RevealMotion(int rank, int ticket)
{
    internal const float Impact = 1.02f;
    internal const float CardHeight = 572f;
    internal const float TitleY = 365f;
    internal static float Duration(int tier) => tier switch { 5 => 3.32f, 4 => 2.98f, 3 => 2.54f, _ => 2.34f };
    internal static float Units(Vector2 screen) => Min(screen.Y / 1080f, screen.X / 1080f);
    internal readonly List<LightMark> Behind = new(720);
    internal readonly List<LightMark> InFront = new(96);
    internal readonly List<FlameWisp> Wisps = new(48);
    private static readonly Color ice = new(.56f, .81f, 1f);
    private static readonly Color ivory = new(1f, .94f, .78f);
    private static readonly Color sun = new(1f, .58f, .115f);
    private static readonly Color rose = new(1f, .088f, .255f);
    private static readonly Color[] hues = [
        new(.58f,.66f,.74f), new(.96f,.91f,.79f), new(.19f,.60f,1f),
        new(.68f,.30f,1f), sun, rose
    ];

    private static float Sat(float x) => Math.Clamp(x, 0f, 1f);
    private static float Smooth(float x)
    {
        x = Sat(x);
        return x * x * (3 - 2 * x);
    }
    private static float Ease(float x) => 1 - Pow(1 - Sat(x), 3);
    private static Vector2 Polar(float a, float length) => new(Cos(a) * length, Sin(a) * length);
    private static float Edge(float a, Vector2 half) =>
        1 / Max(Abs(Cos(a)) / half.X, Abs(Sin(a)) / half.Y);
    private static float Frac(float f) => f - Floor(f);
    // Low-discrepancy particle variations are purely visual. A stable phase
    // avoids jitter when an input skips part of the animation.
    private readonly float phase = ((ticket / 100) % 991) / 991f;
    private float Noise(int i, float step) => Frac((i + 1) * step + phase);

    private void Paint(LightShape shape, Vector2 at, float width, float height, float angle, Color tint,
        float alpha, bool front = false)
    {
        if (alpha <= .002f || width <= 0 || height <= 0) return;
        tint.A = Sat(alpha);
        (front ? InFront : Behind).Add(new(shape, at, new(width, height), angle, tint));
    }

    internal RevealPose Sample(float time, Vector2 halfScreen, float titleHalfWidth)
    {
        Behind.Clear();
        InFront.Clear();
        Wisps.Clear();
        float after = time - Impact, charge = Sat(time / Impact);
        float opacity = Smooth(time / .136f) * Smooth((Duration(rank) - time) / .245f);
        // A common anticipation pose keeps the rank hidden until the swap.
        // Snap out in four frames at 60 Hz, hold the accent, then recoil.
        float scale = Punch(time, rank);
        float title = rank >= 4 ? Smooth((after - .014f) / .064f) : Smooth((after - .055f) / .106f);
        float lift = rank >= 4 && after >= 0 ? 11 + 27 * (1 - Smooth(after / .245f)) : (1 - Ease((after - .05f) / .19f)) * 14;
        float flash = after < 0 ? 0 : Exp(-17 * after);
        float light = .64f + .32f * charge + .04f * Smooth(after / .11f) + .21f * flash;
        float focus = after < 0 ? charge * charge : Exp(-18 * after);
        float ambient = after < 0 || rank < 4 ? .12f : .12f * focus;
        Paint(LightShape.Haze, Vector2.Zero, 1380, 1060, 0, ice, ambient + .29f * focus);
        if (after < 0) Pull(time, halfScreen, scale);
        else if (rank >= 4)
        {
            Fire(after, titleHalfWidth);
        }
        else
        {
            var hue = hues[rank];
            float pulse = .94f + .06f * Cos(after * 5.4f);
            Paint(LightShape.Haze, new(0,-32), 1190, 1220, 0, hue, (.33f + rank * .045f) * pulse);
            Burst(after, hue);
            Title(after, title, titleHalfWidth, lift, hue);
        }
        return new(opacity, scale, light, title, lift);
    }

    internal static float Punch(float time, int tier)
    {
        float t = time - Impact;
        if (t < 0)
            return .76f + .22f * Ease(time / .50f) - .14f * Smooth((t + .156f) / .156f);
        float peak = tier switch { 5 => 1.165f, 4 => 1.14f, _ => 1.105f };
        return .84f + (peak - .84f) * Ease(t / .072f)
            - (peak - .963f) * Smooth((t - .095f) / .133f)
            + .046f * Smooth((t - .228f) / .098f)
            - .009f * Smooth((t - .326f) / .098f);
    }

    private void Pull(float time, Vector2 half, float scale)
    {
        // Start new particles on all four sides throughout the wind-up.
        // The final wave travels faster so it lands at the instant of reveal.
        const int count = 346;
        for (int i = 0; i < count; ++i)
        {
            float birth = -.35f + (Impact + .205f) * (i / (count - 1f));
            float life = Min(.45f + .335f * Noise(i,.47321f), Impact + .003f - birth);
            float u = (time - birth) / life;
            if (u is < 0 or >= 1) continue;
            float a = (i * 2.399963f) + phase * Tau;
            float curl = (.12f + .46f * Noise(i,.31831f)) * (i % 4 == 0 ? -1 : 1);
            float reach = .64f + .49f * Noise(i,.81713f);
            Vector2 Path(float x)
            {
                float angle = a + curl * (1 - x * x);
                float outside = Edge(angle, half) * reach;
                float inside = Edge(angle, new(202, 281)) * scale * .93f;
                return Polar(angle, outside + (inside - outside) * x * (.29f + .71f * x));
            }
            Vector2 p = Path(u), trail = Path(Max(0,u - .057f)) - p;
            float size = .60f + Noise(i,.754877f) * 1.58f;
            float alpha = Smooth(u / .18f) * Smooth((1 - u) / .06f);
            float len = Min(136, trail.Length() * 1.52f + 3);
            float angle = Atan2(trail.Y, trail.X);
            Color tint = i % 5 == 0 ? ivory : ice;
            Paint(LightShape.Trail, p + Polar(angle, len * .42f), len, 4 * size, angle, tint, .92f * alpha);
            Paint(LightShape.Spark, p, 14 * size, 14 * size, 0, tint, alpha);
            if (i % 9 == 0)
                Paint(LightShape.Star, p, 32 * size, 32 * size, angle, ivory, alpha * .90f);
            if (u > .75f)
                Paint(LightShape.Haze, p, size * 73, size * 73, angle, tint, .3f * alpha * Smooth((u-.75f)*4));
        }
    }

    private void Burst(float t, Color hue)
    {
        float hit = Exp(-5 * t);
        const float power = .5f;
        float radius = 505 + Ease(t / .68f) * 680;
        Paint(LightShape.Ring, Vector2.Zero, radius, radius, 0, hue, hit * power);
        Paint(LightShape.Haze, Vector2.Zero, 1330, 949, 0, ivory, hit * .68f);
        // Two flares meet the card at the shoulders. Keep the illustration
        // and all gameplay numbers unobstructed while the tier is readable.
        foreach (int sign in sides)
        {
            var p = new Vector2(sign * 194, -187);
            Paint(LightShape.Star, p, 386 * power, 165 * power, -.06f * sign, ivory, hit, true);
            Paint(LightShape.Haze, p, 279, 165, 0, hue, hit * power, true);
        }
        int count = rank == 3 ? 71 : 42;
        for (int i = 0; i < count; ++i)
        {
            float spin = Noise(i,.4374f);
            float a = i * 2.399963f + phase * Tau;
            float length = 65 + (165 + 37 * rank) * Noise(i,.81937f);
            float u = t / (.62f + .84f * spin + rank * .09f);
            if (u >= 1) continue;
            float d = Edge(a, new(195,273)) + length * Ease(u);
            Vector2 pos = Polar(a, d);
            pos.Y -= 44 * u * u;
            var color = i % 4 == 0 ? ivory : hue;
            float alpha = Smooth((1 - u) / .62f);
            float k = 1 + 2.35f * Noise(i,.33071f);
            Paint(LightShape.Shard, pos, (3 + 18 * hit) * k, 2 * k, a + u * spin * 4, color, alpha);
            Paint(LightShape.Haze, pos, 11 * k, 11 * k, 0, color, alpha * .41f);
            if (i % 5 == 0) Paint(LightShape.Star, pos, 16 * k, 16 * k, .1f * t, ivory,
                alpha * (.65f + .35f * Cos(i + t * 8)));
        }
    }

    private static readonly int[] sides = [-1,1];
    // Loose sparks break off in two waves. They travel ballistically at
    // first, then lose momentum to drag and drift upwards in the hot air.
    // The fire itself is shaded behind the card by RevealFire.
    private void Fire(float t, float titleHalfWidth)
    {
        bool myth = rank == 5;
        float safe = Max(104f, titleHalfWidth * 1.12f);
        Scatter(t, myth, safe);
        var hot = myth ? new Color(1,.135f,.014f) : new Color(1,.40f,.026f);
        var core = myth ? new Color(1,.72f,.23f) : new Color(1,.91f,.51f);
        float shock = Exp(-8 * t), fade = 1 - Smooth((t - .37f) / 1.34f);
        Paint(LightShape.Haze, new(0,-40), 1360, 1120, 0, hot, .21f * fade + .39f * shock);
        Paint(LightShape.Haze, Vector2.Zero, 990, 940, 0, core, .60f * shock);
        int burst = myth ? 160 : 123, total = burst + (myth ? 94 : 60);
        for (int i = 0; i < total; ++i)
        {
            bool late = i >= burst;
            float birth = late ? .18f + (myth ? 1.28f : 1f) * Noise(i,.56431f)
                : .109f * Pow(Noise(i,.73921f), 2.5f);
            float dt = t - birth;
            float life = (.48f + .83f * Noise(i,.87789f)) * (myth ? 1.1f : 1);
            float u = dt / life;
            if (u < 0 || u >= 1) continue;
            float a = i * 2.399963f + phase * Tau;
            // The source is the perimeter at birth, independent of the
            // card's later recoil. Do not drag emitted particles back in.
            float at = Punch(Impact + birth, rank);
            var origin = Polar(a, Edge(a, new(200,275)) * at);
            float energy = Noise(i,.41735f);
            float speed = (late ? 89 + 500 * energy : 325 + 1320 * energy) * (myth ? 1.19f : 1);
            var impulse = Polar(a + (Noise(i,.6471f) - .5f) * .94f, speed);
            float drag = 2.42f + 2.5f * Noise(i,.3337f);
            float decay = Exp(-drag * dt);
            float lift = 81 + 130 * Noise(i,.23693f);
            float flutter = a + dt * 11;
            var pos = origin + impulse * ((1 - decay) / drag)
                + new Vector2(14 * u * Sin(flutter), -lift * dt * dt);
            var vel = impulse * decay + new Vector2(154 * u * Cos(flutter), -2 * lift * dt);
            float opacity = Smooth(dt / .025f) * Smooth((1 - u) / .56f)
                * (.89f + .21f * Sin(i * 3.17f + dt * 23));
            // Leave a clean reading area below the card in both languages.
            opacity *= 1 - Smooth((pos.Y - 286) / 46f) * (1 - Smooth((Abs(pos.X) - safe) / 96f));
            float size = 1.06f + 3.12f * Pow(Noise(i,.67311f), 3);
            float stretch = Min(50, vel.Length() * .023f);
            Color tint = hot.Lerp(core, Sat(1.13f - u * 1.2f - .53f * Noise(i,.618f)));
            Paint(LightShape.Haze, pos, 15 * size, 14 * size, 0, hot, opacity * .41f);
            Paint(LightShape.Ember, pos, size * 2.9f + stretch, size * 1.8f, vel.Angle(), tint, opacity);
        }
    }

    // Small detached islands each have their own speed, drag and buoyancy.
    // Keep the label and the interior of the native card free of overlays.
    private void Scatter(float t, bool myth, float safe)
    {
        int count = myth ? 44 : 33;
        for (int i = 0; i < count; ++i)
        {
            float birth = i % 5 == 0 ? .18f + .68f * Noise(i,.31937f) : .135f * Noise(i,.45913f);
            float dt = t - birth;
            float u = dt / (.41f + .59f * Noise(i,.71843f));
            if (u < 0 || u >= 1) continue;
            float theta = i * 2.399963f + phase * Tau;
            var ray = new Vector2(1.45f * Cos(theta), Sin(theta)).Normalized();
            var pos = ray * (Min(198 / Max(Abs(ray.X), .001f), 266 / Max(Abs(ray.Y), .001f))
                * Punch(Impact + birth, rank));
            float r = Noise(i,.56389f);
            float velocity = (420 + 910 * r) * (myth ? 1.13f : 1);
            var impulse = ray.Rotated((Noise(i,.18617f) - .5f) * .70f) * velocity;
            float drag = 2.5f + 1.76f * Noise(i,.29347f);
            float slow = Exp(-drag * dt);
            float wave = 11 * dt + i * 4.85f;
            var drift = new Vector2(23 * u * Sin(wave), -212 * dt * dt);
            pos += impulse * ((1 - slow) / drag) + drift;
            float alpha = Smooth(dt / .052f) * Smooth((1 - u) / .52f);
            alpha *= 1 - Smooth((pos.Y - 275) / 52f) * (1 - Smooth((Abs(pos.X) - safe) / 99f));
            if (alpha < .005f) continue;
            float size = (.47f + .75f * Noise(i,.78173f)) * (1 - .57f * u);
            var dir = impulse * slow + new Vector2(72 * u * Cos(wave), -248 * dt);
            var dims = new Vector2(67 + 118 * slow, 41 + 24 * r) * size;
            Wisps.Add(new(pos, dims, dir.Angle(), Noise(i,.853f), u, alpha));
        }
    }

    internal static float LetterScale(float t) =>
        .66f + .555f * Ease((t - .014f) / .081f) - .246f * Smooth((t - .116f) / .116f)
        + .031f * Smooth((t - .232f) / .103f);

    private void Title(float t, float show, float halfWidth, float lift, Color hue)
    {
        float y = TitleY + lift;
        Paint(LightShape.Haze, new(0, y), 626, 132, 0, hue, .40f * show);
        float span = Ease((t - .025f) / .34f);
        foreach (int sign in sides)
        {
            float x = halfWidth + 29;
            Paint(LightShape.Shard, new(sign * x, y), 16, 16, 0, ivory, .96f * show, true);
            Paint(LightShape.Trail, new(sign * (x + 10 + 77 * span), y), 154 * span, 3,
                sign > 0 ? 0 : PI, hue, .94f * show, true);
        }
    }
}
