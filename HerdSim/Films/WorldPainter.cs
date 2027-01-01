using HerdSim.Brains;
using HerdSim.Output;
using HerdSim.Recipes;
using HerdSim.Simulation;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>Draws one recorded world around the camera, between two steps if need be.</summary>
internal sealed class WorldPainter
{
    private const int PreyTrail = 36, PredatorTrail = 60, HeroTrail = 90;
    private const float CallLasts = 45, MealLasts = 45, KillLasts = 70, BiteLasts = 28;

    private readonly SKCanvas _canvas;
    private readonly SKRect _view;
    private readonly Recording _r;
    private readonly PreyColors _colors;
    private readonly int _hero;
    private readonly float _camX, _camY, _step, _part, _height, _scale, _body;
    private readonly int _t;
    private readonly Moment _now, _next;

    /// <param name="height">How much of the world fits from top to bottom of the view.</param>
    public WorldPainter(SKCanvas canvas, SKRect view, Recording recording, PreyColors colors, int hero, (float X, float Y) camera, float step, float height)
    {
        (_canvas, _view, _r, _colors, _hero, (_camX, _camY), _step, _height) = (canvas, view, recording, colors, hero, camera, step, height);
        _t = (int)step;
        _part = step - _t;
        (_now, _next) = (recording[_t], recording[_t + 1]);
        _scale = view.Height / height;
        // Creatures grow more slowly than the picture, so they stay readable in both wide and close shots.
        _body = 1.25f * MathF.Pow(_scale / 2.7f, 0.66f);
    }

    public void Paint()
    {
        _canvas.Save();
        _canvas.ClipRect(_view);
        Ground();
        Food();
        for (int i = 0; i < _r.Slots; i++) Trail(i);
        Calls();
        Bites();
        Meals();
        // Prey come last, or predators would cover whom they bite.
        foreach (int i in Enumerable.Range(0, _r.Slots).OrderBy(i => _r.IsPrey(i)).ThenBy(i => i == _hero)) Creature(i);
        _canvas.Restore();
    }

    /// <summary>A place on screen. Everything fades towards the far side of the world, where it would jump to the opposite edge.</summary>
    private (SKPoint Place, float Alpha) At(float x, float y)
    {
        float size = _r.Recipe.World.Size, half = size / 2;
        bool wraps = _r.Recipe.World.Edges == Edges.Wrap;
        float Away(float d) => wraps ? d - size * MathF.Floor(d / size + 0.5f) : d;
        float dx = Away(x - _camX), dy = Away(y - _camY);
        float alpha = wraps ? Math.Clamp((half - Math.Max(MathF.Abs(dx), MathF.Abs(dy))) / 14, 0, 1) : 1;
        return (new SKPoint(_view.MidX + dx * _scale, _view.MidY - dy * _scale), alpha);
    }

    private bool InView(SKPoint p, float margin = 60) => // false for the dead, who are nowhere
        p.X > _view.Left - margin && p.X < _view.Right + margin && p.Y > _view.Top - margin && p.Y < _view.Bottom + margin;

    private void Ground()
    {
        // A faint grid of dots: without it nobody could see that the camera moves.
        float size = _r.Recipe.World.Size;
        using var dot = Drawing.Fill(SKColors.White);
        for (float x = 0; x < size; x += 20)
            for (float y = 0; y < size; y += 20)
            {
                var (p, alpha) = At(x, y);
                if (!InView(p)) continue;
                dot.Color = SKColors.White.Alpha(0.27f * alpha);
                _canvas.DrawCircle(p, Math.Min(2.2f, 1.1f * MathF.Sqrt(_body)), dot);
            }
        float radius = _r.Recipe.Rocks.Radius * _scale;
        foreach (var (x, y) in _r.Rocks)
        {
            var (p, alpha) = At(x, y);
            if (!InView(p, radius)) continue;
            using var rock = Drawing.Fill(Look.Rock.Alpha(alpha));
            using var rim = Drawing.Stroke(Look.RockEdge.Alpha(alpha), 1.5f);
            _canvas.DrawCircle(p, radius, rock);
            _canvas.DrawCircle(p, radius, rim);
        }
    }

    private void Food()
    {
        for (int i = 0; i < _now.ItemX.Length; i++)
        {
            var (p, alpha) = At(_now.ItemX[i], _now.ItemY[i]);
            if (InView(p)) Symbols.Item(_canvas, p, 3.1f * _body, i < _now.ItemX.Length / 2, _now.Good[i], alpha);
        }
    }

