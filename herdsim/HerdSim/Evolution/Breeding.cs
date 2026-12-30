using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Evolution;

public static class Breeding
{
    public static float[][] Founders(IBrain brain, int count, ref Rng rng)
    {
        var genomes = new float[count][];
        for (int i = 0; i < count; i++)
            genomes[i] = brain.Random(ref rng);
        return genomes;
    }

    /// <summary>Keeps the best genomes unchanged and fills the rest with mutated children of tournament winners.</summary>
    public static float[][] NextGeneration(IBrain brain, float[][] parents, double[] fitness, EvolutionRecipe recipe, ref Rng rng)
    {
        int size = parents.Length, elite = Math.Clamp((int)(size * recipe.EliteShare), 1, size);
        var ranking = Enumerable.Range(0, size).OrderByDescending(i => fitness[i]).ToArray();
        var next = new float[size][];
        for (int i = 0; i < size; i++)
        {
            if (i < elite)
            {
                next[i] = (float[])parents[ranking[i]].Clone();
                continue;
            }
            next[i] = (float[])parents[Winner(fitness, recipe.Tournament, ref rng)].Clone();
            if (rng.Chance(recipe.Crossover))
                brain.Cross(next[i], parents[Winner(fitness, recipe.Tournament, ref rng)], ref rng);
            Brain.Mutate(next[i], recipe, ref rng);
        }
        return next;
    }

    /// <summary>How many of the prey genomes, the first ones, belong to poisonous prey.</summary>
    public static int PoisonousShare(Recipe recipe, int population) => population * recipe.Defence.Poisonous / recipe.Prey.Count;

    /// <summary>The next generation of prey. Poisonous and harmless prey breed among themselves.</summary>
    public static float[][] NextPrey(IBrain brain, float[][] parents, double[] fitness, Recipe recipe, ref Rng rng)
    {
        int poisonous = PoisonousShare(recipe, parents.Length);
        if (poisonous == 0) return NextGeneration(brain, parents, fitness, recipe.Evolution, ref rng);
        return [.. NextGeneration(brain, parents[..poisonous], fitness[..poisonous], recipe.Evolution, ref rng),
            .. NextGeneration(brain, parents[poisonous..], fitness[poisonous..], recipe.Evolution, ref rng)];
    }

    /// <summary>Decides which prey genome plays in which place. Poisonous prey take the first places.</summary>
    public static int[][] ComposePrey(Recipe recipe, int worlds, int perWorld, int population, ref Rng rng)
    {
        var (species, poisonous) = (recipe.Prey, perWorld == 0 ? 0 : PoisonousShare(recipe, population));
        if (poisonous == 0) return Compose(worlds, perWorld, population, species.Grouping, species.FamilySize, ref rng);
        int places = recipe.Defence.Poisonous;
        var first = Compose(worlds, places, poisonous, species.Grouping, species.FamilySize, ref rng);
        var second = Compose(worlds, perWorld - places, population - poisonous, species.Grouping, species.FamilySize, ref rng);
        return [.. first.Zip(second, (a, b) => (int[])[.. a, .. b.Select(genome => genome + poisonous)])];
    }

    /// <summary>
    /// Decides which genome plays in which place. Every genome is used equally often (give or take one),
    /// and creatures from the same group of the grouping rule share a genome.
    /// </summary>
    public static int[][] Compose(int worlds, int perWorld, int population, Grouping grouping, int familySize, ref Rng rng)
    {
        int group = grouping switch { Grouping.Clones => perWorld, Grouping.Families => familySize, _ => 1 };
        var order = Enumerable.Range(0, population).ToArray();
        int used = population;
        var result = new int[worlds][];
        for (int w = 0; w < worlds; w++)
        {
            result[w] = new int[perWorld];
            for (int at = 0; at < perWorld; at += group)
            {
                if (used == population)
                {
                    rng.Shuffle<int>(order);
                    used = 0;
                }
                result[w].AsSpan(at, Math.Min(group, perWorld - at)).Fill(order[used++]);
            }
        }
        return result;
    }

    private static int Winner(double[] fitness, int tournament, ref Rng rng)
    {
        int best = rng.Below(fitness.Length);
        for (int k = 1; k < tournament; k++)
        {
            int other = rng.Below(fitness.Length);
            if (fitness[other] > fitness[best]) best = other;
        }
        return best;
    }
}
