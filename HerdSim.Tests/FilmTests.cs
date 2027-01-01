using HerdSim.Brains;
using HerdSim.Commands;
using HerdSim.Evolution;
using HerdSim.Films;
using HerdSim.Output;
using HerdSim.Recipes;
using HerdSim.Simulation;
using SkiaSharp;

namespace HerdSim.Tests;

public class FilmTests
{
    /// <summary>Everything that a film can show: rocks, poison, looks, wounds, learning, packs.</summary>
    private static readonly Recipe Rich = Make.Recipe(
        ("world.steps", 300), ("food.items", 40), ("food.eatRadius", 6), ("food.poison", 1), ("food.swaps", 1), ("rocks.count", 5), ("attack.bites", 2), ("attack.confusion", 0.5),
        ("defence.poisonous", 6), ("vigilance.headDown", 0.5), ("vigilance.stillVisibility", 0.5), ("prey.brain", "neural"), ("prey.learns", true), ("prey.symmetric", true),
        ("prey.seesNeighbourMotion", true), ("prey.tracksMotion", true), ("predator.learns", true), ("predator.count", 3), ("predator.sprintSteps", 40), ("predator.recoverySteps", 80));

    private static Genomes Random(Recipe recipe, ulong seed = 1)
    {
        var rng = new Rng(seed);
        var (prey, predators) = (Brain.ForPrey(recipe), Brain.ForPredators(recipe));
        return new([.. Enumerable.Range(0, 12).Select(_ => prey.Random(ref rng))], [.. Enumerable.Range(0, 6).Select(_ => predators.Random(ref rng))]);
    }

    [TestCase(null)]
    [TestCase("prey 3")]
    [TestCase("predator 1")]
    public void A_recording_shows_the_same_world_whether_or_not_a_mind_is_recorded(string? follow)
    {
        var genomes = Random(Rich);
        var recording = new Recording(Rich, genomes, 4, follow);
        var world = Replay.World(Rich, genomes, 4);
        for (int t = 0; t < recording.Steps; t++)
        {
            Assert.That(recording[t].X, Is.EqualTo(world.X[..recording.Slots]), $"step {t}");
            world.Step();
        }
        Assert.That(recording.Attacks, Is.Not.Empty);
        Assert.That(recording.Meals, Is.Not.Empty);
    }

