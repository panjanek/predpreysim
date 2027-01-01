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
        ("learning", s => s.Learning), ("taking cover", s => s.TakingCover),
        ("predators learn", s => s.PredatorsLearn), ("warning colours", s => s.WarningColours), ("mimicry", s => s.Mimicry),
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
        var senses = summary.Assays.Where(x => !IsPack(x.Key) && x.Value.Ratio is not null).ToList();
        if (senses.Count > 0)
        {
            Console.WriteLine("\nPrey death rate when one thing changes (1 = no effect, below 1 predators catch less, 95% interval):");
            Print([["assay", "ratio", "low", "high"], .. senses.Select(x => new[] { x.Key, $"{x.Value.Ratio:F2}", $"{x.Value.Low:F2}", $"{x.Value.High:F2}" })]);
        }
        var scores = summary.Assays.Where(x => IsAboutPrey(x.Key) && x.Value.ScoreChange is not null).ToList();
        if (scores.Count > 0)
        {
            Console.WriteLine($"\nChange of the prey's score{(summary.End.TryGetValue("preyScore", out double now) ? $", now {now:F1}," : "")} when one thing changes for them (below 0 they are worse off, 95% interval):");
            Print([["assay", "change", "low", "high"], .. scores.Select(x => new[] { x.Key, Signed(x.Value.ScoreChange!.Value), Signed(x.Value.ScoreLow!.Value), Signed(x.Value.ScoreHigh!.Value) })]);
        }
        PrintKinds(summary.Assays.Where(x => x.Value.Predators is not null).Select(x => (x.Key, x.Value.Predators, x.Value.Poisonous, x.Value.Harmless)));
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
        if (summary.Learning is { } learning)
            Console.WriteLine($"Learning: {(learning ? "yes" : "no")}. {summary.End["goodFood"]:P0} of what prey ate was good; without telling the kinds apart it would be half."
                + (summary.GoodFoodByAge is { } ages && ages.TryGetValue(Evolution.Assays.Unchanged, out var shares) ? $" In each twentieth of their lives: {string.Join(' ', shares.Select(s => $"{100 * s:F0}"))} %." : ""));
        if (summary.TakingCover is { } cover)
            Console.WriteLine($"Taking cover: {(cover ? "yes" : "no")}. Prey were beside a rock {summary.End["besideRock"]:F1} times as often as at random, and then on the side away from a nearby predator {summary.End["farSide"]:F2} times as often.");
        if (summary.PredatorsLearn is { } learn)
            Console.WriteLine($"Predators learn: {(learn ? "yes" : "no")}. Where they had the choice, they picked harmless prey for a first bite {summary.End["choosiness"]:F1} times as readily as poisonous ones."
                + (summary.NaiveChoosinessShare is { } naive ? $" Without experience they were {naive:F2} times as choosy." : "")
                + (summary.ChoosinessByAge is { } parts && parts.TryGetValue(Evolution.Assays.Unchanged, out var choices) ? $" In each twentieth of their lives: {string.Join(' ', choices.Select(c => $"{c:F1}"))}." : ""));
        if (summary.WarningColours is { } warning)
            Console.WriteLine($"Warning colours: {(warning ? "yes" : "no")}. Mimicry: {(summary.Mimicry == true ? "yes" : "no")}. The average look of poisonous prey was {summary.End["lookPoisonous"]:F2}, of harmless ones {summary.End["lookHarmless"]:F2}; on average they were {summary.End["lookContrast"]:F2} apart.");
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
            name => !IsPack(name), x => x.Ratio is null ? "-" : $"{x.Ratio:F2}{(x.Low > 1 || x.High < 1 ? "*" : "")}");
        CompareAssays(groups, "\nChange of the prey's score when one thing changes for them, per seed (below 0 they are worse off, * = 95% interval excludes 0):",
            IsAboutPrey, x => x.ScoreChange is not { } change ? "-" : $"{Signed(change)}{(x.ScoreLow > 0 || x.ScoreHigh < 0 ? "*" : "")}");
        foreach (var (who, of) in new (string, Func<Summary.Outcome, Change?>)[] { ("predators'", x => x.Predators), ("poisonous prey's", x => x.Poisonous), ("harmless prey's", x => x.Harmless) })
            CompareAssays([.. groups.Where(g => g.First().Recipe.Defence.Poisonous > 0)], $"\nChange of the {who} score when predators neither remember nor learn, or prey look different to them, per seed (* = 95% interval excludes 0):",
                IsAboutPoison, x => of(x) is not { } change ? "-" : $"{Signed(change.Value)}{(change.Low > 0 || change.High < 0 ? "*" : "")}");
        CompareAssays(groups, "\nKills per predator by pack size, per seed (rising = hunting together pays):", IsPack, x => $"{x.KillsPerPredator:F2}");
        string chart = Path.Combine(root, "comparison.png");
        Charts.PerSeed(Path.GetFileName(Path.GetFullPath(root)), [.. groups.Select(g => (g.Key, g.Select(r => r.Summary.End).ToList()))], show, chart);
        Console.WriteLine($"\nChart: {chart}");
    }

    private static bool IsAboutPrey(string assay) => assay.StartsWith("prey");

    private static bool IsAboutPoison(string assay) => assay is Evolution.Assays.PredatorsForget or Evolution.Assays.PredatorsNaive or Evolution.Assays.PoisonousLookHarmless or Evolution.Assays.HarmlessLookOpposite;

    private static string[] Cells(Change? change) => change is null ? ["-", ""] : [Signed(change.Value), $"({Signed(change.Low)} to {Signed(change.High)})"];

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

    /// <summary>What changes for predators, poisonous and harmless prey, in worlds that have them.</summary>
    private static void PrintKinds(IEnumerable<(string Assay, Change? Predators, Change? Poisonous, Change? Harmless)> all)
    {
        var assays = all.Where(x => IsAboutPoison(x.Assay)).ToList();
        if (assays.Count == 0) return;
        Console.WriteLine($"\nChange of each species' score when predators neither remember nor learn, or prey look different to them (below 0 they are worse off, 95% interval):");
        Print([["assay", "predators", "", "poisonous prey", "", "harmless prey", ""], .. assays.Select(x => (string[])[x.Assay, .. Cells(x.Predators), .. Cells(x.Poisonous), .. Cells(x.Harmless)])]);
    }

    public static void Assays(IReadOnlyList<AssayResult> results)
    {
        PrintOverview(results);
        PrintKinds(results.Where(r => r.Predators is not null).Select(r => (r.Name, r.Predators, r.Poisonous, r.Harmless)));
    }

    private static void PrintOverview(IEnumerable<AssayResult> results) => Print(
    [
        ["assay", "death rate vs unchanged", "low", "high", "prey score vs unchanged", "low", "high", "kills/predator", "preyDensity", "encirclement"],
        .. results.Select(r =>
        {
            string Value(string column) => $"{Simulation.Tally.Columns.First(c => c.Name == column).Value(r.Total):F2}";
            return new[] { r.Name, $"{r.HazardRatio:F2}", $"{r.Low:F2}", $"{r.High:F2}", Signed(r.ScoreChange), Signed(r.ScoreLow), Signed(r.ScoreHigh), Value("killsPerPredator"), Value("preyDensity"), Value("encirclement") };
        }),
    ]);

    /// <summary>Averages the duels of all runs of a variant. Variants are listed one after the other.</summary>
    public static void Duels(string root, List<(Lineage Lineage, Duel Duel)> runs)
    {
        var panels = new List<(string Name, IReadOnlyList<string> Generations, double[,] Catch)>();
        foreach (var variant in runs.GroupBy(r => r.Lineage.Recipe.Name))
        {
            var duels = variant.Select(r => r.Duel).ToList();
            var generations = duels[0].Generations;
            if (duels.Any(d => !d.Generations.SequenceEqual(generations)))
                throw new UserError($"The runs of {variant.Key} saved different generations. Choose common ones with --generations.");
            int count = generations.Count, last = count - 1, met = variant.First().Lineage.Recipe.Evolution.TrainingGenerations;
            var average = new double[count, count];
            for (int p = 0; p < count; p++)
                for (int q = 0; q < count; q++)
                    average[p, q] = duels.Average(d => d.Catch(p, q));
            panels.Add(($"{variant.Key}, {duels.Count} run{(duels.Count > 1 ? "s" : "")}", generations, average));

            Console.WriteLine($"\n{panels[^1].Name}: prey caught per predator, under the rules of the last generation (rows: predators, columns: prey)");
            Print([["generation", .. generations], .. generations.Select((g, p) => new[] { g }.Concat(Enumerable.Range(0, count).Select(q => $"{average[p, q]:F2}")).ToArray())]);

            string Ratio(Func<Duel, double> of)
            {
                var (mean, low, high) = Statistics.AverageRatio([.. duels.Select(of)]);
                return double.IsNaN(low) ? $"{mean:F2}" : $"{mean:F2} ({low:F2}-{high:F2})";
            }
            string Difference(Func<Duel, double> of)
            {
                var (mean, low, high) = Statistics.Average([.. duels.Select(of)]);
                return double.IsNaN(mean) ? "-" : double.IsNaN(low) ? Signed(mean) : $"{Signed(mean)} ({Signed(low)} to {Signed(high)})";
            }
            Console.WriteLine($"\nWhat changes when the final predators or the final prey take the place of an earlier generation{(duels.Count > 1 ? " (95% interval over the runs)" : "")}:");
            Print([["generation", "caught then", "catch of final predators", "catch from final prey", "score of final prey"],
                .. Enumerable.Range(0, last).Select(g => new[] { generations[g], $"{average[g, g]:F2}", Ratio(d => d.CatchRatio((last, g), (g, g))),
                    Ratio(d => d.CatchRatio((g, last), (g, g))), Difference(d => d.PreyScores[g, last] - d.PreyScores[g, g]) })]);
            Console.WriteLine("""
                Catch of final predators above 1: predators have become better hunters since then.
                Catch from final prey below 1: prey have become harder to catch. Score above 0: they are better off, counting food and the cost of moving.
                """);
            if (met > 0)
                Console.WriteLine($"The species first met in generation {met}. Until then each trained against scripted opponents.");
        }
        string chart = Path.Combine(root, "duel.png");
        Charts.Duels(Path.GetFileName(Path.GetFullPath(root)), panels, chart);
        Console.WriteLine($"\nChart: {chart}");
    }

    /// <summary>Rounds before choosing the sign: a tiny negative number is shown as 0.00.</summary>
    public static string Signed(double value) => $"{Math.Round(value, 2) + 0.0:+0.00;-0.00;0.00}";

    private static string[] Choose(Recipe recipe, IEnumerable<string> known, string[]? columns)
    {
        if (columns is null)
            return [.. Usual,
                .. recipe.Signals is { Enabled: true, Voluntary: true } ? new[] { "callThreatened", "callCalm" } : [],
                .. recipe.Prey.SeesNeighbourMotion ? new[] { "paceWarned", "paceUnaware" } : [],
                .. recipe.Vigilance.StillVisibility < 1 ? new[] { "huntPaceMiddle", "huntPaceClose" } : [],
                .. recipe.Food.Poison > 0 ? new[] { "preyScore", "eaten", "goodFood" } : [],
                .. recipe.Defence.Poisonous > 0 ? new[] { "predatorScore", "goodBites", "choosiness", "hazardPoisonous", "hazardHarmless" } : [],
                .. recipe.Defence.LooksEvolve != Looks.None ? new[] { "lookPoisonous", "lookHarmless", "lookContrast" } : [],
                .. recipe.Rocks.Count > 0 ? new[] { "besideRock", "farSide" } : [],
                .. recipe.Hiding.Mode != HidingMode.None ? new[] { "hidingThreatened", "hidingCalm" } : [],
                .. recipe.Hunger.PreyLasts > 0 ? new[] { "preyAlive", "starved" } : [],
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
