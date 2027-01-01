using HerdSim.Brains;
using HerdSim.Evolution;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Output;

/// <summary>The main results of a run, for quick reading and for comparing many runs.</summary>
public sealed class Summary
{
    /// <summary>Prey count as clustered when their density stays at least this many times above random.</summary>
    public const double ClusteredDensity = 3;
    /// <summary>
    /// Clustered prey count as herding if density falls below this share once they cannot see each other.
    /// Otherwise something else, such as a food patch, brings them together.
    /// </summary>
    public const double HerdingDrop = 0.75;

    public string Name { get; set; } = "";
    public int Seed { get; set; }
    public int Generations { get; set; }
    public double Seconds { get; set; }
    public bool Herding { get; set; }
    public bool Clustered { get; set; }
    /// <summary>Whether deliberate alarm calls work without any help from the rules. Missing if prey cannot call on purpose.</summary>
    public bool? AlarmCalls { get; set; }
    /// <summary>Whether prey run because their neighbours do. Missing if they cannot see how fast neighbours move.</summary>
    public bool? EscapeTogether { get; set; }
    /// <summary>Whether predators creep up on prey before they charge. Missing if slow predators are noticed as early as fast ones.</summary>
    public bool? Stalking { get; set; }
    /// <summary>Whether predators depend on each other to hunt. Missing if they hunt alone or in continuous mode.</summary>
    public bool? PackHunting { get; set; }
    /// <summary>Whether prey find out during their lives which food is poisonous. Missing without poison.</summary>
    public bool? Learning { get; set; }
    /// <summary>Whether prey seek rocks and keep them between themselves and predators. Missing without rocks or predators.</summary>
    public bool? TakingCover { get; set; }
    /// <summary>Whether predators find out during their lives which prey are poisonous. Missing without poisonous prey.</summary>
    public bool? PredatorsLearn { get; set; }
    /// <summary>Whether poisonous prey gain from looking different from harmless ones. Missing if looks do not evolve.</summary>
    public bool? WarningColours { get; set; }
    /// <summary>Whether harmless prey gain from looking like poisonous ones. Missing if looks do not evolve.</summary>
    public bool? Mimicry { get; set; }
    /// <summary>Prey density when prey cannot see each other, as a share of the normal density. Missing without assays.</summary>
    public double? BlindDensityShare { get; set; }
    /// <summary>
    /// How choosy predators are when they neither remember nor learn, as a share of how choosy they usually are. Missing without assays or
    /// poisonous prey.
    /// </summary>
    public double? NaiveChoosinessShare { get; set; }
    /// <summary>Average metrics over the first and last fifth of the run.</summary>
    public Dictionary<string, double> Start { get; set; } = [];
    public Dictionary<string, double> End { get; set; } = [];
    /// <summary>For each assay: change of the prey's death rate and of their score, both with a 95% interval, and kills per predator.</summary>
    public Dictionary<string, Outcome> Assays { get; set; } = [];
    /// <summary>Average gene values of readable brains.</summary>
    public Dictionary<string, double>? PreyGenes { get; set; }
    public Dictionary<string, double>? PredatorGenes { get; set; }

    /// <summary>
    /// Share of good food in each twentieth of a life, 0.5 = prey cannot tell: as they are, and when they neither remember nor
    /// learn. Missing without poison.
    /// </summary>
    public Dictionary<string, double[]>? GoodFoodByAge { get; set; }

    /// <summary>
    /// How much more readily predators pick harmless prey than poisonous ones for a first bite in each twentieth of a life, 1 = no difference: as they
    /// are, and when they neither remember nor learn. Missing without poisonous prey.
    /// </summary>
    public Dictionary<string, double[]>? ChoosinessByAge { get; set; }

    /// <summary>Values are missing where they are undefined, such as a change of the death rate if nobody died.</summary>
    public sealed record Outcome(double? Ratio, double? Low, double? High, double KillsPerPredator,
        double? ScoreChange = null, double? ScoreLow = null, double? ScoreHigh = null, Change? Predators = null, Change? Poisonous = null, Change? Harmless = null);

