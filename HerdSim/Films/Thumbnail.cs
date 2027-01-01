using HerdSim.Brains;
using HerdSim.Output;
using HerdSim.Recipes;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>
/// A picture that stands for a video: a predator's brain, its pack around a prey, and a few large words. Brain and places are those of
/// one recorded moment. Everything is drawn much bolder than in films, because such pictures are mostly seen very small.
/// </summary>
public sealed class Thumbnail
{
    private const int Width = 1920, Height = 1080;
    /// <summary>How near a predator must be to belong to the hunt.</summary>
    private const float Reach = 38;
    /// <summary>How much light the glow adds to what is drawn.</summary>
    private const float Glow = 0.41f;
    /// <summary>More connections than these would hide each other.</summary>
    private const int MostSenses = 11, MostWiresPerSense = 8, MostLessons = 16;
    private const float LetterSize = 232, LetterEdge = 30;

    private static readonly SKTypeface Heavy = SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Black, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;
    private static readonly SKTypeface Bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
    /// <summary>Where the four actions end: turn, speed and two memories.</summary>
    private static readonly (int Action, float Row)[] Outputs = [(Actions.Turn, -0.6f), (Actions.Throttle, -0.2f), (Actions.FastMemory, 0.2f), (Actions.SlowMemory, 0.6f)];

    public static IReadOnlyList<string> Designs { get; } = ["wired", "split", "diagonal", "inside", "quiet"];

    private readonly Recording _r;
    private readonly Moment _now;
    private readonly int _step, _prey;
    private readonly string _text;
    private readonly Thought _thought;

    /// <param name="recording">Must follow the predator whose brain is shown.</param>
    /// <param name="text">The last word gets the colour of predators, those before it that of prey.</param>
    public Thumbnail(Recording recording, int step, int prey, string text)
    {
        (_r, _step, _prey, _text) = (recording, step, prey, text);
        int hero = recording.Followed;
        if (hero < 0 || recording.IsPrey(hero)) throw new UserError("A thumbnail shows the brain of a predator.");
        if (recording.Recipe.Predator.Brain == BrainKind.Rules || recording.Genomes[hero] is null) throw new UserError("A thumbnail needs predators with neural networks.");
        if (step < 0 || step >= recording.Steps) throw new UserError($"World {recording.World} has steps 0 to {recording.Steps - 1}, not {step}.");
        if (prey < 0 || prey >= recording.PreyCount) throw new UserError($"There are prey 0 to {recording.PreyCount - 1}, not {prey}.");
        _now = recording[step];
        if (!_now.Alive[prey]) throw new UserError($"Prey {prey} is dead at step {step}.");
        _thought = _now.Thought ?? throw new UserError($"{recording.Name(hero)} is dead at step {step}.");
    }

    public SKBitmap Draw(string design)
    {
        var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        switch (design)
        {
            case "wired": Wired(canvas); break;
            case "split": Split(canvas); break;
            case "diagonal": Diagonal(canvas); break;
            case "inside": Inside(canvas); break;
            case "quiet": Quiet(canvas); break;
            default: bitmap.Dispose(); throw new UserError($"Unknown design \"{design}\". Possible: {string.Join(", ", Designs)}");
        }
        return bitmap;
    }

