namespace HerdSim.Simulation;

public enum Count
{
    Worlds, PreyAtStart, PredatorsAtStart, PreySteps, PredatorSteps, StepsRun,
    Kills, Attacks, SharedHunts, Starved, PreyBorn, PredatorsBorn, Newcomers,
    PreyIncome, Encirclement, EncirclementSamples,
    PreySamples, PreyDensity, PreySpacing, PreyAlignment, HerdSize,
    PredatorSamples, PredatorDensity,
    Threatened, SignalsThreatened, CallsThreatened, HidingThreatened, Calm, SignalsCalm, CallsCalm, HidingCalm,
    PaceThreatened, PaceWarned, Warned, PaceUnaware, Unaware,
    HuntPaceFar, HuntFar, HuntPaceMiddle, HuntMiddle, HuntPaceClose, HuntClose,
    PreyScore, GoodEaten, PoisonEaten, BesideRock, BesideRockChance, FarSide, FarSideChance,
    PredatorScore, HarmlessBites, PoisonousBites, HarmlessChosen, PoisonousChosen, HarmlessChosenByChance,
    PoisonousAtStart, PoisonousSteps, PoisonousKills, PoisonousScore, PoisonousThreatened, PacePoisonousThreatened, LookPoisonous, PoisonousLooks, LookHarmless, HarmlessLooks,
}

/// <summary>Running totals from one or many worlds. Columns turn them into averages.</summary>
public sealed class Tally
{
    /// <summary>Lives are cut into this many equal parts to show how creatures get better at choosing what to eat.</summary>
    public const int LifeParts = 20;

    private readonly double[] _values = new double[Enum.GetValues<Count>().Length];
    private readonly int[] _good = new int[LifeParts], _poison = new int[LifeParts];
    private readonly int[] _harmlessChosen = new int[LifeParts], _poisonousChosen = new int[LifeParts];
    private readonly double[] _harmlessByChance = new double[LifeParts];

    public double this[Count count]
    {
        get => _values[(int)count];
        set => _values[(int)count] = value;
    }

    public void Add(Tally other)
    {
        for (int i = 0; i < _values.Length; i++)
            _values[i] += other._values[i];
        for (int part = 0; part < LifeParts; part++)
        {
            _good[part] += other._good[part];
            _poison[part] += other._poison[part];
            _harmlessChosen[part] += other._harmlessChosen[part];
            _poisonousChosen[part] += other._poisonousChosen[part];
            _harmlessByChance[part] += other._harmlessByChance[part];
        }
    }

    /// <param name="lived">Share of the life that has passed.</param>
    public void CountMeal(float lived, bool good) => (good ? _good : _poison)[LifePart(lived)]++;

    /// <summary>Counts a predator's first bite into a healthy prey.</summary>
    /// <param name="byChance">Share of harmless prey among the healthy ones: how likely the bite was to hit one without any choice.</param>
    public void CountChoice(float lived, bool harmless, float byChance)
    {
        int part = LifePart(lived);
        (harmless ? _harmlessChosen : _poisonousChosen)[part]++;
        _harmlessByChance[part] += byChance;
        this[harmless ? Count.HarmlessChosen : Count.PoisonousChosen]++;
        this[Count.HarmlessChosenByChance] += byChance;
    }

    private static int LifePart(float lived) => Math.Clamp((int)(lived * LifeParts), 0, LifeParts - 1);

    /// <summary>Good and poisonous items eaten in one part of life.</summary>
    public (int Good, int Poison) Meals(int part) => (_good[part], _poison[part]);

    /// <summary>First bites into harmless and poisonous prey in one part of life, and how many harmless ones random bites would have hit.</summary>
    public (int Harmless, int Poisonous, double ByChance) Choices(int part) => (_harmlessChosen[part], _poisonousChosen[part], _harmlessByChance[part]);

    /// <summary>
    /// How much more readily predators bite harmless prey than poisonous ones, given how many of each there are. 1 = no difference. Half a
    /// bite is added to both, so that a perfect choice still has a value.
    /// </summary>
    public static double Choosiness(double harmless, double poisonous, double byChance)
    {
        double all = harmless + poisonous;
        return all == 0 || byChance <= 0 || byChance >= all ? 1 : (harmless + 0.5) / (poisonous + 0.5) / (byChance / (all - byChance));
    }

