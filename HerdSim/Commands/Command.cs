using System.Globalization;
using HerdSim.Evolution;
using HerdSim.Films;
using HerdSim.Output;
using HerdSim.Recipes;

namespace HerdSim.Commands;

public static class Command
{
    public const string Help = """
        herdsim - evolves predators and prey, and measures whether they form herds

          herdsim run <recipe.json>      evolve one recipe
              --seeds 1-4                several independent runs (default: the recipe's seed)
              --out <folder>             default: runs/<recipe name>
              --set name=value           change one setting, e.g. --set predator.speed=1.1 (repeatable)
          herdsim sweep <sweep.json>     evolve many variants and seeds
              --out <folder>             default: runs/<sweep name>
          herdsim report <folder>        table and PNG chart for a run, or a comparison of all runs in a folder
              --columns a,b,c            metrics to show
          herdsim assay <run folder>     repeat the assays, e.g. with more worlds
              --worlds 256
              --genomes final            or a checkpoint such as gen-00100, under the rules of that generation
          herdsim duel <folder>          predators of every saved generation against prey of every saved generation, for one
                                         run or all runs in a folder: do both species improve, or go round in circles?
              --worlds 128               per pair of generations
              --generations 0,200,300    only these checkpoints and the final creatures (default: all)
          herdsim render <run folder>    PNG frames of the evolved creatures
              --genomes final            or a checkpoint such as gen-00100
              --out <folder>             default: <run folder>/frames
              --steps 800  --every 2  --size 720  --world 1
          herdsim scout <run folder>     find creatures and moments worth filming: the clearest of many worlds, not typical ones
              --for stalking             one behaviour (default: all that the recipe allows):
                                         herding, bolting, hiding, stalking, packs, learning, tasting
              --genomes final  --worlds 100  --best 3
          herdsim film <film.json>       a film of evolved creatures, or of all film files in a folder: PNG frames and, if
                                         ffmpeg is installed, mp4
              --out <folder>             default: runs/films
              --fps 60  --height 1080
              --stills 12                only one picture with this many moments, to check a film quickly
              --at 12.5,30               only these seconds, in full size
              --no-frames                only the video, without saving its frames
          herdsim thumbnail <run folder> a picture for a video: a predator's brain, its pack around a prey, and large words
              --world 47 --step 132      the moment, e.g. from scout --for packs
              --prey 13 --predator 2     who is hunted, and whose brain is shown
              --text "THEY LEARN"        the last word gets the colour of predators, the others that of prey
              --design wired             or split, diagonal, inside, quiet, all
              --genomes final  --out <file.png>
          herdsim check <recipe.json>    validate a recipe and print it with all settings filled in
              --set name=value

        For run and sweep: --threads <n> cores to use (default all), --jobs <n> runs at the same time, --overwrite.
        assay, duel, scout and film also take --threads.
        """;

    public static void Run(string[] words)
    {
        var a = new Arguments(words, ["seeds", "out", "set", "threads", "jobs"], ["overwrite"]);
        var recipe = RecipeLoader.Load(a.Single("recipe file"), a.Settings());
        string root = a.Text("out") ?? Path.Combine("runs", recipe.Name);
        int[] seeds = a.Text("seeds") is { } text ? Arguments.Seeds(text) : [recipe.Seed];
        BatchFor(a).Run([.. seeds.Select(seed => new Batch.Job(
            $"seed {seed}", RecipeLoader.With(recipe, [new("seed", seed)]), Path.Combine(root, $"seed-{seed}")))]);
        Console.WriteLine($"Results: {root}");
    }

    public static void Sweep(string[] words)
    {
        var a = new Arguments(words, ["out", "threads", "jobs"], ["overwrite"]);
        var sweep = Commands.Sweep.Load(a.Single("sweep file"));
        string root = a.Text("out") ?? Path.Combine("runs", sweep.Name);
        var jobs = new List<Batch.Job>();
        foreach (var (name, settings) in sweep.Combinations())
            foreach (int seed in sweep.Seeds)
                jobs.Add(new Batch.Job($"{name} seed {seed}",
                    RecipeLoader.Load(sweep.Recipe, [.. settings, new("name", name), new("seed", seed)]),
                    Path.Combine(root, name, $"seed-{seed}")));
        BatchFor(a).Run(jobs);
        Console.WriteLine($"Results: {root}");
    }

    public static void Assay(string[] words)
    {
        var a = new Arguments(words, ["genomes", "worlds", "threads"], []);
        var folder = new RunFolder(a.Single("run folder"));
        var (which, recipe, genomes) = Evolved(a, folder);
        var results = Assays.Run(recipe, genomes, Math.Max(1, a.Number("worlds", 256)), new ParallelOptions { MaxDegreeOfParallelism = Cores(a) });
        folder.SaveAssays(results, which);
        if (which == RunFolder.FinalGenomes)
            folder.SaveSummary(Summary.Create(folder.LoadRecipe(), folder.LoadMetrics(), genomes, results, folder.LoadSummary().Seconds));
        ReportText.Assays(results);
    }

