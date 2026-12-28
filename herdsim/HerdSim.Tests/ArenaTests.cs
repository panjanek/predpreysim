using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

public class ArenaTests
{
    private static double Metric(Tally tally, string name) => Tally.Columns.First(c => c.Name == name).Value(tally);

    /// <summary>Creatures that stand still, for tests that need exact positions.</summary>
    private static Recipe Still(params (string, System.Text.Json.Nodes.JsonNode?)[] settings) => Make.Recipe(
        [("prey.speed", 0), ("predator.speed", 0), ("prey.bodyRadius", 0), ("predator.bodyRadius", 0), .. settings]);

    [Test]
    public void The_same_seed_gives_the_same_history_and_another_seed_does_not()
    {
        float[] Positions(ulong seed)
        {
            var arena = Make.Scripted(Make.Recipe(("food.items", 20)), 20, 3, seed);
            arena.Run(200);
            return [.. arena.X.Where(float.IsFinite)];
        }
        Assert.That(Positions(1), Is.EqualTo(Positions(1)));
        Assert.That(Positions(1), Is.Not.EqualTo(Positions(2)));
    }

    [TestCase(Edges.Wrap)]
    [TestCase(Edges.Walls)]
    public void Creatures_stay_inside_the_world(Edges edges)
    {
        var arena = Make.Scripted(Make.Recipe(("world.edges", edges.ToString().ToLowerInvariant()), ("world.size", 200), ("prey.neighbourVision", 90), ("predator.neighbourVision", 90)), 40, 4);
        for (int i = 0; i < 500; i++)
        {
            arena.Step();
            Assert.That(arena.X.Concat(arena.Y).Where(float.IsFinite), Has.All.InRange(0f, MathF.BitDecrement(200)));
        }
    }

    [Test]
    public void Randomly_placed_prey_score_about_one_on_the_herding_metrics()
    {
        var total = new Tally();
        for (ulong seed = 0; seed < 400; seed++)
        {
            var arena = Make.Scripted(Still(), 32, 0, seed);
            arena.Run(1);
            total.Add(arena.Tally);
        }
        Assert.That(Metric(total, "preyDensity"), Is.EqualTo(1).Within(0.05));
        Assert.That(Metric(total, "preySpacing"), Is.EqualTo(1).Within(0.05));
        Assert.That(Metric(total, "preyAlignment"), Is.EqualTo(0).Within(0.05));
    }

    [Test]
    public void Two_groups_across_the_edge_count_as_one_herd()
    {
        var arena = Make.Scripted(Still(), 10, 0);
        for (int i = 0; i < 10; i++)
            Make.Put(arena, i, i < 5 ? 2 : 396, 100 + i % 5 * 6);
        arena.Run(1);
        Assert.That(Metric(arena.Tally, "herdSize"), Is.EqualTo(10));
        Assert.That(Metric(arena.Tally, "preyAlignment"), Is.EqualTo(1).Within(1e-5));
    }

    [Test]
    public void Bodies_push_each_other_apart()
    {
        var arena = Make.Scripted(Make.Recipe(("prey.speed", 0), ("prey.bodyRadius", 3)), 2, 0);
        Make.Put(arena, 0, 100, 100);
        Make.Put(arena, 1, 101, 100);
        arena.Step();
        Assert.That(arena.X[1] - arena.X[0], Is.EqualTo(6).Within(1e-3));
    }

    [Test]
    public void Handling_time_limits_how_fast_a_predator_kills()
    {
        int Survivors(int handling)
        {
            var arena = Make.Scripted(Still(("attack.confusion", 0), ("attack.handlingSteps", handling)), 20, 1);
            for (int i = 0; i < 20; i++) Make.Put(arena, i, 100, 100);
            Make.Put(arena, arena.PredatorStart, 100, 100);
            for (int i = 0; i < 15; i++) arena.Step();
            return arena.PreyAlive;
        }
        Assert.That(Survivors(0), Is.EqualTo(5));
        Assert.That(Survivors(9), Is.EqualTo(18));
    }

