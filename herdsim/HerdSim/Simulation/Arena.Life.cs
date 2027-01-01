using HerdSim.Brains;
using HerdSim.Recipes;

namespace HerdSim.Simulation;

public sealed partial class Arena
{
    private const int PoolSize = 32;

    private readonly (float X, float Y)[] _patches;
    /// <summary>Genomes of recent parents, used for newcomers when a species is about to die out.</summary>
    private readonly List<float[]> _preyPool = [], _predatorPool = [];

    private void PlaceItem(int item)
    {
        var (x, y) = GrowSomewhere();
        for (int tries = 0; tries < Tries && IsInRock(x, y); tries++)
            (x, y) = GrowSomewhere();
        (ItemX[item], ItemY[item]) = OutOfRock(x, y);
    }

    private (float X, float Y) GrowSomewhere()
    {
        if (_patches.Length == 0)
            return (RandomPlace(), RandomPlace());
        var (cx, cy) = _patches[_rng.Below(_patches.Length)];
        float radius = _recipe.Food.PatchRadius * MathF.Sqrt(_rng.Unit());
        var (sin, cos) = MathF.SinCos(_rng.Unit() * MathF.Tau);
        return (Fit(cx + radius * cos), Fit(cy + radius * sin));
    }

    private void Eat()
    {
        if (ItemX.Length == 0) return;
        Span<int> found = stackalloc int[_foundCapacity];
        for (int i = 0; i < PreySlots; i++)
        {
            if (!Alive[i] || Hidden[i]) continue;
            int n = Near(ItemX, ItemY, 0, ItemX.Length, X[i], Y[i], _recipe.Food.EatRadius, found);
            if (n == 0) continue;
            Taste(i, found[0]);
            PlaceItem(found[0]);
        }
    }

    /// <summary>Evolved prey burn what they ate, and eat again while they graze.</summary>
    private void GetHungry()
    {
        var rules = _recipe.Hunger;
        for (int i = 0; i < PreySlots; i++)
        {
            if (!Alive[i] || Genomes[i] is null) continue;
            Fed[i] -= (1 + rules.Activity * Pace[i] * Pace[i]) / rules.PreyLasts;
            if (Pace[i] < HeadUpPace && !Hidden[i])
                Fed[i] = MathF.Min(1, Fed[i] + FreshGrass(Pace[i]) / rules.PreyMeal);
            if (Fed[i] > 0) continue;
            Leave(i);
            Tally[Count.Starved]++;
        }
    }

    private void Hunt()
    {
        int predators = Slots - PredatorStart;
        if (predators == 0) return;
        Span<int> found = stackalloc int[_foundCapacity];
        int first = _rng.Below(predators); // a different predator strikes first each step
        for (int k = 0; k < predators; k++)
        {
            int i = PredatorStart + (first + k) % predators;
            if (!Alive[i]) continue;
            if (Busy[i] > 0)
            {
                Busy[i]--;
                continue;
            }
            int victim = FindVictim(i, found, out int crowd);
            if (victim < 0) continue;
            Tally[Count.Attacks]++;
            bool hit = _rng.Chance(SuccessChance(victim, crowd, found)), deadly = hit && Bite(i, victim);
            LatestAttacks.Add(new Attack(i, victim, X[victim], Y[victim], deadly ? Outcome.Kill : hit ? Outcome.Wound : Outcome.Miss));
            if (deadly)
            {
                Kill(i, victim, found);
                Busy[i] = _recipe.Attack.HandlingSteps;
            }
            else
            {
                Busy[i] = _recipe.Attack.FailedAttackSteps;
            }
        }
    }

    /// <summary>Wounds a prey. Returns true if it cannot survive.</summary>
    private bool Bite(int predator, int victim)
    {
        TastePrey(predator, victim);
        Health[victim] -= 1f / _recipe.Attack.Bites;
        return Health[victim] < 1e-4f; // thirds do not add up to exactly one
    }

    private int FindVictim(int predator, Span<int> found, out int crowd)
    {
        var attack = _recipe.Attack;
        float reach = Math.Max(attack.KillRadius, attack.ConfusionRadius), best = attack.KillRadius;
        int victim = -1, n = Near(X, Y, 0, PredatorStart, X[predator], Y[predator], reach, found);
        crowd = 0;
        for (int k = 0; k < n; k++)
        {
            int j = found[k];
            if (Hidden[j]) continue;
            float distance = Offset(X[predator], Y[predator], X[j], Y[j]).Distance;
            if (distance < attack.ConfusionRadius) crowd++;
            if (distance < best) (best, victim) = (distance, j);
        }
        crowd = Math.Max(1, crowd);
        return victim;
    }