    [TestCase("prey 3", true)]
    [TestCase("prey 3", false)]
    [TestCase("predator 1", true)]
    public void What_a_brain_panel_shows_adds_up_to_what_the_creature_did(string follow, bool symmetric)
    {
        var recipe = RecipeLoader.With(Rich, [new("prey.symmetric", symmetric), new("predator.symmetric", symmetric)]);
        var r = new Recording(recipe, Random(recipe), 4, follow);
        bool prey = r.IsPrey(r.Followed);
        int hidden = prey ? recipe.Prey.HiddenNeurons : recipe.Predator.HiddenNeurons, inputs = prey ? Senses.ForPrey(recipe) : Senses.ForPredators(recipe);
        var brain = new NeuralBrain(hidden, inputs, symmetric, learns: true);
        float[] genome = r.Genomes[r.Followed]!, layer = new float[2 * hidden];
        int thoughts = 0, learned = 0;
        for (int t = 0; t < r.Steps; t++)
        {
            if (r[t].Thought is not { } thought) continue;
            thoughts++;
            if (thought.Learned.Any(v => v != 0)) learned++;
            brain.Watch(genome, thought.Senses, layer);
            float Half(int from) => MathF.Tanh(genome[hidden * inputs + Actions.Throttle * (hidden + 1) + hidden]
                + Enumerable.Range(0, hidden).Sum(n => (brain.WeightOut(genome, n, Actions.Throttle) + brain.Learned(thought.Learned, n, Actions.Throttle)) * layer[from + n]));
            Assert.That(symmetric ? (Half(0) + Half(hidden)) / 2 : Half(0), Is.EqualTo(thought.Actions[Actions.Throttle]).Within(2e-3), $"step {t}");
        }
        Assert.That((thoughts, learned), Is.GreaterThan((50, 20)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void What_a_rule_panel_shows_adds_up_to_what_the_creature_did(bool motion)
    {
        var recipe = Make.Recipe(("world.steps", 200), ("prey.brain", "rules"), ("signals.enabled", true), ("signals.voluntary", true), ("prey.seesNeighbourMotion", motion));
        var r = new Recording(recipe, Random(recipe), 2, "prey 1");
        var brain = new RuleBrain(motion);
        for (int t = 0; t < 30; t++)
        {
            var thought = r[t].Thought!;
            var rules = brain.Explain(r.Genomes[1]!, thought.Senses);
            Assert.That(MathF.Tanh(rules.Sum(x => x.Speed)), Is.EqualTo(thought.Actions[Actions.Throttle]).Within(1e-4));
            Assert.That(MathF.Tanh(rules.Sum(x => x.Call)), Is.EqualTo(thought.Actions[Actions.Signal]).Within(1e-4));
        }
    }

    [Test]
    public void Attacks_are_reported_with_their_outcome()
    {
        var recipe = Make.Recipe(("attack.bites", 2), ("attack.confusion", 0), ("prey.speed", 0), ("signals.enabled", false));
        var arena = Make.Scripted(recipe, 1, 1);
        Make.Put(arena, 0, 100, 100);
        Make.Put(arena, arena.PredatorStart, 110, 100, MathF.PI);
        var outcomes = new List<Outcome>();
        for (int t = 0; t < 300 && arena.PreyAlive > 0; t++)
        {
            arena.Step();
            outcomes.AddRange(arena.LatestAttacks.Select(a => a.Outcome));
        }
        Assert.That(outcomes, Has.Count.GreaterThan(1));
        Assert.That(outcomes[^1], Is.EqualTo(Outcome.Kill));
        Assert.That(outcomes[..^1], Is.All.EqualTo(Outcome.Wound), "a lone predator needs more than two bites, because wounds heal");
    }

    [Test]
    public void A_track_passes_its_values_smoothly()
    {
        var track = new Track([(100, 40), (200, 10)]);
        Assert.That(new[] { 0, 100, 150, 200, 900 }.Select(s => track.At(s)), Is.EqualTo(new[] { 40, 40, 25, 10, 10 }).Within(1e-4));
        Assert.That(track.ScaleAt(150), Is.EqualTo(20).Within(1e-3), "half-way between two sizes both factors are equal");
    }

    private static readonly Lazy<string> Run = new(() =>
    {
        string folder = Make.TemporaryFolder(), recipe = Path.Combine(folder, "tiny.json");
        File.WriteAllText(recipe, """
            { "name": "tiny", "world": { "steps": 200 }, "food": { "items": 20 }, "signals": { "enabled": true }, "prey": { "count": 8, "population": 16 },
              "predator": { "population": 8 }, "evolution": { "worlds": 4, "generations": 4 }, "output": { "checkpointEvery": 2, "assayWorlds": 4 } }
            """);
        Command.Run([recipe, "--out", folder, "--threads", "4"]);
        return Path.Combine(folder, "seed-1");
    });

    private static string Script(string json)
    {
        string path = Path.Combine(Make.TemporaryFolder(), "film.json");
        File.WriteAllText(path, json.Replace("RUN", Run.Value.Replace('\\', '/')));
        return path;
    }

    private const string TwoParts = """
        { "title": "Two parts", "run": "RUN", "transition": 1, "parts": [
          { "label": "MMMMMMMM", "genomes": "gen-00000", "from": 0, "to": 100, "speed": 25, "charts": [{ "title": "growth", "generations": "preyDensity" }] },
          { "label": "WWWWWWWW", "from": 50, "to": 150, "speed": 25, "captions": [{ "from": 60, "to": 64, "text": "This is gone far too early to be read by anybody." }], "charts": [{ "title": "growth", "generations": "preyDensity" }] } ] }
        """;

    private static double Brightness(Film film, int frame)
    {
        using var image = film.Draw(frame, 270);
        return image.Pixels.Average(c => c.Red + c.Green + c.Blue);
    }

    [Test]
    public void Parts_dissolve_into_each_other_without_getting_dark()
    {
        var film = new Film(FilmScript.Load(Script(TwoParts)), 10);
        Assert.That(film.Frames, Is.EqualTo(40 + 40 - 10), "the second part starts while the first one still plays");
        double before = Brightness(film, 25), after = Brightness(film, 45);
        for (int frame = 30; frame < 40; frame++)
            Assert.That(Brightness(film, frame), Is.GreaterThan(0.85 * Math.Min(before, after)), $"frame {frame}");
        Assert.That(Brightness(film, 0), Is.LessThan(0.1 * before), "only the film as a whole starts from black");
        Assert.That(Brightness(film, film.Frames - 1), Is.LessThan(0.25 * before));
        Assert.That(film.Warnings().Single(), Does.Contain("far too early"));
    }

    [Test]
    public void Two_labels_are_never_on_top_of_each_other()
    {
        var film = new Film(FilmScript.Load(Script(TwoParts)), 10);
        int Brightest(int frame)
        {
            using var image = film.Draw(frame, 1080);
            return Enumerable.Range(92, 20).SelectMany(y => Enumerable.Range(1700, 170).Select(x => (int)image.GetPixel(x, y).Green)).Max();
        }
        Assert.That(new[] { Brightest(28), Brightest(42) }, Is.All.GreaterThan(200));
        Assert.That(Enumerable.Range(30, 10).Min(Brightest), Is.LessThan(40), "the first is gone before the second appears");
    }

    /// <summary>At 120 beats per minute and two beats per bar, a bar lasts a second.</summary>
    private const string ToMusic = """
        { "title": "To music", "run": "RUN", "transition": 0.4, "curtain": 0, "music": { "file": "song.wav", "tempo": 120, "beatsPerBar": 2, "start": 0.5, "play": [[0, 4], [1, 3]] }, "parts": [
          { "bars": 2, "from": 0, "to": 100, "speed": { "0": 30, "100": 60 }, "sync": { "80": 1 } },
          { "bars": 1, "from": 50, "to": 150, "speed": 7 },
          { "bars": 3, "from": 50, "to": 150 } ] }
        """;

    [Test]
    public void Parts_begin_on_bars_and_show_their_moments_on_them()
    {
        var script = FilmScript.Load(Script(ToMusic));
        var film = new Film(script, 30);
        Assert.That(film.Seconds, Is.EqualTo(0.5 + 6).Within(0.02));
        Assert.That(film.Frames, Is.EqualTo(195));
        var shot = new Shot(script.Parts[0], new Slot(162, 30, 60)); // half a second before bar 0, two bars, and half a transition
        Assert.That(shot.Ticks, Is.EqualTo(162));
        Assert.That(shot.TickAt(80), Is.EqualTo(30 + 60).Within(4), "bar 1, although the speed changes sharply there");
        Assert.That(new[] { shot.Step(0), shot.Step(161) }, Is.EqualTo(new[] { 0f, 100f }).Within(0.01f));
        Assert.That(Enumerable.Range(1, 161).All(t => shot.Step(t) >= shot.Step(t - 1)));
        Assert.That(shot.Stretches, Has.Count.EqualTo(2));
        Assert.That(film.Warnings().Single(w => w.Contains("from step 50") && w.Contains("as fast as written")), Is.Not.Null, "100 steps at 7 a second do not fit one bar");
    }

    [Test]
    public void The_frame_rate_changes_neither_what_happens_nor_when()
    {
        foreach (string json in new[] { TwoParts, ToMusic })
        {
            var script = FilmScript.Load(Script(json));
            Film coarse = new(script, 30), fine = new(script, 60);
            Assert.That(fine.Frames, Is.EqualTo(2 * coarse.Frames));
            foreach (int frame in new[] { 20, 59, 70, 88, 100 })
            {
                using SKBitmap a = coarse.Draw(frame, 270), b = fine.Draw(2 * frame, 270);
                Assert.That(a.GetPixelSpan().SequenceEqual(b.GetPixelSpan()), $"frame {frame}");
            }
        }
    }

    [Test]
    public void Chapters_take_over_films_and_change_them()
    {
        string path = Script(TwoParts), folder = Path.GetDirectoryName(path)!;
        string whole = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "whole")).FullName, "whole.json");
        File.WriteAllText(whole, $$"""
            { "transition": 0.5, "chapters": [
              { "film": "../film.json", "subtitle": "Shorter", "parts": [{ "to": 60 }, { "label": "changed" }] },
              { "title": "", "run": "{{Run.Value.Replace('\\', '/')}}", "parts": [{ "to": 100, "speed": 50, "cards": [{ "from": 0, "to": 100, "title": "The end", "text": "Of this", "credits": "Music: nobody" }] }] } ] }
            """);
        var script = FilmScript.Load(whole);
        var first = script.Chapters[0];
        Assert.That((first.Title, first.Subtitle, first.Parts[0].To, first.Parts[0].Genomes, first.Parts[1].Label, first.Parts[1].From), Is.EqualTo(("Two parts", "Shorter", 60, "gen-00000", "changed", 50)));
        var film = new Film(script, 10);
        Assert.That(film.Contents.Select(c => c.Title), Is.EqualTo(new[] { "Two parts", "" }));
        Assert.That(film.Contents.Last().Second, Is.EqualTo(2.4 + 4 - 2 * 0.5 + 0.25).Within(0.05));
        Assert.That(Enumerable.Range(0, film.Frames).Select(f => Brightness(film, f)).Skip(5).SkipLast(5).Min(), Is.GreaterThan(0.1));
        File.WriteAllText(whole, """{ "chapters": [{ "film": "../film.json", "parts": [{}] }] }""");
        Assert.That(() => FilmScript.Load(whole), Throws.TypeOf<UserError>().With.Message.Contains("changes 1 parts"));
    }

