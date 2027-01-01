using System.Text.Json.Nodes;
using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

public class RockTests
{
    /// <summary>Moves as its genes say, turn and throttle, and remembers what it sensed last.</summary>
    private sealed class Steady : IBrain
    {
        public float[] Sensed = [];
        public int GenomeSize => 2;
        public IReadOnlyList<string>? GeneNames => null;
        public float[] Random(ref Rng rng) => [0, 0];
        public void Cross(Span<float> child, ReadOnlySpan<float> other, ref Rng rng) { }
        public void Think(ReadOnlySpan<float> genome, ReadOnlySpan<float> senses, Span<float> actions)
        {
            Sensed = senses.ToArray();
            actions.Clear();
            (actions[Actions.Turn], actions[Actions.Throttle]) = (genome[0], genome[1]);
        }
        public float[] Eye(int first) => Sensed[first..(first + Senses.Sectors)];
    }

    private static readonly float[] Still = [0, -1], Ahead = [0, 1];

    /// <summary>A world with a single rock of radius 20. Creatures are placed relative to its centre.</summary>
    private static (Arena Arena, Steady Prey, Steady Predators, float X, float Y) World(float[][] prey, float[][] predators, Handicap handicap = default, params (string, JsonNode?)[] more)
    {
        var recipe = Make.Recipe([("rocks.count", 1), ("prey.bodyRadius", 0), ("predator.bodyRadius", 0), ("predator.maxTurn", 0.1), .. more]);
        var (eyes, hunters) = (new Steady(), new Steady());
        var arena = new Arena(recipe, new Cast(eyes, hunters, prey, predators), 3, handicap);
        return (arena, eyes, hunters, arena.Rocks[0].X, arena.Rocks[0].Y);
    }

    /// <summary>Around the edges of the wrapping world.</summary>
    private static float In(float v) => (v + 400) % 400;

    [TestCase(Edges.Wrap)]
    [TestCase(Edges.Walls)]
    public void Nothing_ends_up_inside_a_rock_and_there_is_always_a_way_between_two(Edges edges)
    {
        var recipe = Make.Recipe(("world.edges", edges.ToString().ToLowerInvariant()), ("rocks.count", 25), ("food.items", 200), ("food.patches", 5), ("prey.startRadius", 60), ("attack.killRadius", 0));
        var arena = Make.Scripted(recipe, 40, 6);
        double Apart(float ax, float ay, float bx, float by)
        {
            double dx = Math.Abs(ax - bx), dy = Math.Abs(ay - by);
            return edges == Edges.Wrap ? Math.Sqrt(Math.Pow(Math.Min(dx, 400 - dx), 2) + Math.Pow(Math.Min(dy, 400 - dy), 2)) : Math.Sqrt(dx * dx + dy * dy);
        }
        Assert.That(arena.Rocks, Has.Count.EqualTo(25));
        foreach (var a in arena.Rocks)
        {
            Assert.That(arena.Rocks.Count(b => Apart(a.X, a.Y, b.X, b.Y) < 52), Is.EqualTo(1), "only itself");
            if (edges == Edges.Walls) Assert.That(Math.Min(Math.Min(a.X, a.Y), 400 - Math.Max(a.X, a.Y)), Is.GreaterThanOrEqualTo(32));
        }
        for (int t = 0; t < 300; t++)
        {
            foreach (var rock in arena.Rocks)
            {
                for (int i = 0; i < arena.Slots; i++)
                    if (arena.Alive[i]) Assert.That(Apart(rock.X, rock.Y, arena.X[i], arena.Y[i]), Is.GreaterThan(20.9));
                for (int i = 0; i < 200; i++)
                    Assert.That(Apart(rock.X, rock.Y, arena.ItemX[i], arena.ItemY[i]), Is.GreaterThan(20.9));
            }
            arena.Step();
        }
    }

