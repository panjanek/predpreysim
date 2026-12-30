using HerdSim.Brains;
using HerdSim.Evolution;
using HerdSim.Recipes;
using HerdSim.Simulation;
using SkiaSharp;

namespace HerdSim.Output;

/// <summary>Replays one world with evolved creatures and draws it as numbered PNG frames.</summary>
public static class FrameRenderer
{
    private const int Margin = 16, Top = 58, Bottom = 40;
    private const int KillMarkSteps = 20;

    private sealed record Creature(float X, float Y, float Heading, bool Prey, bool Hidden, float Loudness, float Fed, float Look, bool Poisonous);
    private sealed record Frame(int Step, string Alive, List<Creature> Creatures, List<(float X, float Y, bool Good)> Items, List<(float X, float Y)> Kills);

    public static int Render(Recipe recipe, Genomes genomes, string folder, int steps, int every, int size, int world)
    {
        var (arena, frames) = Record(recipe, genomes, steps, every, world);
        Directory.CreateDirectory(folder);
        foreach (string old in Directory.EnumerateFiles(folder, "frame-?????.png").ToList())
            File.Delete(old); // a shorter replay must not leave old frames at the end
        Parallel.For(0, frames.Count, i => Draw(recipe, arena, frames[i], size, Path.Combine(folder, $"frame-{i:D5}.png")));
        return frames.Count;
    }

    private static (Arena Arena, List<Frame> Frames) Record(Recipe recipe, Genomes genomes, int steps, int every, int world)
    {
        var rng = new Rng(Rng.Seed(recipe.Seed, world, 555));
        static int Evolving(SpeciesRecipe species, float[][] pool) => pool.Length == 0 ? 0 : species.Count - species.Scripted;
        static float[]?[] Fill(SpeciesRecipe species, float[][] pool, int[] seats) => [.. Enumerable.Repeat<float[]?>(null, species.Scripted), .. seats.Select(s => pool[s])];
        var prey = Breeding.ComposePrey(recipe, 1, Evolving(recipe.Prey, genomes.Prey), genomes.Prey.Length, ref rng)[0];
        var predators = Breeding.Compose(1, Evolving(recipe.Predator, genomes.Predators), genomes.Predators.Length, recipe.Predator.Grouping, recipe.Predator.FamilySize, ref rng)[0];
        var cast = new Cast(Brain.ForPrey(recipe), Brain.ForPredators(recipe), Fill(recipe.Prey, genomes.Prey, prey), Fill(recipe.Predator, genomes.Predators, predators));
        bool continuous = recipe.Evolution.Mode == EvolutionMode.Continuous;
        var arena = new Arena(recipe, cast, Rng.Seed(recipe.Seed, world, 556), continuous: continuous);

        var frames = new List<Frame>();
        var kills = new List<(int Step, float X, float Y)>();
        for (int t = 0; t < steps && (continuous || arena.PreyAlive > 0); t++)
        {
            if (t % every == 0)
                frames.Add(new Frame(t, Alive(recipe, arena, kills.Count),
                    [.. Enumerable.Range(0, arena.Slots).Where(i => arena.Alive[i])
                        .Select(i => new Creature(arena.X[i], arena.Y[i], arena.Heading[i], i < arena.PredatorStart, arena.Hidden[i], arena.Loudness[i], arena.Fed[i], arena.Look[i], arena.IsPoisonous(i)))],
                    [.. Enumerable.Range(0, recipe.Food.Items).Select(i => (arena.ItemX[i], arena.ItemY[i], arena.IsGood(i)))],
                    [.. kills.Where(k => t - k.Step < KillMarkSteps).Select(k => (k.X, k.Y))]));
            arena.Step();
            kills.AddRange(arena.LatestKills.Select(k => (t, k.X, k.Y)));
        }
        return (arena, frames);
    }

    private static string Alive(Recipe recipe, Arena arena, int caught) => $"{arena.PreyAlive} prey, {arena.PredatorsAlive} predators"
        + (recipe.Hunger.PreyLasts > 0 ? $", {caught} caught, {arena.Tally[Count.Starved]} starved" : "");

    /// <summary>In worlds with poisonous prey, their inherited look. Otherwise, the hungrier a prey, the darker, so that those about to starve stand out.</summary>
    private static SKColor PreyColor(Recipe recipe, float fed, float look) => recipe.Defence.Poisonous > 0 ? Drawing.Mix(Drawing.Blue, Drawing.Pink, look)
        : recipe.Hunger.PreyLasts > 0 ? Drawing.Shade(1 - 0.65f * fed) : Drawing.Blue;

