using Godot;

namespace SpireShuffle;

// One translucent surface behind the original card. A time-varying noise
// field breaks the front into tongues and carries them up as the heat dies.
// The simulation clock belongs to the reveal tween, including click skips.
internal sealed class RevealFire
{
    private static Shader? source;
    private static ImageTexture? field;
    private readonly ShaderMaterial material;
    private readonly Node2D canvas;
    private readonly List<FlameWisp> wisps;

    internal RevealFire(Node2D stage, QualityRoll roll, List<FlameWisp> wisps)
    {
        this.wisps = wisps;
        if (!GodotObject.IsInstanceValid(source)) source = new Shader { Code = Code };
        if (!GodotObject.IsInstanceValid(field))
        {
            using var image = Image.CreateFromData(256, 256, false, Image.Format.Rgba8, NoiseBytes());
            field = ImageTexture.CreateFromImage(image);
        }
        material = new ShaderMaterial { Shader = source };
        material.SetShaderParameter("field", field);
        material.SetShaderParameter("strength", roll.Rank == 5 ? 1f : 0f);
        material.SetShaderParameter("offset", new Vector2(42 + (roll.Ticket / 100) % 167, 54 + (roll.Ticket / 16700) % 151));
        // Start drawing the transparent surface now so the first hot frame
        // isn't also the first time this shader has to run on the GPU.
        canvas = new Node2D { Name = "Fire", Material = material, TextureRepeat = CanvasItem.TextureRepeatEnum.Enabled };
        canvas.Draw += Draw;
        stage.AddChild(canvas);
        Update(-1, 1, 0);
    }

    internal void Update(float seconds, float scale, float titleWidth)
    {
        var time = new Vector3(seconds, scale, titleWidth);
        material.SetShaderParameter("motion", time);
        lettering?.SetShaderParameter("motion", time);
        canvas.QueueRedraw();
    }

    private void Draw()
    {
        canvas.DrawTextureRect(field!, new Rect2(-640, -540, 1280, 1080), false, new Color(0,0,0,1));
        foreach (var wisp in wisps)
        {
            canvas.DrawSetTransform(wisp.At, wisp.Angle);
            canvas.DrawTextureRect(field!, new Rect2(-wisp.Size * .5f, wisp.Size), false,
                new Color(wisp.Variation, wisp.Age, 1, wisp.Alpha));
        }
        canvas.DrawSetTransform(Vector2.Zero);
    }

    internal static byte[] NoiseBytes()
    {
        byte[] pixels = new byte[256 * 256 * 4];
        new System.Random(716345).NextBytes(pixels);
        return pixels;
    }

    private static Shader? letterShader;
    private ShaderMaterial? lettering;

    internal void Style(Label label, bool mythic)
    {
        if (!GodotObject.IsInstanceValid(letterShader)) letterShader = new Shader { Code = Stroke };
        lettering = new ShaderMaterial { Shader = letterShader };
        lettering.SetShaderParameter("mythic", mythic ? 1f : 0f);
        label.Material = lettering;
        label.PivotOffset = label.Size * .5f;
        var native = label.GetThemeFont("font");
        if (native != null)
            label.AddThemeFontOverride("font", new FontVariation { BaseFont = native, VariationEmbolden = .46f });
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeFontSizeOverride("font_size", ModLanguage.English ? 59 : 70);
        label.AddThemeConstantOverride("outline_size", 6);
        label.AddThemeConstantOverride("shadow_outline_size", 11);
        label.AddThemeConstantOverride("shadow_offset_y", 0);
        label.AddThemeColorOverride("font_shadow_color",
            mythic ? new Color(.96f,.10f,.018f,.35f) : new Color(1,.39f,.019f,.30f));
    }

    // Use the native font's coverage mask so the sweep stays in the strokes.
    // Y-up colour stops and a brief hot leading edge also work in English.
    private const string Stroke = """
        shader_type canvas_item;
        render_mode unshaded;
        uniform float mythic;
        uniform vec3 motion;
        varying vec2 local;
        varying float face;
        void vertex() {
            local = VERTEX - vec2(470.0, 55.0);
            face = min(COLOR.b, COLOR.g);
        }
        void fragment() {
            if (face > 0.65) {
                float t = motion.x;
                float y = clamp(0.5 + local.y / 65.0,0.0,1.0);
                float x = (local.x + 0.38 * local.y) / max(43.0,motion.z);
                float streak = 1.0 - smoothstep(0.024,0.43,abs(x - (t-0.31)*5.25));
                float heat = 1.0 - smoothstep(0.071,0.215,t);
                float shimmer = 0.045 * sin(x*9.4 - 13.0*t) + 0.036 * sin(x*4.7 + t*8.0);
                vec3 hot = mix(vec3(1.0,0.97,0.76),vec3(1.0,0.88,0.72),mythic);
                vec3 tip = mix(vec3(1.0,0.52,0.055),vec3(1.0,0.158,0.049),mythic);
                vec3 color = mix(hot,tip, smoothstep(0.14,1.03,y + shimmer));
                COLOR.rgb = mix(color,vec3(1.0,1.0,0.94), max(heat,streak)*0.88);
            }
        }
        """;