    [Test]
    public void Creatures_slide_around_a_rock_instead_of_walking_through()
    {
        var (arena, _, _, x, y) = World([Ahead], []);
        Make.Put(arena, 0, In(x - 40), In(y + 5));
        for (int t = 0; t < 100; t++) arena.Step();
        Assert.That(In(arena.X[0] - x + 200) - 200, Is.GreaterThan(20), "it got past");
        Assert.That(In(arena.Y[0] - y + 200) - 200, Is.EqualTo(21).Within(0.5), "along the side it started on");
    }

    [TestCase(0, false, false)]
    [TestCase(19, false, false)]
    [TestCase(0, true, true)]
    [TestCase(21, false, true)]
    public void Rocks_hide_what_is_behind_them(float aside, bool glass, bool visible)
    {
        var (arena, prey, predators, x, y) = World([Still, Still], [Still], new Handicap { GlassRocks = glass }, ("prey.vision", 80), ("food.items", 1), ("prey.tracksMotion", true));
        Make.Put(arena, 0, In(x + 190), In(y + 190)); // far away
        Make.Put(arena, 1, In(x - 30), In(y + aside));
        Make.Put(arena, arena.PredatorStart, In(x + 30), In(y + aside));
        (arena.ItemX[0], arena.ItemY[0]) = (In(x + 30), In(y + aside));
        arena.Step();
        Assert.That(prey.Eye(Senses.Threat).Max() > 0, Is.EqualTo(visible), "the predator");
        Assert.That(prey.Eye(Senses.Target).Max() > 0, Is.EqualTo(visible), "the food");
        Assert.That(prey.Sensed[Senses.Focus] > 0, Is.EqualTo(visible));
        Assert.That(predators.Eye(Senses.Target).Max() > 0, Is.EqualTo(visible), "the prey");
    }

    [Test]
    public void A_rock_also_hides_neighbours_across_the_edge_of_the_world()
    {
        var (arena, prey, _, x, y) = World([Still, Still], []);
        foreach (float angle in new[] { 0.3f, 1.8f, 3.5f, 5.1f })
        {
            var (sin, cos) = MathF.SinCos(angle);
            Make.Put(arena, 0, In(x + 40 * cos), In(y + 40 * sin));
            Make.Put(arena, 1, In(x - 40 * cos), In(y - 40 * sin));
            arena.Step();
            Assert.That(prey.Eye(Senses.Neighbour).Max(), Is.Zero);
            Make.Put(arena, 1, In(x + 60 * cos), In(y + 60 * sin));
            arena.Step();
            Assert.That(prey.Eye(Senses.Neighbour).Max(), Is.GreaterThan(0.8));
        }
    }

    [Test]
    public void Both_species_see_rocks_unless_handicapped()
    {
        foreach (var (handicap, preySee, predatorsSee) in new[]
        {
            (default(Handicap), true, true), (new Handicap { PreyBlindToRocks = true }, false, true), (new Handicap { PredatorsBlindToRocks = true }, true, false),
        })
        {
            var (arena, prey, predators, x, y) = World([Still], [Still], handicap);
            Make.Put(arena, 0, In(x - 50), y, heading: 0.02f); // 30 from the surface, straight ahead and a little to the right
            Make.Put(arena, arena.PredatorStart, In(x + 50), y, heading: 0.02f);
            arena.Step();
            Assert.That(prey.Eye(Senses.Refuge), Is.EqualTo(preySee ? new[] { 0.5f, 0, 0, 0, 0.5f, 0, 0, 0 } : new float[8]).Within(1e-3));
            Assert.That(predators.Eye(Senses.Refuge), Is.EqualTo(predatorsSee ? new[] { 0, 0, 0, 0.5f, 0, 0, 0, 0.5f } : new float[8]).Within(1e-3), "behind it");
        }
    }

