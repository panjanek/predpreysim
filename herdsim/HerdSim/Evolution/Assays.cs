using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Evolution;

/// <summary>Totals of one assay and how the prey's death rate compares with the unchanged creatures (95% interval).</summary>
/// <param name="ScoreChange">How much better or worse off prey are, counting food and costs. Not a number in continuous mode, which has no score.</param>
public sealed record AssayResult(string Name, Tally Total, double HazardRatio, double Low, double High,
    double ScoreChange = double.NaN, double ScoreLow = double.NaN, double ScoreHigh = double.NaN)
{
    /// <summary>The same for the score of predators, of poisonous and of harmless prey, in worlds with poisonous prey.</summary>
    public Change? Predators { get; init; }
    public Change? Poisonous { get; init; }
    public Change? Harmless { get; init; }
}

/// <summary>A difference with its 95% interval.</summary>
public sealed record Change(double Value, double Low, double High);

/// <summary>
/// Reruns evolved creatures with one sense or condition changed. All assays use the same starting positions,
/// so differences come from the change and not from luck in the setup.
/// </summary>
public static class Assays
{
    public const string Unchanged = "unchanged", PreyBlind = "preyBlindToEachOther", PredatorsBlind = "predatorsBlindToEachOther",
        Deaf = "deaf", DelayedSignals = "delayedSignals", PreyBlindToMotion = "preyBlindToMotion", DelayedMotion = "delayedMotion",
        TargetMotionUnseen = "targetMotionUnseen", AlwaysNoticed = "alwaysNoticed", PreyFeelStarved = "preyFeelStarved", PreyFeelFull = "preyFeelFull",
        PreyForget = "preyForget", PreyNaive = "preyNaive", PredatorsForget = "predatorsForget", PredatorsNaive = "predatorsNaive",
        PoisonousLookHarmless = "poisonousLookHarmless", HarmlessLookOpposite = "harmlessLookOpposite",
        PreyBlindToRocks = "preyBlindToRocks", PredatorsBlindToRocks = "predatorsBlindToRocks", GlassRocks = "glassRocks", PackPrefix = "packOf";

    public static readonly int[] PackSizes = [1, 2, 4, 6];

    public static List<AssayResult> Run(Recipe recipe, Genomes genomes, int worlds, ParallelOptions parallel)
    {
        IBrain preyBrain = Brain.ForPrey(recipe), predatorBrain = Brain.ForPredators(recipe);
        ulong seed = Rng.Seed(recipe.Seed, 777_777);
        IReadOnlyList<Arena>? reference = null;
        var results = new List<AssayResult>();

        void Assay(string name, Handicap handicap = default, int? predators = null)
        {
            var changed = predators is { } count ? WithPredators(recipe, count, evolved: genomes.Predators.Length > 0) : recipe;
            var evaluation = Evaluation.Run(changed, preyBrain, predatorBrain, genomes, worlds, seed, parallel, handicap);
            reference ??= evaluation.Arenas;
            var (ratio, low, high) = Compare(evaluation.Arenas, reference);
            var (change, changeLow, changeHigh) = recipe.Evolution.Mode == EvolutionMode.Continuous ? (double.NaN, double.NaN, double.NaN)
                : CompareScores(evaluation.Arenas, reference);
            var result = new AssayResult(name, evaluation.Total(), ratio, low, high, change, changeLow, changeHigh);
            if (recipe.Defence.Poisonous > 0)
                result = result with
                {
                    Predators = CompareAverages(evaluation.Arenas, reference, Count.PredatorScore, Count.PredatorsAtStart),
                    Poisonous = CompareAverages(evaluation.Arenas, reference, Count.PoisonousScore, Count.PoisonousAtStart),
                    Harmless = CompareHarmless(evaluation.Arenas, reference),
                };
            results.Add(result);
        }

        Assay(Unchanged);
        Assay(PreyBlind, new Handicap { PreyBlindToEachOther = true });
        if (recipe.Predator.Count > 1)
            Assay(PredatorsBlind, new Handicap { PredatorsBlindToEachOther = true });
        if (recipe.Signals.Enabled)
        {
            Assay(Deaf, new Handicap { Deaf = true });
            Assay(DelayedSignals, new Handicap { DelayedSignals = true });
        }
        if (recipe.Prey.SeesNeighbourMotion && recipe.Prey.Count > recipe.Prey.Scripted)
        {
            Assay(PreyBlindToMotion, new Handicap { PreyBlindToMotion = true });
            Assay(DelayedMotion, new Handicap { DelayedMotion = true });
        }
        if (recipe.Predator.TracksMotion && recipe.Predator.Count > recipe.Predator.Scripted)
            Assay(TargetMotionUnseen, new Handicap { PredatorsBlindToTargetMotion = true });
        if (recipe.Vigilance.StillVisibility < 1)
            Assay(AlwaysNoticed, new Handicap { AlwaysNoticed = true });
        if (recipe.Hunger.PreyLasts > 0 && recipe.Prey.Count > recipe.Prey.Scripted)
        {
            Assay(PreyFeelStarved, new Handicap { PreyFeel = 0.15f });
            Assay(PreyFeelFull, new Handicap { PreyFeel = 0.95f });
        }
        if (HasMemory(recipe.Prey))
            Assay(PreyForget, new Handicap { PreyForget = true });
        if (HasMemory(recipe.Prey) && recipe.Food.Poison > 0)
            Assay(PreyNaive, new Handicap { PreyNaive = true });
        if (HasMemory(recipe.Predator))
            Assay(PredatorsForget, new Handicap { PredatorsForget = true });
        if (recipe.Defence.Poisonous > 0 && recipe.Predator.Count > 0)
        {
            Assay(PredatorsNaive, new Handicap { PredatorsNaive = true });
            Assay(PoisonousLookHarmless, new Handicap { PoisonousLookHarmless = true });
            if (recipe.Defence.LooksEvolve != Looks.None)
                Assay(HarmlessLookOpposite, new Handicap { HarmlessLookOpposite = true });
        }
        if (recipe.Rocks.Count > 0)
        {
            Assay(PreyBlindToRocks, new Handicap { PreyBlindToRocks = true });
            Assay(PredatorsBlindToRocks, new Handicap { PredatorsBlindToRocks = true });
            Assay(GlassRocks, new Handicap { GlassRocks = true });
        }
        Assay("noPredators", predators: 0);
        if (recipe.Evolution.Mode == EvolutionMode.Continuous)
            return results; // births and deaths change the number of predators anyway
        foreach (int pack in PackSizes)
            Assay($"{PackPrefix}{pack}", predators: pack);
        return results;
    }

