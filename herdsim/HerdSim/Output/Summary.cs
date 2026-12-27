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
        return new Summary
        {
            Name = recipe.Name,
            Seed = recipe.Seed,
            Generations = rows,
            Seconds = Math.Round(seconds, 1),
            Clustered = end["preyDensity"] >= ClusteredDensity,
            Herding = end["preyDensity"] >= ClusteredDensity && (share ?? 0) < HerdingDrop,
            BlindDensityShare = share is { } known ? Math.Round(known, 3) : null,
            Start = Average(0),
            End = end,
            // Undefined ratios (nobody died) have no JSON form and carry no information.
            Assays = assays.Where(a => a.Name != Evolution.Assays.Unchanged && double.IsFinite(a.HazardRatio) && double.IsFinite(a.Low) && double.IsFinite(a.High))
                .ToDictionary(a => a.Name, a => new Outcome(
                    Math.Round(a.HazardRatio, 3), Math.Round(a.Low, 3), Math.Round(a.High, 3), Math.Round(a.Total.Ratio(Count.Kills, Count.PredatorsAtStart), 3))),
            PreyGenes = AverageGenes(Brain.Create(recipe.Prey), genomes.Prey),
            PredatorGenes = AverageGenes(Brain.Create(recipe.Predator), genomes.Predators),
        };
    }

    private static Dictionary<string, double>? AverageGenes(IBrain brain, float[][] genomes) =>
        brain.GeneNames is not { } names || genomes.Length == 0
            ? null
            : names.Select((name, k) => (name, value: Math.Round(genomes.Average(g => (double)g[k]), 3))).ToDictionary(x => x.name, x => x.value);
}
