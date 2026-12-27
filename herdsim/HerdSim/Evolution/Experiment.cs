using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Evolution;

/// <summary>Receives results while an experiment runs.</summary>
public interface IObserver
{
    void Generation(int generation, Tally tally);
    void Checkpoint(int generation, Genomes genomes);
}

/// <summary>Evolves creatures as the recipe says and returns the final genomes.</summary>
public static class Experiment
{
    public static Genomes Run(Recipe recipe, IObserver observer, ParallelOptions parallel) =>
        recipe.Evolution.Mode == EvolutionMode.Continuous
            ? RunContinuous(recipe, observer, parallel)
            : RunGenerations(recipe, observer, parallel);

    private static Genomes RunGenerations(Recipe recipe, IObserver observer, ParallelOptions parallel)
    {
        var phases = new Phases(recipe);
        IBrain preyBrain = Brain.Create(recipe.Prey), predatorBrain = Brain.Create(recipe.Predator);
        int islands = recipe.Evolution.Islands, worlds = recipe.Evolution.Worlds / islands;
        var rng = new Rng(Rng.Seed(recipe.Seed));
        var population = new Genomes[islands];
        for (int i = 0; i < islands; i++)
            population[i] = new Genomes(
                Breeding.Founders(preyBrain, Evolving(recipe.Prey) / islands, ref rng),
                Breeding.Founders(predatorBrain, Evolving(recipe.Predator) / islands, ref rng));

        for (int g = 0; g < recipe.Evolution.Generations; g++)
        {
            var now = phases.At(g);
            bool training = g < recipe.Evolution.TrainingGenerations;
            var trials = population.Select((genomes, island) => training
                ? Train(now, preyBrain, predatorBrain, genomes, worlds, seed: [recipe.Seed, g, island])
                : Meet(now, preyBrain, predatorBrain, genomes, worlds, seed: [recipe.Seed, g, island])).ToArray();
            // One flat loop over all islands keeps every core busy.
            var runs = trials.SelectMany(t => t.Runs).ToArray();
            Parallel.For(0, runs.Length * worlds, parallel, k => runs[k / worlds](k % worlds));

            var total = new Tally();
            foreach (var evaluation in trials.SelectMany(t => new[] { t.Prey, t.Predators }).Distinct())
                total.Add(evaluation.Total());
            observer.Generation(g, total);
            if (IsCheckpoint(recipe, g))
                observer.Checkpoint(g, Together(population));
            if (g == recipe.Evolution.Generations - 1)
                break; // keep the genomes that produced the last row

            for (int i = 0; i < islands; i++)
            {
                var (prey, predators) = population[i];
                population[i] = new Genomes(
                    prey.Length == 0 ? prey : Breeding.NextGeneration(preyBrain, prey, trials[i].Prey.PreyFitness(prey.Length), now.Evolution, ref rng),
                    predators.Length == 0 ? predators : Breeding.NextGeneration(predatorBrain, predators, trials[i].Predators.PredatorFitness(predators.Length), now.Evolution, ref rng));
            }
            if (islands > 1 && (g + 1) % recipe.Evolution.MigrationEvery == 0)
                Migrate(population, recipe.Evolution.Migrants);
        }
        return Together(population);
    }

    /// <summary>The evaluations that judge each species of an island, and what runs their worlds.</summary>
    private sealed record Trial(Evaluation Prey, Evaluation Predators, Action<int>[] Runs);

    /// <summary>Both species are judged in the same worlds.</summary>
    private static Trial Meet(Recipe recipe, IBrain preyBrain, IBrain predatorBrain, Genomes genomes, int worlds, long[] seed)
    {
        var (evaluation, runWorld) = Evaluation.Prepare(recipe, preyBrain, predatorBrain, genomes, worlds, Rng.Seed(seed));
        return new Trial(evaluation, evaluation, [runWorld]);
    }

    /// <summary>Each species is judged in worlds of its own, against scripted opponents.</summary>
    private static Trial Train(Recipe recipe, IBrain preyBrain, IBrain predatorBrain, Genomes genomes, int worlds, long[] seed)
    {
        Recipe forPrey = RecipeLoader.With(recipe, []), forPredators = RecipeLoader.With(recipe, []);
        forPrey.Predator.Scripted = recipe.Predator.Count;
        forPredators.Prey.Scripted = recipe.Prey.Count;
        var prey = Evaluation.Prepare(forPrey, preyBrain, predatorBrain, genomes, worlds, Rng.Seed([.. seed, 1]));
        var predators = Evaluation.Prepare(forPredators, preyBrain, predatorBrain, genomes, worlds, Rng.Seed([.. seed, 2]));
        return new Trial(prey.Evaluation, predators.Evaluation, [prey.RunWorld, predators.RunWorld]);
    }

