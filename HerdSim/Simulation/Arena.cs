using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using HerdSim.Brains;
using HerdSim.Recipes;

namespace HerdSim.Simulation;

/// <summary>Senses or abilities switched off to measure what they are worth.</summary>
public readonly record struct Handicap
{
    public bool PreyBlindToEachOther { get; init; }
    public bool PredatorsBlindToEachOther { get; init; }
    public bool Deaf { get; init; }
    /// <summary>Prey hear what was signalled a while ago: same loudness on average, but no longer informative.</summary>
    public bool DelayedSignals { get; init; }
    public bool PreyBlindToMotion { get; init; }
    /// <summary>Prey see how fast each neighbour moved a while ago, but where it is now.</summary>
    public bool DelayedMotion { get; init; }
    public bool PredatorsBlindToTargetMotion { get; init; }
    /// <summary>Prey notice slow predators as early as fast ones.</summary>
    public bool AlwaysNoticed { get; init; }
    /// <summary>Memory is wiped at every step.</summary>
    public bool PreyForget { get; init; }
    public bool PredatorsForget { get; init; }
    /// <summary>They live every step as if it were their first: they neither remember nor learn nor still taste their last bite.</summary>
    public bool PreyNaive { get; init; }
    public bool PredatorsNaive { get; init; }
    /// <summary>To predators every poisonous prey looks like one of the harmless ones.</summary>
    public bool PoisonousLookHarmless { get; init; }
    /// <summary>To predators harmless prey look as different from the poisonous ones as possible.</summary>
    public bool HarmlessLookOpposite { get; init; }
    public bool PreyBlindToRocks { get; init; }
    public bool PredatorsBlindToRocks { get; init; }
    /// <summary>Everybody can see through rocks, but still not walk through them.</summary>
    public bool GlassRocks { get; init; }
    /// <summary>What hungry prey feel instead of how full they are, from 0 (starved) to 1. They still get hungry.</summary>
    public float? PreyFeel { get; init; }
}

public enum Outcome { Miss, Wound, Kill }

/// <summary>A predator's attack and where its prey was.</summary>
public readonly record struct Attack(int Predator, int Prey, float X, float Y, Outcome Outcome);

/// <summary>A prey that ate an item in a world with good and poisonous food.</summary>
public readonly record struct Meal(int Prey, bool Good);

/// <summary>The brains and genomes that enter a world. A null genome means a scripted creature.</summary>
public sealed record Cast(IBrain PreyBrain, IBrain PredatorBrain, float[]?[] Prey, float[]?[] Predators);

/// <summary>
/// One world. Creatures live in slots: prey first, then predators. Empty slots have NaN positions, so distance
/// comparisons reject them without a separate check. Same recipe, cast and seed always give the same history.
/// </summary>
public sealed partial class Arena
{
    private const float HidingThrottle = 0.2f;
    private const float BusySpeed = 0.2f;
    private const float FastMemoryRate = 0.3f, SlowMemoryRate = 0.05f;
    /// <summary>Age in steps of what creatures perceive under the "delayed" handicaps.</summary>
    private const int Delay = 150;
    private const float HeadUpPace = 0.5f;

    private readonly Recipe _recipe;
    private readonly Cast _cast;
    private readonly Handicap _handicap;
    private readonly bool _continuous;
    private readonly float _size, _half;
    private readonly float _preyFov, _predatorFov;
    private readonly int _foundCapacity;
    private readonly ulong _seed;
    private Rng _rng;

    private readonly float[] _cos, _sin, _nextHeading, _nextPace, _fastMemory, _slowMemory;
    private readonly float[] _nextLoudness;
    private readonly bool[] _nextHidden;
    /// <summary>Prey born with the involuntary signal.</summary>
    private readonly bool[] _involuntary;
    /// <summary>Steps a prey has kept still in order to hide.</summary>
    private readonly int[] _still;
    private readonly bool[] _seesPredator;
    private float[][]? _loudnessHistory, _paceHistory;

