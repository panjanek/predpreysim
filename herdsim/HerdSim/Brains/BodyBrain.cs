using HerdSim.Simulation;

namespace HerdSim.Brains;

/// <summary>A brain whose genome also carries a gene for the body: how the creature looks. The gene comes last and the brain never notices it.</summary>
public sealed class BodyBrain(IBrain brain) : IBrain
{
    public int GenomeSize => brain.GenomeSize + 1;

    public int ExperienceSize => brain.ExperienceSize;

    public IReadOnlyList<string>? GeneNames { get; } = brain.GeneNames is { } names ? [.. names, "look"] : null;

    /// <summary>From 0 to 1. The gene itself has no limits.</summary>
    public static float Look(ReadOnlySpan<float> genome) => (1 + MathF.Tanh(genome[^1])) / 2;

    public float[] Random(ref Rng rng) => [.. brain.Random(ref rng), rng.Gaussian() * 0.6f];

    public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions) => brain.Think(genome[..^1], senses, actions);

    public void ThinkAndLearn(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions, Span<float> experience, float reward) =>
        brain.ThinkAndLearn(genome[..^1], senses, actions, experience, reward);

    public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng)
    {
        brain.Cross(child[..^1], other[..^1], ref rng);
        if (rng.Chance(0.5f)) child[^1] = other[^1];
    }
}