    /// <summary>
    /// No fitness function: creatures that gather enough energy have children next to them. Worlds run side by side
    /// and occasionally exchange genomes for their newcomers.
    /// </summary>
    private static Genomes RunContinuous(Recipe recipe, IObserver observer, ParallelOptions parallel)
    {
        if (recipe.Schedule.Count > 0)
            throw new UserError("schedule is not supported in continuous mode.");
        IBrain preyBrain = Brain.Create(recipe.Prey), predatorBrain = Brain.Create(recipe.Predator);
        var rng = new Rng(Rng.Seed(recipe.Seed));
        var worlds = new Arena[recipe.Evolution.Worlds];
        for (int w = 0; w < worlds.Length; w++)
        {
            var cast = new Cast(preyBrain, predatorBrain,
                Breeding.Founders(preyBrain, recipe.Prey.Count, ref rng), Breeding.Founders(predatorBrain, recipe.Predator.Count, ref rng));
            worlds[w] = new Arena(recipe, cast, Rng.Seed(recipe.Seed, w), continuous: true);
        }

        for (int epoch = 0; epoch < recipe.Evolution.Generations; epoch++)
        {
            Parallel.For(0, worlds.Length, parallel, w => worlds[w].Run(recipe.World.Steps));
            var total = new Tally();
            foreach (var world in worlds)
                total.Add(world.TakeTally());
            observer.Generation(epoch, total);
            if (IsCheckpoint(recipe, epoch))
                observer.Checkpoint(epoch, Living(worlds));
            if (worlds.Length > 1 && (epoch + 1) % recipe.Evolution.MigrationEvery == 0)
                for (int w = 0; w < worlds.Length; w++)
                    foreach (bool prey in new[] { true, false })
                        if (Pick(worlds[w], prey, ref rng) is { } traveller)
                            worlds[(w + 1) % worlds.Length].Remember(prey, traveller);
        }
        return Living(worlds);
    }

    private static int Evolving(SpeciesRecipe s) => s.Count > s.Scripted ? s.Population : 0;

    private static bool IsCheckpoint(Recipe recipe, int generation) =>
        recipe.Output.CheckpointEvery > 0 && generation % recipe.Output.CheckpointEvery == 0;

    private static Genomes Together(Genomes[] islands) =>
        new([.. islands.SelectMany(i => i.Prey)], [.. islands.SelectMany(i => i.Predators)]);

    /// <summary>Copies the first genomes of each island, its elite, over the last ones of the next island.</summary>
    private static void Migrate(Genomes[] islands, int migrants)
    {
        var sources = islands.Select(i => (Prey: i.Prey.Take(migrants).ToArray(), Predators: i.Predators.Take(migrants).ToArray())).ToArray();
        for (int i = 0; i < islands.Length; i++)
        {
            var (prey, predators) = sources[(i + islands.Length - 1) % islands.Length];
            for (int k = 0; k < prey.Length; k++) islands[i].Prey[^(k + 1)] = (float[])prey[k].Clone();
            for (int k = 0; k < predators.Length; k++) islands[i].Predators[^(k + 1)] = (float[])predators[k].Clone();
        }
    }

    private static Genomes Living(Arena[] worlds)
    {
        float[][] Collect(Func<Arena, (int From, int To)> range) =>
            [.. worlds.SelectMany(w => Enumerable.Range(range(w).From, range(w).To - range(w).From).Where(i => w.Alive[i]).Select(i => w.Genomes[i]!))];
        return new Genomes(Collect(w => (0, w.PreySlots)), Collect(w => (w.PredatorStart, w.Slots)));
    }

    private static float[]? Pick(Arena world, bool prey, ref Rng rng)
    {
        var (from, to) = prey ? (0, world.PreySlots) : (world.PredatorStart, world.Slots);
        var living = Enumerable.Range(from, to - from).Where(i => world.Alive[i]).ToArray();
        return living.Length == 0 ? null : world.Genomes[living[rng.Below(living.Length)]];
    }
}
