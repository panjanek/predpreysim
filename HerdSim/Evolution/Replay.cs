using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Evolution;

/// <summary>Worlds for looking at evolved creatures. The same number always gives the same world, in frames, films and searches alike.</summary>
public static class Replay
{
    /// <param name="listen">Wraps the brains, to note what goes through them.</param>
    public static Arena World(Recipe recipe, Genomes genomes, int world, Handicap handicap = default, Func<IBrain, IBrain>? listen = null)
    {
        var rng = new Rng(Rng.Seed(recipe.Seed, world, 555));
        static int Evolving(SpeciesRecipe species, float[][] pool) => pool.Length == 0 ? 0 : species.Count - species.Scripted;
        static float[]?[] Fill(SpeciesRecipe species, float[][] pool, int[] seats) => [.. Enumerable.Repeat<float[]?>(null, species.Scripted), .. seats.Select(s => pool[s])];
        var prey = Breeding.ComposePrey(recipe, 1, Evolving(recipe.Prey, genomes.Prey), genomes.Prey.Length, ref rng)[0];
        var predators = Breeding.Compose(1, Evolving(recipe.Predator, genomes.Predators), genomes.Predators.Length, recipe.Predator.Grouping, recipe.Predator.FamilySize, ref rng)[0];
        listen ??= brain => brain;
        var cast = new Cast(listen(Brain.ForPrey(recipe)), listen(Brain.ForPredators(recipe)), Fill(recipe.Prey, genomes.Prey, prey), Fill(recipe.Predator, genomes.Predators, predators));
        return new Arena(recipe, cast, Rng.Seed(recipe.Seed, world, 556), handicap, continuous: recipe.Evolution.Mode == EvolutionMode.Continuous);
    }
}
