using HerdSim.Simulation;
using SkiaSharp;

namespace HerdSim.Output;

/// <summary>Small-multiple charts: one panel per metric, because their scales differ.</summary>
public static class Charts
{
    private const int PanelWidth = 400, PanelHeight = 230, Gap = 28, Side = 24, Header = 52;

    /// <summary>Metrics where random behaviour gives exactly 1; the charts mark that line.</summary>
    private static readonly HashSet<string> RelativeToRandom = ["preyDensity", "preySpacing", "predatorDensity"];

    public static void OverTime(string title, Dictionary<string, double[]> metrics, string[] columns, string path)
    {
        int across = Math.Min(3, columns.Length), down = (columns.Length + across - 1) / across;
        using var bitmap = Sheet(title, "each metric by generation", across, down, PanelWidth, PanelHeight, out var canvas);
        using (canvas)
        {
            for (int k = 0; k < columns.Length; k++)
            {
                var values = metrics[columns[k]];
                var plot = Panel(canvas, columns[k], k % across, k / across, PanelWidth, PanelHeight, 44, 24);
                var (low, high) = Limits(values, columns[k]);
                float Y(double v) => plot.Bottom - (float)((v - low) / (high - low)) * plot.Height;
                float X(int i) => plot.Left + plot.Width * i / Math.Max(1, values.Length - 1);
                foreach (double tick in Ticks(low, high))
                {
                    using var grid = Drawing.Stroke(Drawing.Line, 1);
                    canvas.DrawLine(plot.Left, Y(tick), plot.Right, Y(tick), grid);
                    canvas.Text($"{tick:0.###}", plot.Left - 6, Y(tick) + 4, 11, Drawing.Quiet, SKTextAlign.Right);
                }
                canvas.Text("0", plot.Left, plot.Bottom + 16, 11, Drawing.Quiet);
                canvas.Text($"{metrics["generation"][^1]:F0}", plot.Right, plot.Bottom + 16, 11, Drawing.Quiet, SKTextAlign.Right);
                if (RelativeToRandom.Contains(columns[k]))
                    RandomLine(canvas, plot.Left, Y(1), plot.Right, Y(1));
                using var builder = new SKPathBuilder();
                for (int i = 0; i < values.Length; i++)
                    if (i == 0) builder.MoveTo(X(i), Y(values[i]));
                    else builder.LineTo(X(i), Y(values[i]));
                using var line = builder.Detach();
                using var pen = Drawing.Stroke(Drawing.Blue, 2);
                canvas.DrawPath(line, pen);
            }
            Drawing.Save(bitmap, path);
        }
    }

    public static void PerSeed(string title, List<(string Name, List<Dictionary<string, double>> Runs)> variants, string[] columns, string path)
    {
        const int row = 26;
        int across = Math.Min(3, columns.Length), down = (columns.Length + across - 1) / across;
        float labels = variants.Max(v => Drawing.Width(v.Name, 12)) + 12;
        int width = (int)Math.Max(PanelWidth, labels + 260), height = 66 + row * variants.Count;
        using var bitmap = Sheet(title, "one dot per seed, average of the last fifth of the run", across, down, width, height, out var canvas);
        using (canvas)
        {
            for (int k = 0; k < columns.Length; k++)
            {
                var plot = Panel(canvas, columns[k], k % across, k / across, width, height, labels, 24);
                var (low, high) = Limits(variants.SelectMany(v => v.Runs.Select(r => r[columns[k]])), columns[k]);
                float X(double v) => plot.Left + 8 + (float)((v - low) / (high - low)) * (plot.Width - 16);
                foreach (double tick in Ticks(low, high))
                {
                    using var grid = Drawing.Stroke(Drawing.Line, 1);
                    canvas.DrawLine(X(tick), plot.Top, X(tick), plot.Bottom, grid);
                    canvas.Text($"{tick:0.###}", X(tick), plot.Bottom + 16, 11, Drawing.Quiet, SKTextAlign.Center);
                }
                if (RelativeToRandom.Contains(columns[k]))
                    RandomLine(canvas, X(1), plot.Top, X(1), plot.Bottom);
                for (int v = 0; v < variants.Count; v++)
                {
                    float y = plot.Top + plot.Height * (v + 0.5f) / variants.Count;
                    canvas.Text(variants[v].Name, plot.Left - 6, y + 4, 12, Drawing.Quiet, SKTextAlign.Right);
                    using var dot = Drawing.Fill(Drawing.Blue);
                    using var ring = Drawing.Stroke(SKColors.White, 1.5f);
                    foreach (var run in variants[v].Runs)
                    {
                        canvas.DrawCircle(X(run[columns[k]]), y, 5, dot);
                        canvas.DrawCircle(X(run[columns[k]]), y, 5.5f, ring);
                    }
                }
            }
            Drawing.Save(bitmap, path);
        }
    }

    private static SKBitmap Sheet(string title, string subtitle, int across, int down, int width, int height, out SKCanvas canvas)
    {
        var bitmap = new SKBitmap(2 * Side + across * width + (across - 1) * Gap, Header + down * height + (down - 1) * Gap + Side);
        canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        canvas.Text(title, Side, 28, 17, Drawing.Ink, bold: true);
        canvas.Text(subtitle, Side, 46, 12, Drawing.Quiet);
        return bitmap;
    }

    /// <summary>Draws the panel's title and meaning; returns the plotting area.</summary>
    private static SKRect Panel(SKCanvas canvas, string column, int across, int down, int width, int height, float left, float bottom)
    {
        float x = Side + across * (width + Gap), y = Header + 14 + down * (height + Gap);
        canvas.Text(column, x, y + 12, 13, Drawing.Ink, bold: true);
        string meaning = Tally.Columns.FirstOrDefault(c => c.Name == column)?.Meaning ?? "";
        while (Drawing.Width(meaning, 10.5f) > width && meaning.LastIndexOf(' ') is > 0 and var cut)
            meaning = meaning[..cut].TrimEnd(',') + "…";
        canvas.Text(meaning, x, y + 27, 10.5f, Drawing.Quiet);
        return new SKRect(x + left, y + 38, x + width, y + height - 14 - bottom);
    }

    private static void RandomLine(SKCanvas canvas, float x0, float y0, float x1, float y1)
    {
        using var pen = Drawing.Stroke(Drawing.Quiet, 1.5f);
        pen.PathEffect = SKPathEffect.CreateDash([6, 4], 0);
        canvas.DrawLine(x0, y0, x1, y1, pen);
    }

    private static (double Low, double High) Limits(IEnumerable<double> values, string column)
    {
        var finite = values.Where(double.IsFinite).DefaultIfEmpty(0).ToList();
        double low = Math.Min(0, finite.Min()), high = Math.Max(finite.Max(), RelativeToRandom.Contains(column) ? 1 : 0);
        return (low, high > low ? high + 0.05 * (high - low) : low + 1);
    }

    /// <summary>Three to six round numbers inside the range.</summary>
    private static IEnumerable<double> Ticks(double low, double high)
    {
        double rough = (high - low) / 4, power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double step = new[] { 1, 2, 5, 10 }.Select(m => m * power).First(s => s >= rough);
        for (int i = (int)Math.Ceiling(low / step); i * step <= high; i++)
            yield return i * step;
    }
}
