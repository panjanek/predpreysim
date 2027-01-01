using HerdSim.Evolution;
using HerdSim.Output;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Films;

/// <summary>The time a part has to fill: its length, the bar line at which it begins, and the length of a bar, all in ticks.</summary>
internal readonly record struct Slot(int Ticks, double Begin, double Bar);

/// <summary>
/// A part of a film, recorded and planned: which step to show at each moment and where the camera looks. Plans are made in ticks, not in
/// frames. The frame rate therefore only decides how often one looks: it changes neither what happens nor when.
/// </summary>
internal sealed class Shot
{
    /// <summary>Ticks per second.</summary>
    public const int Rate = 60;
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
    public int Ticks => _step.Length;
    /// <summary>How much faster than written the part plays between its synchronised steps.</summary>
    public IReadOnlyList<float> Stretches { get; private set; } = [];

    /// <param name="slot">The time to fill. Without it the part takes as long as its speed says.</param>
    public Shot(PartScript script, Slot? slot = null)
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

        if (slot is { } given) _step = Fit(to, given);
        else
        {
            var steps = new List<float>();
            for (float s = script.From; s < to; s += script.Speed.At(s) / Rate) steps.Add(s);
            _step = [.. steps];
        }
        _camera = [.. Views.Select(Path)];
    }

    /// <summary>Plays faster or slower than written, so that the part fills its slot and the synchronised steps fall on their bars.</summary>
    private float[] Fit(int to, Slot slot)
    {
        var marks = new List<(double Step, double Tick)> { (Script.From, 0) };
        marks.AddRange(Script.Sync.Select(s => ((double)s.Key, slot.Begin + s.Value * slot.Bar)));
        marks.Add((to, slot.Ticks - 1));
        var (steps, stretches) = (new float[slot.Ticks], new List<float>());
        for (int m = 1; m < marks.Count; m++)
        {
            var ((fromStep, fromTick), (toStep, toTick)) = (marks[m - 1], marks[m]);
            // The time that passes at the written speed until each of many points in between.
            int points = (int)Math.Ceiling((toStep - fromStep) * 8);
            double At(int i) => fromStep + (toStep - fromStep) * i / points;
            var time = new double[points + 1];
            for (int i = 1; i <= points; i++) time[i] = time[i - 1] + (At(i) - At(i - 1)) * Rate / Script.Speed.At((float)(At(i) + At(i - 1)) / 2);
            double stretch = time[^1] / (toTick - fromTick);
            stretches.Add((float)stretch);
            int next = 1;
            for (int tick = (int)Math.Ceiling(fromTick); tick <= Math.Min(toTick, slot.Ticks - 1); tick++)
            {
                double at = (tick - fromTick) * stretch;
                while (next < points && time[next] < at) next++;
                steps[tick] = (float)(At(next - 1) + (At(next) - At(next - 1)) * Math.Clamp((at - time[next - 1]) / (time[next] - time[next - 1]), 0, 1));
            }
        }
        Stretches = stretches;
        return [.. Calm(steps, 0.08f * Rate).Select(s => Math.Clamp(s, Script.From, to))]; // no jerk where the speed changes
    }

    public float Step(float tick) => Between(tick, k => _step[k]);

    public float Height(float tick) => Script.Height?.ScaleAt(Step(tick)) ?? (Hero >= 0 ? 250 : Views[0].Recipe.World.Size * (Views.Length > 1 ? 1.35f : 1.01f)); // two worlds leave room for text above and below

    public (float X, float Y) Camera(int view, float tick) => (Between(tick, k => _camera[view][k].X), Between(tick, k => _camera[view][k].Y));

    private float Between(float tick, Func<int, float> at)
    {
        int k = Math.Clamp((int)tick, 0, Ticks - 1);
        return tick <= k || k == Ticks - 1 ? at(k) : at(k) + (at(k + 1) - at(k)) * (tick - k);
    }

    /// <summary>The first tick that shows this step or a later one.</summary>
    public int TickAt(int step)
    {
        int at = Array.BinarySearch(_step, step);
        return at >= 0 ? at : ~at;
    }

    /// <summary>A smooth way of the camera that never jumps when its target crosses the edge of the world.</summary>
    private (float X, float Y)[] Path(Recording r)
    {
        float size = r.Recipe.World.Size;
        if (Hero < 0) return [.. Enumerable.Repeat((size / 2, size / 2), Ticks)];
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
        float[] Along(float[] way) => Calm([.. _step.Select(s => way[(int)s - first] + (way[(int)s - first + 1] - way[(int)s - first]) * (s - (int)s))], Rate * CameraCalm);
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