    public double Ratio(Count part, Count whole) => this[whole] > 0 ? this[part] / this[whole] : 0;

    public sealed record Column(string Name, string Meaning, Func<Tally, double> Value);

    /// <summary>The columns of metrics.csv, in order.</summary>
    public static readonly IReadOnlyList<Column> Columns =
    [
        new("preyDensity", "prey within 30 units of a prey, relative to random placement (1 = random)", t => t.Ratio(Count.PreyDensity, Count.PreySamples)),
        new("preySpacing", "distance to the nearest prey, relative to random placement (1 = random)", t => t.Ratio(Count.PreySpacing, Count.PreySamples)),
        new("preyAlignment", "how well a prey's heading matches its nearest neighbour (0 = random, 1 = same)", t => t.Ratio(Count.PreyAlignment, Count.PreySamples)),
        new("herdSize", "size of the herd a typical prey is in (chains of prey less than 20 apart)", t => t.Ratio(Count.HerdSize, Count.PreySamples)),
        new("hazard", "kills per 1000 prey-steps", t => 1000 * t.Ratio(Count.Kills, Count.PreySteps)),
        new("killedShare", "kills divided by the prey at the start", t => t.Ratio(Count.Kills, Count.PreyAtStart)),
        new("killsPerPredator", "kills per predator and episode", t => t.Ratio(Count.Kills, Count.PredatorsAtStart)),
        new("attacksPerKill", "attacks needed for one kill", t => t.Ratio(Count.Attacks, Count.Kills)),
        new("preyIncome", "food energy per prey, minus what poison cost", t => t.Ratio(Count.PreyIncome, Count.PreyAtStart)),
        new("preyScore", "what prey are selected for: food energy minus the cost of moving and calling, per prey", t => t.Ratio(Count.PreyScore, Count.PreyAtStart)),
        new("eaten", "food items eaten per prey, where some are poisonous", t => (t[Count.GoodEaten] + t[Count.PoisonEaten]) / Math.Max(1, t[Count.PreyAtStart])),
        new("goodFood", "share of those that were good (0.5 = prey cannot tell)", t => t[Count.GoodEaten] / Math.Max(1, t[Count.GoodEaten] + t[Count.PoisonEaten])),
        new("besideRock", "prey within 8 units of a rock, relative to random placement (1 = random)", t => t.Ratio(Count.BesideRock, Count.BesideRockChance)),
        new("farSide", "how often that rock stands between them and a predator within 80 units of it, relative to a random side (1 = random)", t => t.Ratio(Count.FarSide, Count.FarSideChance)),
        new("predatorScore", "what predators are selected for: prey eaten minus what poison and moving cost, per predator", t => t.Ratio(Count.PredatorScore, Count.PredatorsAtStart)),
        new("bitesPerPredator", "bites per predator, where some prey are poisonous", t => (t[Count.HarmlessBites] + t[Count.PoisonousBites]) / Math.Max(1, t[Count.PredatorsAtStart])),
        new("goodBites", "share of those that hit harmless prey", t => t[Count.HarmlessBites] / Math.Max(1, t[Count.HarmlessBites] + t[Count.PoisonousBites])),
        new("choosiness", "how much more readily predators pick a harmless prey than a poisonous one for a first bite, given how many healthy ones there are (1 = no difference)",
            t => Choosiness(t[Count.HarmlessChosen], t[Count.PoisonousChosen], t[Count.HarmlessChosenByChance])),
        new("hazardPoisonous", "kills of poisonous prey per 1000 of their steps", t => 1000 * t.Ratio(Count.PoisonousKills, Count.PoisonousSteps)),
        new("hazardHarmless", "the same for harmless prey, where some are poisonous", t => !(t[Count.PoisonousSteps] > 0) ? 0
            : 1000 * (t[Count.Kills] - t[Count.PoisonousKills]) / Math.Max(1, t[Count.PreySteps] - t[Count.PoisonousSteps])),
        new("pacePoisonous", "speed of poisonous prey that see a predator, as a share of their top speed", t => t.Ratio(Count.PacePoisonousThreatened, Count.PoisonousThreatened)),
        new("paceHarmless", "the same for harmless prey, where some are poisonous", t => !(t[Count.PoisonousThreatened] > 0) ? 0
            : (t[Count.PaceThreatened] - t[Count.PacePoisonousThreatened]) / Math.Max(1, t[Count.Threatened] - t[Count.PoisonousThreatened])),
        new("lookPoisonous", "average inherited look of poisonous prey, from 0 to 1", t => t.Ratio(Count.LookPoisonous, Count.PoisonousLooks)),
        new("lookHarmless", "average inherited look of harmless prey, where some are poisonous", t => t.Ratio(Count.LookHarmless, Count.HarmlessLooks)),
        new("lookContrast", "difference between the two (0 = the species look alike, 1 = completely different)",
            t => Math.Abs(t.Ratio(Count.LookPoisonous, Count.PoisonousLooks) - t.Ratio(Count.LookHarmless, Count.HarmlessLooks))),
        new("predatorDensity", "predators within 60 units of a predator, relative to random placement", t => t.Ratio(Count.PredatorDensity, Count.PredatorSamples)),
        new("sharedHunts", "share of kills with a second predator nearby", t => t.Ratio(Count.SharedHunts, Count.Kills)),
        new("encirclement", "angular spread of predators around a kill (0 = same side, 1 = all around)", t => t.Ratio(Count.Encirclement, Count.EncirclementSamples)),
        new("signalThreatened", "average loudness of all signals while a predator is in view (0 to 1)", t => t.Ratio(Count.SignalsThreatened, Count.Threatened)),
        new("signalCalm", "average loudness of all signals otherwise", t => t.Ratio(Count.SignalsCalm, Count.Calm)),
        new("callThreatened", "average effort put into deliberate calls while a predator is in view (0 to 1)", t => t.Ratio(Count.CallsThreatened, Count.Threatened)),
        new("callCalm", "average effort put into deliberate calls otherwise, even if muted by signals.calmVoice", t => t.Ratio(Count.CallsCalm, Count.Calm)),
        new("hidingThreatened", "share of steps hiding while a predator is in view", t => t.Ratio(Count.HidingThreatened, Count.Threatened)),
        new("hidingCalm", "share of steps hiding otherwise", t => t.Ratio(Count.HidingCalm, Count.Calm)),
        new("paceThreatened", "speed of prey that see a predator, as a share of their top speed", t => t.Ratio(Count.PaceThreatened, Count.Threatened)),
        new("paceWarned", "speed of prey that see none, but have a neighbour within 40 units that does", t => t.Ratio(Count.PaceWarned, Count.Warned)),
        new("paceUnaware", "speed of all other prey", t => t.Ratio(Count.PaceUnaware, Count.Unaware)),
        new("huntPaceFar", "speed of predators whose nearest prey is too far away to see them, as a share of their top speed", t => t.Ratio(Count.HuntPaceFar, Count.HuntFar)),
        new("huntPaceMiddle", "speed of predators at half to all of the distance at which prey can see them", t => t.Ratio(Count.HuntPaceMiddle, Count.HuntMiddle)),
        new("huntPaceClose", "speed of predators closer than that", t => t.Ratio(Count.HuntPaceClose, Count.HuntClose)),
        new("preyAlive", "average number of living prey per world", t => t.Ratio(Count.PreySteps, Count.StepsRun)),
        new("predatorsAlive", "average number of living predators per world", t => t.Ratio(Count.PredatorSteps, Count.StepsRun)),
        new("born", "births per world, continuous mode", t => (t[Count.PreyBorn] + t[Count.PredatorsBorn]) / Math.Max(1, t[Count.Worlds])),
        new("starved", "creatures dead of hunger per world, in continuous mode also of age", t => t.Ratio(Count.Starved, Count.Worlds)),
        new("newcomers", "creatures added to prevent extinction per world, continuous mode", t => t.Ratio(Count.Newcomers, Count.Worlds)),
    ];
}
