using System.Text.Json.Nodes;
using HerdSim.Brains;
using HerdSim.Evolution;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

public class LearningTests
{
    /// <summary>Stands still, and notes what it sensed and how it was rewarded.</summary>
    private sealed class Taster : IBrain
    {
        public readonly List<float> Rewards = [];
        public float[] Sensed = [], Experience = [];
        public int GenomeSize => 1;
        public int ExperienceSize => 3;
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

    /// <summary>One prey at (200, 200). The first of the two items is of the first kind.</summary>
    private static Arena World(IBrain brain, ulong seed = 1, Handicap handicap = default, params (string, JsonNode?)[] more)
    {
        var recipe = Make.Recipe([("food.pastureIncome", 0), ("food.items", 2), ("food.poison", 2), ("prey.moveCost", 0), ("world.steps", 100), .. more]);
        var arena = new Arena(recipe, new Cast(brain, brain, [brain.GenomeSize == 1 ? [0f] : new float[brain.GenomeSize]], []), seed, handicap);
        Make.Put(arena, 0, 200, 200);
        for (int i = 0; i < 2; i++) (arena.ItemX[i], arena.ItemY[i]) = (20, 20);
        return arena;
    }

    private static void Serve(Arena arena, int item)
    {
        for (int i = 0; i < 2; i++) (arena.ItemX[i], arena.ItemY[i]) = (20, 20); // items that were eaten may have grown back anywhere
        (arena.ItemX[item], arena.ItemY[item]) = (200, 200);
        arena.Step();
    }

    [Test]
    public void One_kind_of_food_is_good_and_the_other_poisonous_drawn_anew_for_every_life()
    {
        var firstIsGood = Enumerable.Range(1, 200).Select(seed => World(new Taster(), (ulong)seed)).Select(world =>
        {
            Assert.That(world.IsGood(0), Is.Not.EqualTo(world.IsGood(1)));
            return world.IsGood(0);
        }).Count(good => good);
        Assert.That(firstIsGood, Is.InRange(75, 125));
        Assert.That(new Arena(Make.Recipe(("food.items", 2)), new Cast(new Taster(), new Taster(), [], []), 1) is var plain && plain.IsGood(0) && plain.IsGood(1), "without poison everything is good");
    }

    [Test]
    public void Good_food_feeds_poison_costs_and_both_teach()
    {
        var brain = new Taster();
        var arena = World(brain);
        int good = arena.IsGood(0) ? 0 : 1;
        Serve(arena, good);
        Assert.That(arena.Fitness[0], Is.EqualTo(1));
        Serve(arena, 1 - good);
        Assert.That(arena.Fitness[0], Is.EqualTo(-1), "poison costs two");
        Serve(arena, 0);
        arena.Step();
        Assert.That(brain.Rewards.Take(3), Is.EqualTo(new[] { 0f, 1f, -1f }), "a bite teaches one step later, and only once");
        Assert.That((arena.Tally[Count.GoodEaten] + arena.Tally[Count.PoisonEaten], arena.Tally[Count.PreyScore]), Is.EqualTo((3d, (double)arena.Fitness[0])));
        Assert.That(Enumerable.Range(0, Tally.LifeParts).Sum(part => arena.Tally.Meals(part).Good + arena.Tally.Meals(part).Poison), Is.EqualTo(3));
    }

    [Test]
    public void Prey_taste_each_kind_separately_and_the_taste_fades()
    {
        var brain = new Taster();
        var arena = World(brain);
        Serve(arena, 1);
        arena.Step();
        float taste = arena.IsGood(1) ? 1 : -1;
        Assert.That((brain.Sensed[Senses.Taste], brain.Sensed[Senses.OtherTaste]), Is.EqualTo((0f, 0.9f * taste)));
        for (int t = 0; t < 50; t++) arena.Step();
        Assert.That(brain.Sensed[Senses.OtherTaste], Is.EqualTo(0).Within(0.01));
    }

    [Test]
    public void Prey_see_the_two_kinds_with_different_eyes()
    {
        var brain = new Taster();
        var arena = World(brain);
        (arena.ItemX[0], arena.ItemY[0], arena.ItemX[1], arena.ItemY[1]) = (220, 201, 180, 201); // ahead and behind, both slightly left
        arena.Step();
        float[] Eye(int first) => brain.Sensed[first..(first + Senses.Sectors)];
        Assert.That(Eye(Senses.Target), Is.EqualTo(new[] { 1 - MathF.Sqrt(401) / 60, 0, 0, 0, 0, 0, 0, 0 }).Within(1e-4));
        Assert.That(Eye(Senses.OtherFood), Is.EqualTo(new[] { 0, 0, 0, 1 - MathF.Sqrt(401) / 60, 0, 0, 0, 0 }).Within(1e-4));
    }

