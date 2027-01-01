namespace HerdSim.Simulation;

/// <summary>Small, fast, seedable generator (SplitMix64). A struct, so pass it by reference.</summary>
public struct Rng(ulong seed)
{
    private ulong _state = seed;

    /// <summary>Combines several numbers into one well-mixed seed.</summary>
    public static ulong Seed(params ReadOnlySpan<long> parts)
    {
        ulong hash = 0x632BE59BD9B4E019UL;
        foreach (long part in parts)
            hash = Scramble(hash ^ Scramble((ulong)part + 0x9E3779B97F4A7C15UL));
        return hash;
    }

    public ulong Next() => Scramble(_state += 0x9E3779B97F4A7C15UL);

    /// <summary>Uniform in [0, 1).</summary>
    public float Unit() => (Next() >> 40) * (1f / (1 << 24));

    public float Range(float from, float to) => from + (to - from) * Unit();

    /// <summary>Uniform in [0, count).</summary>
    public int Below(int count) => (int)(((Next() >> 32) * (ulong)count) >> 32);

    public bool Chance(float probability) => Unit() < probability;

    public float Gaussian() => MathF.Sqrt(-2 * MathF.Log(1f - Unit())) * MathF.Cos(MathF.Tau * Unit());

    public void Shuffle<T>(Span<T> items)
    {
        for (int i = items.Length - 1; i > 0; i--)
        {
            int j = Below(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private static ulong Scramble(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
