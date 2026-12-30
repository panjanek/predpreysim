using HerdSim.Commands;
using HerdSim.Evolution;
using HerdSim.Output;
using HerdSim.Recipes;
using SkiaSharp;

namespace HerdSim.Tests;

public class CommandTests
{
    private const string Tiny = """
        { "name": "tiny", "world": { "steps": 60 }, "food": { "items": 5 }, "hiding": { "mode": "refuges", "refuges": 2 },
          "signals": { "enabled": true }, "prey": { "count": 8, "population": 16, "brain": "rules" }, "predator": { "population": 8 },
          "evolution": { "worlds": 4, "generations": 6 }, "output": { "checkpointEvery": 3, "assayWorlds": 4 } }
        """;

    private static (string Folder, string Recipe) Prepare()
    {
        string folder = Make.TemporaryFolder(), recipe = Path.Combine(folder, "tiny.json");
        File.WriteAllText(recipe, Tiny);
        return (folder, recipe);
    }

    private static readonly Lock Printing = new();

    /// <summary>What an action writes to the console. Tests run side by side but share one console, so they take turns.</summary>
    private static string Printed(Action action)
    {
        lock (Printing)
        {
            var before = Console.Out;
            var text = new StringWriter();
            Console.SetOut(TextWriter.Synchronized(text));
            try { action(); }
            finally { Console.SetOut(before); }
            return text.ToString();
        }
    }

    [Test]
    public void A_run_can_be_reported_assayed_and_rendered()
    {
        var (folder, recipe) = Prepare();
        string results = Path.Combine(folder, "out"), run = Path.Combine(results, "seed-2");
        Command.Run([recipe, "--seeds", "1-2", "--out", results, "--threads", "4"]);

        var loaded = new RunFolder(run);
        Assert.That(loaded.LoadMetrics()["generation"], Is.EqualTo(new double[] { 0, 1, 2, 3, 4, 5 }));
        Assert.That(loaded.LoadSummary().PreyGenes, Has.Count.EqualTo(20));
        Assert.That(loaded.LoadGenomes("gen-00003").Prey, Has.Length.EqualTo(16));

        Command.Report([run]);
        Command.Report([results]);
        var before = loaded.LoadSummary();
        Command.Assay([run, "--worlds", "12"]);
        Assert.That(loaded.LoadSummary().End, Is.EqualTo(before.End));
        Assert.That(loaded.LoadSummary().BlindDensityShare, Is.Not.Null.And.Not.EqualTo(before.BlindDensityShare), "the summary follows the new assays");
        Assert.That(File.Exists(Path.Combine(run, "report.png")) && File.Exists(Path.Combine(results, "comparison.png")));

        var final = loaded.LoadSummary();
        Command.Assay([run, "--worlds", "4", "--genomes", "gen-00003"]);
        Assert.That(File.Exists(Path.Combine(run, "assays-gen-00003.csv")));
        Assert.That(loaded.LoadSummary().BlindDensityShare, Is.EqualTo(final.BlindDensityShare), "a checkpoint does not change the run's summary");

        Command.Render([run, "--steps", "20", "--every", "5", "--size", "201"]);
        var frames = Directory.GetFiles(Path.Combine(run, "frames"));
        Assert.That(frames, Has.Length.EqualTo(4));
        using var image = SKBitmap.Decode(frames[0]);
        Assert.That((image.Width % 2, image.Height % 2), Is.EqualTo((0, 0)), "video encoders need even sizes");
    }

    [TestCase(0, false)]
    [TestCase(60, true)]
    public void Frames_show_hungry_prey_darker(int preyLasts, bool darker)
    {
        var recipe = Make.Recipe(("hunger.preyLasts", preyLasts), ("hunger.preyMeal", 100000), ("prey.count", 20), ("predator.count", 0));
        var genomes = new Genomes([new float[HerdSim.Brains.Brain.ForPrey(recipe).GenomeSize]], []);
        string folder = Make.TemporaryFolder();
        FrameRenderer.Render(recipe, genomes, folder, steps: 31, every: 30, size: 400, world: 1);
        double Darkness(string frame)
        {
            using var image = SKBitmap.Decode(Path.Combine(folder, frame));
            var prey = Enumerable.Range(60, 390).SelectMany(y => Enumerable.Range(20, 390).Select(x => image.GetPixel(x, y))).Where(c => c.Blue > c.Red + 60).ToList();
            return 255 - prey.OrderBy(c => c.Red + c.Green).Take(200).Average(c => (c.Red + c.Green) / 2.0);
        }
        Assert.That(Darkness("frame-00001.png") > Darkness("frame-00000.png") + 20, Is.EqualTo(darker));
    }

