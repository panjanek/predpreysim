using HerdSim.Brains;
using HerdSim.Evolution;
using HerdSim.Output;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

public class EvolutionTests
{
    private sealed class Log : IObserver
    {
        public List<string> Rows { get; } = [];
        public List<Tally> Tallies { get; } = [];
        public void Generation(int generation, Tally tally)
        {
            Rows.Add(RunFolder.MetricsRow(generation, tally));
            Tallies.Add(tally);
        }
        public void Checkpoint(int generation, Genomes genomes) { }
    }

    private static Recipe Small(params (string, System.Text.Json.Nodes.JsonNode?)[] settings) => Make.Recipe(
        [("world.steps", 150), ("prey.count", 16), ("prey.population", 32), ("predator.population", 16), ("evolution.worlds", 8), ("evolution.generations", 4), .. settings]);

    [TestCase(0.3, 0.01, 1.1, 1.1, 1, true)]
    [TestCase(0.02, 0.001, 1.1, 1.1, 1, false)] // hardly ever call
    [TestCase(0.3, 0.1, 1.1, 1.1, 1, false)] // too many false alarms
    [TestCase(0.3, 0.01, 0.9, 1.1, 1, false)] // not proven to need the calls
    [TestCase(0.3, 0.01, 1.1, 0.9, 1, false)] // not proven to need them in time
    [TestCase(0.3, 0.01, 1.1, 1.1, 0.5, false)] // the rules still mute false alarms
    public void Calls_count_as_alarms_only_if_targeted_useful_and_unaided(double threatened, double calm, double deafLow, double delayedLow, double calmVoice, bool alarm)
    {
        var recipe = Make.Recipe(("prey.scripted", 32), ("predator.scripted", 3), ("signals.enabled", true), ("signals.involuntary", 0), ("signals.voluntary", true), ("signals.calmVoice", calmVoice));
        var metrics = Tally.Columns.ToDictionary(c => c.Name, _ => new[] { 1.0 });
        (metrics["generation"], metrics["callThreatened"], metrics["callCalm"]) = ([0], [threatened], [calm]);
        AssayResult Raises(string assay, double low) => new(assay, new Tally(), low + 0.1, low, low + 0.2);
        var summary = Summary.Create(recipe, metrics, new Genomes([], []), [Raises(Assays.Deaf, deafLow), Raises(Assays.DelayedSignals, delayedLow)], 0);
        Assert.That(summary.AlarmCalls, Is.EqualTo(alarm));
    }

    private static Summary Judge(Recipe recipe, (string Name, double Value)[] end, params (string Name, double Low, double High, double Kills)[] assays)
    {
        var metrics = Tally.Columns.ToDictionary(c => c.Name, _ => new[] { 1.0 });
        metrics["generation"] = [0];
        foreach (var (name, value) in end) metrics[name] = [value];
        return Summary.Create(recipe, metrics, new Genomes([], []),
            [.. assays.Select(a => new AssayResult(a.Name, new Tally { [Count.Kills] = a.Kills, [Count.PredatorsAtStart] = 1 }, (a.Low + a.High) / 2, a.Low, a.High))], 0);
    }

    private static AssayResult Costs(string assay, double high) => new(assay, new Tally(), double.NaN, double.NaN, double.NaN, high - 0.1, high - 0.2, high);

    [TestCase(0.9, -0.5, true)]
    [TestCase(0.6, -0.5, false)] // hardly better than eating everything
    [TestCase(0.9, 0.1, false)] // not proven to need what they learned
    public void Prey_learn_only_if_they_choose_well_and_need_their_experience(double good, double naiveHigh, bool learning)
    {
        Summary With(double poison)
        {
            var metrics = Tally.Columns.ToDictionary(c => c.Name, _ => new[] { 1.0 });
            (metrics["generation"], metrics["goodFood"]) = ([0], [good]);
            return Summary.Create(Make.Recipe(("food.items", 2), ("food.poison", poison)), metrics, new Genomes([], []), [Costs(Assays.PreyNaive, naiveHigh)], 0);
        }
        Assert.That(With(1).Learning, Is.EqualTo(learning));
        Assert.That(With(1).Assays[Assays.PreyNaive].Ratio, Is.Null, "nobody died, but the score still counts");
        Assert.That(With(0).Learning, Is.Null, "nothing to learn");
    }

