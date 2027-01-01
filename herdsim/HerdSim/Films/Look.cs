using HerdSim.Output;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>Colours and type of films. They were checked for contrast on black and for common colour-vision deficiencies.</summary>
internal static class Look
{
    public static readonly SKColor Prey = SKColor.Parse("#3d9bff"), Predator = SKColor.Parse("#f45f22"), Poison = SKColor.Parse("#e052b8"), Food = SKColor.Parse("#22b573"),
        Calm = SKColor.Parse("#1d4f8a"), Running = SKColor.Parse("#6fc0ff"), Learned = SKColor.Parse("#ffd34d");
    public static readonly SKColor White = SKColors.White, Text = SKColor.Parse("#e8eaed"), Soft = SKColor.Parse("#b4b9c0"), Quiet = SKColor.Parse("#8b9199"), Faint = SKColor.Parse("#2b3036"),
        Rock = SKColor.Parse("#0b0d10"), RockEdge = SKColor.Parse("#3a424b");

    private static readonly SKTypeface Light = SKTypeface.FromFamilyName("Segoe UI Semilight") ?? SKTypeface.Default;
    private static readonly SKTypeface Regular = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;

    public static SKColor Alpha(this SKColor color, float alpha) => color.WithAlpha((byte)MathF.Round(Math.Clamp(alpha, 0, 1) * 255));

    public static SKColor Mix(SKColor a, SKColor b, float share) => Drawing.Mix(a, b, Math.Clamp(share, 0, 1));

    /// <summary>From 0 to 1 with a gentle start and end.</summary>
    public static float Smooth(float share)
    {
        share = Math.Clamp(share, 0, 1);
        return share * share * (3 - 2 * share);
    }

    public static void Write(this SKCanvas canvas, string text, float x, float y, float size, SKColor color, SKTextAlign align = SKTextAlign.Left, bool light = false)
    {
        using var font = Font(size, light);
        using var paint = Drawing.Fill(color);
        canvas.DrawText(text, x, y, align, font, paint);
    }

    public static float Width(string text, float size, bool light = false)
    {
        using var font = Font(size, light);
        return font.MeasureText(text);
    }

    /// <summary>Breaks a text into as few lines as possible and makes them about equally long, so that no single word is left over.</summary>
    public static List<string> Wrap(string text, float size, float width, bool light = false)
    {
        var lines = Break(text, size, width, light);
        for (float narrower = width * 0.96f; narrower > width / 2; narrower *= 0.96f)
        {
            var tried = Break(text, size, narrower, light);
            if (tried.Count > lines.Count) break;
            lines = tried;
        }
        return lines;
    }

    private static List<string> Break(string text, float size, float width, bool light)
    {
        var lines = new List<string>();
        foreach (string word in text.Split(' '))
        {
            if (lines.Count > 0 && Width($"{lines[^1]} {word}", size, light) <= width) lines[^1] += " " + word;
            else lines.Add(word);
        }
        return lines;
    }

    private static SKFont Font(float size, bool light) => new(light ? Light : Regular, size) { Subpixel = true };
}
