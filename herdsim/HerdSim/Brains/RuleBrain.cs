using HerdSim.Simulation;

namespace HerdSim.Brains;

/// <summary>
/// A readable alternative to the network: every gene is the strength of one steering rule,
/// such as attraction to neighbours. No memory. Genes for the motion senses exist only in creatures that have them.
/// </summary>
public sealed class RuleBrain(bool motionSenses = false) : IBrain
{
    private static readonly string[] BasicNames =
    [
        "targetPull", "neighbourPull", "neighbourSpacing", "neighbourBias", "threatPull", "refugePull",
        "alignment", "hearingPull", "foodScentPull", "preyScentPull", "predatorScentPull",
        "speedBase", "speedTarget", "speedNeighbour", "speedThreat", "speedHearing",
        "signalBase", "signalThreat", "signalNeighbour", "signalHearing",
    ];
    private static readonly string[] AllNames = [.. BasicNames, "speedNeighbourMotion", "trackPull", "trackLead", "speedTrack", "speedStamina"];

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

    public int GenomeSize => GeneNames.Count;

    public IReadOnlyList<string> GeneNames { get; } = motionSenses ? AllNames : BasicNames;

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
        float throttle = g[11] + g[12] * target + g[13] * neighbour + g[14] * threat + g[15] * heard;
        if (motionSenses)
        {
            float motion = 0;
            for (int k = 0; k < Senses.Sectors; k++)
                motion = MathF.Max(motion, s[Senses.Motion + k]);
            // Towards what it tracks, and towards where that is going.
            ahead += g[21] * s[Senses.Focus + 1] + g[22] * s[Senses.Focus + 3];
            left += g[21] * s[Senses.Focus + 2] + g[22] * s[Senses.Focus + 4];
            throttle = throttle + g[20] * motion + g[23] * s[Senses.Focus] + g[24] * s[Senses.Stamina];
        }
        actions.Clear();
        actions[Actions.Turn] = Math.Clamp(MathF.Atan2(left, ahead) * 2.5f, -1, 1);
        actions[Actions.Throttle] = MathF.Tanh(throttle);
        actions[Actions.Signal] = MathF.Tanh(g[16] + g[17] * threat + g[18] * neighbour + g[19] * heard);
    }

    /// <summary>What each sense adds to speed and to calling, before squashing, for showing a creature at work.</summary>
    public (string Sense, float Speed, float Call)[] Explain(ReadOnlySpan<float> g, ReadOnlySpan<float> s)
    {
        static float Strongest(ReadOnlySpan<float> senses, int eye)
        {
            float most = 0;
            foreach (float v in senses.Slice(eye, Senses.Sectors)) most = MathF.Max(most, v);
            return most;
        }
        float target = Strongest(s, Senses.Target), neighbour = Strongest(s, Senses.Neighbour), threat = Strongest(s, Senses.Threat), heard = s[Senses.Hearing];
        (string, float, float)[] basic =
        [
            ("habit", g[11], g[16]), ("food", g[12] * target, 0), ("danger", g[14] * threat, g[17] * threat),
            ("calls heard", g[15] * heard, g[19] * heard), ("others", g[13] * neighbour, g[18] * neighbour),
        ];
        return !motionSenses ? basic :
        [
            .. basic, ("their pace", g[20] * Strongest(s, Senses.Motion), 0), ("nearest", g[23] * s[Senses.Focus], 0), ("stamina", g[24] * s[Senses.Stamina], 0),
        ];
    }

    public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng)
    {
        for (int i = 0; i < child.Length; i++)
            if (rng.Chance(0.5f))
                child[i] = other[i];
    }
}
