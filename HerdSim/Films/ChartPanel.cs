using System.Globalization;
using HerdSim.Output;
using HerdSim.Recipes;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>A small chart that grows with the film.</summary>
internal sealed class ChartPanel
{
    private const float Gap = 52, PlotHeight = 88, EventsHeight = 20;

    private readonly string _title;
    private readonly List<(Measure Measure, float[] Values)> _lines = [];
    private readonly List<(int Step, SKColor Color)> _events = [];
    private readonly List<int> _swaps = [];
    private readonly float _from, _to, _max;
    private readonly string _left, _right;

    /// <summary>Whether it runs over generations and not over a life.</summary>
    public bool OverGenerations { get; }

    /// <summary>Space it takes, with its title.</summary>
    public float Height => (_lines.Count > 0 ? PlotHeight : EventsHeight) + Gap;

    public ChartPanel(ChartScript script, Shot shot, Recording view)
    {
        _title = script.Title;
        if (script.Generations is { } column)
        {
            if (!shot.Metrics.TryGetValue(column, out var history)) throw new UserError($"metrics.csv has no column \"{column}\".");
            OverGenerations = true;
            _lines.Add((new Measure(column, "", Look.Prey, (_, _) => 0, "0.0"), [.. history.Select(v => (float)v)]));
            (_from, _to, _left, _right) = (0, history.Length, "generation 0", $"{history.Length}");
        }
        else
        {
            int life = view.Recipe.World.Steps;
            if (script.From < 0 || script.To > life || script.To != 0 && script.To <= script.From) throw new UserError($"The chart \"{script.Title}\" must span steps between 0 and {life}.");
            (_from, _to) = (script.From, script.To > 0 ? script.To : life);
            (_left, _right) = (_from == 0 ? "birth" : "", _to == life ? "end of life" : "");
            var measures = script.Lines.Select(Measures.Find).ToList();
            _lines.AddRange(measures.Select(m => (m, Measures.Values(view, m))));
            if (script.Events is { } events) _events = [.. Measures.Events(view, events)];
            int swaps = view.Recipe.Food.Swaps;
            _swaps = [.. Enumerable.Range(1, swaps).Select(k => life / (swaps + 1) * k)];
        }
        // Worlds side by side share one scale.
        _max = script.Max > 0 ? script.Max
            : _lines.Select(l => l.Measure.Top).Append(0).Max() is > 0 and var top ? top
            : _lines.SelectMany(l => shot.Views.Length == 1 || OverGenerations ? l.Values : shot.Views.SelectMany(v => Measures.Values(v, l.Measure))).Where(float.IsFinite).Append(1e-3f).Max() * 1.05f;
    }

    /// <param name="now">The step, or for charts over generations the generation.</param>
    /// <param name="axis">Whether to name the ends of the axis, which the lowest chart does for all above it.</param>
    public void Draw(SKCanvas canvas, float left, float right, float bottom, float now, bool axis)
    {
        now = Math.Clamp(now, _from, _to);
        float height = Height - Gap, top = bottom - height;
        float X(float at) => left + (at - _from) / (_to - _from) * (right - left);
        float Y(float value) => bottom - Math.Clamp(value / _max, 0, 1) * height;

        canvas.Write(_title, left, top - 12, 16, Look.Quiet);
        using (var line = Drawing.Stroke(Look.Faint, 1.2f))
        {
            canvas.DrawLine(left, bottom, right, bottom, line);
            foreach (int swap in _swaps.Where(s => s >= _from && s <= now && _lines.Count > 0))
            {
                canvas.DrawLine(X(swap), top, X(swap), bottom, line);
                canvas.Write("swap", X(swap) + 5, top + 11, 14, Look.Quiet);
            }
        }
        if (axis)
        {
            canvas.Write(_left, left, bottom + 20, 14, Look.Quiet);
            canvas.Write(_right, right, bottom + 20, 14, Look.Quiet, SKTextAlign.Right);
        }
        foreach (var (step, color) in _events.Where(e => e.Step >= _from && e.Step <= now))
        {
            using var tick = Drawing.Stroke(color, 2.6f);
            canvas.DrawLine(X(step), top + 2, X(step), bottom - 3, tick);
        }

        float end = right; // of the values above the plot, the last one first
        foreach (var (measure, values) in Enumerable.Reverse(_lines))
        {
            if (OverGenerations) Trace(canvas, values, now, _to, Look.Mix(SKColors.Black, measure.Color, 0.33f), 1.5f, X, Y); // what is still to come
            Trace(canvas, values, _from, now, measure.Color, 2.4f, X, Y);
            float value = values[Math.Min((int)now, values.Length - 1)];
            bool known = !float.IsNaN(value) && now < values.Length + 1;
            using var dot = Drawing.Fill(measure.Color);
            if (known) canvas.DrawCircle(X(now), Y(value), 4.5f, dot);
            string text = $"{(_lines.Count > 1 ? measure.Label : "")} {(known && float.IsFinite(value) ? value.ToString(measure.Format, CultureInfo.InvariantCulture) : "")}".Trim();
            canvas.Write(text, end, top - 12, 16, Look.Text, SKTextAlign.Right);
            end -= Look.Width(text, 16);
            if (_lines.Count == 1) break;
            canvas.DrawCircle(end - 9, top - 17, 4, dot);
            end -= 30;
        }
    }

    private static void Trace(SKCanvas canvas, float[] values, float from, float to, SKColor color, float width, Func<float, float> x, Func<float, float> y)
    {
        using var builder = new SKPathBuilder();
        bool open = false;
        int stride = Math.Max(1, values.Length / 700);
        for (float at = from; at <= Math.Min(to, values.Length - 1); at += stride)
        {
            float value = values[(int)at];
            if (!float.IsFinite(value)) open = false;
            else if (open) builder.LineTo(x(at), y(value));
            else
            {
                builder.MoveTo(x(at), y(value));
                open = true;
            }
        }
        using var path = builder.Detach();
        using var line = Drawing.Stroke(color, width);
        canvas.DrawPath(path, line);
    }
}
