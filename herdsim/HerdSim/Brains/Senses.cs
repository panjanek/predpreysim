using System.Runtime.Intrinsics;
using HerdSim.Recipes;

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
    /// <summary>Hiding places, prey only. Rocks, for both species; a world has either refuges or rocks.</summary>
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
    /// <summary>
    /// Fading taste of the last item of each kind, from -1 (poison) to 1 (good). For predators that of the last prey they bit, counted
    /// for both extremes by how it looked. It takes the place of the food and prey scent levels: a world has either scent or poison.
    /// </summary>
    public const int Taste = 40, OtherTaste = 42;
    /// <summary>Predator: busy with a kill. Prey: inside a refuge.</summary>
    public const int Body = 46;
    /// <summary>Energy level in continuous mode. Otherwise how full a prey is, from 0 (starved) to 1, if prey can go hungry.</summary>
    public const int Energy = 47;
    /// <summary>Size without the senses below. Brains that lack them do not carry genes for them. A multiple of 8 for vector instructions.</summary>
    public const int BasicCount = 48;

    /// <summary>Per sector: how fast the own kind moves there, weighted by closeness.</summary>
    public const int Motion = 48;
    /// <summary>
    /// The nearest target (predators) or threat (prey): closeness; direction: ahead, left; its movement relative to its top speed:
    /// ahead, left; whether it faces this creature, from -1 to 1.
    /// </summary>
    public const int Focus = 56;
    /// <summary>Remaining stamina, for creatures that tire.</summary>
    public const int Stamina = 62;
    /// <summary>How the nearest prey looks, from -1 to 1, for predators in worlds with poisonous prey. Otherwise unused.</summary>
    public const int TargetLook = 63;
    /// <summary>Size with everything except the second eye for targets; also a multiple of 8.</summary>
    public const int MotionCount = 64;

    /// <summary>
    /// In worlds with poison, food items of the second kind; <see cref="Target"/> then shows only the first kind. For predators in worlds
    /// with poisonous prey, prey that look like the second extreme.
    /// </summary>
    public const int OtherTarget = 64;
    public const int Count = 72;

    /// <summary>How many of the numbers the brains of prey receive.</summary>
    public static int ForPrey(Recipe recipe) => recipe.Food.Poison > 0 ? Count : CountFor(recipe.Prey);

    /// <summary>How many of the numbers the brains of predators receive.</summary>
    public static int ForPredators(Recipe recipe) => recipe.Defence.Poisonous > 0 ? Count : CountFor(recipe.Predator);

    private static int CountFor(SpeciesRecipe species) =>
        species.SeesNeighbourMotion || species.TracksMotion || species.SprintSteps > 0 ? MotionCount : BasicCount;

    private static readonly int[] MirrorOf = [.. Enumerable.Range(0, Count)];
    private static readonly float[] MirrorSign = [.. Enumerable.Repeat(1f, Count)];

    static Senses()
    {
        foreach (int eye in new[] { Target, Neighbour, Threat, Refuge, Motion, OtherTarget })
            for (int k = 0; k < Sectors; k++)
                MirrorOf[eye + k] = eye + (k + Sectors / 2) % Sectors;
        foreach (int leftward in new[] { NeighbourHeading, Hearing + 2, Scent + 1, Scent + 3, Scent + 5, Focus + 2, Focus + 4 })
            MirrorSign[leftward] = -1;
    }

    /// <summary>What the creature would sense if left and right were swapped.</summary>
    public static void Mirror(ReadOnlySpan<float> senses, Span<float> mirrored)
    {
        // A sense and its mirror image always lie in the same group of 8.
        for (int i = 0; i < mirrored.Length; i += 8)
        {
            var place = Vector256.Create(MirrorOf.AsSpan(i)) & Vector256.Create(7);
            var swapped = Vector256.ShuffleNative(Vector256.Create(senses[i..]), place);
            (swapped * Vector256.Create(MirrorSign.AsSpan(i))).CopyTo(mirrored[i..]);
        }
    }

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
