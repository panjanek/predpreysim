using HerdSim.Evolution;
using HerdSim.Recipes;

namespace HerdSim.Output;

/// <summary>Plain-text tables for the console, plus the matching chart.</summary>
public static class ReportText
{
    private static readonly string[] Usual = ["preyDensity", "herdSize", "preyAlignment", "hazard", "killsPerPredator", "encirclement"];

    /// <summary>Verdicts that only some recipes leave room for.</summary>
    private static readonly (string Name, Func<Summary, bool?> Of)[] SpecialVerdicts =
    [
        ("alarm calls", s => s.AlarmCalls), ("escape together", s => s.EscapeTogether), ("stalking", s => s.Stalking), ("pack hunting", s => s.PackHunting),
    ];

    public static void OneRun(RunFolder folder, string[]? columns)
    {
        var recipe = folder.LoadRecipe();
        var metrics = folder.LoadMetrics();
        var show = Choose(recipe, metrics.Keys, columns);
        Console.WriteLine($"{recipe.Name}, seed {recipe.Seed}: {recipe.Description}\n");

        int rows = metrics["generation"].Length, blocks = Math.Min(10, rows);
        var table = new List<string[]> { new[] { "generations" }.Concat(show).ToArray() };
        for (int b = 0; b < blocks; b++)
        {
            int from = b * rows / blocks, to = (b + 1) * rows / blocks;
            table.Add([$"{from}-{to - 1}", .. show.Select(c => $"{metrics[c][from..to].Average():F3}")]);
        }
        Print(table);

        var summary = folder.LoadSummary();
        var senses = summary.Assays.Where(x => !IsPack(x.Key)).ToList();
        if (senses.Count > 0)
        {
            Console.WriteLine("\nPrey death rate when one thing changes (1 = no effect, below 1 predators catch less, 95% interval):");
            Print([["assay", "ratio", "low", "high"], .. senses.Select(x => new[] { x.Key, $"{x.Value.Ratio:F2}", $"{x.Value.Low:F2}", $"{x.Value.High:F2}" })]);
        }
        var packs = summary.Assays.Where(x => IsPack(x.Key)).ToList();
        if (packs.Count > 0)
        {
            Console.WriteLine("\nKills per predator by pack size (rising = hunting together pays):");
            Print([[.. packs.Select(x => x.Key)], [.. packs.Select(x => $"{x.Value.KillsPerPredator:F2}")]]);
        }
        Console.WriteLine($"\nHerding: {(summary.Herding ? "yes" : "no")}. Prey density {summary.End["preyDensity"]:F1} in the last fifth of the run"
            + (summary.BlindDensityShare is { } share ? $"; blind to each other, prey keep {share:P0} of their density." : "."));
        if (summary.AlarmCalls is { } alarm)
            Console.WriteLine($"Deliberate alarm calls: {(alarm ? "yes" : "no")}. In the last fifth prey called {summary.End["callThreatened"]:P1} of the time with a predator in view, {summary.End["callCalm"]:P1} otherwise.");
        if (summary.EscapeTogether is { } together)
            Console.WriteLine($"Escaping together: {(together ? "yes" : "no")}. Prey moved at {summary.End["paceThreatened"]:P0} of their top speed when they saw a predator, {summary.End["paceWarned"]:P0} when only a neighbour saw one, {summary.End["paceUnaware"]:P0} otherwise.");
        if (summary.Stalking is { } stalking)
            Console.WriteLine($"Stalking: {(stalking ? "yes" : "no")}. Predators approached at {summary.End["huntPaceMiddle"]:P0} of their top speed in the outer half of the prey's sight, {summary.End["huntPaceClose"]:P0} closer by.");
        if (summary.PackHunting is { } pack)
            Console.WriteLine($"Pack hunting: {(pack ? "yes" : "no")}. Around a predator, other predators are {summary.End["predatorDensity"]:F1} times as dense as with random placement.");
        PrintGenes("Prey", summary.PreyGenes);
        PrintGenes("Predator", summary.PredatorGenes);
        string chart = Path.Combine(folder.Location, "report.png");
        Charts.OverTime($"{recipe.Name}, seed {recipe.Seed}", metrics, show, chart);
        Console.WriteLine($"\nChart: {chart}");
    }