    public static void Report(string[] words)
    {
        var a = new Arguments(words, ["columns"], []);
        string path = a.Single("folder");
        var columns = a.Text("columns")?.Split(',');
        if (RunFolder.IsRun(path))
            ReportText.OneRun(new RunFolder(path), columns);
        else
            ReportText.Comparison(path, RunFolder.Find(path), columns);
    }

    public static void Duel(string[] words)
    {
        var a = new Arguments(words, ["worlds", "generations", "threads"], []);
        string path = a.Single("folder");
        int worlds = Math.Max(1, a.Number("worlds", 128));
        int[]? wanted = a.Text("generations") is { } text ? Arguments.List(text, "generations") : null;
        var folders = RunFolder.IsRun(path) ? [new RunFolder(path)] : RunFolder.Find(path);
        var lineages = folders.Select(f => Ancestry(f, wanted)).ToList();
        Console.WriteLine($"{lineages.Count} run(s), {lineages.Sum(l => l.Saved.Count * l.Saved.Count)} pairs of generations, {worlds} worlds each");

        var duels = Evolution.Duel.Run(lineages, worlds, new ParallelOptions { MaxDegreeOfParallelism = Cores(a) });
        for (int i = 0; i < duels.Count; i++)
            folders[i].SaveDuel(duels[i]);
        ReportText.Duels(path, [.. lineages.Zip(duels)]);
    }

    /// <summary>The creatures of a run's checkpoints and its final ones, to be compared under the final rules.</summary>
    private static Lineage Ancestry(RunFolder folder, int[]? wanted)
    {
        var recipe = new Phases(folder.LoadRecipe()).Final;
        // A checkpoint of the last generation holds the final genomes once more.
        var generations = folder.Checkpoints().Where(g => g < recipe.Evolution.Generations - 1).ToList();
        if (wanted?.Except(generations).ToList() is { Count: > 0 } missing)
            throw new UserError($"{folder.Location} has no checkpoint of generation {string.Join(", ", missing)}. Available: {string.Join(", ", generations)}");
        if (wanted is not null) generations = [.. wanted.Order()];
        if (generations.Count == 0)
            throw new UserError($"{folder.Location} has no checkpoints, only final genomes. Set output.checkpointEvery and run it again.");
        List<(string, Genomes)> saved = [.. generations.Select(g => ($"{g}", folder.LoadGenomes(RunFolder.CheckpointName(g)))),
            (RunFolder.FinalGenomes, folder.LoadGenomes(RunFolder.FinalGenomes))];
        foreach (var (_, genomes) in saved)
        {
            RunFolder.CheckFit(recipe, genomes);
            if (genomes.Prey.Length == 0 || genomes.Predators.Length == 0)
                throw new UserError($"In {folder.Location} only one species evolves. A duel needs both.");
        }
        return new Lineage(recipe, saved);
    }

    public static void Render(string[] words)
    {
        var a = new Arguments(words, ["genomes", "out", "steps", "every", "size", "world"], []);
        var folder = new RunFolder(a.Single("run folder"));
        var (which, recipe, genomes) = Evolved(a, folder);
        string output = a.Text("out") ?? Path.Combine(folder.Location, "frames");
        int frames = FrameRenderer.Render(recipe, genomes, output,
            a.Number("steps", recipe.World.Steps), Math.Max(1, a.Number("every", 2)), Math.Clamp(a.Number("size", 720), 100, 4000), a.Number("world", 1));
        Console.WriteLine($"{frames} frames in {output}");
        Console.WriteLine($"ffmpeg -framerate 25 -i \"{Path.Combine(output, "frame-%05d.png")}\" -c:v libx264 -pix_fmt yuv420p \"{Path.Combine(folder.Location, which + ".mp4")}\"");
    }

    public static void Scout(string[] words)
    {
        var a = new Arguments(words, ["for", "genomes", "worlds", "best", "threads"], []);
        var (_, recipe, genomes) = Evolved(a, new RunFolder(a.Single("run folder")));
        var quarries = Films.Scout.Quarries.Where(q => q.Possible(recipe)).ToList();
        if (a.Text("for") is { } name)
            quarries = [quarries.Find(q => q.Name == name) ?? throw new UserError($"Cannot look for \"{name}\" in this run. Possible: {string.Join(", ", quarries.Select(q => q.Name))}")];
        foreach (var quarry in quarries)
        {
            Console.WriteLine($"{quarry.Name}: {quarry.Description}");
            var finds = Films.Scout.Search(recipe, genomes, quarry, Math.Max(1, a.Number("worlds", 100)), Math.Max(1, a.Number("best", 3)), new ParallelOptions { MaxDegreeOfParallelism = Cores(a) });
            foreach (var f in finds)
                Console.WriteLine($"  \"world\": {f.World}, \"follow\": \"{f.Creature}\", step {f.Step}: {f.Note}");
            if (finds.Count == 0) Console.WriteLine("  nothing found");
        }
    }