    private static void Draw(Recipe recipe, Arena arena, Frame frame, int size, string path)
    {
        float scale = size / recipe.World.Size;
        // Video encoders need even dimensions.
        int width = (size + 2 * Margin + 1) & ~1, height = (size + Top + Bottom + 1) & ~1;
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        canvas.Text(recipe.Name, Margin, 24, 17, Drawing.Ink, bold: true);
        canvas.Text($"step {frame.Step}, {frame.Alive}", Margin, 44, 13, Drawing.Quiet);

        SKPoint At(float x, float y) => new(Margin + x * scale, Top + (recipe.World.Size - y) * scale);
        var area = new SKRect(Margin, Top, Margin + size, Top + size);
        canvas.Save();
        canvas.ClipRect(area);
        using (var ground = Drawing.Fill(Drawing.Wash))
            foreach (var (x, y) in arena.Refuges)
                canvas.DrawCircle(At(x, y), recipe.Hiding.RefugeRadius * scale, ground);
        DrawRocks(canvas, recipe, arena, At, scale);
        foreach (var (x, y, good) in frame.Items)
            Food(canvas, At(x, y), 2.2f, good);
        using (var mark = Drawing.Stroke(Drawing.Ink, 1.5f))
            foreach (var (x, y) in frame.Kills)
            {
                var p = At(x, y);
                canvas.DrawLine(p.X - 4, p.Y - 4, p.X + 4, p.Y + 4, mark);
                canvas.DrawLine(p.X - 4, p.Y + 4, p.X + 4, p.Y - 4, mark);
            }
        foreach (var c in frame.Creatures.Where(c => c.Loudness > 0.05f))
        {
            using var ring = Drawing.Stroke(Drawing.Blue.WithAlpha((byte)(110 * c.Loudness)), 1.2f);
            canvas.DrawCircle(At(c.X, c.Y), 9, ring);
        }
        foreach (var c in frame.Creatures)
            Arrow(canvas, At(c.X, c.Y), c.Heading, c.Prey ? 5.5f : 9, c.Prey ? PreyColor(recipe, c.Fed, c.Look) : Drawing.Orange, c.Hidden, c.Poisonous);
        canvas.Restore();
        using (var border = Drawing.Stroke(Drawing.Line, 1))
            canvas.DrawRect(area, border);
        Legend(canvas, recipe, Top + size + 24);
        Drawing.Save(bitmap, path);
    }

    /// <summary>A rock that reaches over the edge of a wrapping world is drawn on both sides.</summary>
    private static void DrawRocks(SKCanvas canvas, Recipe recipe, Arena arena, Func<float, float, SKPoint> at, float scale)
    {
        float size = recipe.World.Size;
        float[] copies = recipe.World.Edges == Edges.Wrap ? [-size, 0, size] : [0];
        using var rock = Drawing.Fill(Drawing.Stone);
        foreach (var (x, y) in arena.Rocks)
            foreach (float right in copies)
                foreach (float up in copies)
                    canvas.DrawCircle(at(x + right, y + up), recipe.Rocks.Radius * scale, rock);
    }

    private static void Food(SKCanvas canvas, SKPoint at, float radius, bool good)
    {
        using var paint = good ? Drawing.Fill(Drawing.Aqua) : Drawing.Stroke(Drawing.Ink, 1);
        canvas.DrawCircle(at, radius, paint);
    }

    private static void Arrow(SKCanvas canvas, SKPoint at, float heading, float size, SKColor color, bool hollow, bool outlined = false)
    {
        SKPoint Corner(float angle, float length) => new(at.X + MathF.Cos(heading + angle) * length, at.Y - MathF.Sin(heading + angle) * length);
        using var builder = new SKPathBuilder();
        builder.MoveTo(Corner(0, size * 1.3f));
        builder.LineTo(Corner(2.5f, size));
        builder.LineTo(Corner(-2.5f, size));
        builder.Close();
        using var path = builder.Detach();
        using var paint = hollow ? Drawing.Stroke(color, 1.2f) : Drawing.Fill(color);
        canvas.DrawPath(path, paint);
        if (!outlined) return;
        using var outline = Drawing.Stroke(Drawing.Ink, 1.4f);
        canvas.DrawPath(path, outline);
    }

    private static void Legend(SKCanvas canvas, Recipe recipe, float y)
    {
        float x = Margin;
        void Entry(string text, Action<SKPoint> symbol)
        {
            symbol(new SKPoint(x + 8, y - 4));
            canvas.Text(text, x + 22, y, 13, Drawing.Quiet);
            x += 22 + Drawing.Width(text, 13) + 18;
        }
        if (recipe.Defence.Poisonous > 0)
        {
            Entry("harmless prey", p => Arrow(canvas, p, 0, 5.5f, Drawing.Blue, false));
            Entry("poisonous prey", p => Arrow(canvas, p, 0, 5.5f, recipe.Defence.LooksEvolve is Looks.Poisonous or Looks.Both ? Drawing.Blue : Drawing.Pink, false, outlined: true));
        }
        else if (recipe.Hunger.PreyLasts > 0)
            foreach (var (text, fed) in new[] { ("full prey", 1f), ("half full", 0.5f), ("starving", 0f) })
                Entry(text, p => Arrow(canvas, p, 0, 5.5f, PreyColor(recipe, fed, 0), false));
        else
            Entry("prey", p => Arrow(canvas, p, 0, 5.5f, Drawing.Blue, false));
        Entry("predator", p => Arrow(canvas, p, 0, 9, Drawing.Orange, false));
        if (recipe.Hiding.Mode != HidingMode.None)
            Entry("hiding", p => Arrow(canvas, p, 0, 5.5f, Drawing.Blue, true));
        if (recipe.Signals.Enabled)
            Entry("signalling", p =>
            {
                using var ring = Drawing.Stroke(Drawing.Blue.WithAlpha(110), 1.2f);
                canvas.DrawCircle(p, 7, ring);
            });
        if (recipe.Food.Items > 0)
            Entry("food", p => Food(canvas, p, 3, good: true));
        if (recipe.Food.Poison > 0)
            Entry("poison", p => Food(canvas, p, 3, good: false));
        if (recipe.Rocks.Count > 0)
            Entry("rock", p =>
            {
                using var rock = Drawing.Fill(Drawing.Stone);
                canvas.DrawCircle(p, 6, rock);
            });
        Entry("kill", p =>
        {
            using var mark = Drawing.Stroke(Drawing.Ink, 1.5f);
            canvas.DrawLine(p.X - 4, p.Y - 4, p.X + 4, p.Y + 4, mark);
            canvas.DrawLine(p.X - 4, p.Y + 4, p.X + 4, p.Y - 4, mark);
        });
    }
}