    [Test]
    public void Music_is_joined_just_before_its_bars()
    {
        var music = FilmScript.Load(Script(ToMusic)).Music!;
        Assert.That(Studio.Arrange(music, 6.5f), Is.EqualTo("[1:a]asplit=2[copy0][copy1];[copy0]atrim=start=0:end=4.5,asetpts=PTS-STARTPTS[piece0];[copy1]atrim=start=1.4,asetpts=PTS-STARTPTS[piece1];" +
            "[piece0][piece1]acrossfade=duration=0.1:curve1=qsin:curve2=qsin[join1];[join1]atrim=end=6.5,afade=t=out:start_time=4.5:duration=2[music]"));
    }

    [Test]
    public void The_film_command_writes_frames_and_pictures()
    {
        string script = Script("""
            { "title": "Side by side", "run": "RUN", "parts": [ { "from": 0, "to": 100, "speed": 50, "label": "with", "charts": [{ "title": "caught", "lines": ["kills"] }],
              "beside": { "label": "without", "without": { "deaf": true } } } ] }
            """), folder = Make.TemporaryFolder();
        Command.Film([script, "--out", folder, "--fps", "5", "--height", "135", "--threads", "4"]);
        var frames = Directory.GetFiles(Path.Combine(folder, "film"), "*.png");
        Assert.That(frames, Has.Length.EqualTo(10));
        using var image = SKBitmap.Decode(frames[0]);
        Assert.That((image.Width, image.Height), Is.EqualTo((240, 134)), "video encoders need even sizes");
        Command.Film([script, "--out", folder, "--stills", "4", "--threads", "4"]);
        Command.Film([script, "--out", folder, "--at", "0.5,1", "--height", "90"]);
        Assert.That(new[] { "film-stills.png", "film-0.5s.png", "film-1s.png" }.All(f => File.Exists(Path.Combine(folder, f))));
    }

