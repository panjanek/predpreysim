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