    private void Trail(int i)
    {
        if (!_now.Alive[i]) return;
        int length = i == _hero ? HeroTrail : _r.IsPrey(i) ? PreyTrail : PredatorTrail;
        var color = Tint(i);
        using var line = Drawing.Stroke(color, (_r.IsPrey(i) ? 1.5f : 2.2f) * MathF.Sqrt(_body));
        line.StrokeCap = SKStrokeCap.Butt; // round ends would overlap and look like beads
        int stride = _height < 260 ? 1 : 2; // fine enough to look round in close shots
        SKPoint? before = null;
        for (int k = length; k >= 0; k -= stride)
        {
            if (_t - k < 0) continue;
            var (p, alpha) = k == 0 ? At(Between(_now.X[i], _next.X[i], i), Between(_now.Y[i], _next.Y[i], i)) : At(_r[_t - k].X[i], _r[_t - k].Y[i]);
            if (before is { } from && SKPoint.Distance(from, p) < 60 * _scale && InView(p)) // longer pieces would run from edge to edge
            {
                line.Color = color.Alpha((1 - k / (float)length) * 0.55f * alpha);
                _canvas.DrawLine(from, p, line);
            }
            before = p;
        }
    }

    /// <summary>Where a coordinate is between this step and the next.</summary>
    private float Between(float now, float next, int creature) => _next.Alive[creature] ? now + _r.Wrap(next - now) * _part : now;

    private void Calls()
    {
        if (!_r.Recipe.Signals.Enabled) return;
        float range = _r.Recipe.Signals.Range;
        const int pause = 9;
        for (int e = Math.Max(0, _t - (int)CallLasts) / pause * pause; e <= _t; e += pause)
            foreach (int i in _r.Prey(e))
            {
                float age = (_step - e) / CallLasts, loudness = _r[e].Loudness[i];
                var (p, alpha) = At(_r[e].X[i], _r[e].Y[i]);
                if (loudness < 0.1f || age > 1 || !InView(p, range * _scale)) continue;
                using var ring = Drawing.Stroke(Look.Prey.Alpha((1 - age) * (1 - age) * 0.5f * alpha * loudness), 1.5f);
                _canvas.DrawCircle(p, (4 + range * 0.6f * age) * _scale, ring);
            }
    }

    private void Bites()
    {
        foreach (var (step, attack) in _r.Attacks)
        {
            float age = (_step - step) / (attack.Outcome == Outcome.Kill ? KillLasts : BiteLasts);
            if (age is < 0 or > 1) continue;
            var (p, alpha) = At(attack.X, attack.Y);
            if (!InView(p, 200)) continue;
            float left = 1 - age;
            if (attack.Outcome == Outcome.Kill)
            {
                using var ring = Drawing.Stroke(Look.Predator.Alpha(left * 0.9f * alpha), 2.5f * left + 0.5f);
                _canvas.DrawCircle(p, (6 + 26 * MathF.Sqrt(age)) * _body, ring);
                using var cross = Drawing.Stroke(Look.White.Alpha(left * alpha), 2);
                float arm = 4.5f * _body;
                _canvas.DrawLine(p.X - arm, p.Y - arm, p.X + arm, p.Y + arm, cross);
                _canvas.DrawLine(p.X - arm, p.Y + arm, p.X + arm, p.Y - arm, cross);
            }
            else
            {
                bool wound = attack.Outcome == Outcome.Wound;
                bool poison = wound && attack.Prey < _r.Recipe.Defence.Poisonous;
                using var spark = Drawing.Stroke((poison ? Look.Poison : Look.White).Alpha(left * (wound ? 0.95f : 0.6f) * alpha), 1.6f);
                float from = (7 + 9 * age) * _body;
                Symbols.Spark(_canvas, p, from, from + 5 * _body * left, step, spark);
            }
        }
    }

    /// <summary>Only those of the creature we follow: rings around everybody who eats would be too much.</summary>
    private void Meals()
    {
        if (_hero < 0 || !_now.Alive[_hero]) return;
        foreach (var (step, meal) in _r.Meals)
        {
            float age = (_step - step) / MealLasts;
            if (meal.Prey != _hero || age is < 0 or > 1) continue;
            var (p, alpha) = At(_now.X[_hero], _now.Y[_hero]);
            using var ring = Drawing.Stroke((meal.Good ? Look.Food : Look.Poison).Alpha((1 - age) * alpha), 3.5f * (1 - age) + 0.5f);
            _canvas.DrawCircle(p, (11 + 24 * MathF.Sqrt(age)) * _body, ring);
        }
    }

    private SKColor Tint(int i) =>
        !_r.IsPrey(i) ? Look.Predator
        : _colors == PreyColors.Alertness ? _now.SeesPredator[i] ? Look.White : Look.Mix(Look.Calm, Look.Running, (_now.Pace[i] - 0.35f) * 2.5f)
        : _r.Recipe.Defence.Poisonous > 0 ? Look.Mix(Look.Prey, Look.Poison, _r.Look[i]) : Look.Prey;

