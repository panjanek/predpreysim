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
    private const float CaptionFades = 0.5f, CardFades = 1.2f;
    private const int LettersPerSecond = 18;

    private sealed record Panels(ChartPanel[][] Charts, IMindPanel? Mind);

    /// <param name="Evolves">Whether the parts show different generations, which the film then names.</param>
    /// <param name="Pairs">Whether all parts show two worlds. They need the whole width, so title and legend go above them.</param>
    private sealed record Chapter(ChapterScript Script, bool Evolves, bool Pairs, List<(string Text, Action<SKCanvas, SKPoint> Symbol)> Legend);

    /// <summary>A shot on screen: its tick, and its share of the picture, below 1 while it dissolves into another one.</summary>
    private readonly record struct Scene(int Index, Shot Shot, Chapter Chapter, float Tick, float Share)
    {
        /// <summary>For texts. Two different texts on top of each other cannot be read, so the old ones go before the new ones come.</summary>
        public float Turn => Look.Smooth(2 * Share - 1);
    }

    private readonly FilmScript _script;
    private readonly int _fps, _overlap, _ticks;
    private readonly Shot[] _shots;
    private readonly Chapter[] _chapters; // of each shot
    private readonly Panels[] _panels;
    private readonly int[] _start;

    public int Frames { get; }
    public float Seconds => (float)Frames / _fps;
    public MusicScript? Music => _script.Music;

    /// <summary>When each chapter begins.</summary>
    public IEnumerable<(float Second, string Title)> Contents =>
        Enumerable.Range(0, _shots.Length).Where(k => k == 0 || _chapters[k] != _chapters[k - 1]).Select(k => ((_start[k] + (k == 0 ? 0 : _overlap / 2f)) / Shot.Rate, _chapters[k].Script.Title));

    public Film(FilmScript script, int fps)
    {
        (_script, _fps) = (script, fps);
        PartScript[] parts = [.. script.Chapters.SelectMany(c => c.Parts)];
        _shots = new Shot[parts.Length];
        _panels = new Panels[parts.Length];
        _start = new int[parts.Length];
        _overlap = parts.Length > 1 ? (int)MathF.Round(script.Transition * Shot.Rate) : 0;
        var slots = script.Music is { } music ? Slots(parts, music) : null;
        for (int k = 0; k < parts.Length; k++)
            try
            {
                var (shot, part) = (new Shot(parts[k], slots?[k]), parts[k]);
                _shots[k] = shot;
                _panels[k] = new Panels([.. shot.Views.Select(v => part.Charts.Select(c => new ChartPanel(c, shot, v)).ToArray())],
                    part.Brain && shot.Views.Length == 1 ? IMindPanel.For(shot.Views[0]) : null);
            }
            catch (UserError e) { throw new UserError($"{Place(script, parts[k])}: {e.Message}"); }

        if (_shots.Any(s => s.Ticks < 2 * _overlap + 2)) throw new UserError("Every part must be longer than two transitions.");
        for (int k = 1; k < _start.Length; k++) _start[k] = _start[k - 1] + _shots[k - 1].Ticks - _overlap;
        _ticks = _start[^1] + _shots[^1].Ticks;
        Frames = (int)Math.Round((double)_ticks * fps / Shot.Rate);
        _chapters = [.. script.Chapters.SelectMany(c => Enumerable.Repeat(Describe(c), c.Parts.Count))];
    }

    private static string Place(FilmScript script, PartScript part)
    {
        int c = script.Chapters.FindIndex(c => c.Parts.Contains(part));
        string place = $"part {script.Chapters[c].Parts.IndexOf(part) + 1}";
        return script.Chapters.Count > 1 ? $"chapter {c + 1}, {place}" : place;
    }

    /// <summary>Puts the middle of every transition on a bar line. Each is rounded on its own, so the film never drifts away from the music.</summary>
    private Slot[] Slots(PartScript[] parts, MusicScript music)
    {
        var slots = new Slot[parts.Length];
        double bar = music.Bar * Shot.Rate, begin = music.Start * Shot.Rate;
        int start = 0;
        for (int k = 0; k < parts.Length; k++)
        {
            double end = begin + parts[k].Bars * bar;
            int next = (int)Math.Round(end - (k < parts.Length - 1 ? _overlap / 2.0 : 0)), ticks = next - start + (k < parts.Length - 1 ? _overlap : 0);
            if (ticks < 2 * _overlap + 2) throw new UserError("Every part must be longer than two transitions.");
            slots[k] = new Slot(ticks, begin - start, bar);
            (start, begin) = (next, end);
        }
        return slots;
    }

    private Chapter Describe(ChapterScript script)
    {
        var own = _shots.Where(s => script.Parts.Contains(s.Script)).ToList();
        return new Chapter(script, own.Select(s => s.Script.Run).Distinct().Count() == 1 && own.Select(s => s.Generation).Distinct().Count() > 1, own.All(s => s.Views.Length > 1), Legend(script, own));
    }

    /// <summary>What a viewer may stumble over: captions that are gone before most people can have read them, and parts far from their written speed.</summary>
    public IEnumerable<string> Warnings()
    {
        foreach (var shot in _shots)
        {
            foreach (var caption in shot.Script.Captions)
            {
                float seconds = (float)(shot.TickAt(caption.To) - shot.TickAt(caption.From)) / Shot.Rate;
                if (caption.Text.Length > LettersPerSecond * seconds)
                    yield return $"\"{caption.Text}\" is shown for {seconds:0.0} s; reading it takes about {caption.Text.Length / (float)LettersPerSecond:0.0} s.";
            }
            if (shot.Stretches.Any(s => s is > 1.5f or < 1 / 1.5f))
                yield return $"The part from step {shot.Script.From} of world {shot.Script.World} plays {string.Join(", then ", shot.Stretches.Select(s => $"{s:0.00}"))} times as fast as written.";
        }
    }

    private List<Scene> Playing(float tick)
    {
        var playing = new List<Scene>();
        for (int k = 0; k < _shots.Length; k++)
        {
            float own = tick - _start[k], left = _shots[k].Ticks - own;
            if (own < 0 || left <= 0) continue;
            float share = 1;
            if (k > 0 && own < _overlap) share = Look.Smooth((own + 1f) / (_overlap + 1));
            else if (k < _shots.Length - 1 && left <= _overlap) share = 1 - Look.Smooth((_overlap - left + 1f) / (_overlap + 1));
            playing.Add(new Scene(k, _shots[k], _chapters[k], own, share));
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
        float tick = (float)frame * Shot.Rate / _fps;
        var playing = Playing(tick);
        foreach (var scene in playing) DrawWorlds(canvas, scene, playing);
        DrawShades(canvas, playing);
        float card = playing.Max(Card);
        Layer(canvas, 1 - card, () =>
        {
            bool turning = playing.Count > 1 && playing[0].Chapter != playing[1].Chapter;
            if (!turning) DrawHeading(canvas, playing);
            foreach (var scene in playing)
            {
                if (turning) Layer(canvas, scene.Turn, () => DrawHeading(canvas, [scene]));
                Layer(canvas, turning ? scene.Turn : scene.Share, () => DrawSteady(canvas, scene, playing));
                Layer(canvas, scene.Turn, () => DrawChanging(canvas, scene));
            }
        });
        if (card > 0) foreach (var scene in playing) DrawCards(canvas, scene);

        float curtain = _script.Curtain > 0 ? 1 - Look.Smooth(Math.Min(tick, _ticks - tick) / Shot.Rate / _script.Curtain) : 0;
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
        var (x, y) = scene.Shot.Camera(view, scene.Tick);
        float height = scene.Shot.Height(scene.Tick);
        if (playing.Count != 2) return (x, y, height);
        var other = playing[0].Index == scene.Index ? playing[1] : playing[0];
        var (here, there) = (scene.Shot.Views[view].Recipe.World, other.Shot.Views[0].Recipe.World);
        if (scene.Shot.Views.Length != other.Shot.Views.Length || here.Size != there.Size || here.Edges != there.Edges) return (x, y, height);
        var (otherX, otherY) = other.Shot.Camera(view, other.Tick);
        // Around a wrapping world there are two ways between two places. The start of the transition decides which one to take, or the camera could turn back half-way.
        var (startX, startY) = Start(scene, other, view);
        var (otherStartX, otherStartY) = Start(other, scene, view);
        float Around(float from, float to) => here.Edges == Edges.Wrap ? here.Size * MathF.Round((to - from) / here.Size) : 0;
        return (x + (otherX - x - Around(startX, otherStartX)) * other.Share, y + (otherY - y - Around(startY, otherStartY)) * other.Share,
            height * MathF.Pow(other.Shot.Height(other.Tick) / height, other.Share));

        (float X, float Y) Start(Scene of, Scene with, int v) => of.Shot.Camera(v, of.Index < with.Index ? of.Shot.Ticks - _overlap : 0);
    }

    private void DrawWorlds(SKCanvas canvas, Scene scene, List<Scene> playing)
    {
        var (_, shot, chapter, tick, share) = scene;
        using var recorder = new SKPictureRecorder();
        var world = recorder.BeginRecording(new SKRect(0, 0, Width, Height));
        for (int v = 0; v < shot.Views.Length; v++)
        {
            var (x, y, height) = Camera(scene, v, playing);
            new WorldPainter(world, View(shot, v), shot.Views[v], chapter.Script.PreyColors, shot.Hero, (x, y), shot.Step(tick), height).Paint();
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
    private static float Closeness(Scene scene) => scene.Shot.Views.Length > 1 ? 0 : Look.Smooth((330 - scene.Shot.Height(scene.Tick)) / 80);

    private static float Mix(List<Scene> playing, Func<Scene, float> value) => playing.Sum(s => s.Share * value(s));

    /// <summary>Calm ground for texts in close shots, and for cards.</summary>
    private static void DrawShades(SKCanvas canvas, List<Scene> playing)
    {
        using (var dim = Drawing.Fill(SKColors.Black.Alpha(0.6f * playing.Max(Card)))) canvas.DrawRect(0, 0, Width, Height, dim);
        float close = Mix(playing, Closeness);
        if (close > 0.01f)
        {
            Shade(canvas, new SKRect(0, Height - 300, Width, Height), SKShader.CreateLinearGradient(new(0, Height - 300), new(0, Height), [SKColors.Black.Alpha(0), SKColors.Black.Alpha(0.78f * close)], SKShaderTileMode.Clamp));
            Shade(canvas, new SKRect(0, 0, Width, 190), SKShader.CreateLinearGradient(new(0, 0), new(0, 190), [SKColors.Black.Alpha(0.7f * close), SKColors.Black.Alpha(0)], SKShaderTileMode.Clamp));
            float edge = Width - PanelWidth - 230;
            Shade(canvas, new SKRect(edge, 0, Width, Height), SKShader.CreateLinearGradient(new(edge, 0), new(edge + 250, 0), [SKColors.Black.Alpha(0), SKColors.Black.Alpha(0.95f * close)], SKShaderTileMode.Clamp));
            Shade(canvas, new SKRect(0, 0, 800, 800), SKShader.CreateRadialGradient(new(0, 0), 760, [SKColors.Black.Alpha(0.92f * close), SKColors.Black.Alpha(0.8f * close), SKColors.Black.Alpha(0)], [0, 0.55f, 1], SKShaderTileMode.Clamp));
        }
    }

    /// <summary>What stays in place for a whole chapter: title, legend and the generation.</summary>
    private static void DrawHeading(SKCanvas canvas, List<Scene> playing)
    {
        var (script, evolves, pairs, legend) = playing[0].Chapter;
        if (script.Title.Length == 0) return;
        canvas.Write(script.Title, Margin, 74, 38, Look.Text, light: true);
        float y = 108;
        if (script.Subtitle.Length > 0)
            foreach (string line in Look.Wrap(script.Subtitle, 19, pairs ? Width / 2 - 2 * Margin : 340))
            {
                canvas.Write(line, Margin, y, 19, Look.Quiet);
                y += 27;
            }
        float x = Margin;
        y += pairs ? 6 : 14;
        foreach (var (text, symbol) in legend)
        {
            symbol(canvas, new SKPoint(x + 9, y - 6));
            canvas.Write(text, x + 30, y, 18, Look.Quiet);
            if (pairs) x += 58 + Look.Width(text, 18);
            else y += 28;
        }
        if (evolves) canvas.Write($"generation {GenerationNow(playing[0].Chapter, playing):0}", Width - Margin, 74, 30, Look.Text, SKTextAlign.Right, light: true);
    }

    private static void Shade(SKCanvas canvas, SKRect area, SKShader shader)
    {
        using (shader)
        using (var paint = new SKPaint { Shader = shader })
            canvas.DrawRect(area, paint);
    }

    /// <summary>Between two parts the counter runs from one generation to the next.</summary>
    private static float GenerationNow(Chapter chapter, List<Scene> playing)
    {
        var own = playing.Where(s => s.Chapter == chapter).ToList();
        return Mix(own, s => s.Shot.Generation) / own.Sum(s => s.Share);
    }

    /// <summary>What looks the same in neighbouring parts: the history of the evolution and the line between two worlds.</summary>
    private void DrawSteady(SKCanvas canvas, Scene scene, List<Scene> playing)
    {
        DrawCharts(canvas, scene, overGenerations: true, GenerationNow(scene.Chapter, playing));
        if (scene.Shot.Views.Length == 1) return;
        using var divider = Drawing.Stroke(Look.Faint, 1.5f);
        canvas.DrawLine(Width / 2, Margin, Width / 2, Height - Margin, divider);
    }

    /// <summary>What belongs to this part alone.</summary>
    private void DrawChanging(SKCanvas canvas, Scene scene)
    {
        var (index, shot, chapter, tick, _) = scene;
        float step = shot.Step(tick), close = Closeness(scene);
        float top = DrawCharts(canvas, scene, overGenerations: false, step);
        for (int v = 0; v < shot.Views.Length; v++)
            if ((v == 0 ? shot.Script.Label : shot.Script.Beside!.Label) is { } label)
                canvas.Write(label, PanelRight(shot, v), chapter.Evolves ? 112 : 74, 26, Look.Text, SKTextAlign.Right, light: true);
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
        var (index, shot, _, tick, _) = scene;
        // Captions stay out of transitions, where two would overlap.
        int first = index > 0 ? _overlap * 2 / 3 : 0, last = shot.Ticks - (index < _shots.Length - 1 ? _overlap : 0);
        foreach (var caption in shot.Script.Captions)
        {
            float alpha = Visible(tick, Math.Max(first, shot.TickAt(caption.From)), Math.Min(last, shot.TickAt(caption.To)), CaptionFades);
            if (alpha <= 0) continue;
            var lines = Look.Wrap(caption.Text, 27, shot.Views.Length > 1 ? 430 : 352 + 780 * close, light: true);
            for (int i = 0; i < lines.Count; i++)
                canvas.Write(lines[i], Margin, Height - 56 - (lines.Count - 1 - i) * 37, 27, Look.Text.Alpha(alpha), light: true);
        }
    }

    /// <summary>From 0 to 1, for something that appears and disappears within some seconds.</summary>
    private static float Visible(float tick, float from, float to, float seconds) => Math.Min(Look.Smooth((tick - from) / (seconds * Shot.Rate)), Look.Smooth((to - tick) / (seconds * Shot.Rate)));

    private static float CardStrength(Scene scene, CardScript card) => Visible(scene.Tick, scene.Shot.TickAt(card.From), scene.Shot.TickAt(card.To), CardFades);

    /// <summary>How much room a card takes at this moment, from 0 to 1.</summary>
    private static float Card(Scene scene) => scene.Share * scene.Shot.Script.Cards.Select(c => CardStrength(scene, c)).DefaultIfEmpty(0).Max();

    private static void DrawCards(SKCanvas canvas, Scene scene)
    {
        foreach (var card in scene.Shot.Script.Cards)
        {
            float alpha = CardStrength(scene, card) * scene.Turn, y = Height / 2 - 30;
            if (alpha <= 0) continue;
            canvas.Write(card.Title, Width / 2, y, 84, Look.Text.Alpha(alpha), SKTextAlign.Center, light: true);
            foreach (string line in Look.Wrap(card.Text, 32, 1000, light: true))
                canvas.Write(line, Width / 2, (y += 46) + 24, 32, Look.Soft.Alpha(alpha), SKTextAlign.Center, light: true);
            canvas.Write(card.Credits, Width / 2, Height - 56, 22, Look.Quiet.Alpha(alpha), SKTextAlign.Center);
        }
    }

    /// <summary>Explains what can appear in the worlds of a chapter, and nothing else.</summary>
    private List<(string, Action<SKCanvas, SKPoint>)> Legend(ChapterScript script, List<Shot> shots)
    {
        var entries = new List<(string, Action<SKCanvas, SKPoint>)>();
        var worlds = shots.SelectMany(s => s.Views).ToList();
        bool Any(Func<Recording, bool> which) => worlds.Any(which);
        void Creature(string text, SKColor color, float size = 7.5f, bool hollow = false) => entries.Add((text, (c, p) => Symbols.Triangle(c, p, 0.5f, size, color, hollow)));

        if (script.PreyColors == PreyColors.Alertness)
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
        if (shots.Any(s => _panels[Array.IndexOf(_shots, s)].Mind is BrainPanel { Learns: true }))
            entries.Add(("learned in this life", (c, p) =>
            {
                using var line = Drawing.Stroke(Look.Learned, 3);
                c.DrawLine(p.X - 8, p.Y, p.X + 8, p.Y, line);
            }));
        return entries;
    }

    private static int Even(float size) => (int)MathF.Round(size) & ~1; // video encoders need even dimensions
}
