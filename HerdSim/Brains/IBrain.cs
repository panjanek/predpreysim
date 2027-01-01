using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Brains;

/// <summary>A creature model: turns a genome and sensed inputs into actions, and knows how its genomes mix.</summary>
public interface IBrain
{
    int GenomeSize { get; }

    /// <summary>One name per gene if single genes are meaningful, otherwise null.</summary>
    IReadOnlyList<string>? GeneNames { get; }

    float[] Random(ref Rng rng);

    void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions);

    /// <summary>How many numbers the brain needs to keep what a creature learned. 0 if it does not learn.</summary>
    int ExperienceSize => 0;

    /// <summary>Thinks with a brain that changes during life. The reward says how good the latest experience was, from -1 to 1; 0 = nothing happened.</summary>
    void ThinkAndLearn(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions, Span<float> experience, float reward) =>
        Think(genome, senses, actions);

    /// <summary>Overwrites parts of the child with matching parts of the other parent.</summary>
    void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng);
}

public static class Brain
{
    public static IBrain ForPrey(Recipe recipe)
    {
        var brain = Create(recipe.Prey, Senses.ForPrey(recipe));
        return recipe.Defence.LooksEvolve != Looks.None ? new BodyBrain(brain) : brain;
    }

    public static IBrain ForPredators(Recipe recipe) => Create(recipe.Predator, Senses.ForPredators(recipe));

    private static IBrain Create(SpeciesRecipe species, int senses) => species.Brain switch
    {
        BrainKind.Neural => new NeuralBrain(species.HiddenNeurons, senses, species.Symmetric, species.Learns),
        BrainKind.Rules => new RuleBrain(motionSenses: senses > Senses.BasicCount),
        _ => throw new ArgumentOutOfRangeException(nameof(species)),
    };

    /// <summary>Nudges a random share of the genes; one nudge in ten is four times larger.</summary>
    public static void Mutate(Span<float> genome, EvolutionRecipe evolution, ref Rng rng)
    {
        // Short genomes would otherwise often be copied unchanged.
        float rate = MathF.Max(evolution.MutationRate, 3f / genome.Length);
        foreach (ref float gene in genome)
            if (rng.Chance(rate))
                gene += rng.Gaussian() * evolution.MutationSize * (rng.Chance(0.1f) ? 4 : 1);
    }
}
