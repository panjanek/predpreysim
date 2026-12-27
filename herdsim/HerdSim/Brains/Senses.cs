namespace HerdSim.Brains;

/// <summary>Layout of the numbers a brain receives. Each "eye" is 8 sectors of 45 degrees holding closeness, 0 (nothing) to 1 (touching).</summary>
public static class Senses
{
    public const int Sectors = 8;
    /// <summary>Food for prey, prey for predators.</summary>
    public const int Target = 0;
    /// <summary>Own species.</summary>
    public const int Neighbour = 8;
    /// <summary>Predators for prey. For predators: how crowded the prey are in that direction.</summary>
    public const int Threat = 16;
    /// <summary>Hiding places, prey only.</summary>
    public const int Refuge = 24;
    /// <summary>Average heading of visible neighbours relative to own heading: sine, cosine.</summary>
    public const int NeighbourHeading = 32;
    /// <summary>Loudness of signals, then their direction: ahead, left.</summary>
    public const int Hearing = 34;
    /// <summary>Two values the brain wrote earlier: fast and slow memory.</summary>
    public const int Memory = 37;
    public const int Bias = 39;
    /// <summary>For food, prey and predator scent: level ahead, then left minus right.</summary>
    public const int Scent = 40;
    /// <summary>Predator: busy with a kill. Prey: inside a refuge.</summary>
    public const int Body = 46;
    /// <summary>Energy level, continuous mode only.</summary>
    public const int Energy = 47;
    /// <summary>Total; a multiple of 8 for vector instructions.</summary>
    public const int Count = 48;

    /// <summary>Sectors 0-3 run from front to back on the left, 4-7 on the right.</summary>
    public static int Sector(float ahead, float left)
    {
        float a = MathF.Abs(ahead), l = MathF.Abs(left);
        int k = ahead >= 0 ? (a >= l ? 0 : 1) : (a < l ? 2 : 3);
        return left >= 0 ? k : k + 4;
    }
}

/// <summary>What a brain decides, each between -1 and 1.</summary>
public static class Actions
{
    public const int Turn = 0;
    public const int Throttle = 1;
    public const int Signal = 2;
    public const int FastMemory = 3;
    public const int SlowMemory = 4;
    public const int Count = 5;
}
