using HerdSim.Commands;
using HerdSim.Recipes;

namespace HerdSim.Tests;

public class RecipeTests
{
    [Test]
    public void Settings_left_out_keep_their_defaults_even_inside_a_section_that_is_given()
    {
        var recipe = RecipeLoader.FromJson("""{ "predator": { "speed": 0.9 } }""");

        Assert.That(recipe.Predator.Speed, Is.EqualTo(0.9f));
        Assert.That(recipe.Predator.Count, Is.EqualTo(new Recipe().Predator.Count));
        Assert.That(recipe.Predator.Vision, Is.EqualTo(new Recipe().Predator.Vision), "not the prey's default");
    }

    [TestCase("""{ "pray": {} }""", "pray")]
    [TestCase("""{ "prey": { "sped": 1 } }""", "sped")]
    [TestCase("""{ "prey": { "grouping": "herd" } }""", "grouping")]
    [TestCase("""{ "prey": { "hiddenNeurons": 10 } }""", "hiddenNeurons")]
    [TestCase("""{ "prey": { "population": 256, "grouping": "clones" } }""", "population is too large")]
    [TestCase("""{ "prey": { "neighbourVision": 300 } }""", "half of world.size")]
    [TestCase("""{ "food": { "pastureIncome": 0 } }""", "nothing to eat")]
    [TestCase("""{ "vigilance": { "headDown": 1.5 } }""", "vigilance.headDown")]
    [TestCase("""{ "attack": { "bites": 0 } }""", "attack.bites")]
    [TestCase("""{ "predator": { "cruise": 1 } }""", "predator.cruise")]
    [TestCase("""{ "predator": { "startRadius": 250 } }""", "predator.startRadius")]
    [TestCase("{ not json", "recipe")]
    public void Mistakes_are_reported_by_name(string json, string expected) =>
        Assert.That(() => RecipeLoader.FromJson(json), Throws.TypeOf<UserError>().With.Message.Contains(expected));

    [Test]
    public void A_recipe_can_extend_another_and_contain_comments()
    {
        string folder = Make.TemporaryFolder();
        File.WriteAllText(Path.Combine(folder, "base.json"), """{ "name": "base", "prey": { "count": 10, "speed": 2 } }""");
        File.WriteAllText(Path.Combine(folder, "child.json"), """{ "extends": "base.json", /* why */ "name": "child", "prey": { "count": 20 }, }""");

        var recipe = RecipeLoader.Load(Path.Combine(folder, "child.json"));

        Assert.That((recipe.Name, recipe.Prey.Count, recipe.Prey.Speed), Is.EqualTo(("child", 20, 2f)));
    }

    [Test]
    public void Recipes_that_extend_each_other_are_rejected()
    {
        string folder = Make.TemporaryFolder();
        File.WriteAllText(Path.Combine(folder, "a.json"), """{ "extends": "b.json" }""");
        File.WriteAllText(Path.Combine(folder, "b.json"), """{ "extends": "a.json" }""");
        Assert.That(() => RecipeLoader.Load(Path.Combine(folder, "a.json")), Throws.TypeOf<UserError>().With.Message.Contains("extends itself"));
    }

    [Test]
    public void A_saved_recipe_loads_back_unchanged()
    {
        var recipe = Make.Recipe(("prey.brain", "rules"), ("attack.cooperation", "flanking"), ("world.edges", "walls"));
        string json = RecipeLoader.ToJson(recipe);
        Assert.That(RecipeLoader.ToJson(RecipeLoader.FromJson(json)), Is.EqualTo(json));
    }

    [Test]
    public void Unknown_settings_in_overrides_are_rejected() =>
        Assert.That(() => Make.Recipe(("prey.sped", 1)), Throws.TypeOf<UserError>().With.Message.Contains("prey.sped"));

    [Test]
    public void The_schedule_applies_from_its_generation_on_and_accumulates()
    {
        var phases = new Phases(RecipeLoader.FromJson("""
            { "schedule": [
                { "generation": 20, "set": { "predator.speed": 0.8 } },
                { "generation": 10, "set": { "predator.speed": 1.0, "attack.confusion": 0 } } ] }
            """));
        Assert.That(phases.At(9).Predator.Speed, Is.EqualTo(1.2f));
        Assert.That(phases.At(10).Predator.Speed, Is.EqualTo(1.0f));
        Assert.That((phases.At(20).Predator.Speed, phases.Final.Attack.Confusion), Is.EqualTo((0.8f, 0f)));
    }

    [Test]
    public void Schedule_steps_after_the_end_of_the_run_never_apply()
    {
        var phases = new Phases(RecipeLoader.FromJson("""
            { "evolution": { "generations": 10 }, "schedule": [ { "generation": 10, "set": { "predator.speed": 0.8 } } ] }
            """));
        Assert.That(phases.Final.Predator.Speed, Is.EqualTo(1.2f));
    }

    [TestCase("prey.hiddenNeurons", "16")]
    [TestCase("predator.symmetric", "true")]
    [TestCase("prey.tracksMotion", "true")]
    public void The_schedule_cannot_change_what_genomes_mean(string setting, string value)
    {
        var recipe = RecipeLoader.FromJson($$"""{ "schedule": [ { "generation": 5, "set": { "{{setting}}": {{value}} } } ] }""");
        Assert.That(() => new Phases(recipe), Throws.TypeOf<UserError>().With.Message.Contains("must stay fixed"));
    }

    private static IEnumerable<string> Shipped(string folder) =>
        Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, folder), "*.json").Select(f => Path.GetFileName(f));

    [TestCaseSource(nameof(Shipped), new object[] { "recipes" })]
    public void Shipped_recipes_are_valid(string file) =>
        Assert.That(() => new Phases(RecipeLoader.Load(Path.Combine(AppContext.BaseDirectory, "recipes", file))), Throws.Nothing);

    [TestCaseSource(nameof(Shipped), new object[] { "sweeps" })]
    public void Shipped_sweeps_are_valid(string file)
    {
        var sweep = Sweep.Load(Path.Combine(AppContext.BaseDirectory, "sweeps", file));
        foreach (var (name, settings) in sweep.Combinations())
            Assert.That(() => RecipeLoader.Load(sweep.Recipe, settings), Throws.Nothing, name);
    }

    [Test]
    public void A_sweep_combines_variants_with_every_varied_value()
    {
        string file = Path.Combine(Make.TemporaryFolder(), "s.json");
        File.WriteAllText(file, """
            { "recipe": "r.json", "variants": { "a": {}, "b": { "attack.confusion": 0 } }, "vary": { "prey.count": [10, 20] } }
            """);
        var combinations = Sweep.Load(file).Combinations();
        Assert.That(combinations.Select(c => c.Name), Is.EqualTo(new[] { "a_count=10", "a_count=20", "b_count=10", "b_count=20" }));
        Assert.That(combinations[3].Settings.Select(s => s.Key), Is.EqualTo(new[] { "attack.confusion", "prey.count" }));
    }

    [Test]
    public void Seed_lists_accept_ranges() => Assert.That(Arguments.Seeds("1-3,7"), Is.EqualTo(new[] { 1, 2, 3, 7 }));

    [TestCase("4-1")]
    [TestCase("x")]
    [TestCase("1-2-3")]
    public void Bad_seed_lists_are_rejected(string text) => Assert.That(() => Arguments.Seeds(text), Throws.TypeOf<UserError>());

    [Test]
    public void Unknown_options_are_rejected() =>
        Assert.That(() => new Arguments(["--sed", "1"], ["seeds"], []), Throws.TypeOf<UserError>().With.Message.Contains("--sed"));
}