    [TestCase(3, 1.2, -0.5, true)]
    [TestCase(1.5, 1.2, -0.5, false)] // do not seek rocks
    [TestCase(3, 1.05, -0.5, false)] // do not care which side they are on
    [TestCase(3, 1.2, 0.1, false)] // not proven to need rocks
    public void Prey_take_cover_only_if_they_seek_the_far_side_of_rocks_and_need_it(double beside, double farSide, double blindHigh, bool cover)
    {
        Summary With(params (string, System.Text.Json.Nodes.JsonNode?)[] settings)
        {
            var metrics = Tally.Columns.ToDictionary(c => c.Name, _ => new[] { 1.0 });
            (metrics["generation"], metrics["besideRock"], metrics["farSide"]) = ([0], [beside], [farSide]);
            return Summary.Create(Make.Recipe(settings), metrics, new Genomes([], []), [Costs(Assays.PreyBlindToRocks, blindHigh)], 0);
        }
        Assert.That(With(("rocks.count", 5)).TakingCover, Is.EqualTo(cover));
        Assert.That(With().TakingCover, Is.Null, "no rocks");
        Assert.That(With(("rocks.count", 5), ("predator.count", 0), ("predator.population", 0)).TakingCover, Is.Null, "nothing to hide from");
    }

    [Test]
    public void Assays_test_memory_learning_and_rocks_where_there_are_any()
    {
        string[] Names(params (string, System.Text.Json.Nodes.JsonNode?)[] settings)
        {
            var recipe = Small([("evolution.generations", 1), .. settings]);
            return [.. Assays.Run(recipe, Experiment.Run(recipe, new Log(), Make.Threads), 2, Make.Threads).Select(r => r.Name)];
        }
        string[] special = [Assays.PreyForget, Assays.PreyNaive, Assays.PredatorsForget, Assays.PreyBlindToRocks, Assays.PredatorsBlindToRocks, Assays.GlassRocks];
        Assert.That(Names(("rocks.count", 5), ("food.items", 40), ("food.poison", 1), ("prey.learns", true)).Intersect(special), Is.EqualTo(special));
        Assert.That(Names(("prey.brain", "rules"), ("predator.scripted", 3)).Intersect(special), Is.Empty);
        Assert.That(Names().Intersect(special), Is.EqualTo(new[] { Assays.PreyForget, Assays.PredatorsForget }));
    }

    [Test]
    public void Assays_test_what_looks_are_worth_where_prey_are_poisonous()
    {
        string[] Names(params (string, System.Text.Json.Nodes.JsonNode?)[] settings)
        {
            var recipe = Small([("evolution.generations", 1), .. settings]);
            var results = Assays.Run(recipe, Experiment.Run(recipe, new Log(), Make.Threads), 2, Make.Threads);
            Assert.That(results.Select(r => r.Harmless is null), Is.All.EqualTo(recipe.Defence.Poisonous == 0));
            return [.. results.Select(r => r.Name)];
        }
        string[] special = [Assays.PredatorsNaive, Assays.PoisonousLookHarmless, Assays.HarmlessLookOpposite];
        Assert.That(Names(("defence.poisonous", 8), ("defence.looksEvolve", "both")).Intersect(special), Is.EqualTo(special));
        Assert.That(Names(("defence.poisonous", 8)).Intersect(special), Is.EqualTo(special[..2]), "fixed looks are as different as can be");
        Assert.That(Names().Intersect(special), Is.Empty);
    }

    [TestCase(0.2, 0.05, 1.1, true)]
    [TestCase(0.06, 0.05, 1.1, false)] // warned prey are as calm as others
    [TestCase(0.2, 0.05, 0.9, false)] // not proven to need their neighbours' movement
    public void Prey_escape_together_only_if_they_run_on_a_hint_and_need_it(double warned, double unaware, double delayedLow, bool together)
    {
        Summary With(bool seesMotion) => Judge(Make.Recipe(("prey.seesNeighbourMotion", seesMotion)), [("paceWarned", warned), ("paceUnaware", unaware)], (Assays.DelayedMotion, delayedLow, 2, 1));
        Assert.That(With(true).EscapeTogether, Is.EqualTo(together));
        Assert.That(With(false).EscapeTogether, Is.Null, "nothing to see, nothing to judge");
    }

