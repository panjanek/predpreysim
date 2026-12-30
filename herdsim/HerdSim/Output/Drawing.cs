using SkiaSharp;

namespace HerdSim.Output;

/// <summary>Colours, fonts and small helpers shared by frames and charts.</summary>
internal static class Drawing
{
    // Blue, orange and aqua stay distinguishable from each other with colour-vision deficiencies.
    public static readonly SKColor Blue = SKColor.Parse("#257de0"), Orange = SKColor.Parse("#f47230"), Aqua = SKColor.Parse("#00b894"), Pink = SKColor.Parse("#ee7fac");
    public static readonly SKColor Ink = SKColor.Parse("#191919"), Quiet = SKColor.Parse("#666666"), Line = SKColor.Parse("#e4e4e4"), Wash = SKColor.Parse("#f1f1f1"), Stone = SKColor.Parse("#b8b4ac");

    private static readonly SKTypeface Regular = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
    private static readonly SKTypeface Bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

    public static void Text(this SKCanvas canvas, string text, float x, float y, float size, SKColor color, SKTextAlign align = SKTextAlign.Left, bool bold = false)
    {
        using var font = new SKFont(bold ? Bold : Regular, size);
        using var paint = Fill(color);
        canvas.DrawText(text, x, y, align, font, paint);
    }

    public static float Width(string text, float size)
    {
        using var font = new SKFont(Regular, size);
        return font.MeasureText(text);
    }

    public static SKPaint Fill(SKColor color) => new() { Color = color, IsAntialias = true };

    public static SKPaint Stroke(SKColor color, float width) =>
        new() { Color = color, IsAntialias = true, IsStroke = true, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };

    /// <summary>One hue from nearly white (0) over blue to dark blue (1), for amounts.</summary>
    public static SKColor Shade(float share)
    {
        const float middle = 0.6f;
        SKColor pale = SKColor.Parse("#edf4fd"), dark = SKColor.Parse("#0c3d75");
        share = Math.Clamp(share, 0, 1);
        return share < middle ? Mix(pale, Blue, share / middle) : Mix(Blue, dark, (share - middle) / (1 - middle));
    }

    /// <summary>A colour on the way from one (0) to another (1).</summary>
    public static SKColor Mix(SKColor a, SKColor b, float t)
    {
        byte Part(byte from, byte to) => (byte)MathF.Round(from + (to - from) * t);
        return new SKColor(Part(a.Red, b.Red), Part(a.Green, b.Green), Part(a.Blue, b.Blue));
    }

    public static void Save(SKBitmap bitmap, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }
}