    [Test]
    public void Everything_that_can_appear_can_be_drawn()
    {
        string folder = Make.TemporaryFolder();
        var run = new RunFolder(folder);
        run.SaveRecipe(Rich);
        run.OpenMetrics().Dispose();
        run.SaveGenomes("final", Random(Rich));
        string script = Path.Combine(folder, "film.json");
        string[] lines = ["alive", "seeing", "running", "calling", "hiding", "company", "kills", "failedBites", "harmlessKilled", "poisonousKilled", "speed", "preyDistance", "packDistance", "goodFood", "neighbours"];
        File.WriteAllText(script, $$"""
            { "title": "All", "subtitle": "Of it", "run": ".", "preyColors": "alertness", "parts": [
              { "follow": "predator 1", "from": 0, "to": 200, "charts": [{ "title": "a", "lines": [{{string.Join(",", lines.Select(l => $"\"{l}\""))}}] }, { "title": "b", "events": "bites" }] },
              { "follow": "prey 0", "world": 2, "camera": "herd", "from": 0, "to": 200, "charts": [{ "title": "c", "events": "meals" }] } ] }
            """);
        var film = new Film(FilmScript.Load(script), 5);
        Assert.That(() => { for (int frame = 0; frame < film.Frames; frame++) film.Draw(frame, 90).Dispose(); }, Throws.Nothing);
    }

    private static string RunOf(Recipe recipe)
    {
        var run = new RunFolder(Make.TemporaryFolder());
        run.SaveRecipe(recipe);
        run.OpenMetrics().Dispose();
        run.SaveGenomes("final", Random(recipe));
        return run.Location;
    }

