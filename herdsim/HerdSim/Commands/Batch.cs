using System.Diagnostics;
using HerdSim.Evolution;
using HerdSim.Output;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Commands;

/// <summary>Runs one or many experiments side by side, each into its own folder.</summary>
public sealed class Batch(int cores, int? jobs, bool overwrite)
{
    public sealed record Job(string Label, Recipe Recipe, string Folder);

    private static readonly TimeSpan ProgressEvery = TimeSpan.FromSeconds(15);
    private readonly Lock _console = new();
    private long _generationsDone;

    public void Run(IReadOnlyList<Job> work)
    {
        foreach (var job in work)
        {
            _ = new Phases(job.Recipe); // reports schedule mistakes before any work is done
            if (!overwrite && RunFolder.IsRun(job.Folder))
                throw new UserError($"{job.Folder} already holds a run. Use --overwrite to replace it, or --out for another folder.");
        }

        // Few threads per run scale better than many: a run waits for its slowest world every generation.
        int together = Math.Clamp(jobs ?? Math.Max(1, cores / 2), 1, work.Count);
        int threads = Math.Max(1, cores / together);
        long total = work.Sum(j => (long)j.Recipe.Evolution.Generations);
        Say($"{work.Count} run(s), {together} at a time with {threads} thread(s) each");

        var clock = Stopwatch.StartNew();
        using (new Timer(_ => Say($"  {clock.Elapsed:m\\:ss}  {100.0 * Interlocked.Read(ref _generationsDone) / total:F0}% of all generations done"), null, ProgressEvery, ProgressEvery))
        {
            // One dedicated thread per job, so waiting jobs never starve the thread pool the worlds run on.
            var queue = new Queue<Job>(work);
            var failures = new List<Exception>();
            var workers = Enumerable.Range(0, together).Select(_ => new Thread(() =>
            {
                while (true)
                {
                    Job? job;
                    lock (queue)
                        if (failures.Count > 0 || !queue.TryDequeue(out job)) return;
                    try { RunOne(job, new ParallelOptions { MaxDegreeOfParallelism = threads }); }
                    catch (Exception e) { lock (queue) failures.Add(e); }
                }
            })).ToList();
            workers.ForEach(w => w.Start());
            workers.ForEach(w => w.Join());
            if (failures.Count > 0) throw new AggregateException(failures);
        }
        Say($"Finished in {Duration(clock.Elapsed)}");
    }

    public static string Duration(TimeSpan time) => time.TotalHours < 1 ? $"{time:m\\:ss}" : $"{(int)time.TotalHours}:{time:mm\\:ss}";

    private void RunOne(Job job, ParallelOptions parallel)
    {
        var clock = Stopwatch.StartNew();
        if (Directory.Exists(job.Folder) && RunFolder.IsRun(job.Folder))
            RunFolder.Clear(job.Folder);
        var folder = new RunFolder(job.Folder);
        folder.SaveRecipe(job.Recipe);
        Genomes genomes;
        using (var metrics = folder.OpenMetrics())
            genomes = Experiment.Run(job.Recipe, new Recorder(this, folder, metrics), parallel);
        folder.SaveGenomes(RunFolder.FinalGenomes, genomes);

        var final = new Phases(job.Recipe).Final;
        var assays = job.Recipe.Output.AssayWorlds > 0 ? Assays.Run(final, genomes, job.Recipe.Output.AssayWorlds, parallel) : [];
        folder.SaveAssays(assays);
        var summary = Summary.Create(job.Recipe, folder.LoadMetrics(), genomes, assays, clock.Elapsed.TotalSeconds);
        folder.SaveSummary(summary);
        Say($"  {job.Label,-40} density {summary.End["preyDensity"],6:F2}  herd {summary.End["herdSize"],5:F1}  hazard {summary.End["hazard"],6:F3}  "
            + $"{(summary.Herding ? "HERDS" : summary.Clustered ? "clustered, but not by herding" : "no herd")}{(summary.AlarmCalls == true ? ", ALARM CALLS" : "")}  ({clock.Elapsed.TotalSeconds:F0} s)");
    }

    private void Say(string text)
    {
        lock (_console) Console.WriteLine(text);
    }

    private sealed class Recorder(Batch batch, RunFolder folder, StreamWriter metrics) : IObserver
    {
        public void Generation(int generation, Tally tally)
        {
            metrics.WriteLine(RunFolder.MetricsRow(generation, tally));
            Interlocked.Increment(ref batch._generationsDone);
        }

        public void Checkpoint(int generation, Genomes genomes) => folder.SaveGenomes(RunFolder.CheckpointName(generation), genomes);
    }
}
