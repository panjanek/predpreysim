using HerdSim.Simulation;

namespace HerdSim.Brains;

/// <summary>
/// A readable alternative to the network: every gene is the strength of one steering rule,
/// such as attraction to neighbours. No memory.
/// </summary>
public sealed class RuleBrain : IBrain
{
    private static readonly string[] Names =
    [
        "targetPull", "neighbourPull", "neighbourSpacing", "neighbourBias", "threatPull", "refugePull",
        "alignment", "hearingPull", "foodScentPull", "preyScentPull", "predatorScentPull",
        "speedBase", "speedTarget", "speedNeighbour", "speedThreat", "speedHearing",
        "signalBase", "signalThreat", "signalNeighbour", "signalHearing",
    ];

    private static readonly float[] Ahead = new float[Senses.Sectors], Left = new float[Senses.Sectors];

    static RuleBrain()
    {
        for (int k = 0; k < Senses.Sectors; k++)
        {
            double angle = (k % 4 * 45 + 22.5) * Math.PI / 180 * (k < 4 ? 1 : -1);
            Ahead[k] = (float)Math.Cos(angle);
            Left[k] = (float)Math.Sin(angle);
        }
    }

    public int GenomeSize => Names.Length;

    public IReadOnlyList<string> GeneNames => Names;

    public float[] Random(ref Rng rng)
    {
        var genome = new float[GenomeSize];
        for (int i = 0; i < genome.Length; i++)
            genome[i] = rng.Gaussian();
        return genome;
    }

    public void Think(ReadOnlySpan<float> g, ReadOnlySpan<float> s, Span<float> actions)
    {
        float ahead = 0.3f, left = 0; // a weak urge to keep going
        float target = 0, neighbour = 0, threat = 0;
        for (int k = 0; k < Senses.Sectors; k++)
        {
            float t = s[Senses.Target + k], n = s[Senses.Neighbour + k], d = s[Senses.Threat + k];
            target = MathF.Max(target, t);
            neighbour = MathF.Max(neighbour, n);
            threat = MathF.Max(threat, d);
            // Neighbours attract when further than the preferred spacing and repel when closer.
            float social = n > 0 ? g[1] * (g[2] - n) + g[3] * n : 0;
            float pull = g[0] * t + social + g[4] * d + g[5] * s[Senses.Refuge + k];
            ahead += pull * Ahead[k];
            left += pull * Left[k];
        }
        ahead += g[6] * s[Senses.NeighbourHeading + 1] + g[7] * s[Senses.Hearing + 1];
        left += g[6] * s[Senses.NeighbourHeading] + g[7] * s[Senses.Hearing + 2];
        for (int k = 0; k < 3; k++)
            left += g[8 + k] * s[Senses.Scent + 2 * k + 1];

        float heard = s[Senses.Hearing];
        actions.Clear();
        actions[Actions.Turn] = Math.Clamp(MathF.Atan2(left, ahead) * 2.5f, -1, 1);
        actions[Actions.Throttle] = MathF.Tanh(g[11] + g[12] * target + g[13] * neighbour + g[14] * threat + g[15] * heard);
        actions[Actions.Signal] = MathF.Tanh(g[16] + g[17] * threat + g[18] * neighbour + g[19] * heard);
    }

    public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng)
    {
        for (int i = 0; i < child.Length; i++)
            if (rng.Chance(0.5f))
                child[i] = other[i];
    }
}
