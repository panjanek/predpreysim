using HerdSim.Evolution;
using HerdSim.Output;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Films;

/// <summary>A part of a film, recorded and planned: which step each frame shows and where the camera looks.</summary>
internal sealed class Shot
{
    private const float HerdRadius = 80;
    /// <summary>Seconds over which the camera averages the way of its target.</summary>
    private const float CameraCalm = 0.45f;

    private readonly float[] _step;
    private readonly (float X, float Y)[][] _camera;

    public PartScript Script { get; }
    /// <summary>The world, and with "beside" the changed one.</summary>
    public Recording[] Views { get; }
    /// <summary>The creature we follow, or -1.</summary>
    public int Hero => Views[0].Followed;
    public int Generation { get; }
    public Dictionary<string, double[]> Metrics { get; }
    public int Frames => _step.Length;

    public Shot(PartScript script, int fps)
    {
        Script = script;
        var folder = new RunFolder(script.Run!);
        if (!RunFolder.IsRun(folder.Location)) throw new UserError($"There is no run in {folder.Location}. Films show finished runs; evolve it first.");
        var phases = new Phases(folder.LoadRecipe());
        Metrics = folder.LoadMetrics();
        int? checkpoint = RunFolder.CheckpointGeneration(script.Genomes);
        var recipe = checkpoint is { } generation ? phases.At(generation) : phases.Final;
        var genomes = folder.LoadGenomes(script.Genomes);
        RunFolder.CheckFit(recipe, genomes);
        Generation = checkpoint ?? recipe.Evolution.Generations;

        Recording Record(Handicap handicap = default) => new(recipe, genomes, script.World, script.Follow, handicap);
        Views = script.Beside is { } changed ? [Record(), Record(changed.Without)] : [Record()];
        int last = Views.Min(v => v.Steps) - 1, to = script.To > 0 ? script.To : last;
        if (script.From < 0 || to > last || script.From >= to) throw new UserError($"A part goes from step {script.From} to {to}, but the world lives from 0 to {last}.");
        if (Hero >= 0 && Views.Any(v => !v[script.From].Alive[Hero])) throw new UserError($"{script.Follow} is already dead at step {script.From}.");

        var steps = new List<float>();
        for (float s = script.From; s < to; s += script.Speed.At(s) / fps) steps.Add(s);
        _step = [.. steps];
        _camera = [.. Views.Select(v => Path(v, fps))];
    }

    public float Step(int frame) => _step[frame];

    public float Height(int frame) => Script.Height?.ScaleAt(_step[frame]) ?? (Hero >= 0 ? 250 : Views[0].Recipe.World.Size * (Views.Length > 1 ? 1.35f : 1.01f)); // two worlds leave room for text above and below

    public (float X, float Y) Camera(int view, int frame) => _camera[view][frame];

    /// <summary>The first frame that shows this step or a later one.</summary>
    public int FrameAt(int step)
    {
        int at = Array.BinarySearch(_step, step);
        return at >= 0 ? at : ~at;
    }

    /// <summary>A smooth way of the camera that never jumps when its target crosses the edge of the world.</summary>
    private (float X, float Y)[] Path(Recording r, int fps)
    {
        float size = r.Recipe.World.Size;
        if (Hero < 0) return [.. Enumerable.Repeat((size / 2, size / 2), Frames)];
        int first = (int)_step[0], count = (int)_step[^1] + 2 - first;
        var (x, y) = (new float[count], new float[count]);
        float heroX = r[first].X[Hero], heroY = r[first].Y[Hero], herdX = 0, herdY = 0;
        for (int k = 0; k < count; k++)
        {
            var m = r[first + k];
            if (m.Alive[Hero])
            {
                heroX += r.Wrap(m.X[Hero] - Inside(heroX, size));
                heroY += r.Wrap(m.Y[Hero] - Inside(heroY, size));
                if (Script.Camera == CameraTarget.Herd)
                {
                    var herd = r.Prey(first + k).Where(i => r.Distance(first + k, Hero, i) < HerdRadius).ToList();
                    if (herd.Count > 0)
                        (herdX, herdY) = (herd.Average(i => r.Wrap(m.X[i] - m.X[Hero])), herd.Average(i => r.Wrap(m.Y[i] - m.Y[Hero])));
                }
            }
            (x[k], y[k]) = (heroX + herdX, heroY + herdY);
        }
        float[] Along(float[] way) => Calm([.. _step.Select(s => way[(int)s - first] + (way[(int)s - first + 1] - way[(int)s - first]) * (s - (int)s))], fps * CameraCalm);
        return [.. Along(x).Zip(Along(y))];
    }

    private static float Inside(float v, float size) => v - size * MathF.Floor(v / size);

    private static float[] Calm(float[] way, float sigma)
    {
        int reach = (int)(3 * sigma), n = way.Length;
        // Beyond its ends the way goes on as it was, so that the camera does not lag there.
        float At(int i) => i < 0 ? 2 * way[0] - way[Math.Min(-i, n - 1)] : i >= n ? 2 * way[^1] - way[Math.Max(0, 2 * n - 2 - i)] : way[i];
        float[] weights = [.. Enumerable.Range(-reach, 2 * reach + 1).Select(k => MathF.Exp(-k * k / (2 * sigma * sigma)))];
        float total = weights.Sum();
        return [.. Enumerable.Range(0, n).Select(i => weights.Select((w, k) => w * At(i + k - reach)).Sum() / total)];
    }
}
