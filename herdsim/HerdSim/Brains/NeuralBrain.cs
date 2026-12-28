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

    [SkipLocalsInit]
    public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions)
    {
        Span<float> layer = stackalloc float[2 * hidden];
        if (!symmetric)
        {
            Feel(genome, senses, senses, layer); // the second half stays unused; skipping it would save next to nothing
            Decide(genome, layer[..hidden], actions);
            Squash(actions);
            return;
        }
        Span<float> mirrored = stackalloc float[inputs], other = stackalloc float[Out];
        Senses.Mirror(senses, mirrored);
        Feel(genome, senses, mirrored, layer);
        Decide(genome, layer[..hidden], actions);
        Decide(genome, layer[hidden..], other);
        Squash(actions);
        Squash(other);
        for (int o = 0; o < Out; o++)
            actions[o] = (actions[o] + (o == Actions.Turn ? -other[o] : other[o])) / 2;
    }

    /// <summary>
    /// Fills the hidden layer, first for what is sensed and then for its mirror image. Each sum has to wait for its previous
    /// step, so four neurons and both images are added up side by side to keep the processor busy.
    /// </summary>
    private void Feel(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, ReadOnlySpan<float> mirrored, Span<float> layer)
    {
        ref float g = ref MemoryMarshal.GetReference(genome);
        ref float s = ref MemoryMarshal.GetReference(senses);
        ref float m = ref MemoryMarshal.GetReference(mirrored);
        ref float h = ref MemoryMarshal.GetReference(layer);

        for (int n = 0; n < hidden; n += 4)
        {
            Vector256<float> a = default, b = default, c = default, d = default;
            Vector256<float> mirroredA = default, mirroredB = default, mirroredC = default, mirroredD = default;
            ref float weights = ref Unsafe.Add(ref g, n * inputs);
            for (int i = 0; i < inputs; i += 8)
            {
                var sensed = Vector256.LoadUnsafe(ref s, (nuint)i);
                var image = Vector256.LoadUnsafe(ref m, (nuint)i);
                var w = Vector256.LoadUnsafe(ref weights, (nuint)i);
                a = Vector256.FusedMultiplyAdd(w, sensed, a);
                mirroredA = Vector256.FusedMultiplyAdd(w, image, mirroredA);
                w = Vector256.LoadUnsafe(ref weights, (nuint)(inputs + i));
                b = Vector256.FusedMultiplyAdd(w, sensed, b);
                mirroredB = Vector256.FusedMultiplyAdd(w, image, mirroredB);
                w = Vector256.LoadUnsafe(ref weights, (nuint)(2 * inputs + i));
                c = Vector256.FusedMultiplyAdd(w, sensed, c);
                mirroredC = Vector256.FusedMultiplyAdd(w, image, mirroredC);
                w = Vector256.LoadUnsafe(ref weights, (nuint)(3 * inputs + i));
                d = Vector256.FusedMultiplyAdd(w, sensed, d);
                mirroredD = Vector256.FusedMultiplyAdd(w, image, mirroredD);
            }
            Sums(a, b, c, d).StoreUnsafe(ref h, (nuint)n);
            Sums(mirroredA, mirroredB, mirroredC, mirroredD).StoreUnsafe(ref h, (nuint)(hidden + n));
        }
        for (int n = 0; n < 2 * hidden; n += 8)
            Tanh(Vector256.LoadUnsafe(ref h, (nuint)n)).StoreUnsafe(ref h, (nuint)n);
    }

    private static Vector128<float> Sums(Vector256<float> a, Vector256<float> b, Vector256<float> c, Vector256<float> d) =>
        Vector128.Create(Vector256.Sum(a), Vector256.Sum(b), Vector256.Sum(c), Vector256.Sum(d));

    /// <summary>The actions before squashing.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Decide(ReadOnlySpan<float> genome, ReadOnlySpan<float> layer, Span<float> actions)
    {
        ref float g = ref MemoryMarshal.GetReference(genome);
        ref float h = ref MemoryMarshal.GetReference(layer);
        int at = hidden * inputs;
        for (int o = 0; o < Out; o++, at += hidden + 1)
        {
            var sum = Vector256<float>.Zero;
            for (int n = 0; n < hidden; n += 8)
                sum = Vector256.FusedMultiplyAdd(Vector256.LoadUnsafe(ref g, (nuint)(at + n)), Vector256.LoadUnsafe(ref h, (nuint)n), sum);
            actions[o] = Vector256.Sum(sum) + genome[at + hidden];
        }
    }

    /// <summary>
    /// Kept out of the methods with vector code: some processors run MathF functions much slower while the wide registers are
    /// in use, and .NET only releases those when a method ends.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Squash(Span<float> actions)
    {
        for (int o = 0; o < Out; o++)
            actions[o] = MathF.Tanh(actions[o]);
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