    [Test]
    public void Rerunning_the_saved_recipe_reproduces_the_run()
    {
        var (folder, recipe) = Prepare();
        Command.Run([recipe, "--out", Path.Combine(folder, "a"), "--set", "seed=5"]);
        Command.Run([Path.Combine(folder, "a", "seed-5", "recipe.json"), "--out", Path.Combine(folder, "b")]);
        string Metrics(string which) => File.ReadAllText(Path.Combine(folder, which, "seed-5", "metrics.csv"));
        Assert.That(Metrics("b"), Is.EqualTo(Metrics("a")));
    }

    [Test]
    public void An_existing_run_is_only_replaced_on_request_and_other_files_are_kept()
    {
        var (folder, recipe) = Prepare();
        string results = Path.Combine(folder, "out"), notes = Path.Combine(results, "seed-1", "notes.txt");
        Command.Run([recipe, "--out", results]);
        File.WriteAllText(notes, "mine");
        Assert.That(() => Command.Run([recipe, "--out", results]), Throws.TypeOf<UserError>().With.Message.Contains("--overwrite"));
        Command.Run([recipe, "--out", results, "--overwrite"]);
        Assert.That(File.ReadAllText(notes), Is.EqualTo("mine"));
    }

    [Test]
    public void A_sweep_runs_every_variant_and_seed()
    {
        var (folder, _) = Prepare();
        string sweep = Path.Combine(folder, "sweep.json"), results = Path.Combine(folder, "out");
        File.WriteAllText(sweep, """{ "recipe": "tiny.json", "seeds": [1, 2], "variants": { "calm": { "predator.count": 0 }, "wild": {} } }""");
        Command.Sweep([sweep, "--out", results]);
        Command.Report([results]);
        Assert.That(RunFolder.Find(results).Select(r => (r.LoadSummary().Name, r.LoadSummary().Seed)),
            Is.EqualTo(new[] { ("calm", 1), ("calm", 2), ("wild", 1), ("wild", 2) }));
    }

    [Test]
    public void A_world_with_rocks_and_poison_can_be_reported_and_drawn()
    {
        var (folder, recipe) = Prepare();
        string results = Path.Combine(folder, "out"), run = Path.Combine(results, "seed-1");
        Command.Run([recipe, "--seeds", "1-2", "--out", results, "--set", "hiding.mode=none", "--set", "signals.enabled=false", "--set", "rocks.count=8", "--set", "food.items=60",
            "--set", "food.eatRadius=6", "--set", "food.poison=1", "--set", "food.swaps=1", "--set", "prey.brain=neural", "--set", "prey.learns=true"]);
        var summary = new RunFolder(run).LoadSummary();
        Assert.That(new[] { summary.Learning, summary.TakingCover }, Has.None.Null);
        Assert.That(summary.GoodFoodByAge!.Values, Has.Exactly(2).Items.And.All.Length.EqualTo(HerdSim.Simulation.Tally.LifeParts));

        string text = Printed(() =>
        {
            Command.Report([run]);
            Command.Report([results]);
        });
        Assert.That(text, Does.Contain("Learning: ").And.Contain("Taking cover: ").And.Contain("preyNaive").And.Contain("goodFood").And.Contain("besideRock"));

        Command.Render([run, "--steps", "2", "--size", "400"]);
        using var image = SKBitmap.Decode(Directory.GetFiles(Path.Combine(run, "frames"))[0]);
        var stone = SKColor.Parse("#b8b4ac");
        double share = image.Pixels.Count(p => p == stone) / (400.0 * 400);
        Assert.That(share, Is.EqualTo(8 * Math.PI * 400 / 160_000).Within(0.01), "all of every rock, also where it reaches over the edge");
    }

