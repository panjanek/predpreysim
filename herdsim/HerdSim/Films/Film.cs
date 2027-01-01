using HerdSim.Output;
using HerdSim.Recipes;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>
/// Draws evolved creatures as a film: dark, close, in slow motion where it matters. Everything is recorded first and drawn afterwards,
/// so frames can be drawn in any order.
/// </summary>
public sealed class Film
{
    /// <summary>Everything is laid out for this size and scaled to the size asked for.</summary>
    private const int Width = 1920, Height = 1080;
    private const int Margin = 48, PanelWidth = 344, MindHeight = 388;
    /// <summary>Seconds in which the film appears from black and disappears again.</summary>
    private const float Curtain = 0.8f;
    private const float CaptionFades = 0.5f;
    private const int LettersPerSecond = 18;

    private sealed record Panels(ChartPanel[][] Charts, IMindPanel? Mind);

    /// <summary>A shot on screen: its frame, and its share of the picture, below 1 while it dissolves into another one.</summary>
    private readonly record struct Scene(int Index, Shot Shot, int Frame, float Share);

    private readonly FilmScript _script;
    private readonly int _fps, _overlap;
    private readonly Shot[] _shots;
    private readonly Panels[] _panels;
    private readonly int[] _start;
    private readonly List<(string Text, Action<SKCanvas, SKPoint> Symbol)> _legend;
    /// <summary>Whether the parts show different generations, which the film then names.</summary>
    private readonly bool _evolves;
    /// <summary>Whether all parts show two worlds. They need the whole width, so title and legend go above them.</summary>
    private readonly bool _pairs;

    public int Frames { get; }
    public float Seconds => (float)Frames / _fps;

    public Film(FilmScript script, int fps)
    {
        (_script, _fps) = (script, fps);
        _shots = new Shot[script.Parts.Count];
        _panels = new Panels[_shots.Length];
        for (int k = 0; k < _shots.Length; k++)
            try
            {
                var (shot, part) = (new Shot(script.Parts[k], fps), script.Parts[k]);
                _shots[k] = shot;
                _panels[k] = new Panels([.. shot.Views.Select(v => part.Charts.Select(c => new ChartPanel(c, shot, v)).ToArray())],
                    part.Brain && shot.Views.Length == 1 ? IMindPanel.For(shot.Views[0]) : null);
            }
            catch (UserError e) { throw new UserError($"Part {k + 1}: {e.Message}"); }

        _overlap = _shots.Length > 1 ? (int)MathF.Round(script.Transition * fps) : 0;
        if (_shots.Any(s => s.Frames < 2 * _overlap + 2)) throw new UserError("Every part must be longer than two transitions.");
        _start = new int[_shots.Length];
        for (int k = 1; k < _start.Length; k++) _start[k] = _start[k - 1] + _shots[k - 1].Frames - _overlap;
        Frames = _start[^1] + _shots[^1].Frames;
        _evolves = _shots.Select(s => s.Script.Run).Distinct().Count() == 1 && _shots.Select(s => s.Generation).Distinct().Count() > 1;
        _pairs = _shots.All(s => s.Views.Length > 1);
        _legend = Legend();
    }

    /// <summary>Captions that are gone before most people can have read them.</summary>
    public IEnumerable<string> HastyCaptions() =>
        from shot in _shots
        from caption in shot.Script.Captions
        let seconds = (float)(shot.FrameAt(caption.To) - shot.FrameAt(caption.From)) / _fps
        where caption.Text.Length > LettersPerSecond * seconds
        select $"\"{caption.Text}\" is shown for {seconds:0.0} s; reading it takes about {caption.Text.Length / (float)LettersPerSecond:0.0} s.";

