using HerdSim.Brains;
using HerdSim.Output;
using HerdSim.Recipes;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>Shows the mind of the creature a film follows, with what goes through it right now.</summary>
internal interface IMindPanel
{
    void Draw(SKCanvas canvas, SKRect box, float step);

    /// <summary>The panel that fits the creature's brain. None for scripted creatures.</summary>
    static IMindPanel? For(Recording recording)
    {
        int hero = recording.Followed;
        if (hero < 0 || recording.Genomes[hero] is null) return null;
        var species = recording.IsPrey(hero) ? recording.Recipe.Prey : recording.Recipe.Predator;
        return species.Brain == BrainKind.Rules ? new RulePanel(recording) : new BrainPanel(recording);
    }
}

/// <summary>A neural network: senses on the left, hidden neurons, actions on the right. Bright lines carry much, yellow ones changed during this life.</summary>
internal sealed class BrainPanel : IMindPanel
{
    /// <summary>Single steps would flicker, so the panel shows the average of this many.</summary>
    private const int Span = 6;
    /// <summary>More lines than these would hide each other.</summary>
    private const int MostWiresIn = 70, MostLessons = 14;
    private const float RingHeight = 47, RowHeight = 21, RingRadius = 17;

    private sealed record Group(string Name, SKColor Color, int[] Senses, bool Ring);

    private readonly Recording _r;
    private readonly float[] _genome;
    private readonly NeuralBrain _brain;
    private readonly int _hidden;
    private readonly bool _symmetric, _calls;

    public bool Learns { get; }
    /// <summary>The largest change that learning made in this life.</summary>
    private readonly float _mostLearned;
    private readonly List<Group> _groups = [];
    private readonly int[] _mirror;
    private readonly float[] _sign;

    public BrainPanel(Recording recording)
    {
        (_r, _genome) = (recording, recording.Genomes[recording.Followed]!);
        bool prey = _r.IsPrey(_r.Followed);
        var recipe = _r.Recipe;
        var self = prey ? recipe.Prey : recipe.Predator;
        int inputs = prey ? Senses.ForPrey(recipe) : Senses.ForPredators(recipe);
        (_hidden, _symmetric) = (self.HiddenNeurons, self.Symmetric);
        Learns = self.Learns;
        _brain = new NeuralBrain(_hidden, inputs, _symmetric, Learns);
        _calls = prey && recipe.Signals.Enabled && recipe.Signals.Voluntary;
        _mostLearned = Enumerable.Range(0, _r.Steps).Select(t => _r[t].Thought).OfType<Thought>().SelectMany(m => m.Learned.Take(2 * _hidden)).Select(MathF.Abs).Append(1e-3f).Max();

        (_mirror, _sign) = MirrorImage();

        bool poison = prey ? recipe.Food.Poison > 0 : recipe.Defence.Poisonous > 0;
        if (prey)
        {
            if (recipe.Food.Items > 0) Ring(poison ? "food A" : "food", Look.Text, Senses.Target);
            if (poison) Ring("food B", Look.Text, Senses.OtherTarget);
            Ring("danger", Look.Predator, Senses.Threat);
            Ring("others", Look.Prey, Senses.Neighbour);
            if (self.SeesNeighbourMotion) Ring("their pace", Look.Prey, Senses.Motion);
        }
        else
        {
            Ring(poison ? "prey, look A" : "prey", poison ? Look.Text : Look.Prey, Senses.Target);
            if (poison) Ring("prey, look B", Look.Text, Senses.OtherTarget);
            Ring("crowding", Look.Prey, Senses.Threat);
            if (self.Count > 1) Ring("pack", Look.Predator, Senses.Neighbour);
        }
        if (recipe.Rocks.Count > 0) Ring("rocks", Look.Quiet, Senses.Refuge);
        else if (prey && recipe.Hiding.Mode == HidingMode.Refuges) Ring("refuges", Look.Quiet, Senses.Refuge);
        if (prey && recipe.Signals.Enabled) Row("hearing", Look.Prey, Senses.Hearing, 3);
        if (self.TracksMotion) Row(prey ? "nearest enemy" : "nearest prey", prey ? Look.Predator : Look.Prey, Senses.Focus, 6);
        if (poison) _groups.Add(new Group("taste", Look.Learned, [Senses.Taste, Senses.OtherTaste], false));
        if (self.SprintSteps > 0) Row("stamina", Look.Text, Senses.Stamina, 1);
        if (prey && recipe.Hunger.PreyLasts > 0) Row("fullness", Look.Text, Senses.Energy, 1);
        Row("memory", Look.Quiet, Senses.Memory, 2);

        void Ring(string name, SKColor color, int eye) => _groups.Add(new Group(name, color, [.. Enumerable.Range(eye, Senses.Sectors)], true));
        void Row(string name, SKColor color, int first, int count) => _groups.Add(new Group(name, color, [.. Enumerable.Range(first, count)], false));
    }