    public int PreySlots { get; }
    public int PredatorStart { get; }
    public int Slots { get; }
    public int Time { get; private set; }
    public int PreyAlive { get; private set; }
    public int PredatorsAlive { get; private set; }

    public float[] X { get; }
    public float[] Y { get; }
    public float[] Heading { get; }
    public float[] Fitness { get; }
    public float[] Energy { get; }
    public int[] Age { get; }
    public int[] Busy { get; }
    public bool[] Alive { get; }
    public bool[] Hidden { get; }
    /// <summary>How loudly each prey signals, from 0 (silent) to 1.</summary>
    public float[] Loudness { get; }
    /// <summary>Speed as a share of the top speed.</summary>
    public float[] Pace { get; }
    /// <summary>From 0 (exhausted) to 1. Stays at 1 in species that never tire.</summary>
    public float[] Stamina { get; }
    /// <summary>From 0 (dead) to 1. Only prey are ever wounded.</summary>
    public float[] Health { get; }
    /// <summary>From 0 (starved) to 1 (full). Stays at 1 in creatures that never go hungry.</summary>
    public float[] Fed { get; }
    public float[]?[] Genomes { get; }
    public float[] ItemX { get; }
    public float[] ItemY { get; }
    public (float X, float Y)[] Refuges { get; }
    public ScentField? Scent { get; }
    /// <summary>What happened during the latest step.</summary>
    public List<Attack> LatestAttacks { get; } = [];
    public List<Meal> LatestMeals { get; } = [];
    public Tally Tally { get; private set; } = new();

    public Arena(Recipe recipe, Cast cast, ulong seed, Handicap handicap = default, bool continuous = false)
    {
        (_recipe, _cast, _handicap, _continuous) = (recipe, cast, handicap, continuous);
        (_seed, _rng) = (seed, new Rng(seed));
        _size = recipe.World.Size;
        _half = recipe.World.Edges == Edges.Wrap ? _size / 2 : float.PositiveInfinity;
        _preyFov = FieldLimit(recipe.Prey);
        _predatorFov = FieldLimit(recipe.Predator);

        PreySlots = Math.Max(cast.Prey.Length, continuous ? recipe.Ecology.MaxPrey : 0);
        int predatorSlots = Math.Max(cast.Predators.Length, continuous ? recipe.Ecology.MaxPredators : 0);
        PredatorStart = RoundUp(PreySlots);
        Slots = PredatorStart + predatorSlots;
        int padded = PredatorStart + RoundUp(predatorSlots);

        Rocks = ScatterRocks();
        (_rockX, _rockY) = (Filled(RoundUp(Rocks.Count), float.NaN), Filled(RoundUp(Rocks.Count), float.NaN));
        for (int k = 0; k < Rocks.Count; k++)
            (_rockX[k], _rockY[k]) = Rocks[k];
        _firstKindStartsGood = new Rng(Rng.Seed((long)seed, 4711)).Chance(0.5f);

        X = Filled(padded, float.NaN);
        Y = Filled(padded, float.NaN);
        (Heading, Fitness, Energy) = (new float[padded], new float[padded], new float[padded]);
        (Age, Busy) = (new int[padded], new int[padded]);
        (Alive, Hidden, Loudness) = (new bool[padded], new bool[padded], new float[padded]);
        Genomes = new float[padded][];
        (_cos, _sin, _nextHeading, _nextPace) = (new float[padded], new float[padded], new float[padded], new float[padded]);
        (_fastMemory, _slowMemory) = (new float[padded], new float[padded]);
        (_nextLoudness, _nextHidden, _involuntary) = (new float[padded], new bool[padded], new bool[padded]);
        (_still, _seesPredator) = (new int[padded], new bool[padded]);
        (Pace, Stamina, Health, Fed) = (new float[padded], new float[padded], new float[padded], new float[padded]);
        (_taste, _otherTaste, _reward) = (new float[padded], new float[padded], new float[padded]);
        _experience = new float[padded][];
        (Look, _seenLook) = (new float[padded], new float[padded]);
        ItemX = Filled(RoundUp(recipe.Food.Items), float.NaN);
        ItemY = Filled(RoundUp(recipe.Food.Items), float.NaN);
        _foundCapacity = Math.Max(padded, ItemX.Length) + 8;

        Settle(0, cast.Prey, recipe.Prey.StartRadius);
        Settle(PredatorStart, cast.Predators, recipe.Predator.StartRadius);
        GiveLooks();

        _patches = [.. Enumerable.Range(0, recipe.Food.Patches).Select(_ => (RandomPlace(), RandomPlace()))];
        for (int i = 0; i < recipe.Food.Items; i++)
            PlaceItem(i);
        Refuges = [.. Enumerable.Range(0, recipe.Hiding.Mode == HidingMode.Refuges ? recipe.Hiding.Refuges : 0).Select(_ => (RandomPlace(), RandomPlace()))];
        if (recipe.Scent.Enabled)
            Scent = new ScentField(recipe.Scent, _size);
        CountStart();
    }