    private List<Scene> Playing(int frame)
    {
        var playing = new List<Scene>();
        for (int k = 0; k < _shots.Length; k++)
        {
            int own = frame - _start[k], left = _shots[k].Frames - own;
            if (own < 0 || left <= 0) continue;
            float share = 1;
            if (k > 0 && own < _overlap) share = Look.Smooth((own + 1f) / (_overlap + 1));
            else if (k < _shots.Length - 1 && left <= _overlap) share = 1 - Look.Smooth((_overlap - left + 1f) / (_overlap + 1));
            playing.Add(new Scene(k, _shots[k], own, share));
        }
        return playing;
    }

    public SKBitmap Draw(int frame, int height = Height)
    {
        float scale = height / (float)Height;
        var bitmap = new SKBitmap(Even(Width * scale), Even(height));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        canvas.Scale(scale);
        var playing = Playing(frame);
        foreach (var scene in playing) DrawWorlds(canvas, scene, playing);
        DrawFixed(canvas, playing);
        foreach (var scene in playing)
        {
            Layer(canvas, scene.Share, () => DrawSteady(canvas, scene, playing));
            // Two different texts on top of each other cannot be read, so the old ones go before the new ones come.
            Layer(canvas, Look.Smooth(2 * scene.Share - 1), () => DrawChanging(canvas, scene));
        }

        float seconds = (float)frame / _fps, curtain = 1 - Look.Smooth(Math.Min(seconds, Seconds - seconds) / Curtain);
        using var black = Drawing.Fill(SKColors.Black.Alpha(curtain));
        canvas.DrawRect(0, 0, Width, Height, black);
        return bitmap;
    }

    /// <summary>Draws something as light that is added to what is there. What both of two dissolving shots show therefore stays as it is.</summary>
    private static void Layer(SKCanvas canvas, float strength, Action draw)
    {
        if (strength <= 0) return;
        if (strength >= 1)
        {
            draw();
            return;
        }
        using var paint = new SKPaint { Color = SKColors.White.Alpha(strength), BlendMode = SKBlendMode.Plus };
        canvas.SaveLayer(paint);
        draw();
        canvas.Restore();
    }

    /// <summary>
    /// Where the camera is and how much it shows. While one part dissolves into another, both share a camera that glides from the view of
    /// the first to that of the second. The ground then stays in one piece and only its inhabitants change.
    /// </summary>
    private (float X, float Y, float Height) Camera(Scene scene, int view, List<Scene> playing)
    {
        var (x, y) = scene.Shot.Camera(view, scene.Frame);
        float height = scene.Shot.Height(scene.Frame);
        if (playing.Count != 2) return (x, y, height);
        var other = playing[0].Index == scene.Index ? playing[1] : playing[0];
        var (here, there) = (scene.Shot.Views[view].Recipe.World, other.Shot.Views[0].Recipe.World);
        if (scene.Shot.Views.Length != other.Shot.Views.Length || here.Size != there.Size || here.Edges != there.Edges) return (x, y, height);
        var (otherX, otherY) = other.Shot.Camera(view, other.Frame);
        // Around a wrapping world there are two ways between two places. The start of the transition decides which one to take, or the camera could turn back half-way.
        var (startX, startY) = Start(scene, other, view);
        var (otherStartX, otherStartY) = Start(other, scene, view);
        float Around(float from, float to) => here.Edges == Edges.Wrap ? here.Size * MathF.Round((to - from) / here.Size) : 0;
        return (x + (otherX - x - Around(startX, otherStartX)) * other.Share, y + (otherY - y - Around(startY, otherStartY)) * other.Share,
            height * MathF.Pow(other.Shot.Height(other.Frame) / height, other.Share));

        (float X, float Y) Start(Scene of, Scene with, int v) => of.Shot.Camera(v, of.Index < with.Index ? of.Shot.Frames - _overlap : 0);
    }