    /// <summary>For every sense the one that takes its place in the mirror image, and with which sign. Asks the simulator, so that drawings cannot disagree with it.</summary>
    internal static (int[] Mirror, float[] Sign) MirrorImage()
    {
        var (mirror, sign) = (new int[Senses.Count], new float[Senses.Count]);
        var probe = new float[Senses.Count];
        var image = new float[Senses.Count];
        for (int i = 0; i < Senses.Count; i++)
        {
            Array.Clear(probe);
            probe[i] = 1;
            Senses.Mirror(probe, image);
            int to = Array.FindIndex(image, v => v != 0);
            (mirror[to], sign[to]) = (i, image[to]);
        }
        return (mirror, sign);
    }

    public void Draw(SKCanvas canvas, SKRect box, float step)
    {
        if (Lately((int)step) is not var (senses, layer, actions, learned)) return;
        float top = box.MidY, right = box.Right - 78;
        SKPoint turn = new(right, top - 78), speed = new(right, top - 6), fast = new(right, top + 62), slow = new(right, top + 82), call = new(right, top + 110);
        float gap = Math.Min(20, (box.Height - 24) / _hidden);
        SKPoint Neuron(int n) => new(box.Left + 232 + (_symmetric ? n < _hidden ? -11 : 11 : 0), top + (n % _hidden - (_hidden - 1) / 2f) * gap + (n < _hidden ? 0 : gap / 2));
        int neurons = _symmetric ? 2 * _hidden : _hidden;

        var wires = new List<(float Flow, SKPoint From, SKPoint To)>();
        foreach (var (sense, place) in DrawSenses(canvas, box, senses))
            for (int n = 0; n < neurons; n++)
            {
                // The mirrored half receives what this sense contributes to the mirror image.
                float weight = n < _hidden ? _brain.WeightIn(_genome, sense, n) : _brain.WeightIn(_genome, _mirror[sense], n - _hidden) * _sign[sense];
                wires.Add((MathF.Abs(weight * senses[sense]), place, Neuron(n)));
            }
        foreach (var (flow, from, to) in wires.Where(w => w.Flow > 0.04f).OrderByDescending(w => w.Flow).Take(MostWiresIn))
            Wire(canvas, from, to, Look.White.Alpha(MathF.Min(0.55f, flow * 0.45f)), 1);

        var lessons = new List<(float Change, SKPoint From, SKPoint To)>();
        foreach (var (action, place) in new[] { (Actions.Turn, turn), (Actions.Throttle, speed), (Actions.FastMemory, fast), (Actions.SlowMemory, slow), (Actions.Signal, call) })
            for (int n = 0; n < neurons && (action != Actions.Signal || _calls); n++)
            {
                float flow = MathF.Abs(_brain.WeightOut(_genome, n % _hidden, action) * layer[n]), change = MathF.Abs(_brain.Learned(learned, n % _hidden, action)) / _mostLearned;
                if (flow > 0.05f) Wire(canvas, Neuron(n), place, Look.White.Alpha(MathF.Min(0.45f, flow * 0.28f)), 1);
                if (change > 0.12f) lessons.Add((change, Neuron(n), place));
            }
        foreach (var (change, from, to) in lessons.OrderByDescending(l => l.Change).Take(MostLessons))
            Wire(canvas, from, to, Look.Learned.Alpha(0.2f + 0.7f * change), 0.8f + 1.8f * change);

        for (int n = 0; n < neurons; n++)
        {
            Blot(canvas, Neuron(n), 6);
            using var dot = layer[n] >= 0 ? Drawing.Fill(Look.Mix(Look.Faint, Look.White, layer[n])) : Drawing.Stroke(Look.Mix(Look.Faint, Look.White, -layer[n]), 1.6f);
            canvas.DrawCircle(Neuron(n), layer[n] >= 0 ? 4.4f : 3.6f, dot);
        }

        Dials.Turn(canvas, turn, actions[Actions.Turn]);
        Dials.Level(canvas, speed, (actions[Actions.Throttle] + 1) / 2, "speed");
        foreach (var (place, value) in new[] { (fast, actions[Actions.FastMemory]), (slow, actions[Actions.SlowMemory]) })
        {
            Blot(canvas, place, 5);
            using var dot = Drawing.Fill(Look.Mix(Look.Faint, Look.White, MathF.Abs(value)));
            canvas.DrawCircle(place, 4.4f, dot);
        }
        canvas.Write("memory", fast.X + 26, fast.Y + 15, 15, Look.Quiet);
        if (_calls) Dials.Lamp(canvas, call, actions[Actions.Signal] > _r.Recipe.Signals.Threshold, "call");
    }