    [Test]
    public void Thumbnails_come_in_every_design()
    {
        string run = RunOf(Rich), output = Path.Combine(Make.TemporaryFolder(), "a.png");
        string[] scene = [run, "--world", "4", "--step", "20", "--prey", "3", "--predator", "1"];
        Command.Thumbnail([.. scene, "--text", "HUNT OR LEARN", "--out", output]); // begins and ends with an upright stroke
        using var image = SKBitmap.Decode(output);
        Assert.That((image.Width, image.Height), Is.EqualTo((1280, 720)));

        // The letters stand in the middle: as much black to the left of the first one as to the right of the last one.
        var letters = Enumerable.Range(0, image.Width).Where(x => Enumerable.Range(600, 50).Any(y => image.GetPixel(x, y).Green > 100)).ToList();
        Assert.That(letters[0] + letters[^1], Is.EqualTo(image.Width - 1).Within(4));
        var (first, last) = (image.GetPixel(letters[0] + 10, 620), image.GetPixel(letters[^1] - 10, 620));
        Assert.That(first.Blue, Is.GreaterThan(first.Red), "prey are blue");
        Assert.That(last.Red, Is.GreaterThan(last.Blue), "predators are red");

        Command.Thumbnail([.. scene, "--text", "A text that is much too long for one line of a picture", "--design", "all", "--out", output]);
        Assert.That(Thumbnail.Designs.All(d => File.Exists(Path.ChangeExtension(output, null) + $"-{d}.png")));
    }

    [TestCase("--prey is missing", "--world", "4", "--step", "20", "--predator", "1")]
    [TestCase("steps 0 to", "--world", "4", "--step", "9999", "--prey", "3", "--predator", "1")]
    [TestCase("There are prey 0 to", "--world", "4", "--step", "20", "--prey", "900", "--predator", "1")]
    [TestCase("no predator 9", "--world", "4", "--step", "20", "--prey", "3", "--predator", "9")]
    [TestCase("Unknown design", "--world", "4", "--step", "20", "--prey", "3", "--predator", "1", "--design", "round")]
    public void Impossible_thumbnails_are_explained(string message, params string[] scene) =>
        Assert.That(() => Command.Thumbnail([RunOf(Rich), .. scene]), Throws.TypeOf<UserError>().With.Message.Contains(message));

    [Test]
    public void Thumbnails_need_a_neural_network()
    {
        string run = RunOf(Make.Recipe(("world.steps", 60), ("predator.brain", "rules")));
        Assert.That(() => Command.Thumbnail([run, "--world", "1", "--step", "5", "--prey", "0", "--predator", "0"]), Throws.TypeOf<UserError>().With.Message.Contains("neural networks"));
    }

