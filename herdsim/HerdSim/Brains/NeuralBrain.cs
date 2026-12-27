using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using HerdSim.Simulation;

namespace HerdSim.Brains;

/// <summary>One hidden layer with tanh. Two of the outputs feed back as memory.</summary>
public sealed class NeuralBrain(int hidden) : IBrain
{
    private const int In = Senses.Count;
    private const int Out = Actions.Count;

    public int GenomeSize => hidden * In + Out * (hidden + 1);

    public IReadOnlyList<string>? GeneNames => null;

    public float[] Random(ref Rng rng)
    {
        var genome = new float[GenomeSize];
        for (int i = 0; i < genome.Length; i++)
            genome[i] = rng.Gaussian() * 0.6f;
        return genome;
    }

    [SkipLocalsInit]
    public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions)
    {
        Span<float> layer = stackalloc float[hidden];
        ref float g = ref MemoryMarshal.GetReference(genome);
        ref float s = ref MemoryMarshal.GetReference(senses);
        ref float h = ref MemoryMarshal.GetReference(layer);

        for (int n = 0; n < hidden; n++)
        {
            var sum = Vector256<float>.Zero;
            for (int i = 0; i < In; i += 8)
                sum = Vector256.FusedMultiplyAdd(Vector256.LoadUnsafe(ref g, (nuint)(n * In + i)), Vector256.LoadUnsafe(ref s, (nuint)i), sum);
            layer[n] = Vector256.Sum(sum);
        }
        for (int n = 0; n < hidden; n += 8)
            Tanh(Vector256.LoadUnsafe(ref h, (nuint)n)).StoreUnsafe(ref h, (nuint)n);

        int at = hidden * In;
        for (int o = 0; o < Out; o++, at += hidden + 1)
        {
            var sum = Vector256<float>.Zero;
            for (int n = 0; n < hidden; n += 8)
                sum = Vector256.FusedMultiplyAdd(Vector256.LoadUnsafe(ref g, (nuint)(at + n)), Vector256.LoadUnsafe(ref h, (nuint)n), sum);
            actions[o] = MathF.Tanh(Vector256.Sum(sum) + genome[at + hidden]);
        }
    }

    /// <summary>Swaps whole neurons, incoming and outgoing weights together, so learned features survive.</summary>
    public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng)
    {
        for (int n = 0; n < hidden; n++)
        {
            if (!rng.Chance(0.5f)) continue;
            other.Slice(n * In, In).CopyTo(child.Slice(n * In, In));
            for (int o = 0; o < Out; o++)
            {
                int weight = hidden * In + o * (hidden + 1) + n;
                child[weight] = other[weight];
            }
        }
    }

    private static Vector256<float> Tanh(Vector256<float> x)
    {
        x = Vector256.Min(Vector256.Max(x, Vector256.Create(-4.97f)), Vector256.Create(4.97f));
        var x2 = x * x;
        var top = x * (Vector256.Create(135135f) + x2 * (Vector256.Create(17325f) + x2 * (Vector256.Create(378f) + x2)));
        var bottom = Vector256.Create(135135f) + x2 * (Vector256.Create(62370f) + x2 * (Vector256.Create(3150f) + x2 * 28f));
        return top / bottom;
    }
}