    [Test]
    public void A_rock_that_is_touched_fills_nearly_half_of_the_view()
    {
        var (arena, prey, _, x, y) = World([Still], []);
        Make.Put(arena, 0, In(x - 21), y, heading: -MathF.PI / 4); // the rock is ahead on the left, between the first two sectors
        arena.Step();
        float close = 1 - 1f / 60;
        Assert.That(prey.Eye(Senses.Refuge), Is.EqualTo(new[] { close, close, close, 0, close, 0, 0, 0 }).Within(1e-3));
    }

    [Test]
    public void Rocks_on_the_left_and_on_the_right_look_mirrored()
    {
        var (arena, prey, _, x, y) = World([Still], []);
        foreach (var (distance, turned) in new[] { (22f, 0.4f), (30f, 1.2f), (45f, 2.2f), (70f, 2.9f), (60f, 0.1f) })
        {
            var mirrored = new float[Senses.Count];
            Make.Put(arena, 0, In(x - distance), y, turned);
            arena.Step();
            Assert.That(prey.Eye(Senses.Refuge).Max(), Is.GreaterThan(0));
            Senses.Mirror(prey.Sensed, mirrored);
            Make.Put(arena, 0, In(x - distance), y, -turned);
            arena.Step();
            Assert.That(prey.Eye(Senses.Refuge), Is.EqualTo(mirrored[Senses.Refuge..(Senses.Refuge + Senses.Sectors)]).Within(1e-4));
        }
    }

    [Test]
    public void Cover_is_measured_against_chance()
    {
        // Two prey hide on the far side of the only rock, one stands on the near side, and one is out in the open.
        var (arena, _, _, x, y) = World([Still, Still, Still, Still], [Still], default, ("attack.killRadius", 0));
        Make.Put(arena, 0, In(x - 24), y);
        Make.Put(arena, 1, In(x - 24), In(y + 3));
        Make.Put(arena, 2, In(x + 24), y);
        Make.Put(arena, 3, In(x + 100), In(y + 100));
        Make.Put(arena, arena.PredatorStart, In(x + 60), y);
        arena.Run(1);
        double ring = Math.PI * (28 * 28 - 21 * 21) / (160_000 - Math.PI * 21 * 21);
        Assert.That(arena.Tally.Ratio(Count.BesideRock, Count.BesideRockChance), Is.EqualTo(3 / (4 * ring)).Within(1e-3));
        Assert.That(arena.Tally[Count.FarSide], Is.EqualTo(2));
        Assert.That(arena.Tally[Count.FarSideChance], Is.InRange(1.2, 2.1), "a line past a rock of this size is blocked on more than 40% of the way round");
    }

    [Test]
    public void Randomly_placed_prey_are_beside_rocks_as_often_as_chance_says()
    {
        var total = new Tally();
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var arena = Make.Scripted(Make.Recipe(("rocks.count", 20), ("prey.bodyRadius", 0)), 60, 3, seed);
            arena.Run(1);
            total.Add(arena.Tally);
        }
        Assert.That(total.Ratio(Count.BesideRock, Count.BesideRockChance), Is.EqualTo(1).Within(0.05));
        Assert.That(total.Ratio(Count.FarSide, Count.FarSideChance), Is.EqualTo(1).Within(0.08));
    }

    [TestCase("""{ "rocks": { "count": 60 } }""", "no room")]
    [TestCase("""{ "rocks": { "count": 5 }, "hiding": { "mode": "refuges", "refuges": 3 } }""", "refuges")]
    [TestCase("""{ "rocks": { "count": 5, "sight": 190 } }""", "half of world.size")]
    [TestCase("""{ "rocks": { "count": 5, "radius": 0 } }""", "positive")]
    [TestCase("""{ "rocks": { "count": -1 } }""", "negative")]
    public void Impossible_rocks_are_rejected(string json, string message) =>
        Assert.That(() => RecipeLoader.FromJson(json), Throws.TypeOf<UserError>().With.Message.Contains(message));
}
