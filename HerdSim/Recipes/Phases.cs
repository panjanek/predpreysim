using HerdSim.Brains;

namespace HerdSim.Recipes;

/// <summary>The recipe in force at each generation, after applying the schedule.</summary>
public sealed class Phases
{
    private readonly List<(int From, Recipe Recipe)> _phases;

    public Phases(Recipe recipe)
    {
        _phases = [(0, recipe)];
        foreach (var step in recipe.Schedule.OrderBy(s => s.Generation))
        {
            var next = RecipeLoader.With(_phases[^1].Recipe, step.Set);
            if (Shape(next) != Shape(recipe))
                throw new UserError($"schedule at generation {step.Generation} changes a setting that must stay fixed (brains, whether they learn, get the motion senses or tell two kinds of food or prey apart, how many prey are poisonous, whether looks evolve, counts, populations, islands, mode, worlds or training).");
            _phases.Add((step.Generation, next));
        }
    }

    public Recipe At(int generation) => _phases.Last(p => p.From <= Math.Max(0, generation)).Recipe;

    /// <summary>The rules of the last generation; schedule steps after the end of the run never apply.</summary>
    public Recipe Final => At(_phases[0].Recipe.Evolution.Generations - 1);

    private static string Shape(Recipe r) => string.Join("|",
        r.Prey.Brain, r.Prey.HiddenNeurons, r.Prey.Symmetric, Senses.ForPrey(r), r.Prey.Learns, r.Prey.Population, r.Prey.Count,
        r.Predator.Brain, r.Predator.HiddenNeurons, r.Predator.Symmetric, Senses.ForPredators(r), r.Predator.Learns, r.Predator.Population, r.Predator.Count,
        r.Defence.Poisonous, r.Defence.LooksEvolve,
        r.Evolution.Mode, r.Evolution.Islands, r.Evolution.Worlds, r.Evolution.Generations, r.Evolution.TrainingGenerations,
        r.Ecology.MaxPrey, r.Ecology.MaxPredators);
}