    [TestCase(0.2, 0.7, 0.5, true)]
    [TestCase(0.6, 0.7, 0.5, false)] // charges from afar
    [TestCase(0.01, 0.7, 0.5, false)] // waits for prey to come
    [TestCase(0.2, 0.7, 1.1, false)] // not proven to need stealth
    public void Predators_stalk_only_if_they_creep_then_charge_and_need_stealth(double middle, double close, double noticedHigh, bool stalking)
    {
        Summary With(double visibility) => Judge(Make.Recipe(("vigilance.stillVisibility", visibility)), [("huntPaceMiddle", middle), ("huntPaceClose", close)], (Assays.AlwaysNoticed, 0.1, noticedHigh, 1));
        Assert.That(With(0.1).Stalking, Is.EqualTo(stalking));
        Assert.That(With(1).Stalking, Is.Null);
    }

    [TestCase(0.9, 0.3, 4, true)]
    [TestCase(1.1, 0.3, 4, false)] // do as well without seeing each other
    [TestCase(0.9, 0.1, 4, false)] // a lone hunter catches more
    [TestCase(0.9, 0.3, 1, null)] // hunts alone
    public void Predators_hunt_as_a_pack_only_if_they_need_each_other_and_gain(double blindHigh, double perHead, int count, bool? pack)
    {
        var summary = Judge(Make.Recipe(("predator.count", count), ("predator.population", 48)), [], (Assays.PredatorsBlind, 0.1, blindHigh, 1), ("packOf1", 1, 1, 0.2), ("packOf4", 1, 1, perHead));
        Assert.That(summary.PackHunting, Is.EqualTo(pack));
    }

    [TestCase("generational")]
    [TestCase("continuous")]
    public void Results_do_not_depend_on_the_number_of_threads(string mode)
    {
        (List<string>, float[]) Run(int threads)
        {
            var log = new Log();
            var genomes = Experiment.Run(Small(("evolution.mode", mode)), log, new ParallelOptions { MaxDegreeOfParallelism = threads });
            return (log.Rows, [.. genomes.Prey.SelectMany(g => g)]);
        }
        var (one, two) = (Run(1), Run(8));
        Assert.That(one.Item1, Is.EqualTo(two.Item1));
        Assert.That(one.Item2, Is.EqualTo(two.Item2));
    }

    /// <summary>Scripted hunters chase at once and random brains rarely do, so attacks show who is hunting.</summary>
    [Test]
    public void In_training_each_species_meets_scripted_opponents_in_worlds_of_its_own()
    {
        Log Run(int training)
        {
            var log = new Log();
            Experiment.Run(Small(("evolution.generations", 5), ("evolution.trainingGenerations", training), ("evolution.islands", 2)), log, Make.Threads);
            return log;
        }
        var (never, trained) = (Run(0), Run(3));
        double Worlds(Tally t) => t[Count.PreyAtStart] / 16.0;
        Assert.That(never.Tallies.Select(Worlds), Is.EqualTo(new[] { 8, 8, 8, 8, 8 }));
        Assert.That(trained.Tallies.Select(Worlds), Is.EqualTo(new[] { 16, 16, 16, 8, 8 }));
        Assert.That(trained.Tallies[0][Count.Kills], Is.GreaterThan(2 * never.Tallies[0][Count.Kills]));
    }

    [TestCase(Grouping.Unrelated, 32)]
    [TestCase(Grouping.Families, 4)]
    [TestCase(Grouping.Clones, 1)]
    public void Grouping_decides_how_many_genomes_share_a_world(Grouping grouping, int expected)
    {
        var rng = new Rng(1);
        var seats = Breeding.Compose(12, 32, 64, grouping, 8, ref rng);
        Assert.That(seats.Select(w => w.Distinct().Count()), Has.All.EqualTo(expected));
    }

    [Test]
    public void Every_genome_is_tested_equally_often()
    {
        var rng = new Rng(1);
        var uses = Breeding.Compose(8, 32, 64, Grouping.Unrelated, 1, ref rng).SelectMany(w => w).CountBy(i => i).ToList();
        Assert.That(uses, Has.Count.EqualTo(64));
        Assert.That(uses.Select(u => u.Value), Has.All.EqualTo(4));
    }

    [Test]
    public void The_best_genome_survives_and_better_ones_leave_more_children()
    {
        var rng = new Rng(2);
        var brain = new RuleBrain();
        // Gene 0 marks the parent; mutation is off so that children can be traced.
        var parents = Enumerable.Range(0, 40).Select(i => Enumerable.Repeat((float)i, brain.GenomeSize).ToArray()).ToArray();
        var recipe = new EvolutionRecipe { MutationSize = 0, Crossover = 0 };
        var next = Breeding.NextGeneration(brain, parents, [.. Enumerable.Range(0, 40).Select(i => (double)i)], recipe, ref rng);
        Assert.That(next[0][0], Is.EqualTo(39));
        Assert.That(next.Average(g => g[0]), Is.GreaterThan(28));
        Assert.That(next, Has.Length.EqualTo(40));
    }