    [Test]
    public void Confusion_makes_attacks_on_a_crowd_fail_in_proportion_to_its_size()
    {
        int kills = 0;
        const int rounds = 4000;
        for (ulong seed = 0; seed < rounds; seed++)
        {
            var arena = Make.Scripted(Still(("attack.confusion", 1)), 10, 1, seed);
            for (int i = 0; i < 10; i++) Make.Put(arena, i, 100 + i, 100);
            Make.Put(arena, arena.PredatorStart, 100, 100);
            arena.Step();
            kills += 10 - arena.PreyAlive;
        }
        Assert.That((double)kills / rounds, Is.EqualTo(0.1).Within(0.02));
    }

    [TestCase(90, 110, 0.95)] // both sides
    [TestCase(110, 111, 0.1)] // same side
    public void Flanking_pays_for_attacking_from_opposite_sides(float firstX, float secondX, double expected)
    {
        int kills = 0;
        const int rounds = 2000;
        for (ulong seed = 0; seed < rounds; seed++)
        {
            var arena = Make.Scripted(Still(("attack.confusion", 0), ("attack.cooperation", "flanking"), ("attack.killRadius", 11), ("attack.failedAttackSteps", 1000)), 1, 2, seed);
            Make.Put(arena, 0, 100, 100);
            Make.Put(arena, arena.PredatorStart, firstX, 100);
            Make.Put(arena, arena.PredatorStart + 1, secondX, 100);
            arena.Busy[arena.PredatorStart + 1] = 1000; // only one of them strikes
            arena.Step();
            kills += 1 - arena.PreyAlive;
        }
        Assert.That((double)kills / rounds, Is.EqualTo(expected).Within(0.06));
    }

    [Test]
    public void Shared_kills_feed_every_predator_nearby()
    {
        var arena = Make.Scripted(Still(("attack.confusion", 0), ("attack.shareRadius", 50), ("predator.moveCost", 0)), 1, 3);
        Make.Put(arena, 0, 100, 100);
        Make.Put(arena, arena.PredatorStart, 100, 101);
        Make.Put(arena, arena.PredatorStart + 1, 130, 100);
        Make.Put(arena, arena.PredatorStart + 2, 300, 300);
        arena.Step();
        Assert.That(arena.Fitness[arena.PredatorStart..(arena.PredatorStart + 3)], Is.EqualTo(new[] { 0.5f, 0.5f, 0f }));
    }

    /// <summary>A rule brain that never moves and therefore hides wherever hiding is allowed.</summary>
    private static float[] Motionless()
    {
        var genome = new float[new RuleBrain().GenomeSize];
        genome[new RuleBrain().GeneNames.ToList().IndexOf("speedBase")] = -10;
        return genome;
    }

