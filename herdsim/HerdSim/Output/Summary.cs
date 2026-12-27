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

    /// <summary>
    /// Deliberate calls count as alarm calls when prey make them at least this often while a predator is in view,
    /// this many times as often as otherwise, and die more when they cannot hear them or hear them late.
    /// </summary>
    public const double AlarmRate = 0.03, AlarmContrast = 5;

    public string Name { get; set; } = "";
    public int Seed { get; set; }
    public int Generations { get; set; }
    public double Seconds { get; set; }
    public bool Herding { get; set; }
    public bool Clustered { get; set; }
    /// <summary>Whether deliberate alarm calls work without any help from the rules. Missing if prey cannot call on purpose.</summary>
    public bool? AlarmCalls { get; set; }
    /// <summary>Prey density when prey cannot see each other, as a share of the normal density. Missing without assays.</summary>
    public double? BlindDensityShare { get; set; }
    /// <summary>Average metrics over the first and last fifth of the run.</summary>
    public Dictionary<string, double> Start { get; set; } = [];
    public Dictionary<string, double> End { get; set; } = [];
    /// <summary>For each assay: change of the prey's death rate with a 95% interval, and kills per predator.</summary>
    public Dictionary<string, Outcome> Assays { get; set; } = [];
    /// <summary>Average gene values of readable brains.</summary>
    public Dictionary<string, double>? PreyGenes { get; set; }
    public Dictionary<string, double>? PredatorGenes { get; set; }

    public sealed record Outcome(double Ratio, double Low, double High, double KillsPerPredator);

    public static Summary Create(Recipe recipe, Dictionary<string, double[]> metrics, Genomes genomes, IReadOnlyList<AssayResult> assays, double seconds)
    {
        int rows = metrics["generation"].Length, window = Math.Max(1, rows / 5);
        Dictionary<string, double> Average(int from) => metrics.Where(m => m.Key != "generation")
            .ToDictionary(m => m.Key, m => Math.Round(m.Value.Skip(from).Take(window).Average(), 4));
        var end = Average(rows - window);
        double? Density(string assay) => assays.FirstOrDefault(a => a.Name == assay)?.Total.Ratio(Count.PreyDensity, Count.PreySamples);
        double? share = Density(Evolution.Assays.PreyBlind) / Density(Evolution.Assays.Unchanged);
        if (share is { } value && !double.IsFinite(value)) share = null;
        // Undefined ratios (nobody died) have no JSON form and carry no information.
        var outcomes = assays.Where(a => a.Name != Evolution.Assays.Unchanged && double.IsFinite(a.HazardRatio) && double.IsFinite(a.Low) && double.IsFinite(a.High))
            .ToDictionary(a => a.Name, a => new Outcome(
                Math.Round(a.HazardRatio, 3), Math.Round(a.Low, 3), Math.Round(a.High, 3), Math.Round(a.Total.Ratio(Count.Kills, Count.PredatorsAtStart), 3)));
        return new Summary
        {
            Name = recipe.Name,
            Seed = recipe.Seed,
            Generations = rows,
            Seconds = Math.Round(seconds, 1),
            Clustered = end["preyDensity"] >= ClusteredDensity,
            Herding = end["preyDensity"] >= ClusteredDensity && (share ?? 0) < HerdingDrop,
            AlarmCalls = HasAlarmCalls(new Phases(recipe).Final.Signals, end, outcomes),
            BlindDensityShare = share is { } known ? Math.Round(known, 3) : null,
            Start = Average(0),
            End = end,
            Assays = outcomes,
            PreyGenes = AverageGenes(Brain.Create(recipe.Prey), genomes.Prey),
            PredatorGenes = AverageGenes(Brain.Create(recipe.Predator), genomes.Predators),
        };
    }

    private static bool? HasAlarmCalls(SignalRecipe final, Dictionary<string, double> end, Dictionary<string, Outcome> assays)
    {
        if (!final.Enabled || !final.Voluntary) return null;
        bool unaided = final.CalmVoice >= 1 && (final.Involuntary <= 0 || final.InvoluntaryShare <= 0);
        double threatened = end.GetValueOrDefault("callThreatened"), calm = end.GetValueOrDefault("callCalm");
        bool Protects(string assay) => assays.TryGetValue(assay, out var outcome) && outcome.Low > 1;
        return unaided && threatened >= AlarmRate && threatened > AlarmContrast * calm
            && Protects(Evolution.Assays.Deaf) && Protects(Evolution.Assays.DelayedSignals);
    }

    private static Dictionary<string, double>? AverageGenes(IBrain brain, float[][] genomes) =>
        brain.GeneNames is not { } names || genomes.Length == 0
            ? null
            : names.Select((name, k) => (name, value: Math.Round(genomes.Average(g => (double)g[k]), 3))).ToDictionary(x => x.name, x => x.value);
}