    private void DrawWorlds(SKCanvas canvas, Scene scene, List<Scene> playing)
    {
        var (_, shot, frame, share) = scene;
        using var recorder = new SKPictureRecorder();
        var world = recorder.BeginRecording(new SKRect(0, 0, Width, Height));
        for (int v = 0; v < shot.Views.Length; v++)
        {
            var (x, y, height) = Camera(scene, v, playing);
            new WorldPainter(world, View(shot, v), shot.Views[v], _script.PreyColors, shot.Hero, (x, y), shot.Step(frame), height).Paint();
        }
        using var picture = recorder.EndRecording();

        // A glow: the same picture, small and blurred, added on top.
        using var small = new SKBitmap(Width / 4, Height / 4);
        using (var c = new SKCanvas(small))
        {
            c.Clear(SKColors.Black);
            c.Scale(0.25f);
            c.DrawPicture(picture);
        }
        using var blur = SKImageFilter.CreateBlur(5, 5);
        using var glow = new SKPaint { ImageFilter = blur, BlendMode = SKBlendMode.Plus, Color = SKColors.White.Alpha(0.55f) };
        using var image = SKImage.FromBitmap(small);
        // Two different worlds at half strength each would look dark, so between shots both are stronger than their shares.
        Layer(canvas, MathF.Sin(share * MathF.PI / 2), () =>
        {
            canvas.DrawPicture(picture);
            canvas.DrawImage(image, new SKRect(0, 0, Width, Height), new SKSamplingOptions(SKFilterMode.Linear), glow);
        });
    }

    private static SKRect View(Shot shot, int view) => shot.Views.Length == 1 ? new SKRect(0, 0, Width, Height)
        : view == 0 ? new SKRect(0, 0, Width / 2, Height) : new SKRect(Width / 2, 0, Width, Height);

    /// <summary>How close the picture is, from 0 to 1. Close shots fill the screen, so text needs a calm ground there, and have room for a brain.</summary>
    private static float Closeness(Scene scene) => scene.Shot.Views.Length > 1 ? 0 : Look.Smooth((330 - scene.Shot.Height(scene.Frame)) / 80);

    private static float Mix(List<Scene> playing, Func<Scene, float> value) => playing.Sum(s => s.Share * value(s));

    /// <summary>What stays in place for the whole film: title, legend and the generation.</summary>
    private void DrawFixed(SKCanvas canvas, List<Scene> playing)
    {
        float close = Mix(playing, Closeness);
        if (close > 0.01f)
        {
            Shade(canvas, new SKRect(0, Height - 300, Width, Height), SKShader.CreateLinearGradient(new(0, Height - 300), new(0, Height), [SKColors.Black.Alpha(0), SKColors.Black.Alpha(0.78f * close)], SKShaderTileMode.Clamp));
            Shade(canvas, new SKRect(0, 0, Width, 190), SKShader.CreateLinearGradient(new(0, 0), new(0, 190), [SKColors.Black.Alpha(0.7f * close), SKColors.Black.Alpha(0)], SKShaderTileMode.Clamp));
            float edge = Width - PanelWidth - 230;
            Shade(canvas, new SKRect(edge, 0, Width, Height), SKShader.CreateLinearGradient(new(edge, 0), new(edge + 250, 0), [SKColors.Black.Alpha(0), SKColors.Black.Alpha(0.95f * close)], SKShaderTileMode.Clamp));
            Shade(canvas, new SKRect(0, 0, 800, 800), SKShader.CreateRadialGradient(new(0, 0), 760, [SKColors.Black.Alpha(0.92f * close), SKColors.Black.Alpha(0.8f * close), SKColors.Black.Alpha(0)], [0, 0.55f, 1], SKShaderTileMode.Clamp));
        }
        canvas.Write(_script.Title, Margin, 74, 38, Look.Text, light: true);
        float y = 108;
        if (_script.Subtitle.Length > 0)
            foreach (string line in Look.Wrap(_script.Subtitle, 19, _pairs ? Width / 2 - 2 * Margin : 340))
            {
                canvas.Write(line, Margin, y, 19, Look.Quiet);
                y += 27;
            }
        float x = Margin;
        y += _pairs ? 6 : 14;
        foreach (var (text, symbol) in _legend)
        {
            symbol(canvas, new SKPoint(x + 9, y - 6));
            canvas.Write(text, x + 30, y, 18, Look.Quiet);
            if (_pairs) x += 58 + Look.Width(text, 18);
            else y += 28;
        }
        if (_evolves) canvas.Write($"generation {GenerationNow(playing):0}", Width - Margin, 74, 30, Look.Text, SKTextAlign.Right, light: true);
    }