    private void Creature(int i)
    {
        if (!_now.Alive[i]) return;
        var (p, alpha) = At(Between(_now.X[i], _next.X[i], i), Between(_now.Y[i], _next.Y[i], i));
        if (!InView(p)) return;
        float turn = _next.Alive[i] ? MathF.IEEERemainder(_next.Heading[i] - _now.Heading[i], MathF.Tau) : 0;
        float heading = _now.Heading[i] + turn * _part;
        bool prey = _r.IsPrey(i);
        float size = (prey ? 6.2f : 8.6f) * _body;
        var color = Tint(i);
        if (!prey && _now.Busy[i] > 0) color = Look.Mix(SKColors.Black, color, 0.55f);
        if (i == _hero) Spotlight(p, heading, size, alpha * Look.Smooth((400 - _height) / 180));
        Symbols.Triangle(_canvas, p, heading, size, color.Alpha(alpha), _now.Hidden[i]);
        if (!prey || _now.Health[i] > 0.95f || _r.Recipe.Attack.Bites == 1) return;
        using var wound = Drawing.Stroke(Look.Predator.Alpha(0.9f * alpha), 1.8f * MathF.Sqrt(_body));
        _canvas.DrawArc(Symbols.Around(p, size * 1.5f), -90, 360 * (1 - _now.Health[i]), false, wound);
    }

    /// <summary>A thin ring marks the creature we follow. Arcs on it show what it senses in each direction.</summary>
    private void Spotlight(SKPoint p, float heading, float size, float alpha)
    {
        if (alpha < 0.01f) return;
        float radius = size * 2.5f;
        using (var ring = Drawing.Stroke(Look.White.Alpha(0.28f * alpha), 1.3f))
            _canvas.DrawCircle(p, radius, ring);
        bool prey = _r.IsPrey(_hero);
        Arcs(Senses.Neighbour, radius + 5, prey ? Look.Prey : Look.Predator);
        Arcs(prey ? Senses.Threat : Senses.Target, radius + 10, prey ? Look.Predator : Look.Prey);
        if (!prey && _r.Recipe.Defence.Poisonous > 0) Arcs(Senses.OtherTarget, radius + 10, Look.Prey);

        void Arcs(int eye, float distance, SKColor color)
        {
            var lately = Enumerable.Range(Math.Max(0, _t - 5), Math.Min(_t, 5) + 1).Select(t => _r[t].Thought).OfType<Thought>().ToList(); // single steps would flicker
            for (int k = 0; k < Senses.Sectors && lately.Count > 0; k++)
            {
                float closeness = lately.Average(m => m.Senses[eye + k]);
                if (closeness < 0.03f) continue;
                float middle = (22.5f + 45 * (k % 4)) * (k < 4 ? 1 : -1); // degrees to the left of straight ahead
                using var arc = Drawing.Stroke(color.Alpha(alpha * MathF.Min(1, 0.25f + closeness)), 3.2f);
                arc.StrokeCap = SKStrokeCap.Butt;
                _canvas.DrawArc(Symbols.Around(p, distance), -(heading * 180 / MathF.PI + middle) - 20, 40, false, arc);
            }
        }
    }
}

/// <summary>Shapes that appear both in the world and in the legend.</summary>
internal static class Symbols
{
    public static SKRect Around(SKPoint p, float radius) => new(p.X - radius, p.Y - radius, p.X + radius, p.Y + radius);

    public static void Triangle(SKCanvas canvas, SKPoint at, float heading, float size, SKColor color, bool hollow = false)
    {
        SKPoint Corner(float angle, float length) => new(at.X + MathF.Cos(heading + angle) * length, at.Y - MathF.Sin(heading + angle) * length);
        using var builder = new SKPathBuilder();
        builder.MoveTo(Corner(0, size * 1.45f));
        builder.LineTo(Corner(2.5f, size));
        builder.LineTo(Corner(-2.5f, size));
        builder.Close();
        using var path = builder.Detach();
        float alpha = color.Alpha / 255f;
        if (hollow)
        {
            using var outline = Drawing.Stroke(color.Alpha(0.75f * alpha), 1.7f);
            canvas.DrawPath(path, outline);
            return;
        }
        using var rim = Drawing.Stroke(SKColors.Black.Alpha(alpha), 2.4f); // keeps creatures apart that touch
        using var fill = Drawing.Fill(color);
        canvas.DrawPath(path, rim);
        canvas.DrawPath(path, fill);
    }

    /// <summary>The two kinds of food differ in shape; the colour says whether a kind is good right now.</summary>
    public static void Item(SKCanvas canvas, SKPoint p, float size, bool first, bool good, float alpha)
    {
        using var paint = Drawing.Fill((good ? Look.Food : Look.Poison).Alpha(alpha * 0.95f));
        if (first)
        {
            canvas.DrawCircle(p, size, paint);
            return;
        }
        canvas.Save();
        canvas.Translate(p.X, p.Y);
        canvas.RotateDegrees(45);
        canvas.DrawRect(Around(default, size * 0.85f), paint);
        canvas.Restore();
    }

    public static void Spark(SKCanvas canvas, SKPoint p, float from, float to, float turn, SKPaint paint)
    {
        for (int k = 0; k < 6; k++)
        {
            var (sin, cos) = MathF.SinCos(k * MathF.PI / 3 + turn);
            canvas.DrawLine(p.X + cos * from, p.Y + sin * from, p.X + cos * to, p.Y + sin * to, paint);
        }
    }
}
