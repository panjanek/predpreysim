using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using HerdSim.Simulation;

namespace HerdSim.Brains;

/// <summary>
/// One hidden layer with tanh. Two of the outputs feed back as memory. A symmetric brain also thinks about the mirror image
/// of what it senses and averages both answers, so whatever it does on the left it does mirrored on the right.
/// </summary>
/// <param name="hidden">Neurons in the hidden layer, a multiple of 8.</param>
/// <param name="inputs">How many of the senses it receives, a multiple of 8.</param>
public sealed class NeuralBrain(int hidden, int inputs = Senses.BasicCount, bool symmetric = false) : IBrain
{
    private const int Out = Actions.Count;

    public int GenomeSize => hidden * inputs + Out * (hidden + 1);

    public IReadOnlyList<string>? GeneNames => null;

    public float[] Random(ref Rng rng)
    {
        var genome = new float[GenomeSize];
        for (int i = 0; i < genome.Length; i++)
            genome[i] = rng.Gaussian() * 0.6f;
        return genome;
    }

    public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions)
    {
        Respond(genome, senses, actions);
        if (!symmetric) return;
        Span<float> mirrored = stackalloc float[inputs], other = stackalloc float[Out];
        Senses.Mirror(senses, mirrored);
        Respond(genome, mirrored, other);
        for (int o = 0; o < Out; o++)
            actions[o] = (actions[o] + (o == Actions.Turn ? -other[o] : other[o])) / 2;
    }

    [SkipLocalsInit]
    private void Respond(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions)
    {
        Span<float> layer = stackalloc float[hidden];
        ref float g = ref MemoryMarshal.GetReference(genome);
        ref float s = ref MemoryMarshal.GetReference(senses);
        ref float h = ref MemoryMarshal.GetReference(layer);

        for (int n = 0; n < hidden; n++)
        {
            var sum = Vector256<float>.Zero;
            for (int i = 0; i < inputs; i += 8)
                sum = Vector256.FusedMultiplyAdd(Vector256.LoadUnsafe(ref g, (nuint)(n * inputs + i)), Vector256.LoadUnsafe(ref s, (nuint)i), sum);
            layer[n] = Vector256.Sum(sum);
        }
        for (int n = 0; n < hidden; n += 8)
            Tanh(Vector256.LoadUnsafe(ref h, (nuint)n)).StoreUnsafe(ref h, (nuint)n);

        int at = hidden * inputs;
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
            other.Slice(n * inputs, inputs).CopyTo(child.Slice(n * inputs, inputs));
            for (int o = 0; o < Out; o++)
            {
                int weight = hidden * inputs + o * (hidden + 1) + n;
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