    private static void Shade(SKCanvas canvas, SKRect area, SKShader shader)
    {
        using (shader)
        using (var paint = new SKPaint { Shader = shader })
            canvas.DrawRect(area, paint);
    }

    /// <summary>Between two parts the counter runs from one generation to the next.</summary>
    private static float GenerationNow(List<Scene> playing) => Mix(playing, s => s.Shot.Generation);

    /// <summary>What looks the same in neighbouring parts: the history of the evolution and the line between two worlds.</summary>
    private void DrawSteady(SKCanvas canvas, Scene scene, List<Scene> playing)
    {
        DrawCharts(canvas, scene, overGenerations: true, GenerationNow(playing));
        if (scene.Shot.Views.Length == 1) return;
        using var divider = Drawing.Stroke(Look.Faint, 1.5f);
        canvas.DrawLine(Width / 2, Margin, Width / 2, Height - Margin, divider);
    }

    /// <summary>What belongs to this part alone.</summary>
    private void DrawChanging(SKCanvas canvas, Scene scene)
    {
        var (index, shot, frame, _) = scene;
        float step = shot.Step(frame), close = Closeness(scene);
        float top = DrawCharts(canvas, scene, overGenerations: false, step);
        for (int v = 0; v < shot.Views.Length; v++)
            if ((v == 0 ? shot.Script.Label : shot.Script.Beside!.Label) is { } label)
                canvas.Write(label, PanelRight(shot, v), _evolves ? 112 : 74, 26, Look.Text, SKTextAlign.Right, light: true);
        if (_panels[index].Mind is { } mind && close > 0.01f)
        {
            float right = PanelRight(shot, 0);
            using var fade = new SKPaint { Color = SKColors.White.Alpha(close) };
            canvas.SaveLayer(fade);
            mind.Draw(canvas, new SKRect(right - PanelWidth - 20, top - MindHeight - 4, right, top - 4), step);
            canvas.Restore();
        }
        DrawCaptions(canvas, scene, close);
    }

    private static float PanelRight(Shot shot, int view) => View(shot, view).Right - (view == shot.Views.Length - 1 ? Margin : Margin / 2);

    /// <summary>Draws the charts of one of the two kinds from the bottom up and returns where the stack of all charts ends.</summary>
    private float DrawCharts(SKCanvas canvas, Scene scene, bool overGenerations, float now)
    {
        var charts = _panels[scene.Index].Charts;
        float bottom = 0;
        for (int v = 0; v < charts.Length; v++)
        {
            bottom = Height - 48;
            float right = PanelRight(scene.Shot, v);
            for (int c = charts[v].Length - 1; c >= 0; c--)
            {
                var chart = charts[v][c];
                if (chart.OverGenerations == overGenerations) chart.Draw(canvas, right - PanelWidth, right, bottom, now, axis: c == charts[v].Length - 1);
                bottom -= chart.Height;
            }
        }
        return bottom;
    }

    private void DrawCaptions(SKCanvas canvas, Scene scene, float close)
    {
        var (index, shot, frame, _) = scene;
        // Captions stay out of transitions, where two would overlap.
        int first = index > 0 ? _overlap * 2 / 3 : 0, last = shot.Frames - (index < _shots.Length - 1 ? _overlap : 0);
        foreach (var caption in shot.Script.Captions)
        {
            float from = Math.Max(first, shot.FrameAt(caption.From)), to = Math.Min(last, shot.FrameAt(caption.To));
            float alpha = Math.Min(Look.Smooth((frame - from) / (CaptionFades * _fps)), Look.Smooth((to - frame) / (CaptionFades * _fps)));
            if (alpha <= 0) continue;
            var lines = Look.Wrap(caption.Text, 27, shot.Views.Length > 1 ? 430 : 352 + 780 * close, light: true);
            for (int i = 0; i < lines.Count; i++)
                canvas.Write(lines[i], Margin, Height - 56 - (lines.Count - 1 - i) * 37, 27, Look.Text.Alpha(alpha), light: true);
        }
    }

