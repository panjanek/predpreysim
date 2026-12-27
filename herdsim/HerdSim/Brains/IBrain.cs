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

    /// <summary>Overwrites parts of the child with matching parts of the other parent.</summary>
    void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng);
}

public static class Brain
{
    public static IBrain Create(SpeciesRecipe species) => species.Brain switch
    {
        BrainKind.Neural => new NeuralBrain(species.HiddenNeurons, Senses.CountFor(species), species.Symmetric),
        BrainKind.Rules => new RuleBrain(motionSenses: Senses.CountFor(species) > Senses.BasicCount),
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
