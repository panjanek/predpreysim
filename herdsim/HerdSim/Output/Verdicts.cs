using HerdSim.Evolution;
using HerdSim.Recipes;

namespace HerdSim.Output;

/// <summary>
/// Decides whether a behaviour evolved. Each verdict needs two things: the behaviour shows in the last fifth of the run, and an
/// assay proves that its owners depend on it. The result is null if the recipe leaves no room for the behaviour.
/// </summary>
public static class Verdicts
{
    /// <summary>
    /// Deliberate calls count as alarm calls when prey make them at least this often while a predator is in view,
    /// this many times as often as otherwise, and die more when they cannot hear them or hear them late.
    /// </summary>
    public const double AlarmRate = 0.03, AlarmContrast = 5;

    /// <summary>
    /// Prey escape together when those that only have a frightened neighbour move this many times as fast as unaware ones,
    /// and more prey die when they see each other's movement late.
    /// </summary>
    public const double EscapeContrast = 1.5;

    /// <summary>
    /// Predators stalk when they approach through the outer half of the prey's sight at no more than this share of the speed they
    /// reach close by, without just sitting there, and catch less when prey notice slow predators as early as fast ones.
    /// </summary>
    public const double CreepingShare = 0.5, SittingPace = 0.05;

    /// <summary>
    /// Prey learn when at least this share of what they eat is good, although each life starts without knowing which kind that is, and
    /// they are worse off when they neither remember nor learn.
    /// </summary>
    public const double GoodChoice = 0.65;

    /// <summary>
    /// Prey take cover when they are beside rocks this many times as often as at random, have the rock between themselves and a
    /// predator this many times as often as on a random side of it, and are worse off when they cannot see rocks.
    /// </summary>
    public const double RockAttraction = 2, FarSideContrast = 1.1;

    /// <summary>
    /// Predators learn when those that neither remember nor learn are at most this choosy, compared with the usual ones, and are worse off.
    /// Only the comparison counts, because one kind of prey may be easier to catch.
    /// </summary>
    public const double NaiveChoosiness = 0.5;

    /// <summary>
    /// Species look different when their average looks are at least this far apart. Poisonous prey have warning colours when they do, and
    /// are worse off when they look like harmless prey. Harmless prey are mimics when they do not, and are worse off when they look
    /// different from the poisonous ones.
    /// </summary>
    public const double ClearContrast = 0.3;

    public static bool? AlarmCalls(Recipe final, Dictionary<string, double> end, Dictionary<string, Summary.Outcome> assays)
    {
        var signals = final.Signals;
        if (!signals.Enabled || !signals.Voluntary) return null;
        bool unaided = signals.CalmVoice >= 1 && (signals.Involuntary <= 0 || signals.InvoluntaryShare <= 0);
        double threatened = end.GetValueOrDefault("callThreatened"), calm = end.GetValueOrDefault("callCalm");
        return unaided && threatened >= AlarmRate && threatened > AlarmContrast * calm
            && MoreDie(assays, Assays.Deaf) && MoreDie(assays, Assays.DelayedSignals);
    }

    public static bool? EscapeTogether(Recipe final, Dictionary<string, double> end, Dictionary<string, Summary.Outcome> assays)
    {
        if (!Evolves(final.Prey) || !final.Prey.SeesNeighbourMotion) return null;
        return end.GetValueOrDefault("paceWarned") > EscapeContrast * end.GetValueOrDefault("paceUnaware")
            && MoreDie(assays, Assays.DelayedMotion);
    }

    public static bool? Stalking(Recipe final, Dictionary<string, double> end, Dictionary<string, Summary.Outcome> assays)
    {
        if (!Evolves(final.Predator) || final.Vigilance.StillVisibility >= 1) return null;
        double middle = end.GetValueOrDefault("huntPaceMiddle"), close = end.GetValueOrDefault("huntPaceClose");
        return middle > SittingPace && middle <= CreepingShare * close && FewerDie(assays, Assays.AlwaysNoticed);
    }

    /// <summary>
    /// Predators hunt as a pack when they catch less without seeing each other, and more per head than a lone hunter.
    /// Continuous worlds have no fixed pack size to compare.
    /// </summary>
    public static bool? PackHunting(Recipe final, Dictionary<string, Summary.Outcome> assays)
    {
        if (!Evolves(final.Predator) || final.Predator.Count < 2 || final.Evolution.Mode == EvolutionMode.Continuous) return null;
        int pack = Assays.PackSizes.Last(size => size <= final.Predator.Count);
        double PerHead(int size) => assays.TryGetValue(Assays.PackPrefix + size, out var outcome) ? outcome.KillsPerPredator : 0;
        return FewerDie(assays, Assays.PredatorsBlind) && PerHead(pack) > PerHead(1);
    }

    public static bool? Learning(Recipe final, Dictionary<string, double> end, Dictionary<string, Summary.Outcome> assays)
    {
        if (!Evolves(final.Prey) || final.Food.Poison <= 0) return null;
        return end.GetValueOrDefault("goodFood") >= GoodChoice && AreWorseOff(assays, Assays.PreyNaive);
    }

    public static bool? TakingCover(Recipe final, Dictionary<string, double> end, Dictionary<string, Summary.Outcome> assays)
    {
        if (!Evolves(final.Prey) || final.Rocks.Count == 0 || final.Predator.Count == 0) return null;
        return end.GetValueOrDefault("besideRock") >= RockAttraction && end.GetValueOrDefault("farSide") >= FarSideContrast
            && AreWorseOff(assays, Assays.PreyBlindToRocks);
    }

    public static bool? PredatorsLearn(Recipe final, double? naiveShare, Dictionary<string, Summary.Outcome> assays)
    {
        if (!Evolves(final.Predator) || final.Defence.Poisonous == 0) return null;
        return naiveShare <= NaiveChoosiness && assays.GetValueOrDefault(Assays.PredatorsNaive)?.Predators?.High < 0;
    }

    public static bool? WarningColours(Recipe final, Dictionary<string, double> end, Dictionary<string, Summary.Outcome> assays) =>
        !LooksEvolve(final) ? null
        : end.GetValueOrDefault("lookContrast") >= ClearContrast && assays.GetValueOrDefault(Assays.PoisonousLookHarmless)?.Poisonous?.High < 0;

    public static bool? Mimicry(Recipe final, Dictionary<string, double> end, Dictionary<string, Summary.Outcome> assays) =>
        !LooksEvolve(final) ? null
        : end.GetValueOrDefault("lookContrast") < ClearContrast && assays.GetValueOrDefault(Assays.HarmlessLookOpposite)?.Harmless?.High < 0;

    private static bool LooksEvolve(Recipe final) => Evolves(final.Prey) && final.Predator.Count > 0 && final.Defence.LooksEvolve != Looks.None;

    private static bool AreWorseOff(Dictionary<string, Summary.Outcome> assays, string assay) => assays.TryGetValue(assay, out var outcome) && outcome.ScoreHigh < 0;

    private static bool Evolves(SpeciesRecipe species) => species.Count > species.Scripted;

    private static bool MoreDie(Dictionary<string, Summary.Outcome> assays, string assay) => assays.TryGetValue(assay, out var outcome) && outcome.Low > 1;

    private static bool FewerDie(Dictionary<string, Summary.Outcome> assays, string assay) => assays.TryGetValue(assay, out var outcome) && outcome.High < 1;
}