    [TestCase("anywhere", true)]
    [TestCase("none", false)]
    public void Hidden_prey_are_safe_but_earn_nothing(string mode, bool safe)
    {
        var recipe = Still(("hiding.mode", mode), ("attack.confusion", 0));
        var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [Motionless()], [null]), 1);
        Make.Put(arena, 0, 100, 100);
        Make.Put(arena, arena.PredatorStart, 100, 100);
        arena.Step();
        Assert.That(arena.PreyAlive, Is.EqualTo(safe ? 1 : 0));
        Assert.That(arena.Tally[Count.PreyIncome], Is.EqualTo(safe ? 0 : recipe.Food.PastureIncome));
    }

    [Test]
    public void Settling_prey_can_be_caught_until_the_settling_time_is_over()
    {
        var recipe = Still(("hiding.mode", "anywhere"), ("hiding.settlingSteps", 10), ("attack.confusion", 0));
        bool Survives(int stepsBeforeAttack)
        {
            var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [Motionless()], [null]), 1);
            Make.Put(arena, 0, 100, 100);
            for (int i = 0; i < stepsBeforeAttack; i++)
            {
                Make.Put(arena, arena.PredatorStart, 300, 300);
                arena.Step();
            }
            Assert.That(arena.Tally[Count.PreyIncome], Is.Zero, "settling prey earn nothing");
            Make.Put(arena, arena.PredatorStart, 100, 100);
            arena.Step();
            return arena.PreyAlive == 1;
        }
        Assert.That((Survives(9), Survives(10)), Is.EqualTo((false, true)));
    }

    [Test]
    public void Only_prey_inside_a_refuge_can_hide_there()
    {
        var recipe = Still(("hiding.mode", "refuges"), ("hiding.refuges", 1));
        var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [Motionless(), Motionless()], []), 1);
        var (x, y) = arena.Refuges[0];
        Make.Put(arena, 0, x, y);
        Make.Put(arena, 1, (x + 100) % 400, y);
        arena.Step();
        Assert.That((arena.Hidden[0], arena.Hidden[1]), Is.EqualTo((true, false)));
    }

    [Test]
    public void The_involuntary_cue_sounds_exactly_when_a_predator_is_visible()
    {
        var arena = Make.Scripted(Still(("signals.enabled", true), ("signals.involuntary", 1), ("attack.killRadius", 0)), 2, 1);
        Make.Put(arena, 0, 100, 100);
        Make.Put(arena, 1, 300, 300);
        Make.Put(arena, arena.PredatorStart, 100 + arena_vision - 5, 100);
        arena.Step();
        Assert.That((arena.Loudness[0], arena.Loudness[1]), Is.EqualTo((1f, 0f)));
    }

    [Test]
    public void Prey_born_without_the_cue_stay_silent_unless_they_call_on_purpose()
    {
        int signalling = 0, calls = 0;
        const int rounds = 400;
        for (ulong seed = 0; seed < rounds; seed++)
        {
            var recipe = Still(("signals.enabled", true), ("signals.involuntaryShare", 0.25), ("signals.voluntary", true), ("attack.killRadius", 0));
            var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [new float[new RuleBrain().GenomeSize]], [null]), seed);
            for (int step = 0; step < 3; step++)
            {
                Make.Put(arena, 0, 100, 100);
                Make.Put(arena, arena.PredatorStart, 120, 100);
                arena.Step();
            }
            signalling += (int)arena.Loudness[0];
            Assert.That(arena.Tally[Count.SignalsThreatened], Is.EqualTo(3 * arena.Loudness[0]), "the same prey has the cue for life");
            calls += (int)arena.Tally[Count.CallsThreatened];
        }
        Assert.That((double)signalling / rounds, Is.EqualTo(0.25).Within(0.07));
        Assert.That(calls, Is.Zero, "an involuntary signal is not a deliberate call");
    }

    [TestCase(false, 0)]
    [TestCase(true, 0.5)]
    public void Graded_calls_have_a_loudness_between_silent_and_full(bool graded, double expected)
    {
        var recipe = Still(("signals.enabled", true), ("signals.voluntary", true), ("signals.graded", graded), ("signals.cost", 0.1), ("food.pastureIncome", 0), ("food.items", 1), ("prey.moveCost", 0));
        var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [new float[new RuleBrain().GenomeSize]], []), 1);
        arena.Step();
        Assert.That(arena.Loudness[0], Is.EqualTo(expected), "the brain's output is 0, halfway between silent and full and below the threshold of on/off calls");
        Assert.That(arena.Fitness[0], Is.EqualTo(-0.1 * expected).Within(1e-6), "loudness sets the cost");
    }

    [Test]
    public void Calm_prey_call_as_loudly_as_their_voice_allows()
    {
        var recipe = Still(("signals.enabled", true), ("signals.involuntary", 0), ("signals.voluntary", true), ("signals.graded", true), ("signals.calmVoice", 0.2), ("signals.cost", 0.1), ("attack.killRadius", 0), ("food.pastureIncome", 0), ("food.items", 1), ("prey.moveCost", 0));
        var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [new float[new RuleBrain().GenomeSize]], [null]), 1);
        Make.Put(arena, 0, 100, 100);
        Make.Put(arena, arena.PredatorStart, 120, 100);
        arena.Step();
        Assert.That(arena.Loudness[0], Is.EqualTo(0.5f), "a predator is in view");
        Make.Put(arena, arena.PredatorStart, 400, 400);
        arena.Step();
        Assert.That(arena.Loudness[0], Is.EqualTo(0.1f).Within(1e-6), "nothing is in view");
        Assert.That(arena.Fitness[0], Is.EqualTo(-0.1).Within(1e-6), "a muted call costs as much as a loud one");
    }

    private const float arena_vision = 60;

    /// <summary>Whether the prey at slot 0 sees a predator, read off the involuntary cue.</summary>
    private static bool Notices(Arena arena) => arena.Loudness[0] > 0;

    [TestCase(1, 12, true)] // at full speed it is seen from as far as anything else
    [TestCase(1, 62, false)]
    [TestCase(-1, 12, true)]
    [TestCase(-1, 18, false)] // motionless: a quarter of the usual distance
    public void Slow_predators_are_noticed_late(float throttle, float distance, bool noticed)
    {
        var recipe = Make.Recipe(("prey.speed", 0), ("predator.speed", 0), ("signals.enabled", true), ("vigilance.stillVisibility", 0.25), ("attack.killRadius", 0));
        var genome = new float[new RuleBrain().GenomeSize];
        genome[new RuleBrain().GeneNames.ToList().IndexOf("speedBase")] = 10 * throttle;
        var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [null], [genome]), 1);
        Make.Put(arena, 0, 100, 100);
        Make.Put(arena, arena.PredatorStart, 100 + distance, 100);
        arena.Step(); // the predator's pace shows from its first move on
        arena.Step();
        Assert.That(arena.Pace[arena.PredatorStart], Is.EqualTo((throttle + 1) / 2).Within(1e-3));
        Assert.That(Notices(arena), Is.EqualTo(noticed));
    }

    [Test]
    public void Without_stealth_a_motionless_predator_is_noticed_at_full_distance()
    {
        bool Seen(Handicap handicap)
        {
            var recipe = Still(("signals.enabled", true), ("vigilance.stillVisibility", 0.25), ("attack.killRadius", 0));
            var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [null], [Motionless()]), 1, handicap);
            Make.Put(arena, 0, 100, 100);
            Make.Put(arena, arena.PredatorStart, 150, 100);
            arena.Step();
            return Notices(arena);
        }
        Assert.That((Seen(default), Seen(new Handicap { AlwaysNoticed = true })), Is.EqualTo((false, true)));
    }

    [TestCase(1, 28, true)] // half the usual distance
    [TestCase(1, 32, false)]
    [TestCase(-1, 5, true)] // a quarter of that if the predator does not move
    [TestCase(-1, 9, false)]
    public void Prey_with_their_head_down_can_be_made_to_notice_what_is_close(float throttle, float distance, bool noticed)
    {
        var recipe = Make.Recipe(("prey.speed", 0), ("prey.vision", 60), ("predator.speed", 0), ("signals.enabled", true), ("attack.killRadius", 0),
            ("vigilance.headDown", 1), ("vigilance.headDownSight", 0.5), ("vigilance.stillVisibility", 0.25));
        var genome = Motionless();
        genome[new RuleBrain().GeneNames.ToList().IndexOf("speedBase")] = 10 * throttle;
        var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [Motionless()], [genome]), 1);
        for (int t = 0; t < 2; t++) // the predator's pace shows from its first move on
        {
            Make.Put(arena, 0, 100, 100);
            Make.Put(arena, arena.PredatorStart, 100 + distance, 100);
            arena.Step();
        }
        Assert.That(Notices(arena), Is.EqualTo(noticed));
    }

    [TestCase(-10, 0.25)] // slow prey miss a predator for the chosen share of the time
    [TestCase(10, 1)] // running prey keep their head up
    public void Grazing_prey_have_their_head_down_part_of_the_time(float speedGene, double expected)
    {
        var recipe = Still(("signals.enabled", true), ("vigilance.headDown", 0.75), ("attack.killRadius", 0));
        var genome = Motionless();
        genome[new RuleBrain().GeneNames.ToList().IndexOf("speedBase")] = speedGene;
        int noticed = 0, switches = 0;
        const int steps = 40000;
        var arena = new Arena(recipe, new Cast(new RuleBrain(), new RuleBrain(), [genome], [null]), 1);
        bool before = false;
        for (int t = 0; t < steps; t++)
        {
            Make.Put(arena, 0, 100, 100);
            Make.Put(arena, arena.PredatorStart, 120, 100);
            arena.Step();
            if (Notices(arena)) noticed++;
            if (Notices(arena) != before) switches++;
            before = Notices(arena);
        }
        Assert.That((double)noticed / steps, Is.EqualTo(expected).Within(0.03));
        Assert.That(switches, Is.LessThanOrEqualTo(steps / recipe.Vigilance.BoutSteps + 1), "the head stays up or down for a whole bout");
    }

    [Test]
    public void Sprinting_tires_and_rest_restores()
    {
        var recipe = Make.Recipe(("predator.sprintSteps", 10), ("predator.recoverySteps", 40), ("predator.cruise", 0.4), ("attack.killRadius", 0));
        var brain = new RuleBrain(motionSenses: true);
        var genome = new float[brain.GenomeSize];
        int speed = brain.GeneNames.ToList().IndexOf("speedBase");
        genome[speed] = 10;
        var arena = new Arena(recipe, new Cast(new RuleBrain(), brain, [], [genome]), 1);
        int hunter = arena.PredatorStart;
        double Average(int steps) => Enumerable.Range(0, steps).Average(_ => { arena.Step(); return (double)arena.Pace[hunter]; });

        Assert.That(Average(10), Is.EqualTo(1).Within(0.01), "a full sprint");
        // Every other step restores a fortieth of the stamina, which pays for a quarter of a sprint step in the next.
        Assert.That(Average(200), Is.EqualTo(0.4 + 0.6 * 0.25 / 2).Within(0.01), "trying to sprint while exhausted");
        genome[speed] = -10;
        Average(40);
        Assert.That(arena.Stamina[hunter], Is.EqualTo(1).Within(1e-4));
        genome[speed] = 10;
        Assert.That(Average(10), Is.EqualTo(1).Within(0.01), "fresh again");
    }

    [Test]
    public void Tough_prey_need_several_bites_and_heal()
    {
        var recipe = Still(("attack.confusion", 0), ("attack.bites", 3), ("attack.healingSteps", 90), ("attack.failedAttackSteps", 0));
        var arena = Make.Scripted(recipe, 1, 1);
        void Bite()
        {
            Make.Put(arena, 0, 100, 100);
            Make.Put(arena, arena.PredatorStart, 100, 100);
            arena.Step();
        }
        Bite();
        Assert.That(arena.Health[0], Is.EqualTo(2f / 3).Within(1e-5));
        Make.Put(arena, arena.PredatorStart, 300, 300);
        for (int t = 0; t < 30; t++) arena.Step();
        Assert.That(arena.Health[0], Is.EqualTo(1).Within(1e-5), "healed a third in a third of the time");
        for (int bite = 0; bite < 3; bite++)
        {
            Assert.That(arena.PreyAlive, Is.EqualTo(1));
            Bite();
        }
        // Three bites in a row leave the little it healed in between.
        Assert.That(arena.PreyAlive, Is.EqualTo(1));
        Bite();
        Assert.That(arena.PreyAlive, Is.Zero);
        Assert.That((arena.Tally[Count.Attacks], arena.Tally[Count.Kills]), Is.EqualTo((5d, 1d)));
    }

    [Test]
    public void Several_predators_can_kill_tough_prey_in_one_step()
    {
        var arena = Make.Scripted(Still(("attack.confusion", 0), ("attack.bites", 3)), 1, 3);
        for (int i = 0; i < 3; i++) Make.Put(arena, arena.PredatorStart + i, 100, 100);
        Make.Put(arena, 0, 100, 100);
        arena.Step();
        Assert.That(arena.PreyAlive, Is.Zero);
    }

    [Test]
    public void Prey_near_a_neighbour_that_sees_a_predator_count_as_warned()
    {
        var arena = Make.Scripted(Still(("attack.killRadius", 0)), 3, 1);
        Make.Put(arena, arena.PredatorStart, 100, 100);
        Make.Put(arena, 0, 150, 100); // sees it
        Make.Put(arena, 1, 180, 100); // too far to see it, but close to the first
        Make.Put(arena, 2, 300, 300);
        arena.Step();
        Assert.That((arena.Tally[Count.Threatened], arena.Tally[Count.Warned], arena.Tally[Count.Unaware]), Is.EqualTo((1d, 1d, 1d)));
        Assert.That(Metric(arena.Tally, "paceThreatened"), Is.EqualTo(1), "scripted prey flee at full speed");
        Assert.That(Metric(arena.Tally, "paceWarned"), Is.EqualTo(0.6).Within(1e-6), "and ignore their neighbours");
    }

    [Test]
    public void Prey_see_how_fast_neighbours_move_unless_handicapped()
    {
        // This prey runs only when a neighbour moves; the scripted neighbour always does.
        float PaceAfter(int steps, Handicap handicap)
        {
            var recipe = Make.Recipe(("prey.seesNeighbourMotion", true), ("prey.scriptedPace", 1), ("prey.speed", 0));
            var brain = new RuleBrain(motionSenses: true);
            var genome = new float[brain.GenomeSize];
            genome[brain.GeneNames.ToList().IndexOf("speedBase")] = -5;
            genome[brain.GeneNames.ToList().IndexOf("speedNeighbourMotion")] = 20;
            var arena = new Arena(recipe, new Cast(brain, brain, [null, genome], []), 1, handicap);
            Make.Put(arena, 0, 100, 100);
            Make.Put(arena, 1, 110, 100);
            for (int t = 0; t < steps; t++) arena.Step();
            return arena.Pace[1];
        }
        Assert.That(PaceAfter(3, default), Is.GreaterThan(0.99));
        Assert.That(PaceAfter(3, new Handicap { PreyBlindToMotion = true }), Is.LessThan(0.01));
        Assert.That(PaceAfter(100, new Handicap { DelayedMotion = true }), Is.LessThan(0.01));
        Assert.That(PaceAfter(160, new Handicap { DelayedMotion = true }), Is.GreaterThan(0.99));
    }

    [Test]
    public void A_predator_can_aim_ahead_of_moving_prey_unless_handicapped()
    {
        // The prey crosses to the left, straight ahead of the predator; trackLead turns towards where it is going.
        float Turn(Handicap handicap)
        {
            var recipe = Make.Recipe(("predator.tracksMotion", true), ("prey.fieldOfView", 10), ("attack.killRadius", 0));
            var brain = new RuleBrain(motionSenses: true);
            var genome = new float[brain.GenomeSize];
            genome[brain.GeneNames.ToList().IndexOf("trackLead")] = 1;
            var arena = new Arena(recipe, new Cast(new RuleBrain(), brain, [null], [genome]), 1, handicap);
            arena.Step();
            Make.Put(arena, 0, 140, 100, MathF.PI / 2);
            Make.Put(arena, arena.PredatorStart, 100, 100);
            arena.Step();
            return arena.Heading[arena.PredatorStart];
        }
        Assert.That(Turn(default), Is.GreaterThan(0.1));
        Assert.That(Turn(new Handicap { PredatorsBlindToTargetMotion = true }), Is.Zero.Within(1e-6));
    }

    [Test]
    public void Prey_cannot_see_predators_outside_their_field_of_view()
    {
        bool Seen(float heading)
        {
            var arena = Make.Scripted(Still(("prey.fieldOfView", 90), ("signals.enabled", true)), 1, 1);
            Make.Put(arena, 0, 100, 100, heading);
            Make.Put(arena, arena.PredatorStart, 130, 100);
            arena.Step();
            return arena.Loudness[0] > 0;
        }
        Assert.That(Seen(0), Is.True, "straight ahead");
        Assert.That(Seen(MathF.PI), Is.False, "behind");
    }

    [TestCase("prey")]
    [TestCase("predator")]
    public void A_species_can_start_close_together(string species)
    {
        var recipe = Make.Recipe(($"{species}.startRadius", 30));
        var homes = new HashSet<int>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var arena = Make.Scripted(recipe, 8, 8, seed);
            double Gap(float a, float b) => Math.Min(Math.Abs(a - b), recipe.World.Size - Math.Abs(a - b)); // the world wraps around
            double Widest(int first) => (from i in Enumerable.Range(first, 8) from j in Enumerable.Range(first, 8)
                                         select Math.Sqrt(Math.Pow(Gap(arena.X[i], arena.X[j]), 2) + Math.Pow(Gap(arena.Y[i], arena.Y[j]), 2))).Max();
            int together = species == "prey" ? 0 : arena.PredatorStart, scattered = arena.PredatorStart - together;
            Assert.That(Widest(together), Is.GreaterThan(0).And.LessThanOrEqualTo(60.01));
            Assert.That(Widest(scattered), Is.GreaterThan(100));
            homes.Add((int)arena.X[together] / 50);
        }
        Assert.That(homes, Has.Count.GreaterThan(3), "home differs from world to world");
    }

    [TestCase(0, 0, 1)] // by default prey graze at any pace
    [TestCase(0, 0.9, 1)]
    [TestCase(0.25, 0, 0)]
    [TestCase(0.25, 0.1, 0.4)]
    [TestCase(0.25, 0.25, 1)]
    [TestCase(0.25, 0.9, 1)]
    public void Prey_find_fresh_grass_only_while_walking(double grazingPace, double pace, double expected)
    {
        var arena = Make.Scripted(Make.Recipe(("food.grazingPace", grazingPace), ("food.pastureIncome", 0.01), ("prey.scriptedPace", pace)), 10, 0);
        arena.Run(100);
        Assert.That(Metric(arena.Tally, "preyIncome"), Is.EqualTo(expected).Within(0.01));
    }

    [Test]
    public void Eaten_food_feeds_the_prey_and_grows_back()
    {
        var arena = Make.Scripted(Make.Recipe(("food.pastureIncome", 0), ("food.items", 8)), 1, 0);
        (arena.ItemX[0], arena.ItemY[0]) = (arena.X[0], arena.Y[0]);
        arena.Step();
        Assert.That(arena.Tally[Count.PreyIncome], Is.EqualTo(1));
        Assert.That(arena.ItemX.Count(float.IsFinite), Is.EqualTo(8));
    }

    [Test]
    public void Scent_spreads_and_fades()
    {
        var field = new ScentField(new ScentRecipe { Persistence = 0.9f }, 400);
        field.Emit(ScentField.Prey, 200, 200, 1);
        field.Advance(0);
        Assert.That(field.At(ScentField.Prey, 200 + 400f / 64, 200), Is.GreaterThan(0), "reached the next cell");
        Assert.That(field.Grid(ScentField.Prey).ToArray().Sum(), Is.EqualTo(Math.Pow(0.9, 4)).Within(1e-4));
        Assert.That(field.At(ScentField.Food, 200, 200), Is.Zero);
    }

    [Test]
    public void In_continuous_mode_creatures_are_born_and_stay_within_the_limits()
    {
        var recipe = Make.Recipe(("evolution.mode", "continuous"), ("ecology.maxPrey", 40), ("ecology.maxPredators", 6), ("ecology.birthEnergy", 1.5));
        var rng = new Rng(1);
        var brain = new RuleBrain();
        var arena = new Arena(recipe, new Cast(brain, brain, [.. Enumerable.Range(0, 32).Select(_ => brain.Random(ref rng))], [.. Enumerable.Range(0, 3).Select(_ => brain.Random(ref rng))]), 1, continuous: true);
        for (int i = 0; i < 3000; i++)
        {
            arena.Step();
            Assert.That(arena.PreyAlive, Is.InRange(recipe.Ecology.MinPrey, 40));
            Assert.That(arena.PredatorsAlive, Is.InRange(recipe.Ecology.MinPredators, 6));
            Assert.That(arena.Alive.Count(a => a), Is.EqualTo(arena.PreyAlive + arena.PredatorsAlive));
        }
        Assert.That(arena.Tally[Count.PreyBorn], Is.GreaterThan(10));
    }
}