    private const string Code = """
        shader_type canvas_item;
        render_mode unshaded, blend_add;
        uniform sampler2D field : repeat_enable, filter_linear;
        uniform float strength;
        uniform vec2 offset;
        uniform vec3 motion;
        varying vec4 ink;
        void vertex() {
            ink = COLOR;
        }

        // Four decorrelated channels in one small tiling texture.
        vec4 noise4(vec2 p) {
            vec2 k = floor(p);
            vec2 d = p - k;
            d = d * d * (3.0 - 2.0 * d);
            return texture(field, fract((k + d + offset + 0.5) / 256.0)) - 0.5;
        }

        vec3 gradient(float f) {
            vec3 rim = mix(vec3(0.65,0.143,0.012), vec3(0.73,0.018,0.008), strength);
            vec3 middle = mix(vec3(1.0,0.57,0.067), vec3(1.0,0.221,0.022), strength);
            vec3 core = mix(vec3(1.0,0.98,0.63), vec3(1.0,0.86,0.39), strength);
            return mix(mix(rim, middle, smoothstep(0.01,0.76,f)), core, smoothstep(0.55,1.36,f));
        }

        // Each fragment has a small incandescent leading edge and a
        // turbulent tail, stretched along its own instantaneous velocity.
        vec4 wisp(vec2 uv, float key, float age) {
            float x = 1.0 - uv.x;
            float y = 2.0 * uv.y - 1.0;
            vec2 p = vec2(4.8*x - age*4.1, 1.7*y) + vec2(83.2,17.3)*key;
            vec4 n = noise4(p * 0.72);
            vec4 m = noise4(p * vec2(1.21,1.82) + n.xy * 1.2 + age);
            vec4 tip = noise4(p * 3.87 + m.zw + n.xy);
            float dy = y + (0.09 + x*0.63) * (n.x * 1.16 + 0.75*m.w);
            float pulse = smoothstep(0.0,0.20,x) * (1.0 - smoothstep(0.19,0.99,x));
            float e = pulse * (0.75 + 0.51 * n.z + 0.62*m.z + 0.31*tip.x)
                      - 1.87 * abs(dy) - 0.10 - age*0.14;
            float hot = max(0.0, e * 1.53);
            float alpha = smoothstep(-0.23,0.175,e) * smoothstep(0.0,0.06,x) *
                          (1.0 - smoothstep(0.68,0.99,abs(y))) * (1.0 - smoothstep(0.78,1.0,x));
            return vec4(gradient(hot), alpha);
        }

        vec4 flame(vec2 p, float t) {
            float lift = max(0.0, t - 0.10);
            float expansion = 1.0 - exp(-6.8 * t);
            float flare = expansion * (1.0 - smoothstep(0.115, 0.67 + 0.09 * strength, t));
            float sustain = 1.0 - smoothstep(0.65, 1.64 + 0.28 * strength, t);
            vec2 q = abs(p) - (vec2(196.0, 278.0) * motion.y - 38.0);
            float dist = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - 38.0;
            // Far outside the fire or safely under the card.
            if (dist < -68.0 || dist > 396.0) return vec4(0.0);

            // Backtrace the initial outward impulse. Rising eddies take over
            // as the pressure falls. Varying the flow across scales permits
            // the flame tips to tear free instead of translating as a sheet.
            vec2 adv = (p + vec2(9.0 * lift, 135.0 * lift + 73.0 * lift * lift))
                     / (vec2(1.0) + vec2(0.89, 0.47) * expansion);
            vec2 v = adv * vec2(0.030, 0.018);
            v = mat2(vec2(0.887,0.462),vec2(-0.462,0.887)) * v;
            vec2 drift = vec2(0.21, 1.0) * t;
            vec4 large = noise4(v * 0.63 + drift * 0.54);
            v += 1.12 * large.xy;
            vec4 curl = noise4(v * 1.38 - drift);
            v += 0.48 * curl.zw;
            vec4 eddy = noise4(v * 2.87 + drift * 1.7);
            v += 0.16 * eddy.xy;
            vec4 tip = noise4(v * 6.43 - drift * 2.2);
            float turb = large.z * 0.46 + curl.y * 0.56 + eddy.z * 0.34 + tip.w * 0.16;
            float top = clamp(-p.y / 341.0, -1.0, 1.0);
            float side = smoothstep(116.0, 258.0, abs(p.x));
            float base = (30.0 + 11.0 * strength) * (1.0 + 0.57 * top) * sustain;
            float kick = (93.0 + 26.0 * strength) * flare * (0.55 + 0.45 * side + 0.14 * top);
            float reach = max(8.0, base + kick);
            float u = dist / reach;
            float heat = 0.88 - u + turb * 2.10 + large.w * 0.26;
            // Once the initial flare clears, open holes between clumps.
            float driftOut = smoothstep(0.12, 0.41, t) * (1.0 - smoothstep(0.56, 0.94, t));
            heat -= driftOut * 0.64 * (1.0 - smoothstep(0.03, 0.65, u));
            float density = smoothstep(-0.32, 0.53, heat);
            vec3 col = gradient(heat);
            float glow = exp(-max(0.0, dist) / (27.0 + 23.0 * flare));
            vec3 light = col * density + gradient(0.0) * (glow * 0.47 + 0.14 * smoothstep(-0.48, 0.37, heat));
            float keep = 1.0 - smoothstep(302.0, 394.0, dist);
            keep *= 1.0 - smoothstep(425.0, 538.0, abs(p.y));
            keep *= 1.0 - smoothstep(548.0, 638.0, abs(p.x));
            keep *= 1.0 - smoothstep(282.0, 346.0, p.y) * (1.0 - smoothstep(max(116.0,motion.z), max(116.0,motion.z) + 98.0, abs(p.x)));
            return vec4(light, keep * min(1.0, sustain * 1.4) * smoothstep(-0.01, 0.03, t));
        }

        void fragment() {
            vec4 fire = vec4(0.0);
            if (motion.x >= 0.0) {
                if (ink.b > 0.5) {
                    fire = wisp(UV, ink.r, ink.g);
                } else {
                    fire = flame((UV - 0.5) * vec2(1280.0, 1080.0), motion.x);
                }
            }
            COLOR = vec4(fire.rgb, fire.a * ink.a);
        }
        """;
}
