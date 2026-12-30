using System.Text.Json.Nodes;
using HerdSim.Brains;
using HerdSim.Evolution;
using HerdSim.Output;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

/// <summary>Poisonous prey, their looks, and predators that learn whom to leave alone.</summary>
public class DefenceTests
{
    /// <summary>Stands still, and notes what it sensed and how it was rewarded.</summary>
    private sealed class Biter : IBrain
    {
        public readonly List<float> Rewards = [];
        public float[] Sensed = [], Experience = [];
        public int GenomeSize => 1;
        public int ExperienceSize => 1;
        public IReadOnlyList<string>? GeneNames => null;
        public float[] Random(ref Rng rng) => [0];
        public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng) { }
        public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions) => throw new InvalidOperationException("it learns");

        public void ThinkAndLearn(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions, Span<float> experience, float reward)
        {
            Rewards.Add(reward);
            (Sensed, Experience) = (senses.ToArray(), experience.ToArray());
            experience[0]++;
            actions.Clear();
            actions[Actions.Throttle] = -1;
        }
    }

    /// <summary>Prey 0 and 1 are poisonous, prey 2 and 3 are not. All are far from the predator at (200, 200), which looks to the right.</summary>
    private static Arena World(Biter predator, ulong seed = 1, Handicap handicap = default, float[]?[]? prey = null, params (string, JsonNode?)[] more)
    {
        var recipe = Make.Recipe([("prey.count", 4), ("prey.population", 32), ("defence.poisonous", 2), ("defence.cost", 0.5), ("defence.looksRedrawn", false), ("prey.scriptedPace", 0),
            ("attack.bites", 2), ("attack.healingSteps", 1_000_000), ("attack.failedAttackSteps", 0), ("attack.handlingSteps", 0), ("attack.confusion", 0), ("world.steps", 100), .. more]);
        var arena = new Arena(recipe, new Cast(new RuleBrain(), predator, prey ?? new float[]?[4], [[0f]]), seed, handicap);
        for (int i = 0; i < 4; i++) Make.Put(arena, i, 20 + 20 * i, 20);
        Make.Put(arena, arena.PredatorStart, 200, 200);
        return arena;
    }

    /// <summary>Puts one prey next to the predator for a single step.</summary>
    private static void Serve(Arena arena, int prey)
    {
        Make.Put(arena, prey, 202, 200);
        arena.Step();
        if (arena.Alive[prey]) Make.Put(arena, prey, 20 + 20 * prey, 20);
    }

    [Test]
    public void Biting_poisonous_prey_costs_and_killing_it_brings_nothing()
    {
        var arena = World(new Biter());
        int predator = arena.PredatorStart;
        Serve(arena, 0);
        Assert.That((arena.Fitness[predator], arena.Alive[0]), Is.EqualTo((-0.5f, true)), "the prey survives one bite");
        Serve(arena, 0);
        Assert.That((arena.Fitness[predator], arena.Alive[0]), Is.EqualTo((-1f, false)), "the second kills it, for nothing");
        Serve(arena, 2);
        Serve(arena, 2);
        Assert.That((arena.Fitness[predator], arena.Alive[2]), Is.EqualTo((0f, false)), "harmless prey feeds as usual");
        double Total(Count count) => arena.Tally[count];
        Assert.That((Total(Count.PredatorScore), Total(Count.Kills), Total(Count.PoisonousKills)), Is.EqualTo((0d, 2d, 1d)));
        Assert.That((Total(Count.PoisonousBites), Total(Count.HarmlessBites)), Is.EqualTo((2d, 2d)));
        Assert.That((Total(Count.PoisonousChosen), Total(Count.HarmlessChosen)), Is.EqualTo((1d, 1d)), "only first bites are a choice");
        Assert.That(Total(Count.HarmlessChosenByChance), Is.EqualTo(2 / 4d + 2 / 3d).Within(1e-6), "of the healthy prey at each first bite");
        Assert.That(Enumerable.Range(0, Tally.LifeParts).Sum(part => arena.Tally.Choices(part).Harmless + arena.Tally.Choices(part).Poisonous), Is.EqualTo(2));
        Assert.That(Total(Count.PoisonousSteps), Is.EqualTo(2 + 2 + 1 + 1), "counted at the start of each step");
    }

    [Test]
    public void A_bite_teaches_one_step_later_and_leaves_a_taste_that_goes_with_the_look()
    {
        var brain = new Biter();
        var arena = World(brain);
        Serve(arena, 0);
        Serve(arena, 2);
        Assert.That((brain.Sensed[Senses.Taste], brain.Sensed[Senses.OtherTaste]), Is.EqualTo((0f, -0.9f)), "poisonous prey look like the second extreme");
        arena.Step();
        Assert.That((brain.Sensed[Senses.Taste], brain.Sensed[Senses.OtherTaste]), Is.EqualTo((0.9f, 0f)), "harmless ones like the first");
        arena.Step();
        Assert.That(brain.Rewards, Is.EqualTo(new[] { 0f, -1f, 1f, 0f }));
    }

    [TestCase(false, 3)]
    [TestCase(true, 0)]
    public void Naive_predators_live_every_step_as_if_it_were_their_first(bool naive, int remembered)
    {
        var brain = new Biter();
        var arena = World(brain, handicap: new Handicap { PredatorsNaive = naive });
        arena.Step();
        arena.Step();
        Serve(arena, 0);
        arena.Step();
        Assert.That(brain.Experience, Is.EqualTo(new float[] { remembered }));
        Assert.That(brain.Sensed[Senses.OtherTaste] == 0, Is.EqualTo(naive));
        Assert.That(brain.Sensed[Senses.Memory] == 0 && brain.Sensed[Senses.Memory + 1] == 0, Is.EqualTo(naive));
    }

    [Test]
    public void Predators_see_the_two_looks_with_different_eyes_and_the_look_of_the_nearest_prey()
    {
        var brain = new Biter();
        var arena = World(brain, more: ("predator.tracksMotion", true));
        Make.Put(arena, 0, 230, 201); // poisonous, ahead and slightly left
        Make.Put(arena, 2, 160, 201); // harmless, behind
        arena.Step();
        float Closeness(float distance) => 1 - MathF.Sqrt(distance * distance + 1) / 80;
        float[] Eye(int first) => brain.Sensed[first..(first + Senses.Sectors)];
        Assert.That(Eye(Senses.OtherTarget), Is.EqualTo(new[] { Closeness(30), 0, 0, 0, 0, 0, 0, 0 }).Within(1e-4));
        Assert.That(Eye(Senses.Target), Is.EqualTo(new[] { 0, 0, 0, Closeness(40), 0, 0, 0, 0 }).Within(1e-4));
        Assert.That(brain.Sensed[Senses.TargetLook], Is.EqualTo(1));
    }

    private static float[] PreyWithLook(float gene)
    {
        var genome = new float[new BodyBrain(new RuleBrain()).GenomeSize];
        genome[^1] = gene;
        return genome;
    }

    /// <summary>What a predator sees of the look of prey 0 to 3, whose inherited looks are given as genes.</summary>
    private static float[] SeenLooks(ulong seed, Handicap handicap, bool redrawn, params float[] genes)
    {
        var brain = new Biter();
        var recipe = Make.Recipe(("prey.count", 4), ("prey.population", 32), ("prey.brain", "rules"), ("defence.poisonous", 2), ("defence.looksEvolve", "both"), ("defence.looksRedrawn", redrawn), ("predator.tracksMotion", true));
        var arena = new Arena(recipe, new Cast(new BodyBrain(new RuleBrain()), brain, [.. genes.Select(PreyWithLook)], [[0f]]), seed, handicap);
        return [.. Enumerable.Range(0, 4).Select(i =>
        {
            for (int k = 0; k < 4; k++) Make.Put(arena, k, 20, 20 + 20 * k);
            Make.Put(arena, arena.PredatorStart, 200, 200);
            Make.Put(arena, i, 230, 200);
            arena.Step();
            return (brain.Sensed[Senses.TargetLook] + 1) / 2;
        })];
    }

    [Test]
    public void Prey_look_as_their_last_gene_says_and_tests_can_disguise_them()
    {
        float Look(float gene) => (1 + MathF.Tanh(gene)) / 2;
        float[] genes = [2, 1, -1, 0], own = [.. genes.Select(Look)];
        Assert.That(SeenLooks(1, default, redrawn: false, genes), Is.EqualTo(own).Within(1e-5));
        Assert.That(SeenLooks(1, new Handicap { PoisonousLookHarmless = true }, redrawn: false, genes), Is.EqualTo(new[] { own[2], own[3], own[2], own[3] }).Within(1e-5));
        Assert.That(SeenLooks(1, new Handicap { HarmlessLookOpposite = true }, redrawn: false, genes), Is.EqualTo(new[] { own[0], own[1], 0, 0 }).Within(1e-5));
        Assert.That(SeenLooks(1, new Handicap { HarmlessLookOpposite = true }, redrawn: false, [-2, -1, 1, 0]), Is.EqualTo(new[] { Look(-2), Look(-1), 1, 1 }).Within(1e-5));
    }

    [TestCase("none", 1, 1, 0, 0)]
    [TestCase("poisonous", 0.2f, 0.2f, 0, 0)]
    [TestCase("harmless", 1, 1, 0.2f, 0.2f)]
    [TestCase("both", 0.2f, 0.2f, 0.2f, 0.2f)]
    public void The_recipe_says_whose_looks_are_inherited(string who, float first, float second, float third, float fourth)
    {
        var recipe = Make.Recipe(("prey.count", 4), ("prey.population", 32), ("prey.brain", "rules"), ("defence.poisonous", 2), ("defence.looksEvolve", who));
        var arena = new Arena(recipe, new Cast(new BodyBrain(new RuleBrain()), new RuleBrain(), [.. Enumerable.Repeat(PreyWithLook(MathF.Atanh(-0.6f)), 4)], []), 1);
        Assert.That(arena.Look[..4], Is.EqualTo(new[] { first, second, third, fourth }).Within(1e-5));
        Assert.That(arena.Tally[Count.LookPoisonous] + arena.Tally[Count.LookHarmless], Is.EqualTo(first + second + third + fourth).Within(1e-5));
    }

    [TestCase("none", 1, 0)]
    [TestCase("both", 0, 0)] // nothing to report
    public void Scripted_prey_do_not_count_where_looks_evolve(string who, double poisonous, double harmless)
    {
        var recipe = Make.Recipe(("prey.count", 4), ("prey.population", 32), ("prey.brain", "rules"), ("prey.scripted", 4), ("defence.poisonous", 2), ("defence.looksEvolve", who));
        var arena = new Arena(recipe, new Cast(new BodyBrain(new RuleBrain()), new RuleBrain(), new float[]?[4], []), 1);
        Assert.That(arena.Look[..4], Is.EqualTo(new[] { 1f, 1, 0, 0 }));
        Assert.That((arena.Tally.Ratio(Count.LookPoisonous, Count.PoisonousLooks), arena.Tally.Ratio(Count.LookHarmless, Count.HarmlessLooks)), Is.EqualTo((poisonous, harmless)));
        Assert.That(arena.Tally[Count.PoisonousLooks] + arena.Tally[Count.HarmlessLooks], Is.EqualTo(who == "none" ? 4 : 0));
    }

    [Test]
    public void In_half_of_the_worlds_looks_appear_the_other_way_round()
    {
        float[] genes = [2, 1, -1, 0];
        float plain = SeenLooks(1, default, redrawn: false, genes)[0];
        var seen = Enumerable.Range(1, 200).Select(seed => SeenLooks((ulong)seed, default, redrawn: true, genes)[0]).ToList();
        Assert.That(seen.Count(look => MathF.Abs(look - plain) < 1e-5), Is.InRange(75, 125));
        Assert.That(seen, Is.All.EqualTo(plain).Within(1e-5).Or.EqualTo(1 - plain).Within(1e-5));
    }

    [Test]
    public void The_gene_for_the_look_mixes_and_mutates_but_never_reaches_the_brain()
    {
        var rng = new Rng(3);
        var plain = new NeuralBrain(8, Senses.BasicCount, learns: true);
        var brain = new BodyBrain(plain);
        Assert.That((brain.GenomeSize, brain.ExperienceSize), Is.EqualTo((plain.GenomeSize + 1, plain.ExperienceSize)));
        float[] genome = brain.Random(ref rng), senses = [.. Enumerable.Range(0, Senses.BasicCount).Select(_ => rng.Range(-1, 1))];
        float[] Think(IBrain b, float[] g)
        {
            var (actions, experience) = (new float[Actions.Count], new float[b.ExperienceSize]);
            for (int t = 0; t < 5; t++) b.ThinkAndLearn(g, senses, actions, experience, 1);
            return actions;
        }
        var before = Think(brain, genome);
        genome[^1] += 5;
        Assert.That(Think(brain, genome), Is.EqualTo(before));
        Assert.That(Think(plain, genome[..^1]), Is.EqualTo(before));

        int inherited = Enumerable.Range(0, 200).Count(_ =>
        {
            var child = new float[brain.GenomeSize];
            brain.Cross(child, Enumerable.Repeat(1f, brain.GenomeSize).ToArray(), ref rng);
            return child[^1] == 1;
        });
        Assert.That(inherited, Is.InRange(75, 125));
        Assert.That(new BodyBrain(new RuleBrain()).GeneNames![^1], Is.EqualTo("look"));
    }

    [Test]
    public void The_two_species_take_their_own_places_and_breed_among_themselves()
    {
        var rng = new Rng(4);
        var recipe = Make.Recipe(("prey.count", 12), ("prey.population", 24), ("defence.poisonous", 3), ("evolution.crossover", 1), ("evolution.mutationSize", 0));
        var seats = Breeding.ComposePrey(recipe, 16, 12, 24, ref rng);
        Assert.That(seats, Is.All.Matches<int[]>(world => world.Length == 12 && world[..3].All(g => g < 6) && world[3..].All(g => g is >= 6 and < 24)));
        Assert.That(seats.SelectMany(w => w).GroupBy(g => g).Select(g => g.Count()), Is.All.EqualTo(8));
        Assert.That(Breeding.ComposePrey(recipe, 2, 0, 24, ref rng), Is.All.Empty, "worlds with scripted prey only");

        recipe = Make.Recipe(("prey.count", 12), ("prey.population", 96), ("defence.poisonous", 6), ("prey.grouping", "clones"));
        Assert.That(Breeding.ComposePrey(recipe, 48, 12, 96, ref rng), Is.All.Matches<int[]>(world => world.Distinct().Count() == 2), "one genome for each species");
        recipe = Make.Recipe(("prey.count", 12), ("prey.population", 24), ("defence.poisonous", 3), ("evolution.crossover", 1), ("evolution.mutationSize", 0));

        var parents = Enumerable.Range(0, 24).Select(g => Enumerable.Repeat(g < 6 ? 1f : 2f, 20).ToArray()).ToArray();
        var children = Breeding.NextPrey(new RuleBrain(), parents, [.. Enumerable.Range(0, 24).Select(g => (double)g)], recipe, ref rng);
        Assert.That(children[..6].SelectMany(g => g), Is.All.EqualTo(1f));
        Assert.That(children[6..].SelectMany(g => g), Is.All.EqualTo(2f));
    }

    [TestCase(30, 10, 20, 3)]
    [TestCase(10, 30, 10, 1)] // three quarters of the living prey were poisonous
    [TestCase(0, 0, 0, 1)]
    public void Choosiness_allows_for_how_many_of_each_kind_there_are(int harmless, int poisonous, double byChance, double expected) =>
        Assert.That(Tally.Choosiness(harmless, poisonous, byChance), Is.EqualTo(expected).Within(0.12));

    private static Summary Judge(double naiveChoosiness, double contrast, double naive, double disguised, double exposed, bool evolve = true)
    {
        var recipe = Make.Recipe(("prey.count", 12), ("prey.population", 24), ("defence.poisonous", 6), ("defence.looksEvolve", evolve ? "both" : "none"));
        var metrics = Tally.Columns.ToDictionary(c => c.Name, _ => new[] { 1.0 });
        (metrics["generation"], metrics["lookContrast"]) = ([0], [contrast]);
        static Change Up(double high) => new(high - 0.1, high - 0.2, high);
        AssayResult Assay(string name, double predators = 1, double poisonous = 1, double harmless = 1) =>
            new(name, Choices(name == Assays.PredatorsNaive ? naiveChoosiness : 4), 1, 1, 1) { Predators = Up(predators), Poisonous = Up(poisonous), Harmless = Up(harmless) };
        static Tally Choices(double choosiness) => new() { [Count.HarmlessChosen] = 1000 * choosiness, [Count.PoisonousChosen] = 1000, [Count.HarmlessChosenByChance] = 500 * (1 + choosiness) };
        return Summary.Create(recipe, metrics, new Genomes([], []),
            [Assay(Assays.Unchanged), Assay(Assays.PredatorsNaive, predators: naive), Assay(Assays.PoisonousLookHarmless, poisonous: disguised), Assay(Assays.HarmlessLookOpposite, harmless: exposed)], 0);
    }

    [TestCase(1, -0.1, true)]
    [TestCase(3, -0.1, false)] // nearly as choosy without experience
    [TestCase(1, 0.1, false)] // not proven to need what they learned
    public void Predators_learn_only_if_experience_makes_them_choosy_and_they_need_it(double naiveChoosiness, double naive, bool learn) =>
        Assert.That(Judge(naiveChoosiness, 1, naive, 1, 1).PredatorsLearn, Is.EqualTo(learn));

    [TestCase(0.8, -0.1, 0.1, true, false)]
    [TestCase(0.8, 0.1, -0.1, false, false)] // looking different does not help the poisonous ones
    [TestCase(0.1, -0.1, -0.1, false, true)]
    [TestCase(0.1, -0.1, 0.1, false, false)] // alike, but harmless prey gain nothing from it
    public void Warning_colours_and_mimicry_need_the_right_looks_and_a_gain(double contrast, double disguised, double exposed, bool warning, bool mimicry)
    {
        var summary = Judge(3, contrast, -1, disguised, exposed);
        Assert.That((summary.WarningColours, summary.Mimicry), Is.EqualTo(((bool?)warning, (bool?)mimicry)));
        var fixedLooks = Judge(3, contrast, -1, disguised, exposed, evolve: false);
        Assert.That((fixedLooks.WarningColours, fixedLooks.Mimicry), Is.EqualTo(((bool?)null, (bool?)null)), "fixed looks cannot evolve");
    }

    /// <summary>A small, short version of the real thing: evolution finds predators that learn, and they fail once they cannot.</summary>
    [Test]
    public void Predators_evolve_that_learn_which_prey_to_leave_alone()
    {
        var recipe = Make.Recipe(("world.steps", 700), ("world.size", 250), ("attack.confusion", 0), ("attack.handlingSteps", 10), ("attack.failedAttackSteps", 10), ("attack.killRadius", 6),
            ("defence.poisonous", 16), ("defence.cost", 0.5), ("prey.count", 32), ("prey.scripted", 32), ("prey.scriptedPace", 0.25), ("prey.neighbourVision", 60),
            ("predator.count", 3), ("predator.population", 48), ("predator.hiddenNeurons", 16), ("predator.symmetric", true), ("predator.tracksMotion", true), ("predator.learns", true),
            ("predator.speed", 1.6), ("predator.neighbourVision", 100), ("evolution.generations", 40), ("evolution.worlds", 32));
        var genomes = Experiment.Run(recipe, new Silent(), Make.Threads);
        var results = Assays.Run(recipe, genomes, 64, Make.Threads).ToDictionary(r => r.Name);
        double Choosiness(string assay) => Tally.Columns.First(c => c.Name == "choosiness").Value(results[assay].Total);
        TestContext.Out.WriteLine($"{Choosiness(Assays.Unchanged):F2} {Choosiness(Assays.PredatorsNaive):F2} {results[Assays.PredatorsNaive].Predators}");
        Assert.That(Choosiness(Assays.Unchanged), Is.GreaterThan(2));
        Assert.That(Choosiness(Assays.PredatorsNaive), Is.LessThan(1.5));
        Assert.That(results[Assays.PredatorsNaive].Predators!.High, Is.LessThan(0));
    }

    private sealed class Silent : IObserver
    {
        public void Generation(int generation, Tally tally) { }
        public void Checkpoint(int generation, Genomes genomes) { }
    }

    [TestCase("""{ "predator": { "learns": true } }""", "nothing else to learn from")]
    [TestCase("""{ "defence": { "looksEvolve": "both" } }""", "looks mean nothing")]
    [TestCase("""{ "defence": { "poisonous": 32 } }""", "some prey have to be harmless")]
    [TestCase("""{ "defence": { "poisonous": 16 }, "predator": { "brain": "rules" } }""", "tell looks apart")]
    [TestCase("""{ "defence": { "poisonous": 16 }, "scent": { "enabled": true } }""", "scent")]
    [TestCase("""{ "defence": { "poisonous": 16 }, "prey": { "scripted": 5 } }""", "all prey are scripted or none")]
    [TestCase("""{ "defence": { "poisonous": 5 }, "prey": { "population": 100 } }""", "same proportion")]
    [TestCase("""{ "defence": { "poisonous": 16 }, "evolution": { "islands": 2 } }""", "without islands")]
    public void Recipes_where_poisonous_prey_make_no_sense_are_rejected(string json, string message) =>
        Assert.That(() => RecipeLoader.FromJson(json), Throws.TypeOf<UserError>().With.Message.Contains(message));
}
