using HerdSim.Evolution;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Films;

/// <summary>A creature and a moment worth watching.</summary>
public sealed record Find(double Score, int World, string Creature, int Step, string Note);

/// <summary>Something to look for. It judges one world at a time.</summary>
/// <param name="Possible">Whether the behaviour can occur under these rules.</param>
public sealed record Quarry(string Name, string Description, Func<Recipe, bool> Possible, Func<Recording, IEnumerable<Find>> Judge);

/// <summary>Searches many worlds of a run for the clearest examples of a behaviour. They show what it looks like, not how common it is.</summary>
public static class Scout
{
    public static readonly Quarry[] Quarries =
    [
        new("herding", "a prey that spends its life among others", _ => true, Herding),
        new("bolting", "a calm group runs from a predator that most of them have not seen", r => r.Prey.SeesNeighbourMotion, Bolting),
        new("hiding", "a prey that keeps hiding when others call, without having seen the predator", r => r.Signals.Enabled && r.Hiding.Mode != HidingMode.None, Hiding),
        new("stalking", "a predator creeps up slowly, then dashes and kills", r => r.Vigilance.StillVisibility < 1, Stalking),
        new("packs", "several predators close in on one prey from different sides", r => r.Predator.Count > 1, Packs),
        new("learning", "a prey that finds out which food is poisonous", r => r.Food.Poison > 0, Learning),
        new("tasting", "a predator that gives up biting poisonous prey", r => r.Defence.Poisonous > 0, Tasting),
    ];

    /// <summary>The best finds, at most one of each world.</summary>
    public static List<Find> Search(Recipe recipe, Genomes genomes, Quarry quarry, int worlds, int best, ParallelOptions parallel)
    {
        var finds = new Find?[worlds];
        Parallel.For(0, worlds, parallel, i => finds[i] = quarry.Judge(new Recording(recipe, genomes, i + 1)).MaxBy(f => f.Score));
        return [.. finds.OfType<Find>().OrderByDescending(f => f.Score).Take(best)];
    }

    private static IEnumerable<Find> Herding(Recording r)
    {
        int last = r.Steps - 1;
        foreach (int i in r.Prey(last))
        {
            var company = Enumerable.Range(0, last / 10 + 1).Select(k => 10 * k).Where(t => t >= last / 4).Select(t => r.Company(t, i)).ToList();
            int attacks = r.Attacks.Count(a => r.Distance(a.Step, i, a.Attack.Predator) < 40);
            yield return new Find(company.Average() + 0.05 * attacks, r.World, r.Name(i), last / 2, $"{company.Average():0.0} neighbours on average, at most {company.Max()}; {attacks} attacks nearby");
        }
    }

    private static IEnumerable<Find> Bolting(Recording r)
    {
        const int before = 24, wave = 40, flight = 40;
        const float far = 20;
        for (int t = before; t < r.Steps - wave - flight; t += 4)
            foreach (int hero in r.Prey(t))
            {
                if (!r[^1].Alive[hero] || r.Company(t, hero, 50) < 5) continue;
                int calm = 0, seeing = 0, lost = 0;
                bool heroBlind = false;
                var ways = new List<float>(); // of those who run before they have seen anything
                foreach (int i in r.Prey(t).Where(i => i == hero || r.Distance(t, hero, i) < 50))
                {
                    if (Enumerable.Range(t - before, before + 1).Any(s => r[s].Pace[i] > 0.55f)) continue;
                    calm++;
                    int start = Enumerable.Range(t + 1, wave).FirstOrDefault(s => r[s].Alive[i] && r[s].Pace[i] > 0.7f);
                    if (!r[t + wave + flight - 1].Alive[i]) lost++;
                    else if (start > 0)
                    {
                        float way = MathF.Sqrt(MathF.Pow(r.Wrap(r[start + flight - 1].X[i] - r[start].X[i]), 2) + MathF.Pow(r.Wrap(r[start + flight - 1].Y[i] - r[start].Y[i]), 2));
                        if (Enumerable.Range(t - before, start + 1 - t + before).Any(s => r[s].SeesPredator[i])) seeing++;
                        else if (way > far)
                        {
                            ways.Add(way);
                            heroBlind |= i == hero;
                        }
                    }
                }
                if (ways.Count < 3 || seeing < 1 || !heroBlind) continue;
                yield return new Find(ways.Count + 3.0 * (ways.Count + seeing) / calm + ways.Average() / 15 - 0.3 * seeing - lost, r.World, r.Name(hero), t,
                    $"of {calm} calm prey {seeing} see a predator and run; {ways.Count} run before they have seen it, {ways.Average():0} units far; {lost} caught");
            }
    }