    /// <summary>In the size that YouTube recommends.</summary>
    public void Save(string design, string path)
    {
        using var large = Draw(design);
        using var image = SKImage.FromBitmap(large);
        using var small = new SKBitmap(1280, 720);
        using (var canvas = new SKCanvas(small))
            canvas.DrawImage(image, new SKRect(0, 0, small.Width, small.Height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        Drawing.Save(small, path);
    }

    /// <summary>The brain's outputs lead on into the predators.</summary>
    private void Wired(SKCanvas canvas)
    {
        var box = new SKRect(50, 40, 800, 760);
        var hunt = new Hunt(new SKPoint(1430, 425), 11.3f);
        Shine(canvas, c =>
        {
            int output = 0;
            foreach (var place in Hunters().Select(d => Place(d, hunt)).OrderBy(p => p.Y))
                Wire(c, InBox(box, 1, Outputs[Math.Min(output++, Outputs.Length - 1)].Row), place, Look.Learned.WithAlpha(210), 9);
            Brain(c, (u, v) => InBox(box, u, v));
            Pack(c, hunt);
        });
        Write(canvas, Heavy, LetterSize, null, 1005);
    }

    private void Split(SKCanvas canvas)
    {
        Shine(canvas, c => Brain(c, (u, v) => InBox(new SKRect(70, 50, 900, 760), u, v)));
        Within(canvas, new SKRect(Width / 2f, 0, Width, Height), new Hunt(new SKPoint(1425, 425), 11.5f));
        using var border = Drawing.Stroke(SKColors.White.WithAlpha(150), 5);
        canvas.DrawLine(Width / 2f, 0, Width / 2f, 760, border);
        Write(canvas, Heavy, LetterSize, null, 1005);
    }

    private void Diagonal(SKCanvas canvas)
    {
        const float top = 1180, bottom = 760;
        using var builder = new SKPathBuilder();
        builder.MoveTo(top, 0);
        builder.LineTo(Width, 0);
        builder.LineTo(Width, Height);
        builder.LineTo(bottom, Height);
        builder.Close();
        using var right = builder.Detach();
        Shine(canvas, c => Brain(c, (u, v) => InBox(new SKRect(50, 330, 800, 1050), u, v)));
        canvas.Save();
        canvas.ClipPath(right, SKClipOperation.Intersect, true);
        canvas.Clear(new SKColor(40, 14, 6));
        var hunt = new Hunt(new SKPoint(1450, 690), 11.5f);
        Shine(canvas, c => { Ground(c, hunt); Pack(c, hunt); });
        canvas.Restore();
        using var border = Drawing.Stroke(Look.Predator, 10);
        canvas.DrawLine(top, 0, bottom, Height, border);
        Write(canvas, Heavy, 250, 60, 250);
    }

    /// <summary>One large predator with its brain inside. Only the brain is from the recording, the chase is not.</summary>
    private void Inside(SKCanvas canvas)
    {
        const float size = 540;
        var middle = new SKPoint(540, 410);
        float nose = middle.X + 1.45f * size, back = middle.X + MathF.Cos(2.5f) * size, half = MathF.Sin(2.5f) * size;
        using var builder = new SKPathBuilder();
        builder.MoveTo(nose, middle.Y);
        builder.LineTo(back, middle.Y - half);
        builder.LineTo(back, middle.Y + half);
        builder.Close();
        using var body = builder.Detach();
        Shine(canvas, c =>
        {
            using var fill = Drawing.Fill(SKColors.White);
            fill.Shader = SKShader.CreateLinearGradient(new(back, 0), new(nose, 0), [new SKColor(70, 22, 6), new SKColor(150, 52, 16)], SKShaderTileMode.Clamp);
            using var rim = Drawing.Stroke(Look.Predator, 16);
            c.DrawPath(body, fill);
            c.DrawPath(body, rim);
            // The brain narrows like the body around it, only its outputs stay far enough apart to be seen.
            float Spread(float u) => (1 - (u * 0.66f + 0.055f)) * half * 0.84f * (u > 0.9f ? 1.35f : 1);
            Brain(c, (u, v) => new SKPoint(back + 66 + u * (nose - back) * 0.6f, middle.Y + v * Spread(u)), 0.85f, 0.72f);
            for (int k = 0; k < 9; k++)
            {
                using var trail = Drawing.Stroke(Look.Prey.WithAlpha((byte)(22 * (9 - k))), 16);
                trail.StrokeCap = SKStrokeCap.Butt;
                c.DrawLine(1560 - k * 26, 338 + k * 9, 1560 - (k + 1) * 26, 338 + (k + 1) * 9, trail);
            }
            Symbols.Triangle(c, new SKPoint(1640, 330), 0.33f, 120, Look.Running);
        });
        Write(canvas, Heavy, LetterSize, null, 1005);
    }

    /// <summary>Like <see cref="Split"/>, but plain as the films are.</summary>
    private void Quiet(SKCanvas canvas)
    {
        Shine(canvas, c => Brain(c, (u, v) => InBox(new SKRect(70, 60, 860, 1020), u, v)));
        Within(canvas, new SKRect(Width / 2f, 0, Width, Height), new Hunt(new SKPoint(1450, 690), 11.5f));
        using var border = Drawing.Stroke(SKColors.White.WithAlpha(90), 4);
        canvas.DrawLine(Width / 2f, 60, Width / 2f, 1020, border);
        Write(canvas, Bold, 190, 1010, 215);
    }

    /// <summary>Where the hunted prey is on the picture, and how many pixels one unit of the world takes.</summary>
    private readonly record struct Hunt(SKPoint Middle, float Scale);

    private IEnumerable<int> Hunters() => _r.Predators(_step).Where(d => _r.Distance(_step, d, _prey) < Reach);

    private SKPoint Place(int creature, Hunt hunt) => Place(_now.X[creature], _now.Y[creature], hunt);

    private SKPoint Place(float x, float y, Hunt hunt) =>
        new(hunt.Middle.X + _r.Wrap(x - _now.X[_prey]) * hunt.Scale, hunt.Middle.Y - _r.Wrap(y - _now.Y[_prey]) * hunt.Scale);

    private static SKPoint InBox(SKRect box, float u, float v) => new(box.Left + 50 + u * (box.Width - 90), box.MidY + v * (box.Height / 2 - 30));

    private void Within(SKCanvas canvas, SKRect view, Hunt hunt)
    {
        canvas.Save();
        canvas.ClipRect(view);
        Shine(canvas, c => { Ground(c, hunt); Pack(c, hunt); });
        canvas.Restore();
    }

    private static void Ground(SKCanvas canvas, Hunt hunt)
    {
        using var dot = Drawing.Fill(SKColors.White.WithAlpha(60));
        for (int i = -12; i <= 12; i++)
            for (int j = -12; j <= 12; j++)
                canvas.DrawCircle(hunt.Middle.X + i * 10 * hunt.Scale + 30, hunt.Middle.Y + j * 10 * hunt.Scale + 30, 3, dot);
    }

    /// <summary>The hunted prey and all predators. Other prey are left out, they would only distract.</summary>
    private void Pack(SKCanvas canvas, Hunt hunt)
    {
        int[] creatures = [.. _r.Predators(_step), _prey];
        foreach (int i in creatures)
        {
            int length = _r.IsPrey(i) ? 22 : 34;
            for (int k = Math.Min(length, _step); k > 0; k--)
            {
                var (from, to) = (_r[_step - k], _r[_step - k + 1]);
                var (a, b) = (Place(from.X[i], from.Y[i], hunt), Place(to.X[i], to.Y[i], hunt));
                if (!(SKPoint.Distance(a, b) < 200)) continue; // across the edge of the world, or not born yet
                float share = 1 - k / (float)length;
                using var line = Drawing.Stroke((_r.IsPrey(i) ? Look.Running : Look.Predator).WithAlpha((byte)(190 * share)), 3 + 11 * share);
                line.StrokeCap = SKStrokeCap.Butt; // round ends would overlap and look like beads
                canvas.DrawLine(a, b, line);
            }
        }
        foreach (int i in creatures)
            Symbols.Triangle(canvas, Place(i, hunt), _now.Heading[i], _r.IsPrey(i) ? 62 : 84, _r.IsPrey(i) ? Look.Running : Look.Predator);
    }

    /// <summary>The strongest senses, the hidden neurons and four actions. Yellow are the connections that learning changed most.</summary>
    /// <param name="at">The place of a point that is u (0 to 1) from left to right and v (-1 to 1) from top to bottom.</param>
    private void Brain(SKCanvas canvas, Func<float, float, SKPoint> at, float size = 1, float outputSize = 1)
    {
        var self = _r.Recipe.Predator;
        int inputs = Senses.ForPredators(_r.Recipe), hidden = self.HiddenNeurons, neurons = self.Symmetric ? 2 * hidden : hidden;
        float[] genome = _r.Genomes[_r.Followed]!, layer = new float[2 * hidden];
        var brain = new NeuralBrain(hidden, inputs, self.Symmetric, self.Learns);
        brain.Watch(genome, _thought.Senses, layer);
        var (mirror, sign) = BrainPanel.MirrorImage();

        int[] senses = [.. Enumerable.Range(Senses.Target, Senses.Sectors), .. Enumerable.Range(Senses.OtherTarget, Senses.Sectors),
            .. Enumerable.Range(Senses.Neighbour, Senses.Sectors), .. Enumerable.Range(Senses.Focus, 6), .. Enumerable.Range(Senses.Memory, 2)];
        float Influence(int sense) => MathF.Abs(_thought.Senses[sense]) * Enumerable.Range(0, hidden).Sum(n => MathF.Abs(brain.WeightIn(genome, sense, n)));
        senses = [.. senses.Where(s => s < inputs).OrderByDescending(Influence).Take(MostSenses).Order()];

        SKPoint Sense(int k) => at(0, (k + 0.5f) / senses.Length * 2 - 1);
        SKPoint Neuron(int n) => at(self.Symmetric ? n < hidden ? 0.455f : 0.545f : 0.5f, (n % hidden + (n < hidden ? 0.25f : 0.75f)) / hidden * 2 - 1);

        var wires = new List<(float Flow, int Sense, int Neuron)>();
        for (int k = 0; k < senses.Length; k++)
            wires.AddRange(Enumerable.Range(0, neurons).Select(n =>
            {
                int s = senses[k];
                float weight = n < hidden ? brain.WeightIn(genome, s, n) : brain.WeightIn(genome, mirror[s], n - hidden) * sign[s];
                return (Flow: MathF.Abs(weight * _thought.Senses[s]), k, n);
            }).Where(w => w.Flow > 0.05f).OrderByDescending(w => w.Flow).Take(MostWiresPerSense));
        float strongest = wires.Select(w => w.Flow).DefaultIfEmpty(1).Max();
        foreach (var (flow, k, n) in wires.OrderBy(w => w.Flow))
        {
            float share = MathF.Sqrt(flow / strongest);
            Wire(canvas, Sense(k), Neuron(n), SKColors.White.WithAlpha((byte)(50 + 150 * share)), (2 + 3 * share) * size);
        }

        var lessons = new List<(float Change, int Neuron, float Row)>();
        foreach (var (action, row) in Outputs)
            for (int n = 0; n < neurons; n++)
            {
                float flow = Math.Min(1, MathF.Abs(brain.WeightOut(genome, n % hidden, action) * layer[n]));
                if (flow > 0.25f) Wire(canvas, Neuron(n), at(1, row), SKColors.White.WithAlpha((byte)(25 + 70 * flow)), (1.5f + 2 * flow) * size);
                lessons.Add((MathF.Abs(brain.Learned(_thought.Learned, n % hidden, action)), n, row));
            }
        float most = Math.Max(1e-3f, lessons.Max(l => l.Change));
        foreach (var (change, n, row) in lessons.OrderByDescending(l => l.Change).Take(MostLessons).Where(l => l.Change > 0.1f * most))
            Wire(canvas, Neuron(n), at(1, row), Look.Learned.WithAlpha((byte)(130 + 125 * change / most)), (3 + 8 * change / most) * size);

        void Node(SKPoint p, float radius, float value, SKColor color)
        {
            using var gap = Drawing.Fill(SKColors.Black);
            using var fill = Drawing.Fill(Look.Mix(new SKColor(70, 76, 84), color, MathF.Abs(value)));
            canvas.DrawCircle(p, radius + 5 * size, gap);
            canvas.DrawCircle(p, radius, fill);
        }
        for (int k = 0; k < senses.Length; k++)
            Node(Sense(k), 17 * size, 0.35f + MathF.Abs(_thought.Senses[senses[k]]), senses[k] switch
            {
                >= Senses.Neighbour and < Senses.Neighbour + Senses.Sectors => Look.Predator,
                >= Senses.Memory and < Senses.Memory + 2 => SKColors.White,
                _ => Look.Running,
            });
        for (int n = 0; n < neurons; n++) Node(Neuron(n), 12 * size, layer[n], SKColors.White);
        foreach (var (_, row) in Outputs) Node(at(1, row), 25 * size * outputSize, 1, Look.Learned);
    }

    /// <summary>Draws something and lets it glow.</summary>
    private static void Shine(SKCanvas canvas, Action<SKCanvas> draw)
    {
        using var recorder = new SKPictureRecorder();
        draw(recorder.BeginRecording(new SKRect(0, 0, Width, Height)));
        using var picture = recorder.EndRecording();
        using var blur = SKImageFilter.CreateBlur(16, 16);
        using var light = new SKPaint { ImageFilter = blur, BlendMode = SKBlendMode.Plus, Color = SKColors.White.Alpha(Glow) };
        canvas.DrawPicture(picture);
        canvas.SaveLayer(light);
        canvas.DrawPicture(picture);
        canvas.Restore();
    }

    /// <summary>A colour as it looks once it glows, so that letters match the creatures.</summary>
    private static SKColor Lit(SKColor color)
    {
        static byte Part(byte part) => (byte)Math.Min(255, part * (1 + Glow));
        return new SKColor(Part(color.Red), Part(color.Green), Part(color.Blue));
    }

    /// <param name="left">Where the text begins. Without it the text is centred.</param>
    private void Write(SKCanvas canvas, SKTypeface face, float size, float? left, float y)
    {
        using var font = new SKFont(face, size) { Subpixel = true };
        float room = Width - 2 * (left ?? 60), needed = font.MeasureText(_text);
        if (left > Width / 2f) room = Width - left.Value - 50;
        if (needed > room) font.Size *= room / needed;
        font.MeasureText(_text, out var ink); // the letters themselves are centred, without the gaps before and after them
        float x = left ?? Width / 2f - ink.MidX;
        int split = _text.LastIndexOf(' ') + 1;
        foreach (var (words, color) in new[] { (_text[..split], Look.Running), (_text[split..], Look.Predator) })
        {
            using var edge = Drawing.Stroke(SKColors.Black, LetterEdge);
            using var fill = Drawing.Fill(Lit(color));
            canvas.DrawText(words, x, y, SKTextAlign.Left, font, edge);
            canvas.DrawText(words, x, y, SKTextAlign.Left, font, fill);
            x += font.MeasureText(words);
        }
    }

    private static void Wire(SKCanvas canvas, SKPoint a, SKPoint b, SKColor color, float width)
    {
        using var builder = new SKPathBuilder();
        float half = (b.X - a.X) / 2;
        builder.MoveTo(a);
        builder.CubicTo(a.X + half, a.Y, b.X - half, b.Y, b.X, b.Y);
        using var path = builder.Detach();
        using var paint = Drawing.Stroke(color, width);
        paint.StrokeCap = SKStrokeCap.Butt;
        canvas.DrawPath(path, paint);
    }
}
