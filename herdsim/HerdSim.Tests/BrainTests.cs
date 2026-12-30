using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

public class BrainTests
{
    [TestCase(8, Senses.BasicCount)]
    [TestCase(24, Senses.Count)]
    public void The_vectorised_network_matches_a_plain_calculation(int hidden, int inputs)
    {
        var rng = new Rng(3);
        var brain = new NeuralBrain(hidden, inputs);
        for (int round = 0; round < 50; round++)
        {
            var genome = brain.Random(ref rng);
            var senses = Enumerable.Range(0, inputs).Select(_ => rng.Range(-1, 1)).ToArray();
            var actions = new float[Actions.Count];
            brain.Think(genome, senses, actions);

            var layer = Enumerable.Range(0, hidden).Select(n => Math.Tanh(senses.Select((s, i) => (double)s * genome[n * inputs + i]).Sum())).ToArray();
            for (int o = 0; o < Actions.Count; o++)
            {
                int at = hidden * inputs + o * (hidden + 1);
                double expected = Math.Tanh(layer.Select((h, n) => h * genome[at + n]).Sum() + genome[at + hidden]);
                Assert.That(actions[o], Is.EqualTo(expected).Within(2e-3));
            }
        }
    }

    [Test]
    public void Sectors_are_mirror_images()
    {
        foreach (var (ahead, left) in new[] { (1f, 0.2f), (0.2f, 1f), (-0.2f, 1f), (-1f, 0.2f) })
            Assert.That(Senses.Sector(ahead, -left), Is.EqualTo(Senses.Sector(ahead, left) + 4));
    }

    [TestCase(BrainKind.Neural)]
    [TestCase(BrainKind.Rules)]
    public void Only_brains_of_creatures_with_motion_senses_have_genes_for_them(BrainKind kind)
    {
        int Genes(SpeciesRecipe species)
        {
            species.Brain = kind;
            return Brain.ForPrey(new Recipe { Prey = species }).GenomeSize;
        }
        int basic = Genes(new SpeciesRecipe());
        Assert.That(Genes(new SpeciesRecipe { SeesNeighbourMotion = true }), Is.GreaterThan(basic));
        Assert.That(Genes(new SpeciesRecipe { TracksMotion = true }), Is.GreaterThan(basic));
        Assert.That(Genes(new SpeciesRecipe { SprintSteps = 10 }), Is.GreaterThan(basic));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Symmetric_brains_and_only_those_behave_mirrored_in_a_mirrored_world(bool symmetric)
    {
        const float size = 400;
        var recipe = Make.Recipe(("food.items", 24), ("food.itemEnergy", 0), ("food.eatRadius", 0), ("hiding.mode", "refuges"), ("hiding.refuges", 3), ("hiding.refugeRadius", 0),
            ("signals.enabled", true), ("scent.enabled", true), ("attack.killRadius", 0), ("vigilance.stillVisibility", 0.5),
            ("prey.symmetric", symmetric), ("prey.seesNeighbourMotion", true), ("prey.tracksMotion", true), ("prey.sprintSteps", 20),
            ("predator.symmetric", symmetric), ("predator.seesNeighbourMotion", true), ("predator.tracksMotion", true));
        IBrain prey = Brain.ForPrey(recipe), predator = Brain.ForPredators(recipe);
        var rng = new Rng(4);
        var cast = new Cast(prey, predator, [.. Enumerable.Range(0, 24).Select(_ => prey.Random(ref rng))], [.. Enumerable.Range(0, 4).Select(_ => predator.Random(ref rng))]);
        Arena world = new(recipe, cast, 1), mirrored = new(recipe, cast, 1);
        for (int i = 0; i < world.Slots; i++)
            Make.Put(mirrored, i, world.X[i], size - world.Y[i], -world.Heading[i]);
        for (int i = 0; i < 24; i++)
            mirrored.ItemY[i] = size - world.ItemY[i];
        for (int i = 0; i < 3; i++)
            mirrored.Refuges[i].Y = size - world.Refuges[i].Y;

        for (int step = 0; step < 10; step++)
        {
            world.Step();
            mirrored.Step();
        }
        double apart = Enumerable.Range(0, world.Slots).Where(i => world.Alive[i])
            .Max(i => Math.Abs(Math.IEEERemainder(world.Y[i] + mirrored.Y[i], size)) + Math.Abs(Math.IEEERemainder(world.X[i] - mirrored.X[i], size)));
        Assert.That(apart, symmetric ? Is.LessThan(0.01) : Is.GreaterThan(1));
    }

    [TestCase(1, true)]
    [TestCase(-1, false)]
    public void A_rule_brain_turns_towards_what_attracts_it(float pull, bool towards)
    {
        var brain = new RuleBrain();
        var genome = new float[brain.GenomeSize];
        genome[brain.GeneNames.ToList().IndexOf("targetPull")] = 5 * pull;
        var senses = new float[Senses.Count];
        senses[Senses.Target + Senses.Sector(0.5f, 1)] = 0.8f; // food on the left
        var actions = new float[Actions.Count];
        brain.Think(genome, senses, actions);
        Assert.That(actions[Actions.Turn] > 0, Is.EqualTo(towards));
    }

    [TestCase(BrainKind.Neural)]
    [TestCase(BrainKind.Rules)]
    public void Crossover_takes_every_gene_from_one_of_the_parents_and_mixes_them(BrainKind kind)
    {
        var rng = new Rng(5);
        var brain = Brain.ForPrey(new Recipe { Prey = new SpeciesRecipe { Brain = kind } });
        var child = Enumerable.Repeat(1f, brain.GenomeSize).ToArray();
        brain.Cross(child, Enumerable.Repeat(2f, brain.GenomeSize).ToArray(), ref rng);
        Assert.That(child, Has.All.EqualTo(1f).Or.All.EqualTo(2f).Or.Some.EqualTo(1f).And.Some.EqualTo(2f));
        Assert.That(child.Distinct(), Is.EquivalentTo(new[] { 1f, 2f }));
    }

    [Test]
    public void Mutation_changes_roughly_the_requested_share_of_genes()
    {
        var rng = new Rng(9);
        var genome = new float[20000];
        Brain.Mutate(genome, new EvolutionRecipe { MutationRate = 0.1f }, ref rng);
        Assert.That(genome.Count(g => g != 0) / 20000.0, Is.EqualTo(0.1).Within(0.01));
    }
}
