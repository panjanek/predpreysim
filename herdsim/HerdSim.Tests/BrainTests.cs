using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Tests;

public class BrainTests
{
    [TestCase(8)]
    [TestCase(24)]
    public void The_vectorised_network_matches_a_plain_calculation(int hidden)
    {
        var rng = new Rng(3);
        var brain = new NeuralBrain(hidden);
        for (int round = 0; round < 50; round++)
        {
            var genome = brain.Random(ref rng);
            var senses = Enumerable.Range(0, Senses.Count).Select(_ => rng.Range(-1, 1)).ToArray();
            var actions = new float[Actions.Count];
            brain.Think(genome, senses, actions);

            var layer = Enumerable.Range(0, hidden).Select(n => Math.Tanh(senses.Select((s, i) => (double)s * genome[n * Senses.Count + i]).Sum())).ToArray();
            for (int o = 0; o < Actions.Count; o++)
            {
                int at = hidden * Senses.Count + o * (hidden + 1);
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
        var brain = Brain.Create(new SpeciesRecipe { Brain = kind });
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