    /// <summary>Runs an episode. Stops early if every prey is dead, unless births can continue the story.</summary>
    public void Run(int steps)
    {
        for (int i = 0; i < steps && (_continuous || PreyAlive > 0); i++)
        {
            if (Time % MeasureEvery == 0)
                Measure();
            Step();
        }
    }

    public void Step()
    {
        LatestAttacks.Clear();
        LatestMeals.Clear();
        Tally[Count.StepsRun]++;
        Tally[Count.PreySteps] += PreyAlive;
        Tally[Count.PredatorSteps] += PredatorsAlive;
        Tally[Count.PoisonousSteps] += _poisonousAlive;
        UpdateDirections();
        Decide();
        Move();
        PushApart(0, PredatorStart, _recipe.Prey.BodyRadius);
        PushApart(PredatorStart, Alive.Length, _recipe.Predator.BodyRadius);
        Eat();
        Hunt();
        if (_recipe.Hunger.PreyLasts > 0)
            GetHungry();
        if (_continuous)
            LiveAndBreed();
        if (Scent != null)
            EmitScent();
        Time++;
    }

    /// <summary>Returns the totals so far and starts counting again.</summary>
    public Tally TakeTally()
    {
        var finished = Tally;
        Tally = new Tally();
        CountStart();
        return finished;
    }

    private void CountStart()
    {
        Tally[Count.Worlds] = 1;
        Tally[Count.PreyAtStart] = PreyAlive;
        Tally[Count.PredatorsAtStart] = PredatorsAlive;
        Tally[Count.PoisonousAtStart] = _poisonousAlive;
        CountLooks();
    }

    private bool IsPrey(int slot) => slot < PredatorStart;

    /// <summary>Whether this prey noticed a predator during the latest step.</summary>
    public bool SeesPredator(int prey) => _seesPredator[prey];

    private void Enter(int slot, float[]? genome, float x, float y, float energy)
    {
        Alive[slot] = true;
        Genomes[slot] = genome;
        (X[slot], Y[slot]) = OutOfRock(x, y);
        Heading[slot] = _rng.Range(-MathF.PI, MathF.PI);
        (Fitness[slot], Energy[slot], Age[slot], Busy[slot], _still[slot]) = (0, energy, 0, 0, 0);
        (Hidden[slot], Loudness[slot]) = (false, 0);
        (Pace[slot], Stamina[slot], Health[slot], Fed[slot]) = (0, 1, 1, 1);
        _involuntary[slot] = _recipe.Signals.InvoluntaryShare >= 1 || _rng.Chance(_recipe.Signals.InvoluntaryShare);
        // Different starting moods let clones take different roles.
        (_fastMemory[slot], _slowMemory[slot]) = (_rng.Range(-1, 1), _rng.Range(-1, 1));
        (_taste[slot], _otherTaste[slot], _reward[slot]) = (0, 0, 0);
        _experience[slot] = new float[genome is null ? 0 : (IsPrey(slot) ? _cast.PreyBrain : _cast.PredatorBrain).ExperienceSize];
        if (IsPrey(slot)) PreyAlive++; else PredatorsAlive++;
        if (IsPoisonous(slot)) _poisonousAlive++;
    }

