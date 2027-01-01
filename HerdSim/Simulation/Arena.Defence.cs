using HerdSim.Recipes;

namespace HerdSim.Simulation;

/// <summary>Poisonous prey, how prey look to predators, and what predators learn from biting them.</summary>
public sealed partial class Arena
{
    /// <summary>
    /// How predators see each prey, from 0 to 1. In half of the worlds that is the opposite of how prey were born, and handicaps can
    /// disguise prey.
    /// </summary>
    private readonly float[] _seenLook;
    private int _poisonousAlive;

    /// <summary>The look each prey was born with, from 0 to 1.</summary>
    public float[] Look { get; }

    private bool HasPoisonousPrey => _recipe.Defence.Poisonous > 0;

    /// <summary>Whether a predator that bites this creature regrets it.</summary>
    public bool IsPoisonous(int slot) => slot < _recipe.Defence.Poisonous;

    private void GiveLooks()
    {
        if (!HasPoisonousPrey) return;
        int poisonous = _recipe.Defence.Poisonous, harmless = PreySlots - poisonous;
        for (int i = 0; i < PreySlots; i++)
            Look[i] = _recipe.Defence.LooksEvolve is var who && (who == Looks.Both || who == (IsPoisonous(i) ? Looks.Poisonous : Looks.Harmless)) && Genomes[i] is { } genome ? Brains.BodyBrain.Look(genome) : IsPoisonous(i) ? 1 : 0;
        Look.CopyTo(_seenLook, 0);
        if (_handicap.PoisonousLookHarmless)
            for (int i = 0; i < poisonous; i++)
                _seenLook[i] = Look[poisonous + i % harmless];
        if (_handicap.HarmlessLookOpposite)
            _seenLook.AsSpan(poisonous, harmless).Fill(Look.Take(poisonous).Average() >= 0.5f ? 0 : 1);
        if (_recipe.Defence.LooksRedrawn && new Rng(Rng.Seed((long)_seed, 4712)).Chance(0.5f))
            for (int i = 0; i < PreySlots; i++)
                _seenLook[i] = 1 - _seenLook[i];
    }

    /// <summary>
    /// Where looks evolve, scripted prey do not count: predators train against them while prey train elsewhere, and their fixed looks
    /// would hide what evolution does.
    /// </summary>
    private void CountLooks()
    {
        for (int i = 0; HasPoisonousPrey && i < PreySlots; i++)
        {
            if (_recipe.Defence.LooksEvolve != Looks.None && Genomes[i] is null) continue;
            Tally[IsPoisonous(i) ? Count.LookPoisonous : Count.LookHarmless] += Look[i];
            Tally[IsPoisonous(i) ? Count.PoisonousLooks : Count.HarmlessLooks]++;
        }
    }

    /// <summary>Whoever bites a poisonous prey pays for it, and remembers how the prey looked.</summary>
    private void TastePrey(int predator, int victim)
    {
        if (!HasPoisonousPrey) return;
        bool good = !IsPoisonous(victim);
        if (!good) Gain(predator, -_recipe.Defence.Cost);
        _reward[predator] = good ? 1 : -1;
        (_taste[predator], _otherTaste[predator]) = (_reward[predator] * (1 - _seenLook[victim]), _reward[predator] * _seenLook[victim]);
        Tally[good ? Count.HarmlessBites : Count.PoisonousBites]++;
        if (IsHealthy(victim))
            CountChoice(good);
    }

    private bool IsHealthy(int prey) => Alive[prey] && Health[prey] >= 1;

    /// <summary>
    /// Only first bites show a choice by looks: whoever has tasted a prey may well bite the harmless ones again. They are compared with
    /// the prey that nobody has bitten lately.
    /// </summary>
    private void CountChoice(bool harmless)
    {
        int healthy = 0, healthyPoisonous = 0;
        for (int i = 0; i < PreySlots; i++)
        {
            if (!IsHealthy(i)) continue;
            healthy++;
            if (IsPoisonous(i)) healthyPoisonous++;
        }
        Tally.CountChoice((float)Time / _recipe.World.Steps, harmless, byChance: 1 - (float)healthyPoisonous / healthy);
    }

    /// <summary>Predators have one eye for each extreme; a look in between shows weakly in both.</summary>
    private bool SeeLook(Span<float> senses, int i, float dx, float dy, float distance, float look)
    {
        float ahead = dx * _cos[i] + dy * _sin[i], left = dy * _cos[i] - dx * _sin[i];
        if (ahead < _predatorFov * distance) return false;
        int sector = Brains.Senses.Sector(ahead, left);
        float closeness = 1 - distance / _recipe.Predator.Vision;
        ref float one = ref senses[Brains.Senses.Target + sector], other = ref senses[Brains.Senses.OtherTarget + sector];
        one = MathF.Max(one, closeness * (1 - look));
        other = MathF.Max(other, closeness * look);
        return true;
    }
}
