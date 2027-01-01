global using NUnit.Framework;
using System.Text.Json.Nodes;
using HerdSim.Brains;
using HerdSim.Recipes;
using HerdSim.Simulation;

[assembly: Parallelizable(ParallelScope.All)]

namespace HerdSim.Tests;

internal static class Make
{
    public static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 4 };

    /// <summary>A recipe with the given settings, e.g. ("prey.count", 5).</summary>
    public static Recipe Recipe(params (string Setting, JsonNode? Value)[] settings) =>
        RecipeLoader.With(new Recipe(), settings.Select(s => new KeyValuePair<string, JsonNode?>(s.Setting, s.Value)));

    /// <summary>A small world of scripted creatures.</summary>
    public static Arena Scripted(Recipe recipe, int prey, int predators, ulong seed = 1) =>
        new(recipe, new Cast(new RuleBrain(), new RuleBrain(), new float[]?[prey], new float[]?[predators]), seed);

    public static void Put(Arena arena, int slot, float x, float y, float heading = 0) =>
        (arena.X[slot], arena.Y[slot], arena.Heading[slot]) = (x, y, heading);

    public static string TemporaryFolder()
    {
        string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "tmp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