    private void Leave(int slot)
    {
        Alive[slot] = false;
        (Hidden[slot], Loudness[slot]) = (false, 0);
        X[slot] = Y[slot] = float.NaN;
        if (IsPrey(slot)) PreyAlive--; else PredatorsAlive--;
        if (IsPoisonous(slot)) _poisonousAlive--;
    }

    private void Gain(int slot, float amount)
    {
        Fitness[slot] += amount;
        Tally[IsPrey(slot) ? Count.PreyScore : Count.PredatorScore] += amount;
        if (IsPoisonous(slot)) Tally[Count.PoisonousScore] += amount;
        Energy[slot] += amount;
    }

    /// <summary>
    /// A method of its own because Decide clears its buffers with wide registers, and some processors run MathF functions much
    /// slower until those are released. Inside Decide this loop would halve the speed of the whole simulation there.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UpdateDirections()
    {
        for (int i = 0; i < Slots; i++)
            if (Alive[i])
                (_sin[i], _cos[i]) = MathF.SinCos(Heading[i]);
    }

    private void Decide()
    {
        Span<float> senses = stackalloc float[Senses.Count];
        Span<float> actions = stackalloc float[Actions.Count];
        Span<int> found = stackalloc int[_foundCapacity];
        float[] heard = Perceived(Loudness, _handicap.DelayedSignals, ref _loudnessHistory);
        float[] pace = Perceived(Pace, _handicap.DelayedMotion, ref _paceHistory);

        for (int i = 0; i < Slots; i++)
        {
            if (!Alive[i]) continue;
            bool prey = IsPrey(i);
            senses.Clear();
            var view = prey ? SensePrey(i, senses, found, heard, pace) : SensePredator(i, senses, found);
            if (!(prey ? _handicap.PreyForget || _handicap.PreyNaive : _handicap.PredatorsForget || _handicap.PredatorsNaive))
                (senses[Senses.Memory], senses[Senses.Memory + 1]) = (_fastMemory[i], _slowMemory[i]);
            senses[Senses.Bias] = 1;
            if (prey ? HasPoison && !_handicap.PreyNaive : HasPoisonousPrey && !_handicap.PredatorsNaive)
                SenseTaste(i, senses);
            if (Rocks.Count > 0 && !(prey ? _handicap.PreyBlindToRocks : _handicap.PredatorsBlindToRocks))
                SeeRocks(i, senses);
            if (_continuous)
                senses[Senses.Energy] = Energy[i] / _recipe.Ecology.BirthEnergy;
            else if (prey && _recipe.Hunger.PreyLasts > 0)
                senses[Senses.Energy] = _handicap.PreyFeel ?? Fed[i];

            var species = prey ? _recipe.Prey : _recipe.Predator;
            if (species.SprintSteps > 0)
                senses[Senses.Stamina] = Stamina[i];
            if (Genomes[i] is { } genome)
            {
                Think(i, prey, genome, senses, actions);
                _fastMemory[i] += FastMemoryRate * (actions[Actions.FastMemory] - _fastMemory[i]);
                _slowMemory[i] += SlowMemoryRate * (actions[Actions.SlowMemory] - _slowMemory[i]);
            }
            else
            {
                FollowScript(i, prey, view, species, actions);
            }
            Act(i, prey, species, view, actions);
        }
        CountPreyPace(found);
    }