    [Test]
    public void A_world_with_poisonous_prey_can_be_reported_and_drawn()
    {
        var (folder, recipe) = Prepare();
        string results = Path.Combine(folder, "out"), run = Path.Combine(results, "seed-1");
        Command.Run([recipe, "--seeds", "1-2", "--out", results, "--set", "defence.poisonous=2", "--set", "defence.looksEvolve=both", "--set", "predator.learns=true", "--set", "attack.killRadius=15"]);
        var summary = new RunFolder(run).LoadSummary();
        Assert.That(new[] { summary.PredatorsLearn, summary.WarningColours, summary.Mimicry }, Has.None.Null);
        Assert.That(summary.ChoosinessByAge!.Values, Has.Exactly(2).Items.And.All.Length.EqualTo(HerdSim.Simulation.Tally.LifeParts));
        Assert.That(summary.PreyGenes, Does.ContainKey("look"));
        var outcome = summary.Assays[Assays.HarmlessLookOpposite];
        Assert.That(new[] { outcome.Predators, outcome.Poisonous, outcome.Harmless }, Has.None.Null);

        string text = Printed(() =>
        {
            Command.Report([run]);
            Command.Report([results]);
        });
        Assert.That(text, Does.Contain("Predators learn: ").And.Contain("Warning colours: ").And.Contain("predatorsNaive").And.Contain("choosiness").And.Contain("harmless prey's score"));
        text = Printed(() => Command.Assay([run, "--genomes", "gen-00003", "--worlds", "2"]));
        Assert.That(text, Does.Match(@"harmlessLookOpposite +\S+ +\(\S+ to \S+\)"), "an earlier generation shows the change for each kind of prey, too");
        Command.Render([run, "--steps", "2", "--size", "400"]);
        Assert.That(Directory.GetFiles(Path.Combine(run, "frames")), Is.Not.Empty);
    }

    [Test]
    public void Frames_show_the_look_of_prey()
    {
        var recipe = Make.Recipe(("prey.count", 20), ("prey.population", 20), ("prey.brain", "rules"), ("defence.poisonous", 10), ("defence.looksEvolve", "both"), ("predator.count", 0));
        float[] Genome(float look) => [.. new float[HerdSim.Brains.Brain.ForPrey(recipe).GenomeSize - 1], look];
        string folder = Make.TemporaryFolder();
        FrameRenderer.Render(recipe, new Genomes([Genome(5), Genome(-5)], []), folder, steps: 1, every: 1, size: 400, world: 1);
        using var image = SKBitmap.Decode(Path.Combine(folder, "frame-00000.png"));
        var arena = Enumerable.Range(60, 390).SelectMany(y => Enumerable.Range(18, 390).Select(x => image.GetPixel(x, y))).ToList();
        int Count(string color) => arena.Count(c => c == SKColor.Parse(color));
        Assert.That(new[] { Count("#ee7fac"), Count("#257de0") }, Is.All.GreaterThan(50), "poisonous prey pink, harmless ones blue");
    }

    [Test]
    public void Reports_judge_only_behaviours_that_a_recipe_leaves_room_for()
    {
        var (folder, recipe) = Prepare();
        string results = Path.Combine(folder, "out");
        Command.Run([recipe, "--out", Path.Combine(results, "plain"), "--set", "predator.count=1", "--set", "predator.population=4"]);
        Command.Run([recipe, "--out", Path.Combine(results, "rich"), "--set", "prey.seesNeighbourMotion=true", "--set", "vigilance.stillVisibility=0.5",
            "--set", "vigilance.headDown=0.5", "--set", "predator.tracksMotion=true", "--set", "predator.symmetric=true", "--set", "predator.sprintSteps=20", "--set", "attack.bites=2"]);
        foreach (var run in RunFolder.Find(results))
        {
            Command.Report([run.Location]);
            var summary = run.LoadSummary();
            var verdicts = new[] { summary.EscapeTogether, summary.Stalking, summary.PackHunting };
            Assert.That(verdicts, run.Location.Contains("rich") ? Has.None.Null : Is.All.Null);
        }
        Command.Report([results]);
    }

