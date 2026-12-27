using System.Numerics;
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
}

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
    private const int SignalDelay = 150;

    private readonly Recipe _recipe;
    private readonly Cast _cast;
    private readonly Handicap _handicap;
    private readonly bool _continuous;
    private readonly float _size, _half;
    private readonly float _preyFov, _predatorFov;
    private readonly int _foundCapacity;
    private Rng _rng;

    private readonly float[] _cos, _sin, _nextHeading, _nextSpeed, _fastMemory, _slowMemory;
    private readonly float[] _nextLoudness;
    private readonly bool[] _nextHidden;
    /// <summary>Prey born with the involuntary signal.</summary>
    private readonly bool[] _involuntary;
    /// <summary>Steps a prey has kept still in order to hide.</summary>
    private readonly int[] _still;
    private float[][]? _loudnessHistory;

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
    public float[]?[] Genomes { get; }
    public float[] ItemX { get; }
    public float[] ItemY { get; }
    public (float X, float Y)[] Refuges { get; }
    public ScentField? Scent { get; }
    /// <summary>Where prey died during the latest step.</summary>
    public List<(float X, float Y)> LatestKills { get; } = [];
    public Tally Tally { get; private set; } = new();

    public Arena(Recipe recipe, Cast cast, ulong seed, Handicap handicap = default, bool continuous = false)
    {
        (_recipe, _cast, _handicap, _continuous) = (recipe, cast, handicap, continuous);
        _rng = new Rng(seed);
        _size = recipe.World.Size;
        _half = recipe.World.Edges == Edges.Wrap ? _size / 2 : float.PositiveInfinity;
        _preyFov = FieldLimit(recipe.Prey);
        _predatorFov = FieldLimit(recipe.Predator);

        PreySlots = Math.Max(cast.Prey.Length, continuous ? recipe.Ecology.MaxPrey : 0);
        int predatorSlots = Math.Max(cast.Predators.Length, continuous ? recipe.Ecology.MaxPredators : 0);
        PredatorStart = RoundUp(PreySlots);
        Slots = PredatorStart + predatorSlots;
        int padded = PredatorStart + RoundUp(predatorSlots);

        X = Filled(padded, float.NaN);
        Y = Filled(padded, float.NaN);
        (Heading, Fitness, Energy) = (new float[padded], new float[padded], new float[padded]);
        (Age, Busy) = (new int[padded], new int[padded]);
        (Alive, Hidden, Loudness) = (new bool[padded], new bool[padded], new float[padded]);
        Genomes = new float[padded][];
        (_cos, _sin, _nextHeading, _nextSpeed) = (new float[padded], new float[padded], new float[padded], new float[padded]);
        (_fastMemory, _slowMemory) = (new float[padded], new float[padded]);
        (_nextLoudness, _nextHidden, _involuntary) = (new float[padded], new bool[padded], new bool[padded]);
        _still = new int[padded];
        ItemX = Filled(RoundUp(recipe.Food.Items), float.NaN);
        ItemY = Filled(RoundUp(recipe.Food.Items), float.NaN);
        _foundCapacity = Math.Max(padded, ItemX.Length) + 8;

        for (int i = 0; i < cast.Prey.Length; i++)
            Enter(i, cast.Prey[i], RandomPlace(), RandomPlace(), recipe.Ecology.StartEnergy);
        for (int i = 0; i < cast.Predators.Length; i++)
            Enter(PredatorStart + i, cast.Predators[i], RandomPlace(), RandomPlace(), recipe.Ecology.StartEnergy);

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
        LatestKills.Clear();
        Tally[Count.StepsRun]++;
        Tally[Count.PreySteps] += PreyAlive;
        Tally[Count.PredatorSteps] += PredatorsAlive;
        Decide();
        Move();
        PushApart(0, PredatorStart, _recipe.Prey.BodyRadius);
        PushApart(PredatorStart, Alive.Length, _recipe.Predator.BodyRadius);
        Eat();
        Hunt();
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
    }

    private bool IsPrey(int slot) => slot < PredatorStart;

    private void Enter(int slot, float[]? genome, float x, float y, float energy)
    {
        Alive[slot] = true;
        Genomes[slot] = genome;
        (X[slot], Y[slot], Heading[slot]) = (x, y, _rng.Range(-MathF.PI, MathF.PI));
        (Fitness[slot], Energy[slot], Age[slot], Busy[slot], _still[slot]) = (0, energy, 0, 0, 0);
        (Hidden[slot], Loudness[slot]) = (false, 0);
        _involuntary[slot] = _recipe.Signals.InvoluntaryShare >= 1 || _rng.Chance(_recipe.Signals.InvoluntaryShare);
        // Different starting moods let clones take different roles.
        (_fastMemory[slot], _slowMemory[slot]) = (_rng.Range(-1, 1), _rng.Range(-1, 1));
        if (IsPrey(slot)) PreyAlive++; else PredatorsAlive++;
    }

    private void Leave(int slot)
    {
        Alive[slot] = false;
        (Hidden[slot], Loudness[slot]) = (false, 0);
        X[slot] = Y[slot] = float.NaN;
        if (IsPrey(slot)) PreyAlive--; else PredatorsAlive--;
    }

    private void Gain(int slot, float amount)
    {
        Fitness[slot] += amount;
        Energy[slot] += amount;
    }

    private void Decide()
    {
        Span<float> senses = stackalloc float[Senses.Count];
        Span<float> actions = stackalloc float[Actions.Count];
        Span<int> found = stackalloc int[_foundCapacity];
        for (int i = 0; i < Slots; i++)
            if (Alive[i])
                (_sin[i], _cos[i]) = MathF.SinCos(Heading[i]);
        float[] heard = SignalsToHear();

        for (int i = 0; i < Slots; i++)
        {
            if (!Alive[i]) continue;
            bool prey = IsPrey(i);
            senses.Clear();
            var view = prey ? SensePrey(i, senses, found, heard) : SensePredator(i, senses, found);
            senses[Senses.Memory] = _fastMemory[i];
            senses[Senses.Memory + 1] = _slowMemory[i];
            senses[Senses.Bias] = 1;
            if (_continuous)
                senses[Senses.Energy] = Energy[i] / _recipe.Ecology.BirthEnergy;

            var species = prey ? _recipe.Prey : _recipe.Predator;
            if (Genomes[i] is { } genome)
            {
                (prey ? _cast.PreyBrain : _cast.PredatorBrain).Think(genome, senses, actions);
                _fastMemory[i] += FastMemoryRate * (actions[Actions.FastMemory] - _fastMemory[i]);
                _slowMemory[i] += SlowMemoryRate * (actions[Actions.SlowMemory] - _slowMemory[i]);
            }
            else
            {
                FollowScript(i, prey, view, species.MaxTurn, actions);
            }
            Act(i, prey, species, view, actions);
        }
    }

    private void Act(int i, bool prey, SpeciesRecipe species, View view, ReadOnlySpan<float> actions)
    {
        float throttle = (actions[Actions.Throttle] + 1) / 2;
        if (Busy[i] > 0)
            throttle *= BusySpeed;
        bool hidden = false;
        if (prey)
        {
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
                Earn(i, _recipe.Food.PastureIncome);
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
        _nextHidden[i] = hidden;
        _nextHeading[i] = Heading[i] + actions[Actions.Turn] * species.MaxTurn;
        _nextSpeed[i] = throttle * species.Speed;
        Gain(i, -species.MoveCost * throttle * throttle);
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
            Place(i, X[i] + cos * _nextSpeed[i], Y[i] + sin * _nextSpeed[i]);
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

    private void Place(int i, float x, float y) => (X[i], Y[i]) = (Fit(x), Fit(y));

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
