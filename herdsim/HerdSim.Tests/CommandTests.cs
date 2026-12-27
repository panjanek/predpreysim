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