    /// <summary>An eye is a small compass with straight ahead at the top, other senses are rows of dots.</summary>
    private List<(int Sense, SKPoint Place)> DrawSenses(SKCanvas canvas, SKRect box, float[] senses)
    {
        var places = new List<(int, SKPoint)>();
        float heights = _groups.Sum(g => g.Ring ? RingHeight : RowHeight), scale = Math.Min(1.15f, (box.Height - 6) / heights);
        float x = box.Left + 124, y = box.MidY - heights * scale / 2, radius = RingRadius * scale;
        foreach (var group in _groups)
        {
            float height = (group.Ring ? RingHeight : RowHeight) * scale, middle = y + height / 2;
            y += height;
            canvas.Write(group.Name, x - 30, middle + 5, 15, Look.Quiet, SKTextAlign.Right);
            if (group.Ring)
            {
                using var circle = Drawing.Stroke(Look.Faint, 1);
                canvas.DrawCircle(x, middle, radius, circle);
            }
            int count = group.Senses.Length;
            for (int k = 0; k < count; k++)
            {
                var (sin, cos) = MathF.SinCos((22.5f + 45 * (k % 4)) * MathF.PI / 180);
                var place = group.Ring ? new SKPoint(x + (k < 4 ? -sin : sin) * radius, middle - cos * radius) : new SKPoint(x + (count == 1 ? 0 : k * 30f / (count - 1) - 15), middle);
                float strength = MathF.Abs(senses[group.Senses[k]]);
                using var dot = Drawing.Fill(Look.Mix(Look.Faint, group.Color, MathF.Sqrt(strength) * 1.2f));
                canvas.DrawCircle(place, 2.2f + 2.2f * Math.Min(1, strength), dot);
                places.Add((group.Senses[k], place));
            }
        }
        return places;
    }

    private (float[] Senses, float[] Layer, float[] Actions, float[] Learned)? Lately(int t)
    {
        var thoughts = Enumerable.Range(Math.Max(0, t - Span + 1), Math.Min(t + 1, Span)).Select(k => _r[k].Thought).OfType<Thought>().ToList();
        if (thoughts.Count == 0) return null;
        float[] Average(Func<Thought, float[]> part) => [.. thoughts.Select(part).Aggregate((a, b) => [.. a.Zip(b, (x, y) => x + y)]).Select(v => v / thoughts.Count)];
        return (Average(m => m.Senses), Average(Layer), Average(m => m.Actions), thoughts[^1].Learned);
    }

    private float[] Layer(Thought thought)
    {
        var layer = new float[2 * _hidden];
        _brain.Watch(_genome, thought.Senses, layer);
        return layer;
    }

    /// <summary>A black ground, so that lines seem to end at the edge of a symbol.</summary>
    private static void Blot(SKCanvas canvas, SKPoint p, float radius)
    {
        using var black = Drawing.Fill(SKColors.Black);
        canvas.DrawCircle(p, radius, black);
    }

    private static void Wire(SKCanvas canvas, SKPoint a, SKPoint b, SKColor color, float width)
    {
        using var builder = new SKPathBuilder();
        float half = (b.X - a.X) / 2;
        builder.MoveTo(a);
        builder.CubicTo(a.X + half, a.Y, b.X - half, b.Y, b.X, b.Y);
        using var path = builder.Detach();
        using var paint = Drawing.Stroke(color, width);
        canvas.DrawPath(path, paint);
    }
}

/// <summary>A rule brain: how much each sense speeds its owner up or slows it down, and makes it call or keeps it silent.</summary>
internal sealed class RulePanel : IMindPanel
{
    private const int Span = 6;
    private const float Row = 25, FullBar = 62;

    private readonly Recording _r;
    private readonly RuleBrain _brain;
    private readonly float[] _genome;
    private readonly bool _calls;
    private readonly HashSet<string> _absent = [];

    public RulePanel(Recording recording)
    {
        (_r, _genome) = (recording, recording.Genomes[recording.Followed]!);
        bool prey = _r.IsPrey(_r.Followed);
        var recipe = _r.Recipe;
        _brain = new RuleBrain((prey ? Senses.ForPrey(recipe) : Senses.ForPredators(recipe)) > Senses.BasicCount);
        _calls = prey && recipe.Signals.Enabled && recipe.Signals.Voluntary;
        if (prey && recipe.Food.Items == 0) _absent.Add("food");
        if (!prey || !recipe.Signals.Enabled) _absent.Add("calls heard");
        if ((prey ? recipe.Prey : recipe.Predator).SprintSteps == 0) _absent.Add("stamina");
    }