    [TestCase(0, new[] { false, false, false })]
    [TestCase(1, new[] { false, true, true })]
    [TestCase(2, new[] { false, true, false })]
    public void Good_and_poisonous_food_swap_as_often_as_the_recipe_says(int swaps, bool[] swapped)
    {
        var arena = World(new Taster(), more: ("food.swaps", swaps));
        bool atFirst = arena.IsGood(0);
        var seen = new List<bool>();
        foreach (int until in new[] { 10, 60, 90 })
        {
            while (arena.Time < until) arena.Step();
            seen.Add(arena.IsGood(0) != atFirst);
        }
        Assert.That(seen, Is.EqualTo(swapped));
        while (arena.Time < 250) arena.Step();
        Assert.That(arena.IsGood(0) != atFirst, Is.EqualTo(swaps % 2 == 1), "a longer replay does not add swaps");
    }

    [TestCase(false, 5)]
    [TestCase(true, 0)]
    public void Naive_prey_live_every_step_as_if_it_were_their_first(bool naive, int remembered)
    {
        var brain = new Taster();
        var arena = World(brain, handicap: new Handicap { PreyNaive = naive });
        for (int t = 0; t < 4; t++) arena.Step();
        Serve(arena, 0);
        arena.Step();
        Assert.That(brain.Sensed[Senses.Taste] == 0, Is.EqualTo(naive));
        Assert.That(brain.Experience, Is.EqualTo(new float[] { remembered, 0, 0 }));
        Assert.That(brain.Sensed[Senses.Memory] == 0 && brain.Sensed[Senses.Memory + 1] == 0, Is.EqualTo(naive));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void A_connection_grows_after_a_reward_and_shrinks_after_a_punishment(bool symmetric)
    {
        var brain = new NeuralBrain(8, Senses.BasicCount, symmetric, learns: true);
        var genome = new float[brain.GenomeSize];
        genome[Senses.Bias] = 1; // the first hidden neuron is always active
        genome[8 * Senses.BasicCount + 1 * 9] = 0.5f; // and makes the creature move
        genome[^8] = 2; // the learning rate of that connection
        var senses = new float[Senses.BasicCount];
        senses[Senses.Bias] = 1;

        float Throttle(params float[] rewards)
        {
            var (actions, experience) = (new float[Actions.Count], new float[brain.ExperienceSize]);
            foreach (float reward in rewards)
                brain.ThinkAndLearn(genome, senses, actions, experience, reward);
            return actions[Actions.Throttle];
        }
        var plain = new float[Actions.Count];
        brain.Think(genome, senses, plain);
        Assert.That(Throttle(0, 0, 0), Is.EqualTo(plain[Actions.Throttle]).Within(1e-6), "nothing happened, nothing learned");
        Assert.That(Throttle(0, 0, 1), Is.GreaterThan(plain[Actions.Throttle] + 0.02));
        Assert.That(Throttle(0, 0, -1), Is.LessThan(plain[Actions.Throttle] - 0.02));
        Assert.That(Throttle(0, 0, 1, 0), Is.GreaterThan(plain[Actions.Throttle] + 0.02), "a lesson lasts");
        Assert.That(Throttle([.. Enumerable.Repeat(1f, 500)]), Is.LessThanOrEqualTo(1), "and stays within limits");
    }

    [Test]
    public void What_a_symmetric_brain_learns_on_one_side_holds_for_the_other()
    {
        var rng = new Rng(8);
        var brain = new NeuralBrain(16, Senses.Count, symmetric: true, learns: true);
        var genome = brain.Random(ref rng);
        var (left, right) = (new float[brain.ExperienceSize], new float[brain.ExperienceSize]);
        var (actions, mirrored) = (new float[Actions.Count], new float[Actions.Count]);
        for (int t = 0; t < 20; t++)
        {
            var senses = Enumerable.Range(0, Senses.Count).Select(_ => rng.Range(-1, 1)).ToArray();
            var image = new float[Senses.Count];
            Senses.Mirror(senses, image);
            float reward = t % 5 == 4 ? rng.Range(-1, 1) : 0;
            brain.ThinkAndLearn(genome, senses, actions, left, reward);
            brain.ThinkAndLearn(genome, image, mirrored, right, reward);
            Assert.That(mirrored[Actions.Turn], Is.EqualTo(-actions[Actions.Turn]).Within(1e-4));
            Assert.That(mirrored[Actions.Throttle], Is.EqualTo(actions[Actions.Throttle]).Within(1e-4));
        }
        Assert.That(left, Is.EqualTo(right).Within(1e-3));
        Assert.That(left.Take(32).Max(Math.Abs), Is.GreaterThan(0.01), "it did learn something");
    }

    [Test]
    public void Learning_rates_are_inherited_with_their_neuron_but_lessons_are_not()
    {
        var rng = new Rng(5);
        var brain = new NeuralBrain(8, Senses.BasicCount, learns: true);
        int size = brain.GenomeSize, rates = size - 16;
        Assert.That(size, Is.EqualTo(new NeuralBrain(8, Senses.BasicCount).GenomeSize + 16));
        var child = Enumerable.Repeat(1f, size).ToArray();
        brain.Cross(child, Enumerable.Repeat(2f, size).ToArray(), ref rng);
        for (int n = 0; n < 8; n++)
            Assert.That((child[rates + n], child[rates + 8 + n]), Is.EqualTo((child[n * Senses.BasicCount], child[n * Senses.BasicCount])));

        var recipe = Make.Recipe(("food.items", 40), ("food.poison", 1), ("prey.learns", true), ("prey.count", 4), ("prey.population", 32));
        var learner = Brain.ForPrey(recipe);
        float[] genome = learner.Random(ref rng), before = [.. genome];
        new Arena(recipe, new Cast(learner, learner, [genome, genome, genome, genome], []), 1).Run(200);
        Assert.That(genome, Is.EqualTo(before));
    }

    [Test]
    public void Only_prey_in_worlds_with_poison_have_genes_for_a_second_kind_of_food()
    {
        Recipe plain = Make.Recipe(("prey.tracksMotion", true)), poison = Make.Recipe(("prey.tracksMotion", true), ("food.items", 2), ("food.poison", 1));
        int hidden = plain.Prey.HiddenNeurons;
        Assert.That(Brain.ForPrey(poison).GenomeSize - Brain.ForPrey(plain).GenomeSize, Is.EqualTo(Senses.Sectors * hidden));
        Assert.That(Brain.ForPredators(poison).GenomeSize, Is.EqualTo(Brain.ForPredators(plain).GenomeSize));
        Assert.That(Brain.ForPrey(plain).ExperienceSize, Is.Zero);
    }

    /// <summary>A small, short version of the real thing: evolution finds learners, and they fail once they cannot learn.</summary>
    [Test]
    public void Learning_evolves_where_every_life_brings_another_poison()
    {
        var recipe = Make.Recipe(("world.steps", 600), ("food.pastureIncome", 0), ("food.items", 300), ("food.eatRadius", 5), ("food.poison", 1),
            ("prey.count", 12), ("prey.population", 48), ("prey.hiddenNeurons", 16), ("prey.symmetric", true), ("prey.learns", true), ("prey.moveCost", 0),
            ("predator.count", 0), ("predator.population", 0), ("evolution.generations", 40), ("evolution.worlds", 32));
        var genomes = Experiment.Run(recipe, new Silent(), Make.Threads);
        var results = Assays.Run(recipe, genomes, 64, Make.Threads).ToDictionary(r => r.Name);
        double Good(string assay) => results[assay].Total[Count.GoodEaten] / (results[assay].Total[Count.GoodEaten] + results[assay].Total[Count.PoisonEaten]);
        Assert.That(Good(Assays.Unchanged), Is.GreaterThan(0.65));
        Assert.That(Good(Assays.PreyNaive), Is.LessThan(0.6));
        Assert.That(results[Assays.PreyNaive].ScoreHigh, Is.LessThan(0));
    }

    private sealed class Silent : IObserver
    {
        public void Generation(int generation, Tally tally) { }
        public void Checkpoint(int generation, Genomes genomes) { }
    }

    [TestCase("""{ "food": { "items": 3, "poison": 1 } }""", "even number")]
    [TestCase("""{ "food": { "poison": 1 } }""", "even number")]
    [TestCase("""{ "food": { "items": 2, "poison": 1 }, "scent": { "enabled": true } }""", "scent")]
    [TestCase("""{ "food": { "items": 2, "poison": 1 }, "prey": { "brain": "rules" } }""", "neural")]
    [TestCase("""{ "food": { "items": 2, "swaps": 1 } }""", "swaps")]
    [TestCase("""{ "prey": { "learns": true } }""", "nothing else to learn from")]
    [TestCase("""{ "predator": { "learns": true } }""", "not supported")]
    public void Recipes_where_learning_makes_no_sense_are_rejected(string json, string message) =>
        Assert.That(() => RecipeLoader.FromJson(json), Throws.TypeOf<UserError>().With.Message.Contains(message));
}