    /// <summary>Explains what can appear in the film's worlds, and nothing else.</summary>
    private List<(string, Action<SKCanvas, SKPoint>)> Legend()
    {
        var entries = new List<(string, Action<SKCanvas, SKPoint>)>();
        var worlds = _shots.SelectMany(s => s.Views).ToList();
        bool Any(Func<Recording, bool> which) => worlds.Any(which);
        void Creature(string text, SKColor color, float size = 7.5f, bool hollow = false) => entries.Add((text, (c, p) => Symbols.Triangle(c, p, 0.5f, size, color, hollow)));

        if (_script.PreyColors == PreyColors.Alertness)
        {
            Creature("calm prey", Look.Calm);
            Creature("running prey", Look.Running);
            Creature("prey that sees a predator", Look.White);
        }
        else if (Any(w => w.Recipe.Defence.Poisonous > 0))
        {
            Creature("harmless prey", Look.Prey);
            Creature("poisonous prey", Look.Poison);
        }
        else Creature("prey", Look.Prey);
        if (Any(w => w.Recipe.Hiding.Mode != HidingMode.None)) Creature("prey in hiding", Look.Prey, hollow: true);
        if (Any(w => w.Slots > w.PredatorStart)) Creature("predator", Look.Predator, 10.5f);
        if (Any(w => w.Recipe.Signals.Enabled))
            entries.Add(("alarm call", (c, p) =>
            {
                using var ring = Drawing.Stroke(Look.Prey, 1.5f);
                c.DrawCircle(p, 8, ring);
                c.DrawCircle(p, 4, ring);
            }));
        if (Any(w => w.Recipe.Attack.Confusion > 0 && w.Slots > w.PredatorStart))
            entries.Add(("bite that fails", (c, p) =>
            {
                using var spark = Drawing.Stroke(Look.White, 1.6f);
                Symbols.Spark(c, p, 4, 8, 0, spark);
            }));
        if (Any(w => w.Recipe.Attack.Bites > 1 && w.Slots > w.PredatorStart))
            entries.Add(("wound", (c, p) =>
            {
                using var wound = Drawing.Stroke(Look.Predator, 2);
                c.DrawArc(Symbols.Around(p, 8), -90, 180, false, wound);
            }));
        if (Any(w => w.Rocks.Count > 0))
            entries.Add(("rock", (c, p) =>
            {
                using var rock = Drawing.Fill(Look.Rock);
                using var rim = Drawing.Stroke(Look.RockEdge, 1.5f);
                c.DrawCircle(p, 8, rock);
                c.DrawCircle(p, 8, rim);
            }));
        if (Any(w => w.Recipe.Food.Items > 0))
            foreach (bool good in Any(w => w.Recipe.Food.Poison > 0) ? new[] { true, false } : [true])
                entries.Add((good ? "good food" : "poison", (c, p) =>
                {
                    Symbols.Item(c, new(p.X - 6, p.Y), 4.6f, true, good, 1);
                    Symbols.Item(c, new(p.X + 6, p.Y), 4.6f, false, good, 1);
                }));
        if (_panels.Any(p => p.Mind is BrainPanel { Learns: true }))
            entries.Add(("learned in this life", (c, p) =>
            {
                using var line = Drawing.Stroke(Look.Learned, 3);
                c.DrawLine(p.X - 8, p.Y, p.X + 8, p.Y, line);
            }));
        return entries;
    }

    private static int Even(float size) => (int)MathF.Round(size) & ~1; // video encoders need even dimensions
}