    public void Draw(SKCanvas canvas, SKRect box, float step)
    {
        var thoughts = Enumerable.Range(Math.Max(0, (int)step - Span + 1), Math.Min((int)step + 1, Span)).Select(t => _r[t].Thought).OfType<Thought>().ToList();
        if (thoughts.Count == 0) return;
        var rules = thoughts.Select(m => _brain.Explain(_genome, m.Senses)).ToList();
        (string Sense, float Speed, float Call)[] average = [.. Enumerable.Range(0, rules[0].Length)
            .Select(k => (rules[0][k].Sense, rules.Average(r => r[k].Speed), rules.Average(r => r[k].Call))).Where(r => !_absent.Contains(r.Sense))];

        float height = (average.Length * Row + 34) * (_calls ? 2 : 1), y = box.MidY - height / 2;
        float speed = (thoughts.Average(m => m.Actions[Actions.Throttle]) + 1) / 2;
        y = Section("slower", "faster", [.. average.Select(r => (r.Sense, r.Speed))], p => Dials.Level(canvas, p, speed, "speed"), y);
        if (_calls) Section("silent", "call", [.. average.Where(r => r.Sense != "food").Select(r => (r.Sense, r.Call))],
            p => Dials.Lamp(canvas, p, thoughts.Average(m => m.Actions[Actions.Signal]) > _r.Recipe.Signals.Threshold, "call"), y);

        float Section(string less, string more, (string Sense, float Push)[] rows, Action<SKPoint> dial, float from)
        {
            float zero = box.Left + 200;
            canvas.Write(less, zero - 8, from + 12, 13, Look.Quiet, SKTextAlign.Right);
            canvas.Write(more, zero + 8, from + 12, 13, Look.Quiet);
            float first = from + 20, last = first + rows.Length * Row;
            using (var axis = Drawing.Stroke(Look.Faint, 1.2f)) canvas.DrawLine(zero, from + 2, zero, last, axis);
            for (int k = 0; k < rows.Length; k++)
            {
                var (sense, push) = rows[k];
                float middle = first + (k + 0.5f) * Row, end = zero + Math.Clamp(push / 3, -1, 1) * FullBar;
                var color = sense switch { "danger" or "nearest" => Look.Predator, "habit" or "stamina" => Look.Quiet, _ => Look.Prey };
                canvas.Write(sense, zero - FullBar - 12, middle + 5, 15, Look.Quiet, SKTextAlign.Right);
                if (MathF.Abs(push) < 0.03f) continue;
                using var bar = Drawing.Fill(color);
                canvas.DrawRoundRect(new SKRect(Math.Min(zero, end), middle - 5, Math.Max(zero, end), middle + 5), 2, 2, bar);
            }
            dial(new SKPoint(box.Right - 78, (first + last) / 2));
            return last + 14;
        }
    }
}

/// <summary>What a creature decides to do.</summary>
internal static class Dials
{
    /// <summary>A needle: up = straight on.</summary>
    public static void Turn(SKCanvas canvas, SKPoint p, float left)
    {
        using var black = Drawing.Fill(SKColors.Black);
        using var frame = Drawing.Stroke(Look.Quiet, 1.4f);
        using var needle = Drawing.Stroke(Look.White, 3);
        canvas.DrawCircle(p, 17, black);
        canvas.DrawCircle(p, 17, frame);
        var (sin, cos) = MathF.SinCos(left * 1.5f);
        canvas.DrawLine(p.X, p.Y, p.X - sin * 14, p.Y - cos * 14, needle);
        canvas.Write("turn", p.X + 26, p.Y + 5, 15, Look.Quiet);
    }

    public static void Level(SKCanvas canvas, SKPoint p, float share, string name)
    {
        using var black = Drawing.Fill(SKColors.Black);
        using var frame = Drawing.Stroke(Look.Quiet, 1.4f);
        using var full = Drawing.Fill(Look.White);
        var bar = new SKRect(p.X - 6, p.Y - 24, p.X + 6, p.Y + 24);
        canvas.DrawRoundRect(bar, 3, 3, black);
        canvas.DrawRoundRect(bar, 3, 3, frame);
        canvas.DrawRoundRect(new SKRect(bar.Left + 2.5f, bar.Bottom - 2.5f - 43 * share, bar.Right - 2.5f, bar.Bottom - 2.5f), 2, 2, full);
        canvas.Write(name, p.X + 26, p.Y + 5, 15, Look.Quiet);
    }

    public static void Lamp(SKCanvas canvas, SKPoint p, bool on, string name)
    {
        using var black = Drawing.Fill(SKColors.Black);
        using var frame = Drawing.Stroke(Look.Quiet, 1.4f);
        canvas.DrawCircle(p, 9, black);
        canvas.DrawCircle(p, 9, frame);
        using var light = Drawing.Fill(Look.White);
        if (on) canvas.DrawCircle(p, 5.5f, light);
        canvas.Write(name, p.X + 26, p.Y + 5, 15, Look.Quiet);
    }
}