    public static void Film(string[] words)
    {
        var a = new Arguments(words, ["out", "fps", "height", "stills", "at", "threads"], ["no-frames"]);
        string path = a.Single("film file");
        var files = Directory.Exists(path) ? [.. Directory.EnumerateFiles(path, "*.json").Order()] : new List<string> { path };
        if (files.Count == 0) throw new UserError($"No film files in {path}");
        string output = a.Text("out") ?? Path.Combine("runs", "films");
        int fps = Math.Clamp(a.Number("fps", 60), 1, 240), height = Math.Clamp(a.Number("height", 1080), 90, 4320), threads = Cores(a);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = threads };
        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file), target = Path.Combine(output, name);
            Film film;
            try { film = new Film(FilmScript.Load(file), fps); }
            catch (UserError e) when (!e.Message.StartsWith(file)) { throw new UserError($"{file}: {e.Message}"); }
            foreach (string warning in film.Warnings()) Console.WriteLine($"{name}: {warning}");
            if (a.Text("at") is { } moments)
            {
                foreach (string moment in moments.Split(','))
                    Studio.SaveStill(film, fps, float.TryParse(moment, CultureInfo.InvariantCulture, out float second) ? second : throw new UserError($"Cannot read --at \"{moments}\". Use for example 12.5,30."), height, $"{target}-{moment}s.png");
                Console.WriteLine($"{target}-...s.png");
            }
            else if (a.Number("stills", 0) is > 0 and var count)
            {
                Studio.SaveContactSheet(film, fps, count, $"{target}-stills.png", parallel);
                Console.WriteLine($"{target}-stills.png: {film.Seconds:0.0} s");
            }
            else
            {
                bool keep = !a.Has("no-frames");
                if (keep) Studio.SaveFrames(film, target, height, parallel);
                bool video = keep ? Studio.Encode(film, target, $"{target}.mp4", fps, threads) : Studio.Stream(film, $"{target}.mp4", fps, height, threads);
                Console.WriteLine(video ? $"{target}.mp4: {film.Seconds:0.0} s, {film.Frames} frames"
                    : $"{(keep ? $"{film.Frames} frames in {target}. " : "")}To make a video, install ffmpeg and repeat this.");
                if (film.Contents.Count() > 1)
                    foreach (var (second, title) in film.Contents) Console.WriteLine($"{(int)second / 60}:{(int)second % 60:00} {(title.Length > 0 ? title : "End")}");
            }
        }
    }

    public static void Thumbnail(string[] words)
    {
        var a = new Arguments(words, ["world", "step", "prey", "predator", "text", "design", "genomes", "out"], []);
        var (_, recipe, genomes) = Evolved(a, new RunFolder(a.Single("run folder")));
        int Needed(string option) => a.Text(option) is null ? throw new UserError($"--{option} is missing.") : a.Number(option, 0);
        var recording = new Recording(recipe, genomes, Needed("world"), $"predator {Needed("predator")}");
        var thumbnail = new Thumbnail(recording, Needed("step"), Needed("prey"), a.Text("text") ?? "");
        string output = a.Text("out") ?? Path.Combine("runs", "films", "thumbnail.png"), design = a.Text("design") ?? Films.Thumbnail.Designs[0];
        foreach (string name in design == "all" ? Films.Thumbnail.Designs : [design])
        {
            string path = design == "all" ? Path.ChangeExtension(output, null) + $"-{name}.png" : output;
            thumbnail.Save(name, path);
            Console.WriteLine(path);
        }
    }

    public static void Check(string[] words)
    {
        var a = new Arguments(words, ["set"], []);
        var recipe = RecipeLoader.Load(a.Single("recipe file"), a.Settings());
        _ = new Phases(recipe);
        Console.WriteLine(RecipeLoader.ToJson(recipe));
    }

    /// <summary>The genomes chosen with --genomes and the rules they lived under.</summary>
    private static (string Which, Recipe Recipe, Genomes Genomes) Evolved(Arguments a, RunFolder folder)
    {
        string which = a.Text("genomes") ?? RunFolder.FinalGenomes;
        var phases = new Phases(folder.LoadRecipe());
        var recipe = RunFolder.CheckpointGeneration(which) is { } generation ? phases.At(generation) : phases.Final;
        var genomes = folder.LoadGenomes(which);
        RunFolder.CheckFit(recipe, genomes);
        return (which, recipe, genomes);
    }

    private static Batch BatchFor(Arguments a) =>
        new(Cores(a), a.Text("jobs") is null ? null : Math.Max(1, a.Number("jobs", 1)), a.Has("overwrite"));

    private static int Cores(Arguments a) => Math.Max(1, a.Number("threads", Environment.ProcessorCount));
}