    private void Act(int i, bool prey, SpeciesRecipe species, View view, ReadOnlySpan<float> actions)
    {
        float throttle = (actions[Actions.Throttle] + 1) / 2;
        if (Busy[i] > 0)
            throttle *= BusySpeed;
        if (species.SprintSteps > 0)
            throttle = Tire(i, species, throttle);
        bool hidden = false;
        if (prey)
        {
            Health[i] = MathF.Min(1, Health[i] + 1f / _recipe.Attack.HealingSteps);
            _seesPredator[i] = view.Threatened;
            bool hiding = throttle < HidingThrottle && _recipe.Hiding.Mode switch
            {
                HidingMode.Anywhere => true,
                HidingMode.Refuges => view.InRefuge,
                _ => false,
            };
            if (hiding)
            {
                hidden = _still[i]++ >= _recipe.Hiding.SettlingSteps;
                throttle = 0;
            }
            else
            {
                _still[i] = 0;
                Earn(i, _recipe.Food.PastureIncome * FreshGrass(throttle));
            }

            var signals = _recipe.Signals;
            bool cue = signals.Enabled && view.Threatened && _involuntary[i] && _rng.Chance(signals.Involuntary);
            float call = !signals.Enabled || !signals.Voluntary ? 0
                : signals.Graded ? (actions[Actions.Signal] + 1) / 2
                : actions[Actions.Signal] > signals.Threshold ? 1 : 0;
            float effort = cue ? 1 : call;
            float loudness = cue || view.Threatened ? effort : effort * signals.CalmVoice;
            Gain(i, -signals.Cost * effort);
            _nextLoudness[i] = loudness;
            CountBehaviour(view.Threatened, loudness, call, hidden);
        }
        else if (view.Nearest >= 0 && Busy[i] == 0)
        {
            CountHuntPace(view.NearestDistance, throttle);
        }
        _nextHidden[i] = hidden;
        _nextHeading[i] = Heading[i] + actions[Actions.Turn] * species.MaxTurn;
        _nextPace[i] = throttle;
        Gain(i, -species.MoveCost * throttle * throttle);
    }

    /// <summary>Uses stamina above cruising speed and restores it below. Returns the throttle the remaining stamina can pay for.</summary>
    private float Tire(int i, SpeciesRecipe species, float throttle)
    {
        float affordable = MathF.Min(1, Stamina[i] * species.SprintSteps);
        throttle = MathF.Min(throttle, species.Cruise + (1 - species.Cruise) * affordable);
        float excess = (throttle - species.Cruise) / (1 - species.Cruise);
        Stamina[i] = Math.Clamp(Stamina[i] + (excess > 0 ? -excess / species.SprintSteps : 1f / species.RecoverySteps), 0, 1);
        return throttle;
    }

    /// <summary>Share of the full income that a prey finds at this pace.</summary>
    private float FreshGrass(float pace)
    {
        float enough = _recipe.Food.GrazingPace;
        return pace >= enough ? 1 : pace / enough;
    }

    private void Earn(int prey, float amount)
    {
        Gain(prey, amount);
        Tally[Count.PreyIncome] += amount;
    }

    private void Move()
    {
        for (int i = 0; i < Slots; i++)
        {
            if (!Alive[i]) continue;
            float heading = _nextHeading[i];
            if (heading > MathF.PI) heading -= MathF.Tau;
            else if (heading < -MathF.PI) heading += MathF.Tau;
            Heading[i] = heading;
            var (sin, cos) = MathF.SinCos(heading);
            float speed = _nextPace[i] * (IsPrey(i) ? _recipe.Prey : _recipe.Predator).Speed;
            Place(i, X[i] + cos * speed, Y[i] + sin * speed);
            Pace[i] = _nextPace[i];
            Loudness[i] = _nextLoudness[i];
            Hidden[i] = _nextHidden[i];
        }
    }

    /// <summary>Moves overlapping bodies apart, half the overlap each.</summary>
    private void PushApart(int from, int to, float radius)
    {
        if (radius <= 0) return;
        Span<int> found = stackalloc int[_foundCapacity];
        for (int i = from; i < Math.Min(to, Slots); i++)
        {
            if (!Alive[i]) continue;
            int n = Near(X, Y, from, to, X[i], Y[i], 2 * radius, found);
            for (int k = 0; k < n; k++)
            {
                int j = found[k];
                if (j <= i) continue;
                float dx = Wrap(X[j] - X[i]), dy = Wrap(Y[j] - Y[i]);
                float distance = MathF.Sqrt(dx * dx + dy * dy);
                if (distance >= 2 * radius) continue; // moved away while handling an earlier neighbour
                if (distance < 1e-3f)
                    (dx, dy, distance) = (1e-3f, 0, 1e-3f);
                float push = (2 * radius - distance) / 2 / distance;
                Place(i, X[i] - dx * push, Y[i] - dy * push);
                Place(j, X[j] + dx * push, Y[j] + dy * push);
            }
        }
    }