    public static void Comparison(string root, List<RunFolder> folders, string[]? columns)
    {
        var runs = folders.Select(f => (Folder: f, Summary: f.LoadSummary(), Recipe: f.LoadRecipe())).ToList();
        var show = Choose(runs[0].Recipe, runs[0].Summary.End.Keys, columns);
        var groups = runs.GroupBy(r => r.Summary.Name).ToList();

        Console.WriteLine("Average of the last fifth of each run. Mean over seeds, then the values per seed.\n");
        var verdicts = SpecialVerdicts.Where(v => runs.Any(r => v.Of(r.Summary) is not null)).ToList();
        var table = new List<string[]> { (string[])["variant", "herding", "clustered", .. verdicts.Select(v => v.Name), .. show, "preyDensity per seed"] };
        foreach (var g in groups)
            table.Add([g.Key, $"{g.Count(r => r.Summary.Herding)}/{g.Count()}", $"{g.Count(r => r.Summary.Clustered)}/{g.Count()}",
                .. verdicts.Select(v => g.All(r => v.Of(r.Summary) is null) ? "-" : $"{g.Count(r => v.Of(r.Summary) == true)}/{g.Count()}"),
                .. show.Select(c => $"{g.Average(r => r.Summary.End[c]):F3}"),
                string.Join(' ', g.OrderBy(r => r.Summary.Seed).Select(r => $"{r.Summary.End["preyDensity"]:F1}"))]);
        Print(table);

        CompareAssays(groups, "\nPrey death rate when one thing changes, per seed (1 = no effect, below 1 predators catch less, * = 95% interval excludes 1):",
            name => !IsPack(name), x => $"{x.Ratio:F2}{(x.Low > 1 || x.High < 1 ? "*" : "")}");
        CompareAssays(groups, "\nKills per predator by pack size, per seed (rising = hunting together pays):", IsPack, x => $"{x.KillsPerPredator:F2}");
        string chart = Path.Combine(root, "comparison.png");
        Charts.PerSeed(Path.GetFileName(Path.GetFullPath(root)), [.. groups.Select(g => (g.Key, g.Select(r => r.Summary.End).ToList()))], show, chart);
        Console.WriteLine($"\nChart: {chart}");
    }

    private static bool IsPack(string assay) => assay.StartsWith(Evolution.Assays.PackPrefix);

    private static void CompareAssays(IEnumerable<IGrouping<string, (RunFolder Folder, Summary Summary, Recipe Recipe)>> variants,
        string title, Func<string, bool> include, Func<Summary.Outcome, string> cell)
    {
        var names = variants.SelectMany(g => g.SelectMany(r => r.Summary.Assays.Keys)).Distinct().Where(include).ToList();
        if (names.Count == 0) return;
        Console.WriteLine(title);
        Print([["variant", .. names], .. variants.Select(g => new[] { g.Key }.Concat(names.Select(name =>
            string.Join(' ', g.OrderBy(r => r.Summary.Seed).Select(r => r.Summary.Assays.TryGetValue(name, out var x) ? cell(x) : "-")))).ToArray())]);
    }

    public static void Assays(IEnumerable<AssayResult> results) => Print(
    [
        ["assay", "death rate vs unchanged", "low", "high", "kills/predator", "preyDensity", "encirclement"],
        .. results.Select(r =>
        {
            string Value(string column) => $"{Simulation.Tally.Columns.First(c => c.Name == column).Value(r.Total):F2}";
            return new[] { r.Name, $"{r.HazardRatio:F2}", $"{r.Low:F2}", $"{r.High:F2}", Value("killsPerPredator"), Value("preyDensity"), Value("encirclement") };
        }),
    ]);

    private static string[] Choose(Recipe recipe, IEnumerable<string> known, string[]? columns)
    {
        if (columns is null)
            return [.. Usual,
                .. recipe.Signals is { Enabled: true, Voluntary: true } ? new[] { "callThreatened", "callCalm" } : [],
                .. recipe.Prey.SeesNeighbourMotion ? new[] { "paceWarned", "paceUnaware" } : [],
                .. recipe.Vigilance.StillVisibility < 1 ? new[] { "huntPaceMiddle", "huntPaceClose" } : [],
                .. recipe.Hiding.Mode != HidingMode.None ? new[] { "hidingThreatened", "hidingCalm" } : [],
                .. recipe.Evolution.Mode == EvolutionMode.Continuous ? new[] { "preyAlive", "predatorsAlive", "newcomers" } : []];
        var unknown = columns.Except(known).ToList();
        return unknown.Count == 0 ? columns : throw new UserError($"Unknown columns: {string.Join(", ", unknown)}. Known: {string.Join(", ", known)}");
    }

    private static void PrintGenes(string species, Dictionary<string, double>? genes)
    {
        if (genes is null) return;
        Console.WriteLine($"\n{species} genes, population average:");
        Print([.. genes.Select(g => new[] { g.Key, $"{g.Value:F2}" })]);
    }

    private static void Print(List<string[]> rows)
    {
        var widths = Enumerable.Range(0, rows[0].Length).Select(k => rows.Max(r => r[k].Length)).ToArray();
        foreach (var row in rows)
            Console.WriteLine(string.Join("  ", row.Select((cell, k) => k == 0 ? cell.PadRight(widths[k]) : cell.PadLeft(widths[k]))));
    }
}
