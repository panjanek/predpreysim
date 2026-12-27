using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Evolution;

/// <summary>The evolved genomes of both species.</summary>
public sealed record Genomes(float[][] Prey, float[][] Predators);

/// <summary>Places genomes into worlds, runs the worlds and hands back each genome's average fitness.</summary>
public sealed class Evaluation
{
    /// <summary>Continuous worlds start scattered and nearly empty; this many epochs pass before measuring.</summary>
    private const int SettlingEpochs = 4;

    private readonly int[][] _prey, _predators;
    private readonly Arena[] _arenas;
    private readonly int _preyScripted, _predatorsScripted;

    private Evaluation(int[][] prey, int[][] predators, int preyScripted, int predatorsScripted)
    {
        (_prey, _predators, _preyScripted, _predatorsScripted) = (prey, predators, preyScripted, predatorsScripted);
        _arenas = new Arena[prey.Length];
    }

    public IReadOnlyList<Arena> Arenas => _arenas;

    /// <summary>Prepares worlds without running them. World number w always gets seed (seed, w), whatever the thread count.</summary>
    public static (Evaluation Evaluation, Action<int> RunWorld) Prepare(
        Recipe recipe, IBrain preyBrain, IBrain predatorBrain, Genomes genomes, int worlds, ulong seed, Handicap handicap = default)
    {
        var rng = new Rng(Rng.Seed((long)seed, -1));
        int preyScripted = recipe.Prey.Scripted, predatorsScripted = Math.Min(recipe.Predator.Scripted, recipe.Predator.Count);
        var evaluation = new Evaluation(
            Seats(recipe.Prey, preyScripted, genomes.Prey, worlds, ref rng),
            Seats(recipe.Predator, predatorsScripted, genomes.Predators, worlds, ref rng),
            preyScripted, predatorsScripted);

        return (evaluation, w =>
        {
            var cast = new Cast(preyBrain, predatorBrain,
                Fill(preyScripted, evaluation._prey[w], genomes.Prey), Fill(predatorsScripted, evaluation._predators[w], genomes.Predators));
            bool continuous = recipe.Evolution.Mode == EvolutionMode.Continuous;
            var arena = new Arena(recipe, cast, Rng.Seed((long)seed, w), handicap, continuous);
            if (continuous)
            {
                arena.Run(SettlingEpochs * recipe.World.Steps);
                arena.TakeTally();
            }
            arena.Run(recipe.World.Steps);
            evaluation._arenas[w] = arena;
        });
    }

    public static Evaluation Run(Recipe recipe, IBrain preyBrain, IBrain predatorBrain, Genomes genomes, int worlds, ulong seed,
        ParallelOptions parallel, Handicap handicap = default)
    {
        var (evaluation, runWorld) = Prepare(recipe, preyBrain, predatorBrain, genomes, worlds, seed, handicap);
        Parallel.For(0, worlds, parallel, runWorld);
        return evaluation;
    }

    public double[] PreyFitness(int population) => Average(_prey, population, (arena, k) => arena.Fitness[_preyScripted + k]);

    public double[] PredatorFitness(int population) => Average(_predators, population, (arena, k) => arena.Fitness[arena.PredatorStart + _predatorsScripted + k]);

    public Tally Total()
    {
        var total = new Tally();
        foreach (var arena in _arenas)
            total.Add(arena.Tally);
        return total;
    }

    private static int[][] Seats(SpeciesRecipe species, int scripted, float[][] genomes, int worlds, ref Rng rng)
    {
        int evolving = genomes.Length == 0 ? 0 : Math.Max(0, species.Count - scripted);
        return Breeding.Compose(worlds, evolving, genomes.Length, species.Grouping, species.FamilySize, ref rng);
    }

    private static float[]?[] Fill(int scripted, int[] seats, float[][] genomes) =>
        [.. Enumerable.Repeat<float[]?>(null, scripted), .. seats.Select(s => genomes[s])];

    private double[] Average(int[][] seats, int population, Func<Arena, int, float> fitness)
    {
        var sum = new double[population];
        var count = new int[population];
        for (int w = 0; w < _arenas.Length; w++)
            for (int k = 0; k < seats[w].Length; k++)
            {
                sum[seats[w][k]] += fitness(_arenas[w], k);
                count[seats[w][k]]++;
            }
        for (int i = 0; i < population; i++)
            sum[i] /= Math.Max(1, count[i]);
        return sum;
    }
}