    private float SuccessChance(int victim, int crowd, Span<int> found)
    {
        var attack = _recipe.Attack;
        float chance = attack.Confusion > 0 ? MathF.Pow(crowd, -attack.Confusion) : 1;
        if (attack.Cooperation == Cooperation.None)
            return chance;
        var (attackers, spread) = Surround(X[victim], Y[victim], attack.AssistRadius, found);
        return attack.Cooperation == Cooperation.Helpers
            ? attackers >= attack.HelpersNeeded ? chance : chance * attack.SoloSuccess
            : chance * (attack.SoloSuccess + (1 - attack.SoloSuccess) * spread);
    }

    /// <summary>Counts predators around a point and how evenly their directions spread: 0 = one side, 1 = all around.</summary>
    private (int Predators, float Spread) Surround(float x, float y, float radius, Span<int> found)
    {
        float sx = 0, sy = 0;
        int n = Near(X, Y, PredatorStart, Alive.Length, x, y, radius, found);
        for (int k = 0; k < n; k++)
        {
            var (dx, dy, distance) = Offset(x, y, X[found[k]], Y[found[k]]);
            sx += dx / (distance + 1e-4f);
            sy += dy / (distance + 1e-4f);
        }
        return (n, n < 2 ? 0 : 1 - MathF.Sqrt(sx * sx + sy * sy) / n);
    }

    private void Kill(int predator, int victim, Span<int> found)
    {
        var attack = _recipe.Attack;
        float x = X[victim], y = Y[victim];
        Tally[Count.Kills]++;
        if (IsPoisonous(victim)) Tally[Count.PoisonousKills]++;

        if (Surround(x, y, attack.AssistRadius, found).Predators > 1)
            Tally[Count.SharedHunts]++;
        var (around, spread) = Surround(x, y, SurroundRadius, found);
        if (around > 1)
        {
            Tally[Count.Encirclement] += spread;
            Tally[Count.EncirclementSamples]++;
        }

        float energy = IsPoisonous(victim) ? 0 : _continuous ? _recipe.Ecology.KillEnergy : 1;
        int sharing = attack.ShareRadius > 0 ? Near(X, Y, PredatorStart, Alive.Length, x, y, attack.ShareRadius, found) : 0;
        if (sharing == 0)
            Gain(predator, energy);
        for (int k = 0; k < sharing; k++)
            Gain(found[k], energy / sharing);
        Leave(victim);
    }

    private void LiveAndBreed()
    {
        var rules = _recipe.Ecology;
        for (int i = 0; i < Slots; i++)
        {
            if (!Alive[i]) continue;
            Energy[i] -= IsPrey(i) ? rules.PreyUpkeep : rules.PredatorUpkeep;
            if (Energy[i] <= 0 || ++Age[i] > rules.MaxAge)
            {
                Leave(i);
                Tally[Count.Starved]++;
            }
            else if (Energy[i] >= rules.BirthEnergy)
            {
                GiveBirth(i);
            }
        }
        while (PreyAlive < rules.MinPrey)
            Invite(prey: true);
        while (PredatorsAlive < rules.MinPredators)
            Invite(prey: false);
    }

    private void GiveBirth(int parent)
    {
        bool prey = IsPrey(parent);
        int slot = FreeSlot(prey);
        if (slot < 0)
        {
            Energy[parent] = _recipe.Ecology.BirthEnergy; // no room: wait
            return;
        }
        Energy[parent] /= 2;
        var genome = Genomes[parent]!;
        Remember(prey, genome);
        float radius = _recipe.Ecology.BirthRadius;
        Enter(slot, Mutant(genome), Fit(X[parent] + _rng.Range(-radius, radius)), Fit(Y[parent] + _rng.Range(-radius, radius)), Energy[parent]);
        Tally[prey ? Count.PreyBorn : Count.PredatorsBorn]++;
    }

    private void Invite(bool prey)
    {
        var pool = prey ? _preyPool : _predatorPool;
        var genome = pool.Count > 0
            ? Mutant(pool[_rng.Below(pool.Count)])
            : (prey ? _cast.PreyBrain : _cast.PredatorBrain).Random(ref _rng);
        Enter(FreeSlot(prey), genome, RandomPlace(), RandomPlace(), _recipe.Ecology.StartEnergy);
        Tally[Count.Newcomers]++;
    }

    /// <summary>Adds a genome from elsewhere to those that newcomers are drawn from.</summary>
    public void Remember(bool prey, float[] genome)
    {
        var pool = prey ? _preyPool : _predatorPool;
        if (pool.Count < PoolSize) pool.Add(genome);
        else pool[_rng.Below(PoolSize)] = genome;
    }

    private float[] Mutant(float[] genome)
    {
        var child = (float[])genome.Clone();
        Brain.Mutate(child, _recipe.Evolution, ref _rng);
        return child;
    }

    private int FreeSlot(bool prey)
    {
        var (from, to) = prey ? (0, PreySlots) : (PredatorStart, Slots);
        for (int i = from; i < to; i++)
            if (!Alive[i])
                return i;
        return -1;
    }
}
