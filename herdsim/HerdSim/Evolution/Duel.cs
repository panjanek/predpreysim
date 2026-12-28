using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Evolution;

/// <summary>One run's creatures from several generations, oldest first, and the rules they are compared under.</summary>
public sealed record Lineage(Recipe Recipe, IReadOnlyList<(string Generation, Genomes Genomes)> Saved);

/// <summary>
/// Pits predators of every saved generation against prey of every saved generation. While both species evolve, a steady catch may
/// hide that both improve, or that they go round in circles; meeting the opponents of another time tells these apart.
/// </summary>
/// <param name="Totals">Results by predator generation, then prey generation.</param>
/// <param name="PreyScores">
/// Average fitness of the prey, in the same order: food minus costs such as moving. Prey can lower the catch by fleeing all day and
/// still be worse off. Not a number in continuous mode, which has no fitness.
/// </param>
public sealed record Duel(IReadOnlyList<string> Generations, Tally[,] Totals, double[,] PreyScores)
{
    /// <summary>
    /// Runs every pair of generations under the rules in <see cref="Lineage.Recipe"/>. All pairs of a run start from the same
    /// positions, so differences come from the creatures and not from luck in the setup.
    /// </summary>
    public static List<Duel> Run(IReadOnlyList<Lineage> runs, int worlds, ParallelOptions parallel)
    {
        var duels = runs.Select(r => new Duel([.. r.Saved.Select(s => s.Generation)], new Tally[r.Saved.Count, r.Saved.Count], new double[r.Saved.Count, r.Saved.Count])).ToList();
        var pairs = runs.SelectMany((r, run) => Enumerable.Range(0, r.Saved.Count * r.Saved.Count)
            .Select(k => (Run: run, Predators: k / r.Saved.Count, Prey: k % r.Saved.Count))).ToList();
        var alone = new ParallelOptions { MaxDegreeOfParallelism = 1 };
        Parallel.ForEach(pairs, parallel, pair =>
        {
            var (recipe, saved) = runs[pair.Run];
            var genomes = new Genomes(saved[pair.Prey].Genomes.Prey, saved[pair.Predators].Genomes.Predators);
            var evaluation = Evaluation.Run(recipe, Brain.Create(recipe.Prey), Brain.Create(recipe.Predator),
                genomes, worlds, Rng.Seed(recipe.Seed, 888_888), alone);
            duels[pair.Run].Totals[pair.Predators, pair.Prey] = evaluation.Total();
            duels[pair.Run].PreyScores[pair.Predators, pair.Prey] = recipe.Evolution.Mode == EvolutionMode.Continuous ? double.NaN
                : evaluation.Arenas.Average(arena => arena.Fitness.Take(arena.PreySlots).Average());
        });
        return duels;
    }

    /// <summary>Prey caught per predator.</summary>
    public double Catch(int predators, int prey) => Totals[predators, prey].Ratio(Count.Kills, Count.PredatorsAtStart);

    /// <summary>Catch of one pair of generations divided by that of another. Half a kill is added to both, so that no kills at all still compare.</summary>
    public double CatchRatio((int Predators, int Prey) pair, (int Predators, int Prey) reference)
    {
        double Rate((int Predators, int Prey) p) => (Totals[p.Predators, p.Prey][Count.Kills] + 0.5) / Totals[p.Predators, p.Prey][Count.PredatorsAtStart];
        return Rate(pair) / Rate(reference);
    }
}