    [TestCase("""{ "parts": [] }""", "parts")]
    [TestCase("""{ "parts": [{}] }""", "\"run\" is missing")]
    [TestCase("""{ "run": "RUN", "parts": [{ "sped": 3 }] }""", "sped")]
    [TestCase("""{ "run": "RUN", "parts": [{ "speed": "fast" }] }""", "$.parts[0].speed")]
    [TestCase("""{ "run": "RUN", "parts": [{ "speed": 0 }] }""", "speed must be above 0")]
    [TestCase("""{ "run": "RUN", "parts": [{ "captions": [{ "from": 5, "to": 50, "text": "a" }, { "from": 40, "to": 60, "text": "b" }] }] }""", "\"b\" starts before")]
    [TestCase("""{ "run": "RUN", "parts": [{ "charts": [{ "title": "x", "lines": ["beauty"] }] }] }""", "Unknown line \"beauty\"")]
    [TestCase("""{ "run": "RUN", "parts": [{ "charts": [{ "title": "x", "events": "naps" }] }] }""", "Unknown events \"naps\"")]
    [TestCase("""{ "run": "RUN", "parts": [{ "charts": [{ "title": "x", "lines": ["speed"] }] }] }""", "needs \"follow\"")]
    [TestCase("""{ "run": "RUN", "parts": [{ "charts": [{ "title": "x" }] }] }""", "needs either")]
    [TestCase("""{ "run": "RUN", "parts": [{ "charts": [{ "title": "x", "generations": "luck" }] }] }""", "no column \"luck\"")]
    [TestCase("""{ "run": "RUN", "parts": [{ "to": 5000 }] }""", "lives from 0 to")]
    [TestCase("""{ "run": "RUN", "parts": [{ "follow": "prey 99" }] }""", "There is no prey 99")]
    [TestCase("""{ "run": "RUN", "parts": [{ "follow": "Bambi" }] }""", "Cannot read \"Bambi\"")]
    [TestCase("""{ "run": "RUN/nowhere", "parts": [{}] }""", "There is no run")]
    [TestCase("""{ "run": "RUN", "parts": [{ "to": 60 }, { "to": 60 }] }""", "longer than two transitions")]
    [TestCase("""{ "run": "RUN", "parts": [{ "bars": 2 }] }""", "needs \"music\"")]
    [TestCase("""{ "run": "RUN", "music": { "file": "a", "tempo": 60 }, "parts": [{}] }""", "needs \"bars\"")]
    [TestCase("""{ "run": "RUN", "music": { "file": "a" }, "parts": [{ "bars": 2 }] }""", "\"tempo\" above 0")]
    [TestCase("""{ "run": "RUN", "music": { "file": "a", "tempo": 60, "play": [[2, 4]] }, "parts": [{ "bars": 2 }] }""", "first pair starts at 0")]
    [TestCase("""{ "run": "RUN", "music": { "file": "a", "tempo": 60, "play": [[0, 3]] }, "parts": [{ "bars": 2 }] }""", "take 2 bars, but the music plays 3")]
    [TestCase("""{ "run": "RUN", "music": { "file": "a", "tempo": 60 }, "parts": [{ "bars": 2, "sync": { "50": 2 } }] }""", "step 50 cannot be shown 2 bars")]
    [TestCase("""{ "run": "RUN", "parts": [{}], "chapters": [{ "parts": [{}] }] }""", "either \"parts\" or \"chapters\"")]
    [TestCase("""{ "chapters": [{ "run": "RUN", "parts": [{}] }, { "run": "RUN", "parts": [{ "speed": 0 }] }] }""", "chapter 2: part 1: speed")]
    public void Mistakes_in_a_film_file_are_explained(string json, string message) =>
        Assert.That(() => Command.Film([Script(json), "--out", Make.TemporaryFolder(), "--stills", "1"]), Throws.TypeOf<UserError>().With.Message.Contains(message));

    private static IEnumerable<string> Shipped() => Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "films"), "*.json", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "films"), f));

    [TestCaseSource(nameof(Shipped))]
    public void Shipped_films_are_valid(string file) =>
        Assert.That(FilmScript.Load(Path.Combine(AppContext.BaseDirectory, "films", file)).Title, Is.Not.Empty);

    [Test]
    public void A_search_judges_every_behaviour_the_rules_allow()
    {
        var genomes = Random(Rich);
        foreach (var quarry in Scout.Quarries)
        {
            Assert.That(quarry.Possible(Rich), Is.EqualTo(quarry.Name != "hiding"), quarry.Name);
            var finds = Scout.Search(Rich, genomes, quarry, worlds: 6, best: 3, Make.Threads);
            Assert.That(finds.Count, Is.LessThanOrEqualTo(3));
            Assert.That(finds.Select(f => f.Score), Is.Ordered.Descending);
            Assert.That(finds.Select(f => f.World), Is.Unique);
        }
        Assert.That(Scout.Search(Rich, genomes, Scout.Quarries.First(q => q.Name == "herding"), 6, 3, Make.Threads), Has.Count.EqualTo(3));
    }

    [Test]
    public void A_search_finds_what_it_describes()
    {
        var find = Scout.Search(Rich, Random(Rich), Scout.Quarries.First(q => q.Name == "learning"), 6, 1, Make.Threads).Single();
        var recording = new Recording(Rich, Random(Rich), find.World, find.Creature);
        string meals = string.Concat(recording.Meals.Where(m => m.Meal.Prey == recording.Followed).Select(m => m.Meal.Good ? '+' : '-'));
        Assert.That(find.Note.Split(": ")[1].Replace(" swap ", ""), Is.EqualTo(meals));
    }

    [Test]
    public void The_scout_command_names_what_it_can_look_for() =>
        Assert.That(() => Command.Scout([Run.Value, "--for", "romance"]), Throws.TypeOf<UserError>().With.Message.Contains("herding"));
}