    [Test]
    public void Prey_learn_to_find_food()
    {
        var log = new Log();
        var recipe = Make.Recipe(("food.pastureIncome", 0), ("food.items", 40), ("predator.count", 0), ("prey.population", 64),
            ("evolution.worlds", 16), ("evolution.generations", 40), ("world.steps", 300));
        Experiment.Run(recipe, log, Make.Threads);
        double Income(IEnumerable<Tally> t) => t.Average(x => x.Ratio(Count.PreyIncome, Count.PreyAtStart));
        Assert.That(Income(log.Tallies.TakeLast(5)), Is.GreaterThan(1.8 * Income(log.Tallies.Take(3))));
    }

    [Test]
    public void Islands_and_schedules_run_together()
    {
        var log = new Log();
        var recipe = Small(("evolution.islands", 2), ("evolution.migrationEvery", 2), ("schedule", System.Text.Json.Nodes.JsonNode.Parse("""[{ "generation": 2, "set": { "attack.killRadius": 0 } }]""")));
        var genomes = Experiment.Run(recipe, log, Make.Threads);
        Assert.That(genomes.Prey, Has.Length.EqualTo(32));
        Assert.That(log.Tallies.Take(2).Sum(t => t[Count.Kills]), Is.GreaterThan(0));
        Assert.That(log.Tallies.Skip(2).Sum(t => t[Count.Kills]), Is.Zero, "the schedule disarmed the predators");
    }

    [Test]
    public void Scripted_species_have_no_genomes()
    {
        var genomes = Experiment.Run(Small(("predator.scripted", 3)), new Log(), Make.Threads);
        Assert.That(genomes.Predators, Is.Empty);
    }

    [Test]
    public void Pack_size_assays_also_change_the_number_of_scripted_predators()
    {
        var recipe = Small(("predator.scripted", 3), ("evolution.generations", 1));
        var genomes = Experiment.Run(recipe, new Log(), Make.Threads);
        var results = Assays.Run(recipe, genomes, 4, Make.Threads).ToDictionary(r => r.Name);
        Assert.That(new[] { 1, 2, 4, 6 }.Select(n => results[$"packOf{n}"].Total[Count.PredatorsAtStart]), Is.EqualTo(new double[] { 4, 8, 16, 24 }));
    }

    [TestCase(8, 3, true, true)]
    [TestCase(8, 7, true, false)] // crowded for another reason, such as a food patch
    [TestCase(2, 1, false, false)]
    public void Prey_count_as_herding_only_if_seeing_each_other_keeps_them_together(double density, double whenBlind, bool clustered, bool herding)
    {
        Tally WithDensity(double value) => new() { [Count.PreyDensity] = value, [Count.PreySamples] = 1 };
        var recipe = Make.Recipe(("prey.scripted", 32), ("predator.scripted", 3));
        var metrics = Tally.Columns.ToDictionary(c => c.Name, _ => new[] { density });
        metrics["generation"] = [0];
        var summary = Summary.Create(recipe, metrics, new Genomes([], []),
            [new(Assays.Unchanged, WithDensity(density), 1, 1, 1), new(Assays.PreyBlind, WithDensity(whenBlind), 1, 1, 1)], 0);
        Assert.That((summary.Clustered, summary.Herding), Is.EqualTo((clustered, herding)));
    }

    [TestCase("generational")]
    [TestCase("continuous")]
    public void A_duel_puts_predators_of_one_generation_against_prey_of_another(string mode)
    {
        var recipe = Small(("evolution.mode", mode), ("evolution.generations", 2));
        Genomes old = Experiment.Run(recipe, new Log(), Make.Threads), young = Experiment.Run(RecipeLoader.With(recipe, [new("seed", 9)]), new Log(), Make.Threads);
        var duel = Duel.Run([new Lineage(recipe, [("0", old), ("final", young)])], 6, Make.Threads).Single();

        IBrain prey = Brain.ForPrey(recipe), predator = Brain.ForPredators(recipe);
        var expected = Evaluation.Run(recipe, prey, predator, new Genomes(old.Prey, young.Predators), 6, Rng.Seed(recipe.Seed, 888_888), Make.Threads);
        foreach (var count in Enum.GetValues<Count>())
            Assert.That(duel.Totals[1, 0][count], Is.EqualTo(expected.Total()[count]), $"{count} of young predators against old prey");
        Assert.That(duel.Totals[0, 1][Count.PreySteps], Is.Not.EqualTo(duel.Totals[1, 0][Count.PreySteps]), "the other way round is another duel");
        Assert.That(double.IsNaN(duel.PreyScores[0, 0]), Is.EqualTo(mode == "continuous"));
        if (mode == "generational")
            Assert.That(duel.PreyScores[1, 0], Is.EqualTo(expected.Arenas.Average(a => a.Fitness.Take(recipe.Prey.Count).Average())).Within(1e-6));
    }