    [Test]
    public void A_duel_pairs_all_saved_generations_of_one_run_or_many()
    {
        var (folder, recipe) = Prepare();
        string results = Path.Combine(folder, "out"), run = Path.Combine(results, "seed-1"), table = Path.Combine(run, "duel.csv");
        Command.Run([recipe, "--seeds", "1-2", "--out", results]);
        string[] Pairs() => [.. File.ReadLines(table).Skip(1).Select(l => string.Join('-', l.Split(',')[..2]))];

        Command.Duel([run, "--worlds", "3"]);
        Assert.That(Pairs(), Is.EqualTo(new[] { "0-0", "0-3", "0-final", "3-0", "3-3", "3-final", "final-0", "final-3", "final-final" }));
        Assert.That(File.Exists(Path.Combine(run, "duel.png")));
        string first = File.ReadAllText(table);
        Command.Duel([results, "--worlds", "3", "--threads", "1"]);
        Assert.That(File.ReadAllText(table), Is.EqualTo(first), "neither other runs nor the number of threads change a run's results");
        Assert.That(File.Exists(Path.Combine(results, "seed-2", "duel.csv")) && File.Exists(Path.Combine(results, "duel.png")));

        Command.Duel([run, "--worlds", "3", "--generations", "3"]);
        Assert.That(Pairs(), Is.EqualTo(new[] { "3-3", "3-final", "final-3", "final-final" }));
        Assert.That(() => Command.Duel([run, "--generations", "3-4"]), Throws.TypeOf<UserError>().With.Message.Contains("generation 4").And.Message.Contains("0, 3"));

        Command.Run([recipe, "--seeds", "1", "--out", results, "--overwrite"]);
        Assert.That(File.Exists(table), Is.False, "results of a replaced run are removed");
    }

    [Test]
    public void A_duel_leaves_out_a_checkpoint_that_equals_the_final_creatures()
    {
        var (folder, recipe) = Prepare();
        Command.Run([recipe, "--out", folder, "--set", "evolution.generations=4"]);
        Command.Duel([Path.Combine(folder, "seed-1"), "--worlds", "1"]);
        Assert.That(File.ReadLines(Path.Combine(folder, "seed-1", "duel.csv")).Skip(1).Select(l => l.Split(',')[1]).Distinct(), Is.EqualTo(new[] { "0", "final" }));
    }

    [TestCase("predator.scripted=3", "only one species")]
    [TestCase("output.checkpointEvery=0", "no checkpoints")]
    public void A_duel_explains_what_is_missing(string setting, string message)
    {
        var (folder, recipe) = Prepare();
        Command.Run([recipe, "--out", folder, "--set", setting]);
        Assert.That(() => Command.Duel([Path.Combine(folder, "seed-1")]), Throws.TypeOf<UserError>().With.Message.Contains(message));
    }

    [TestCase(0.126, "+0.13")]
    [TestCase(-0.5, "-0.50")]
    [TestCase(-0.001, "0.00")]
    public void Differences_are_shown_with_their_sign(double value, string text) => Assert.That(ReportText.Signed(value), Is.EqualTo(text));

    [TestCase(586, "9:46")]
    [TestCase(4786, "1:19:46")]
    [TestCase(90000, "25:00:00")]
    public void Durations_keep_their_hours(int seconds, string text) => Assert.That(Batch.Duration(TimeSpan.FromSeconds(seconds)), Is.EqualTo(text));

    [Test]
    public void Genomes_survive_saving_including_an_empty_species()
    {
        var folder = new RunFolder(Make.TemporaryFolder());
        folder.SaveGenomes("final", new Genomes([[1.5f, -2f], [3f, 4f]], []));
        var loaded = folder.LoadGenomes("final");
        Assert.That(loaded.Prey, Is.EqualTo(new float[][] { [1.5f, -2f], [3f, 4f] }));
        Assert.That(loaded.Predators, Is.Empty);
        Assert.That(() => folder.LoadGenomes("gen-00009"), Throws.TypeOf<UserError>().With.Message.Contains("final"));
    }
}
