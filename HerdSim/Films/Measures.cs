using HerdSim.Recipes;
using HerdSim.Simulation;
using SkiaSharp;

namespace HerdSim.Films;

/// <summary>Something a chart can show over the life of a world, one value per step. A value that is not a number leaves a gap.</summary>
internal sealed record Measure(string Name, string Label, SKColor Color, Func<Recording, int, float> At, string Format = "0", bool Hero = false, int Average = 1, float Top = 0);

/// <summary>The lines and events that the charts of a film can show.</summary>
internal static class Measures
{
    public static readonly Measure[] Lines =
    [
        new("kills", "deadly", Look.Predator, (r, t) => Bites(r, t, a => a.Outcome == Outcome.Kill)),
        new("failedBites", "failed", Look.White, (r, t) => Bites(r, t, a => a.Outcome != Outcome.Kill)),
        new("harmlessKilled", "harmless", Look.Prey, (r, t) => Bites(r, t, a => a.Outcome == Outcome.Kill && a.Prey >= r.Recipe.Defence.Poisonous)),
        new("poisonousKilled", "poisonous", Look.Poison, (r, t) => Bites(r, t, a => a.Outcome == Outcome.Kill && a.Prey < r.Recipe.Defence.Poisonous)),
        new("alive", "alive", Look.Prey, (r, t) => r.Prey(t).Count()),
        new("seeing", "see it", Look.White, (r, t) => r.Prey(t).Count(i => r[t].SeesPredator[i]), Average: 4),
        new("running", "run", Look.Prey, (r, t) => r.Prey(t).Count(i => r[t].Pace[i] > 0.6f), Average: 4),
        new("calling", "calling", Look.White, (r, t) => r.Prey(t).Count(i => r[t].Loudness[i] > 0.1f), Average: 6),
        new("hiding", "hiding", Look.Prey, (r, t) => r.Prey(t).Count(i => r[t].Hidden[i]), Average: 6),
        new("company", "", Look.Prey, (r, t) => (float)r.Prey(t).Select(i => r.Company(t, i)).DefaultIfEmpty(0).Average(), "0.0", Average: 15),
        new("neighbours", "", Look.Prey, (r, t) => r.Company(t, r.Followed), Hero: true, Average: 15),
        new("preyDistance", "", Look.Prey, (r, t) => r.Nearest(t, r.Followed, r.Prey(t)), Hero: true),
        new("packDistance", "", Look.Predator, (r, t) => r.Predators(t).Where(i => i != r.Followed).Select(i => r.Distance(t, r.Followed, i)).DefaultIfEmpty(float.NaN).Average(), Hero: true, Average: 8),
        new("speed", "", Look.White, (r, t) => r[t].Pace[r.Followed], "0.0", Hero: true, Average: 5, Top: 1),
        new("goodFood", "", Look.Food, GoodFood, "0%", Hero: true, Top: 1),
    ];

    public static readonly string[] EventNames = ["meals", "bites"];

    /// <summary>The "meals" or "bites" of the creature we follow, with the colour that tells good from bad.</summary>
    public static IEnumerable<(int Step, SKColor Color)> Events(Recording r, string name) => name switch
    {
        "meals" => r.Meals.Where(m => m.Meal.Prey == r.Followed).Select(m => (m.Step, m.Meal.Good ? Look.Food : Look.Poison)),
        _ => r.Attacks.Where(a => a.Attack.Predator == r.Followed && a.Attack.Outcome != Outcome.Miss).Select(a => (a.Step, a.Attack.Prey < r.Recipe.Defence.Poisonous ? Look.Poison : Look.Prey)),
    };

    public static Measure Find(string name) => Lines.FirstOrDefault(m => m.Name == name)
        ?? throw new UserError($"Unknown line \"{name}\". Known: {string.Join(", ", Lines.Select(m => m.Name))}");

    /// <summary>The measure at every step, averaged over the steps just before.</summary>
    public static float[] Values(Recording r, Measure measure)
    {
        float[] raw = [.. Enumerable.Range(0, r.Steps).Select(t => measure.Hero && !r[t].Alive[r.Followed] ? float.NaN : measure.At(r, t))];
        return measure.Average == 1 ? raw : [.. raw.Select((_, t) => raw.AsSpan(Math.Max(0, t - measure.Average + 1)..(t + 1)).ToArray().Average())];
    }

    private static float Bites(Recording r, int step, Func<Attack, bool> which) => r.Attacks.TakeWhile(a => a.Step < step).Count(a => which(a.Attack));

    /// <summary>Share of good items among the last six.</summary>
    private static float GoodFood(Recording r, int step)
    {
        var last = r.Meals.TakeWhile(m => m.Step < step).Where(m => m.Meal.Prey == r.Followed).TakeLast(6).ToList();
        return last.Count == 0 ? float.NaN : last.Count(m => m.Meal.Good) / (float)last.Count;
    }
}