    private static IEnumerable<Find> Hiding(Recording r)
    {
        foreach (int i in r.Prey(r.Steps - 1))
        {
            var moments = new List<(int Step, float Danger)>();
            for (int t = 40; t < r.Steps - 60; t++)
            {
                if (!r[t].Hidden[i] || r[t - 1].Hidden[i]) continue;
                bool grazed = !Enumerable.Range(t - 40, 25).Any(s => r[s].Hidden[i]), unseen = !Enumerable.Range(t - 40, 41).Any(s => r[s].SeesPredator[i]);
                bool warned = Enumerable.Range(t - 20, 20).Any(s => r.Prey(s).Any(j => j != i && r[s].Loudness[j] > 0.3f && r.Distance(s, i, j) < r.Recipe.Signals.Range));
                if (grazed && unseen && warned) moments.Add((t, Enumerable.Range(t, 60).Min(s => r.Nearest(s, i, r.Predators(s)))));
            }
            if (moments.Count == 0) continue;
            var (step, danger) = moments.MinBy(m => m.Danger);
            yield return new Find(Math.Min(moments.Count, 10) - danger / 15, r.World, r.Name(i), step, $"hides {moments.Count} times after a call alone; here the predator then comes within {danger:0} units");
        }
    }

    /// <summary>Waiting does not count: the predator itself must move, slowly and towards its victim.</summary>
    private static IEnumerable<Find> Stalking(Recording r)
    {
        foreach (var (t, kill) in r.Attacks.Where(a => a.Attack.Outcome == Outcome.Kill))
        {
            int p = kill.Predator, dash = 0, creep = 0, noticed = 0;
            float way = 0;
            while (t - dash > 0 && r[t - dash].Pace[p] > 0.6f) dash++;
            int leap = t - dash;
            for (; creep < 260 && leap - creep > 0 && r[leap - creep].Pace[p] < 0.5f; creep++) way += r[leap - creep].Pace[p] * r.Recipe.Predator.Speed;
            while (noticed < t && r[t - noticed].SeesPredator[kill.Prey]) noticed++;
            float start = r.Distance(leap - creep, p, kill.Prey), end = r.Distance(leap, p, kill.Prey);
            if (dash < 8 || creep < 50 || way < 30 || start < end + 25) continue;
            yield return new Find(Math.Min(way, 80) / 10 + Math.Min(start - end, 80) / 10 + Math.Min(dash, 35) / 10.0 - Math.Max(0, noticed - dash) / 5.0, r.World, r.Name(p), t,
                $"creeps for {creep} steps from {start:0} to {end:0} units, dashes for {dash}; the prey notices it {noticed} steps before the end");
        }
    }

    private static IEnumerable<Find> Packs(Recording r)
    {
        var kills = r.Attacks.Where(a => a.Attack.Outcome == Outcome.Kill).ToList();
        foreach (var (t, kill) in kills)
        {
            int before = Math.Max(0, t - 15);
            var m = r[before];
            var around = r.Predators(before).Where(p => r.Distance(before, kill.Prey, p) < 70).Select(p => MathF.Atan2(r.Wrap(m.Y[p] - m.Y[kill.Prey]), r.Wrap(m.X[p] - m.X[kill.Prey]))).ToList();
            if (around.Count < 2) continue;
            double spread = 1 - Math.Sqrt(Math.Pow(around.Sum(MathF.Cos), 2) + Math.Pow(around.Sum(MathF.Sin), 2)) / around.Count;
            int more = kills.Count(k => Math.Abs(k.Step - t) < 500);
            yield return new Find(around.Count * spread + 0.5 * more, r.World, r.Name(kill.Predator), t, $"{around.Count} predators near the prey, {(spread > 0.6 ? "on all sides" : spread > 0.25 ? "from different sides" : "from one side")}; {more} kills within 500 steps");
        }
    }

    private static IEnumerable<Find> Learning(Recording r)
    {
        int lives = r.Recipe.Food.Swaps + 1, length = r.Recipe.World.Steps / lives;
        foreach (int i in r.Prey(r.Steps - 1))
        {
            double score = 0;
            var story = new List<string>();
            foreach (var life in Enumerable.Range(0, lives))
            {
                var meals = r.Meals.Where(m => m.Meal.Prey == i && Math.Min(lives - 1, m.Step / length) == life).Select(m => m.Meal.Good).ToList();
                var later = meals.Skip(4).ToList();
                // It should first make mistakes and then none.
                score += later.Count == 0 ? -5 : 6.0 * later.Count(g => g) / later.Count + 0.05 * later.Count + 0.5 * meals.Take(4).Count(g => !g);
                story.Add(string.Concat(meals.Select(g => g ? '+' : '-')));
            }
            yield return new Find(score, r.World, r.Name(i), 0, $"bites, + = good, - = poisonous: {string.Join(" swap ", story)}");
        }
    }

    private static IEnumerable<Find> Tasting(Recording r)
    {
        foreach (int p in Enumerable.Range(r.PredatorStart, r.Slots - r.PredatorStart))
        {
            bool Poisonous((int Step, Attack Attack) a) => a.Attack.Prey < r.Recipe.Defence.Poisonous;
            var bites = r.Attacks.Where(a => a.Attack.Predator == p && a.Attack.Outcome != Outcome.Miss).ToList();
            if (bites.Count(Poisonous) is 0 or > 5) continue;
            int last = bites.Last(Poisonous).Step;
            yield return new Find(bites.Count(b => b.Step > last) - last / 200.0, r.World, r.Name(p), last, $"bites, + = harmless, - = poisonous: {string.Concat(bites.Select(b => Poisonous(b) ? '-' : '+'))}");
        }
    }
}
