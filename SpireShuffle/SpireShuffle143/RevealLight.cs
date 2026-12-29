using Godot;
using static System.MathF;

namespace SpireShuffle;

// All seven brushes are small, procedural alpha masks. A pair of CanvasItems
// draws the full effect with a fixed node count, independent of particle count.
internal static class RevealLight
{
    private static readonly ImageTexture?[] textures = new ImageTexture[Enum.GetValues<LightShape>().Length];
    internal static int Side(LightShape shape) => shape switch
    {
        LightShape.Ring => 512, LightShape.Haze or LightShape.Star => 128, _ => 64
    };

    internal static byte[] Mask(LightShape shape)
    {
        int n = Side(shape);
        var pixels = new byte[n * n * 4];
        static float Gaussian(float x) => Exp(-x * x);
        for (int row = 0; row < n; row++)
        for (int col = 0; col < n; col++)
        {
            int k = 4 * (row * n + col);
            float x = (col * 2 + 1f) / n - 1f, y = (row * 2 + 1f) / n - 1f;
            float ax = Abs(x), ay = Abs(y), r2 = x*x + y*y;
            float a;
            switch (shape)
            {
                case LightShape.Haze:
                    float fade = Max(0, 1 - r2);
                    a = fade * fade * Exp(-1.75f * r2);
                    break;
                case LightShape.Spark:
                    a = Exp(-25 * r2) + .54f * Exp(-5 * r2);
                    break;
                case LightShape.Trail:
                    float tail = (x + 1) * .5f;
                    a = Min(1, tail * 16) * Pow(1 - tail, 1.45f) *
                        (.33f * Gaussian(y * 1.8f) + .94f * Gaussian(y * 6));
                    break;
                case LightShape.Shard:
                    a = Math.Clamp((1 - ax - ay) * 5, 0f, 1f) * (.69f + (1 - ay) * .31f);
                    break;
                case LightShape.Ring:
                    float radial = Sqrt(r2) - .81f;
                    a = .86f * Gaussian(radial * 226) + .18f * Gaussian(radial * 42) +
                        .068f * Gaussian(radial * 16);
                    break;
                case LightShape.Ember:
                    float spine = y - .07f * (1 - x*x);
                    float width = (1 - x*x) * (.52f + .27f * x);
                    a = Math.Clamp(7 * (width - Abs(spine)), 0, 1) * (.78f + .22f * x);
                    break;
                default:
                    float spokes = (Gaussian(ax * 41) * (1 - ay) + Gaussian(ay * 41) * (1 - ax)) *
                        Max(0, 1 - r2);
                    a = Exp(-38 * r2) + .40f * Exp(-8 * r2) + spokes +
                        .50f * Gaussian((ax - ay) * 31) * Exp(-9 * r2);
                    break;
            }
            pixels[k] = pixels[k+1] = pixels[k+2] = 255;
            pixels[k+3] = (byte)Round(Math.Clamp(a, 0f, 1f) * 255);
        }
        return pixels;
    }

    private static ImageTexture Texture(LightShape shape)
    {
        var cached = textures[(int)shape];
        if (cached != null && GodotObject.IsInstanceValid(cached)) return cached;
        int n = Side(shape);
        using var image = Image.CreateFromData(n, n, false, Image.Format.Rgba8, Mask(shape));
        image.GenerateMipmaps();
        return textures[(int)shape] = ImageTexture.CreateFromImage(image);
    }

    internal static Node2D Canvas(string name) => new()
    {
        Name = name,
        TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        Material = new CanvasItemMaterial
        {
            BlendMode = CanvasItemMaterial.BlendModeEnum.Add,
            LightMode = CanvasItemMaterial.LightModeEnum.Unshaded
        }
    };

    internal static void Draw(Node2D layer, List<LightMark> marks)
    {
        foreach (var mark in marks)
        {
            layer.DrawSetTransform(mark.At, mark.Angle);
            layer.DrawTextureRect(Texture(mark.Shape), new Rect2(-mark.Size * .5f, mark.Size), false, mark.Tint);
        }
        layer.DrawSetTransform(Vector2.Zero);
    }
}