    [Test]
    public void Catches_are_compared_even_if_one_side_catches_nothing()
    {
        Tally Kills(int kills) => new() { [Count.Kills] = kills, [Count.PredatorsAtStart] = 10 };
        var duel = new Duel(["0", "final"], new[,] { { Kills(0), Kills(2) }, { Kills(12), Kills(7) } }, new double[2, 2]);
        Assert.That(duel.Catch(1, 0), Is.EqualTo(1.2));
        Assert.That(duel.CatchRatio((1, 0), (0, 0)), Is.EqualTo(25).Within(1e-9));
        Assert.That(duel.CatchRatio((0, 1), (1, 1)), Is.EqualTo(1.0 / 3).Within(1e-9));
    }

    [Test]
    public void Averages_over_runs_come_with_a_95_percent_interval()
    {
        var (mean, low, high) = Statistics.Average([1, 2, 3, 4, 5]); // standard error 0.7071, Student's t for 4 degrees of freedom 2.776
        Assert.That(new[] { mean, low, high }, Is.EqualTo(new[] { 3, 1.037, 4.963 }).Within(0.001));
        var ratio = Statistics.AverageRatio([0.5, 2]);
        Assert.That(ratio.Mean, Is.EqualTo(1).Within(1e-9), "half and twice cancel out");
        Assert.That(ratio.Low * ratio.High, Is.EqualTo(1).Within(1e-9));
        var single = Statistics.AverageRatio([3]);
        Assert.That(single.Mean, Is.EqualTo(3).Within(1e-9));
        Assert.That(single.Low, Is.NaN, "one run says nothing about the spread between runs");
    }

    [TestCase("generational")]
    [TestCase("continuous")]
    public void Assays_compare_the_same_worlds(string mode)
    {
        var recipe = Small(("evolution.mode", mode), ("signals.enabled", true), ("evolution.generations", 2));
        var genomes = Experiment.Run(recipe, new Log(), Make.Threads);
        var results = Assays.Run(recipe, genomes, 12, Make.Threads).ToDictionary(r => r.Name);

        Assert.That(results[Assays.Unchanged].HazardRatio, Is.EqualTo(1));
        Assert.That((results[Assays.Unchanged].Low, results[Assays.Unchanged].High), Is.EqualTo((1d, 1d)));
        Assert.That(results["noPredators"].Total[Count.Kills], Is.Zero);
        if (mode == "generational")
            Assert.That(results["packOf6"].Total[Count.PredatorsAtStart], Is.EqualTo(72));
        else
            Assert.That(results.Keys, Has.None.StartsWith(Assays.PackPrefix), "the number of predators is not fixed");
        Assert.That(results.Keys, Does.Contain("deaf").And.Contain("delayedSignals"));
    }

    [Test]
    public void Assays_test_every_new_sense_a_recipe_uses_and_no_other()
    {
        string[] Names(Recipe recipe) => [.. Assays.Run(recipe, Experiment.Run(recipe, new Log(), Make.Threads), 4, Make.Threads).Select(r => r.Name)];
        string[] special = [Assays.PreyBlindToMotion, Assays.DelayedMotion, Assays.TargetMotionUnseen, Assays.AlwaysNoticed, Assays.PreyFeelStarved, Assays.PreyFeelFull];
        Assert.That(Names(Small(("evolution.generations", 1))).Intersect(special), Is.Empty);
        Assert.That(Names(Small(("evolution.generations", 1), ("prey.seesNeighbourMotion", true), ("predator.tracksMotion", true), ("vigilance.stillVisibility", 0.5), ("hunger.preyLasts", 200))).Intersect(special), Is.EqualTo(special));
    }
}
