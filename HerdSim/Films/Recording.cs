using HerdSim.Brains;
using HerdSim.Evolution;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Films;

/// <summary>What a creature sensed, what it did, and what it had learned by then.</summary>
public sealed record Thought(float[] Senses, float[] Actions, float[] Learned);

/// <summary>A world at the start of a step.</summary>
public sealed class Moment
{
    public required float[] X, Y, Heading, Pace, Loudness, Health, Fitness;
    public required bool[] Alive, Hidden, SeesPredator;
    public required int[] Busy;
    public required float[] ItemX, ItemY;
    public required bool[] Good;
    /// <summary>Of the creature whose mind is recorded, during this step.</summary>
    public Thought? Thought;
}

/// <summary>The complete history of one world, recorded before anything is drawn or judged.</summary>
public sealed class Recording
{
    private readonly List<Moment> _moments = [];
    private readonly float _size, _half;

    public Recipe Recipe { get; }
    public int World { get; }
    public int PredatorStart { get; }
    public int PreyCount { get; }
    public int Slots { get; }
    public float[]?[] Genomes { get; }
    /// <summary>The look each prey was born with, from 0 to 1.</summary>
    public float[] Look { get; }
    public IReadOnlyList<(float X, float Y)> Rocks { get; }
    public List<(int Step, Attack Attack)> Attacks { get; } = [];
    public List<(int Step, Meal Meal)> Meals { get; } = [];

    public int Steps => _moments.Count;
    public Moment this[int step] => _moments[step];
    public Moment this[Index step] => _moments[step];

    /// <summary>The creature whose thoughts are recorded, or -1.</summary>
    public int Followed { get; } = -1;

    /// <param name="follow">A creature, e.g. "prey 3", whose thoughts are recorded. That has no effect on what happens.</param>
    public Recording(Recipe recipe, Genomes genomes, int world, string? follow = null, Handicap handicap = default)
    {
        if (recipe.Evolution.Mode == EvolutionMode.Continuous)
            throw new UserError("Films and searches need lives with a beginning and an end, which continuous evolution does not have. Use render.");
        var thoughts = new List<Thought>();
        var arena = Replay.World(recipe, genomes, world, handicap, follow is null ? null : brain => new Listener(brain, thoughts));
        (Recipe, World, PredatorStart, PreyCount, Slots) = (recipe, world, arena.PredatorStart, arena.PreySlots, arena.Slots);
        (_size, _half) = (recipe.World.Size, recipe.World.Edges == Edges.Wrap ? recipe.World.Size / 2 : float.PositiveInfinity);
        (Genomes, Look, Rocks) = (arena.Genomes[..Slots], arena.Look[..Slots], arena.Rocks);
        if (follow is not null) Followed = Slot(follow);
        int items = recipe.Food.Items;
        for (int t = 0; t < recipe.World.Steps && arena.PreyAlive > 0; t++)
        {
            var moment = new Moment
            {
                X = arena.X[..Slots], Y = arena.Y[..Slots], Heading = arena.Heading[..Slots], Pace = arena.Pace[..Slots], Loudness = arena.Loudness[..Slots],
                Health = arena.Health[..Slots], Fitness = arena.Fitness[..Slots], Alive = arena.Alive[..Slots], Hidden = arena.Hidden[..Slots], Busy = arena.Busy[..Slots],
                SeesPredator = [.. Enumerable.Range(0, Slots).Select(arena.SeesPredator)],
                ItemX = arena.ItemX[..items], ItemY = arena.ItemY[..items], Good = [.. Enumerable.Range(0, items).Select(arena.IsGood)],
            };
            _moments.Add(moment);
            thoughts.Clear();
            arena.Step();
            if (Followed >= 0 && moment.Alive[Followed] && Genomes[Followed] is not null)
                moment.Thought = thoughts[Enumerable.Range(0, Followed).Count(i => moment.Alive[i] && Genomes[i] is not null)]; // creatures think in turn
            Attacks.AddRange(arena.LatestAttacks.Select(a => (t, a)));
            Meals.AddRange(arena.LatestMeals.Select(m => (t, m)));
        }
    }

    public bool IsPrey(int slot) => slot < PredatorStart;

    /// <summary>"prey 3" or "predator 0".</summary>
    public string Name(int slot) => IsPrey(slot) ? $"prey {slot}" : $"predator {slot - PredatorStart}";

    /// <summary>The slot of a creature given as "prey 3" or "predator 0".</summary>
    public int Slot(string name)
    {
        var words = name.Split(' ');
        if (words.Length == 2 && words[0] is "prey" or "predator" && int.TryParse(words[1], out int number) && number >= 0)
        {
            bool prey = words[0] == "prey";
            int count = prey ? PreyCount : Slots - PredatorStart;
            return number < count ? (prey ? 0 : PredatorStart) + number : throw new UserError($"There is no {name}: the numbers go from 0 to {count - 1}.");
        }
        throw new UserError($"Cannot read \"{name}\". Use for example \"prey 3\" or \"predator 0\".");
    }

    /// <summary>Shortest offset along one axis, around the edge if the world wraps.</summary>
    public float Wrap(float d) => d > _half ? d - _size : d < -_half ? d + _size : d;

    public float Distance(int step, int a, int b)
    {
        var m = this[step];
        float dx = Wrap(m.X[b] - m.X[a]), dy = Wrap(m.Y[b] - m.Y[a]);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public IEnumerable<int> Prey(int step) => Enumerable.Range(0, PreyCount).Where(i => this[step].Alive[i]);

    public IEnumerable<int> Predators(int step) => Enumerable.Range(PredatorStart, Slots - PredatorStart).Where(i => this[step].Alive[i]);

    /// <summary>Living prey within the radius of a creature, without itself.</summary>
    public int Company(int step, int slot, float radius = 30) => Prey(step).Count(i => i != slot && Distance(step, slot, i) < radius);

    /// <summary>Distance to the nearest of some others; infinite if there are none.</summary>
    public float Nearest(int step, int slot, IEnumerable<int> others) => others.Where(i => i != slot).Select(i => Distance(step, slot, i)).DefaultIfEmpty(float.PositiveInfinity).Min();

    /// <summary>Passes everything on to the real brain and notes what went in and out.</summary>
    private sealed class Listener(IBrain brain, List<Thought> notes) : IBrain
    {
        public int GenomeSize => brain.GenomeSize;
        public int ExperienceSize => brain.ExperienceSize;
        public IReadOnlyList<string>? GeneNames => brain.GeneNames;
        public float[] Random(ref Rng rng) => brain.Random(ref rng);
        public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng) => brain.Cross(child, other, ref rng);

        public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions)
        {
            brain.Think(genome, senses, actions);
            notes.Add(new Thought(senses.ToArray(), actions.ToArray(), []));
        }

        /// <summary>A brain learns first and then acts, so what it knows now is what it acted on.</summary>
        public void ThinkAndLearn(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions, Span<float> experience, float reward)
        {
            brain.ThinkAndLearn(genome, senses, actions, experience, reward);
            notes.Add(new Thought(senses.ToArray(), actions.ToArray(), experience.ToArray()));
        }
    }
}
