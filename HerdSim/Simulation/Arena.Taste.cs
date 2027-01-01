using HerdSim.Brains;

namespace HerdSim.Simulation;

/// <summary>Good and poisonous food, and what prey learn from it.</summary>
public sealed partial class Arena
{
    /// <summary>Share of a taste that is left after each step.</summary>
    private const float TasteFades = 0.9f;

    private readonly bool _firstKindStartsGood;
    /// <summary>Fading taste of the last item of the first and of the second kind.</summary>
    private readonly float[] _taste, _otherTaste;
    /// <summary>How good the last bite was, until the brain has taken note of it.</summary>
    private readonly float[] _reward;
    /// <summary>What each creature learned during its life. Empty for those that cannot learn.</summary>
    private readonly float[][] _experience;

    private bool HasPoison => _recipe.Food.Poison > 0;

    private bool IsFirstKind(int item) => item < _recipe.Food.Items / 2;

    /// <summary>Whether an item is worth eating right now.</summary>
    public bool IsGood(int item)
    {
        if (!HasPoison) return true;
        int swaps = _recipe.Food.Swaps, stretch = Math.Max(1, _recipe.World.Steps / (swaps + 1));
        bool swapped = Math.Min(swaps, Time / stretch) % 2 == 1;
        return IsFirstKind(item) == (_firstKindStartsGood != swapped);
    }

    private void Taste(int prey, int item)
    {
        bool good = IsGood(item);
        Earn(prey, good ? _recipe.Food.ItemEnergy : -_recipe.Food.Poison);
        if (!HasPoison) return;
        LatestMeals.Add(new Meal(prey, good));
        _reward[prey] = good ? 1 : -1;
        (IsFirstKind(item) ? _taste : _otherTaste)[prey] = _reward[prey];
        Tally[good ? Count.GoodEaten : Count.PoisonEaten]++;
        Tally.CountMeal((float)Time / _recipe.World.Steps, good);
    }

    private void SenseTaste(int prey, Span<float> senses)
    {
        _taste[prey] *= TasteFades;
        _otherTaste[prey] *= TasteFades;
        (senses[Senses.Taste], senses[Senses.OtherTaste]) = (_taste[prey], _otherTaste[prey]);
    }

    private void Think(int i, bool prey, float[] genome, ReadOnlySpan<float> senses, Span<float> actions)
    {
        var brain = prey ? _cast.PreyBrain : _cast.PredatorBrain;
        var experience = _experience[i];
        if (experience.Length == 0)
        {
            brain.Think(genome, senses, actions);
            return;
        }
        if (prey ? _handicap.PreyNaive : _handicap.PredatorsNaive)
            Array.Clear(experience);
        brain.ThinkAndLearn(genome, senses, actions, experience, _reward[i]);
        _reward[i] = 0;
    }
}
