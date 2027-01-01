using System.Text.Json.Nodes;
using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

public class HungerTests
{
    /// <summary>Always moves at the pace in its only gene, and remembers what it sensed last.</summary>
    private sealed class Steady : IBrain
    {
        public float[] Sensed = [];
        public int GenomeSize => 1;
        public IReadOnlyList<string>? GeneNames => null;
        public float[] Random(ref Rng rng) => [0];
        public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng) { }
        public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions)
        {
            Sensed = senses.ToArray();
            actions.Clear();
            actions[Actions.Throttle] = 2 * genome[0] - 1;
        }
    }

    /// <summary>A full prey at rest starves after 100 steps, and 40 steps of grazing fill an empty one.</summary>
    private static Arena World(float[]?[] prey, Steady? brain = null, Handicap handicap = default, params (string, JsonNode?)[] more)
    {
        var recipe = Make.Recipe([("hunger.preyLasts", 100), ("hunger.preyMeal", 40), ("hunger.activity", 2), ("prey.bodyRadius", 0), .. more]);
        return new Arena(recipe, new Cast(brain ?? new Steady(), new Steady(), prey, []), 1, handicap);
    }

    private static int[] StepsUntilDeath(Arena arena, int steps)
    {
        var died = new int[arena.PreySlots];
        for (int t = 1; t <= steps; t++)
        {
            arena.Step();
            for (int i = 0; i < died.Length; i++)
                if (!arena.Alive[i] && died[i] == 0) died[i] = t;
        }
        return died;
    }

    [Test]
    public void Prey_live_on_while_they_graze_and_starve_sooner_the_faster_they_run()
    {
        var arena = World([[0f], [0.4f], [0.6f], [1f], null]);
        int[] died = StepsUntilDeath(arena, 300);
        Assert.That((died[0], died[1]), Is.EqualTo((0, 0)), "slow prey graze");
        Assert.That(died[2], Is.InRange(58, 59), "100 / (1 + 2 * 0.6 * 0.6)");
        Assert.That(died[3], Is.InRange(33, 35), "at top speed three times as hungry as at rest");
        Assert.That(died[4], Is.Zero, "scripted prey never go hungry");
        Assert.That(arena.Tally[Count.Starved], Is.EqualTo(2));
        Assert.That((arena.Fed[0], arena.Fed[4]), Is.EqualTo((1f, 1f)));
    }

    [Test]
    public void A_meal_takes_as_long_as_the_recipe_says()
    {
        var arena = World([[0f]]);
        arena.Fed[0] = 0.1f;
        for (int t = 0; t < 20; t++) arena.Step();
        Assert.That(arena.Fed[0], Is.EqualTo(0.1f + 20f / 40 - 20f / 100).Within(1e-4));
    }

    [Test]
    public void Hiding_prey_and_prey_on_eaten_grass_find_nothing()
    {
        Assert.That(StepsUntilDeath(World([[0f]], more: [("hiding.mode", "anywhere"), ("hiding.settlingSteps", 0)]), 150)[0], Is.InRange(99, 103));
        Assert.That(StepsUntilDeath(World([[0f]], more: ("food.grazingPace", 0.3)), 150)[0], Is.InRange(99, 103));
        Assert.That(StepsUntilDeath(World([[0.4f]], more: ("food.grazingPace", 0.3)), 150)[0], Is.Zero, "walking prey find fresh grass");
    }

    [TestCase(null, 0.5f)]
    [TestCase(0.95f, 0.95f)]
    public void Prey_feel_how_full_they_are_unless_an_assay_tells_them_otherwise(float? told, float felt)
    {
        var brain = new Steady();
        var arena = World([[1f]], brain, new Handicap { PreyFeel = told });
        arena.Fed[0] = 0.5f;
        arena.Step();
        Assert.That(brain.Sensed[Senses.Energy], Is.EqualTo(felt).Within(1e-5));
        Assert.That(arena.Fed[0], Is.EqualTo(0.47f).Within(1e-4), "it gets hungry all the same");
    }

    [Test]
    public void Without_hunger_prey_neither_starve_nor_feel_anything()
    {
        var brain = new Steady();
        var arena = World([[1f]], brain, more: ("hunger.preyLasts", 0));
        Assert.That(StepsUntilDeath(arena, 300)[0], Is.Zero);
        Assert.That((brain.Sensed[Senses.Energy], arena.Fed[0]), Is.EqualTo((0f, 1f)));
    }

    [Test]
    public void Hunger_is_rejected_where_it_means_nothing()
    {
        string[] Problems(params (string, JsonNode?)[] settings)
        {
            var recipe = new Recipe();
            recipe.Hunger.PreyLasts = 100;
            foreach (var (name, value) in settings)
            {
                if (name == "mode") recipe.Evolution.Mode = EvolutionMode.Continuous;
                if (name == "pasture") (recipe.Food.PastureIncome, recipe.Food.Items) = (0, 20);
                if (name == "meal") recipe.Hunger.PreyMeal = (int)value!;
            }
            return [.. RecipeRules.Problems(recipe).Where(p => p.Contains("hung"))];
        }
        Assert.That(Problems(), Is.Empty);
        Assert.That(Problems(("mode", null)), Has.Length.EqualTo(1));
        Assert.That(Problems(("pasture", null)), Has.Length.EqualTo(1));
        Assert.That(Problems(("meal", 0)), Has.Length.EqualTo(1));
    }
}