    public static Summary Create(Recipe recipe, Dictionary<string, double[]> metrics, Genomes genomes, IReadOnlyList<AssayResult> assays, double seconds)
    {
        int rows = metrics["generation"].Length, window = Math.Max(1, rows / 5);
        Dictionary<string, double> Average(int from) => metrics.Where(m => m.Key != "generation")
            .ToDictionary(m => m.Key, m => Math.Round(m.Value.Skip(from).Take(window).Average(), 4));
        var end = Average(rows - window);
        var final = new Phases(recipe).Final;
        double? Density(string assay) => assays.FirstOrDefault(a => a.Name == assay)?.Total.Ratio(Count.PreyDensity, Count.PreySamples);
        double? share = Density(Evolution.Assays.PreyBlind) / Density(Evolution.Assays.Unchanged);
        if (share is { } value && !double.IsFinite(value)) share = null;
        double? Choosy(string assay) => assays.FirstOrDefault(a => a.Name == assay)?.Total is { } t
            ? Tally.Choosiness(t[Count.HarmlessChosen], t[Count.PoisonousChosen], t[Count.HarmlessChosenByChance]) : null;
        double? naive = recipe.Defence.Poisonous == 0 ? null : Choosy(Evolution.Assays.PredatorsNaive) / Choosy(Evolution.Assays.Unchanged);
        var outcomes = assays.Where(a => a.Name != Evolution.Assays.Unchanged).Select(a => (a.Name, Outcome: ToOutcome(a)))
            .Where(a => a.Outcome.Ratio is not null || a.Outcome.ScoreChange is not null).ToDictionary(a => a.Name, a => a.Outcome);
        return new Summary
        {
            Name = recipe.Name,
            Seed = recipe.Seed,
            Generations = rows,
            Seconds = Math.Round(seconds, 1),
            Clustered = end["preyDensity"] >= ClusteredDensity,
            Herding = end["preyDensity"] >= ClusteredDensity && (share ?? 0) < HerdingDrop,
            AlarmCalls = Verdicts.AlarmCalls(final, end, outcomes),
            EscapeTogether = Verdicts.EscapeTogether(final, end, outcomes),
            Stalking = Verdicts.Stalking(final, end, outcomes),
            PackHunting = Verdicts.PackHunting(final, outcomes),
            Learning = Verdicts.Learning(final, end, outcomes),
            TakingCover = Verdicts.TakingCover(final, end, outcomes),
            PredatorsLearn = Verdicts.PredatorsLearn(final, naive, outcomes),
            NaiveChoosinessShare = naive is { } ratio ? Math.Round(ratio, 3) : null,
            WarningColours = Verdicts.WarningColours(final, end, outcomes),
            Mimicry = Verdicts.Mimicry(final, end, outcomes),
            BlindDensityShare = share is { } known ? Math.Round(known, 3) : null,
            Start = Average(0),
            End = end,
            Assays = outcomes,
            GoodFoodByAge = recipe.Food.Poison == 0 ? null : assays.Where(a => a.Name is Evolution.Assays.Unchanged or Evolution.Assays.PreyNaive)
                .ToDictionary(a => a.Name, a => Enumerable.Range(0, Tally.LifeParts).Select(part => GoodShare(a.Total.Meals(part))).ToArray()),
            ChoosinessByAge = recipe.Defence.Poisonous == 0 ? null : assays.Where(a => a.Name is Evolution.Assays.Unchanged or Evolution.Assays.PredatorsNaive)
                .ToDictionary(a => a.Name, a => Enumerable.Range(0, Tally.LifeParts).Select(part => Choosiness(a.Total.Choices(part))).ToArray()),
            PreyGenes = AverageGenes(Brain.ForPrey(recipe), genomes.Prey),
            PredatorGenes = AverageGenes(Brain.ForPredators(recipe), genomes.Predators),
        };
    }

    private static Outcome ToOutcome(AssayResult a)
    {
        // Undefined numbers have no JSON form.
        static (double?, double?, double?) Known(double value, double low, double high) =>
            double.IsFinite(value) && double.IsFinite(low) && double.IsFinite(high) ? (Math.Round(value, 3), Math.Round(low, 3), Math.Round(high, 3)) : (null, null, null);
        var (ratio, low, high) = Known(a.HazardRatio, a.Low, a.High);
        var (change, changeLow, changeHigh) = Known(a.ScoreChange, a.ScoreLow, a.ScoreHigh);
        static Change? Rounded(Change? c) => c is null || !double.IsFinite(c.Value + c.Low + c.High) ? null : new Change(Math.Round(c.Value, 3), Math.Round(c.Low, 3), Math.Round(c.High, 3));
        return new Outcome(ratio, low, high, Math.Round(a.Total.Ratio(Count.Kills, Count.PredatorsAtStart), 3), change, changeLow, changeHigh,
            Rounded(a.Predators), Rounded(a.Poisonous), Rounded(a.Harmless));
    }

    private static double Choosiness((int Harmless, int Poisonous, double ByChance) bites) => Math.Round(Tally.Choosiness(bites.Harmless, bites.Poisonous, bites.ByChance), 2);

    private static double GoodShare((int Good, int Poison) meals) => Math.Round(meals.Good / Math.Max(1.0, meals.Good + meals.Poison), 3);

    private static Dictionary<string, double>? AverageGenes(IBrain brain, float[][] genomes) =>
        brain.GeneNames is not { } names || genomes.Length == 0
            ? null
            : names.Select((name, k) => (name, value: Math.Round(genomes.Average(g => (double)g[k]), 3))).ToDictionary(x => x.name, x => x.value);
}