    private static bool HasMemory(SpeciesRecipe species) => species.Brain == BrainKind.Neural && species.Count > species.Scripted;

    private static Recipe WithPredators(Recipe recipe, int count, bool evolved)
    {
        var changed = RecipeLoader.With(recipe, []);
        changed.Predator.Count = count;
        changed.Predator.Scripted = evolved ? Math.Min(recipe.Predator.Scripted, count) : count;
        changed.Ecology.MinPredators = Math.Min(recipe.Ecology.MinPredators, count);
        return changed;
    }

    /// <summary>Ratio of death rates with a bootstrap interval that resamples whole worlds in pairs.</summary>
    private static (double Ratio, double Low, double High) Compare(IReadOnlyList<Arena> changed, IReadOnlyList<Arena> reference)
    {
        double Ratio(Func<int, int> pick)
        {
            double kills = 0, steps = 0, referenceKills = 0, referenceSteps = 0;
            for (int i = 0; i < changed.Count; i++)
            {
                var (a, b) = (changed[pick(i)].Tally, reference[pick(i)].Tally);
                kills += a[Count.Kills];
                steps += a[Count.PreySteps];
                referenceKills += b[Count.Kills];
                referenceSteps += b[Count.PreySteps];
            }
            return referenceKills == 0 ? double.NaN : kills / steps / (referenceKills / referenceSteps);
        }
        return Bootstrap(changed.Count, Ratio);
    }

    /// <summary>Difference in the average prey's score, with the same kind of interval.</summary>
    private static (double Change, double Low, double High) CompareScores(IReadOnlyList<Arena> changed, IReadOnlyList<Arena> reference)
    {
        static double Score(Arena arena) => arena.Tally.Ratio(Count.PreyScore, Count.PreyAtStart);
        return Difference(changed, reference, Score);
    }

    private static Change CompareAverages(IReadOnlyList<Arena> changed, IReadOnlyList<Arena> reference, Count sum, Count number)
    {
        var (value, low, high) = Difference(changed, reference, arena => arena.Tally.Ratio(sum, number));
        return new Change(value, low, high);
    }

    private static Change CompareHarmless(IReadOnlyList<Arena> changed, IReadOnlyList<Arena> reference)
    {
        var (value, low, high) = Difference(changed, reference, arena => (arena.Tally[Count.PreyScore] - arena.Tally[Count.PoisonousScore])
            / (arena.Tally[Count.PreyAtStart] - arena.Tally[Count.PoisonousAtStart]));
        return new Change(value, low, high);
    }

    private static (double Value, double Low, double High) Difference(IReadOnlyList<Arena> changed, IReadOnlyList<Arena> reference, Func<Arena, double> score)
    {
        double[] changes = [.. changed.Zip(reference, (a, b) => score(a) - score(b))];
        return Bootstrap(changes.Length, pick => Enumerable.Range(0, changes.Length).Average(i => changes[pick(i)]));
    }

    private static (double Value, double Low, double High) Bootstrap(int worlds, Func<Func<int, int>, double> value)
    {
        const int resamples = 1000;
        var rng = new Rng(1);
        var samples = new List<double>(resamples);
        var picks = new int[worlds];
        for (int s = 0; s < resamples; s++)
        {
            for (int i = 0; i < picks.Length; i++) picks[i] = rng.Below(picks.Length);
            double sample = value(i => picks[i]);
            if (double.IsFinite(sample)) samples.Add(sample); // undefined when a resample happens to contain no kills
        }
        if (samples.Count == 0) return (double.NaN, double.NaN, double.NaN);
        samples.Sort();
        return (value(i => i), samples[samples.Count * 25 / 1000], samples[samples.Count * 975 / 1000]);
    }
}