    /// <summary>Puts a species into the world, scattered or, with a radius, around one random place.</summary>
    private void Settle(int first, float[]?[] genomes, float radius)
    {
        var (homeX, homeY) = radius > 0 ? (RandomPlace(), RandomPlace()) : default;
        for (int i = 0; i < genomes.Length; i++)
        {
            var (x, y) = radius > 0 ? PlaceNear(homeX, homeY, radius) : (RandomPlace(), RandomPlace());
            for (int tries = 0; tries < Tries && IsInRock(x, y); tries++)
                (x, y) = radius > 0 ? PlaceNear(homeX, homeY, radius) : (RandomPlace(), RandomPlace());
            Enter(first + i, genomes[i], x, y, _recipe.Ecology.StartEnergy);
        }
    }

    private (float X, float Y) PlaceNear(float x, float y, float radius)
    {
        float distance = radius * MathF.Sqrt(_rng.Unit()); // the root spreads them evenly over the circle
        var (sin, cos) = MathF.SinCos(_rng.Unit() * MathF.Tau);
        return (Fit(x + distance * cos), Fit(y + distance * sin));
    }

    private void Place(int i, float x, float y) => (X[i], Y[i]) = OutOfRock(Fit(x), Fit(y));

    private float Fit(float v)
    {
        if (float.IsPositiveInfinity(_half))
            return Math.Clamp(v, 0, MathF.BitDecrement(_size));
        if (v < 0) v += _size;
        else if (v >= _size) v -= _size;
        return v >= _size ? 0 : v; // a tiny negative number plus the size can round up to the size
    }

    /// <summary>Shortest offset along one axis, going around the edge if the world wraps.</summary>
    private float Wrap(float d) => d > _half ? d - _size : d < -_half ? d + _size : d;

    private float RandomPlace() => _rng.Unit() * _size;

    /// <summary>Collects the slots in [from, to) closer than the radius. Both bounds are multiples of 8.</summary>
    private int Near(float[] xs, float[] ys, int from, int to, float x, float y, float radius, Span<int> found)
    {
        int count = 0;
        if (from >= to) return 0;
        var size = Vector256.Create(_size);
        var half = Vector256.Create(_half);
        var minusHalf = Vector256.Create(-_half);
        var px = Vector256.Create(x);
        var py = Vector256.Create(y);
        var limit = Vector256.Create(radius * radius);
        ref float rx = ref xs[0];
        ref float ry = ref ys[0];
        for (int at = from; at < to; at += 8)
        {
            var dx = Vector256.LoadUnsafe(ref rx, (nuint)at) - px;
            var dy = Vector256.LoadUnsafe(ref ry, (nuint)at) - py;
            dx -= Vector256.GreaterThan(dx, half) & size;
            dx += Vector256.LessThan(dx, minusHalf) & size;
            dy -= Vector256.GreaterThan(dy, half) & size;
            dy += Vector256.LessThan(dy, minusHalf) & size;
            uint hits = Vector256.LessThan(dx * dx + dy * dy, limit).ExtractMostSignificantBits();
            while (hits != 0)
            {
                found[count++] = at + BitOperations.TrailingZeroCount(hits);
                hits &= hits - 1;
            }
        }
        return count;
    }

    private static int RoundUp(int n) => (n + 7) & ~7;

    private static float[] Filled(int length, float value)
    {
        var array = new float[length];
        Array.Fill(array, value);
        return array;
    }

    /// <summary>Smallest cosine of the angle from straight ahead that is still visible.</summary>
    private static float FieldLimit(SpeciesRecipe s) => s.FieldOfView >= 360 ? -2 : MathF.Cos(s.FieldOfView / 2 * MathF.PI / 180);
}
