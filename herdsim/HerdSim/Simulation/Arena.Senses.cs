using HerdSim.Brains;
using HerdSim.Recipes;

namespace HerdSim.Simulation;

public sealed partial class Arena
{
    /// <summary>Exact facts from sensing that brains only receive in coarse form; scripts and bookkeeping use them.</summary>
    private struct View()
    {
        public bool Threatened, InRefuge, HasGoal;
        public float GoalX, GoalY, GoalDistance;
        public float FleeX, FleeY;
        /// <summary>Slot of the nearest visible prey (for predators) or predator (for prey), -1 if there is none.</summary>
        public int Nearest = -1;
        public float NearestX, NearestY, NearestDistance;

        public void Consider(float dx, float dy, float distance)
        {
            if (HasGoal && distance >= GoalDistance) return;
            (HasGoal, GoalX, GoalY, GoalDistance) = (true, dx, dy, distance);
        }

        public void Notice(int slot, float dx, float dy, float distance)
        {
            if (Nearest >= 0 && distance >= NearestDistance) return;
            (Nearest, NearestX, NearestY, NearestDistance) = (slot, dx, dy, distance);
        }
    }

    private View SensePrey(int i, Span<float> senses, Span<int> found, float[] heard, float[] pace)
    {
        var view = new View();
        var self = _recipe.Prey;
        float x = X[i], y = Y[i];

        int n = Near(ItemX, ItemY, 0, ItemX.Length, x, y, self.Vision, found);
        for (int k = 0; k < n; k++)
        {
            var (dx, dy, distance) = Offset(x, y, ItemX[found[k]], ItemY[found[k]]);
            if (IsBehindRock(i, dx, dy)) continue;
            if (See(senses, HasPoison && !IsFirstKind(found[k]) ? Senses.OtherTarget : Senses.Target, i, dx, dy, distance, self.Vision, _preyFov))
                view.Consider(dx, dy, distance);
        }

        foreach (var (rx, ry) in Refuges)
        {
            var (dx, dy, distance) = Offset(x, y, rx, ry);
            if (distance < _recipe.Hiding.RefugeRadius)
                view.InRefuge = true;
            if (distance < self.Vision)
                See(senses, Senses.Refuge, i, dx, dy, distance, self.Vision, _preyFov);
        }
        senses[Senses.Body] = view.InRefuge ? 1 : 0;

        if (!_handicap.PreyBlindToEachOther)
            SeeNeighbours(i, 0, PredatorStart, self.NeighbourVision, _preyFov, senses, found, self.SeesNeighbourMotion && !_handicap.PreyBlindToMotion ? pace : null);
        if (_recipe.Signals.Enabled && !_handicap.Deaf)
            Hear(i, senses, found, heard);

        float sight = HeadIsDown(i) ? self.Vision * _recipe.Vigilance.HeadDownSight : self.Vision;
        n = sight > 0 ? Near(X, Y, PredatorStart, Alive.Length, x, y, sight, found) : 0;
        for (int k = 0; k < n; k++)
        {
            var (dx, dy, distance) = Offset(x, y, X[found[k]], Y[found[k]]);
            if (IsUnnoticed(found[k], distance, sight) || IsBehindRock(i, dx, dy)) continue;
            if (!See(senses, Senses.Threat, i, dx, dy, distance, self.Vision, _preyFov)) continue;
            view.Threatened = true;
            view.Notice(found[k], dx, dy, distance);
            float weight = 1 / (distance * distance + 1e-3f);
            view.FleeX -= dx * weight;
            view.FleeY -= dy * weight;
        }
        if (self.TracksMotion)
            Track(i, view, self.Vision, seesMovement: true, senses);
        Smell(i, senses);
        return view;
    }

    /// <summary>Slow prey graze head down for whole bouts. Not drawn from the world's random numbers, so nothing else changes with it.</summary>
    private bool HeadIsDown(int prey)
    {
        var vigilance = _recipe.Vigilance;
        if (vigilance.HeadDown <= 0 || Pace[prey] >= HeadUpPace) return false;
        int outOfStep = 7 * prey; // so that prey do not all look up together
        var luck = new Rng(Rng.Seed((long)_seed, prey, (Time + outOfStep) / vigilance.BoutSteps));
        return luck.Unit() < vigilance.HeadDown;
    }

    private bool IsUnnoticed(int predator, float distance, float sight)
    {
        float still = _recipe.Vigilance.StillVisibility;
        return still < 1 && !_handicap.AlwaysNoticed && distance > sight * (still + (1 - still) * Pace[predator]);
    }

    private View SensePredator(int i, Span<float> senses, Span<int> found)
    {
        var view = new View();
        var self = _recipe.Predator;
        float x = X[i], y = Y[i];
        int n = Near(X, Y, 0, PredatorStart, x, y, self.Vision, found);
        for (int k = 0; k < n; k++)
        {
            int j = found[k];
            if (Hidden[j]) continue;
            var (dx, dy, distance) = Offset(x, y, X[j], Y[j]);
            if (IsBehindRock(i, dx, dy)) continue;
            if (!(HasPoisonousPrey ? SeeLook(senses, i, dx, dy, distance, _seenLook[j]) : See(senses, Senses.Target, i, dx, dy, distance, self.Vision, _predatorFov))) continue;
            view.Consider(dx, dy, distance);
            view.Notice(j, dx, dy, distance);
            senses[Senses.Threat + SectorOf(i, dx, dy)]++;
        }
        for (int k = Senses.Threat; k < Senses.Threat + Senses.Sectors; k++)
            senses[k] /= senses[k] + 3; // crowding, saturating towards 1

        if (!_handicap.PredatorsBlindToEachOther)
            SeeNeighbours(i, PredatorStart, Alive.Length, self.NeighbourVision, _predatorFov, senses, found, self.SeesNeighbourMotion ? Pace : null);
        senses[Senses.Body] = Busy[i] > 0 ? 1 : 0;
        if (self.TracksMotion)
            Track(i, view, self.Vision, !_handicap.PredatorsBlindToTargetMotion, senses);
        if (HasPoisonousPrey && view.Nearest >= 0)
            senses[Senses.TargetLook] = 2 * _seenLook[view.Nearest] - 1;
        Smell(i, senses);
        return view;
    }

    /// <summary>Exact direction and movement of the nearest target or threat, which the eye sectors only show roughly.</summary>
    private void Track(int i, View view, float range, bool seesMovement, Span<float> senses)
    {
        int j = view.Nearest;
        if (j < 0) return;
        float distance = view.NearestDistance + 1e-3f, dx = view.NearestX / distance, dy = view.NearestY / distance;
        senses[Senses.Focus] = 1 - distance / range;
        senses[Senses.Focus + 1] = dx * _cos[i] + dy * _sin[i];
        senses[Senses.Focus + 2] = dy * _cos[i] - dx * _sin[i];
        if (!seesMovement) return;
        senses[Senses.Focus + 3] = Pace[j] * (_cos[j] * _cos[i] + _sin[j] * _sin[i]);
        senses[Senses.Focus + 4] = Pace[j] * (_sin[j] * _cos[i] - _cos[j] * _sin[i]);
        senses[Senses.Focus + 5] = -(_cos[j] * dx + _sin[j] * dy);
    }

    /// <summary>With the neighbours' pace given, their average heading counts fast ones more, and each sector shows the fastest.</summary>
    private void SeeNeighbours(int i, int from, int to, float range, float fov, Span<float> senses, Span<int> found, float[]? pace)
    {
        float sin = 0, cos = 0;
        int seen = 0, n = Near(X, Y, from, to, X[i], Y[i], range, found);
        for (int k = 0; k < n; k++)
        {
            int j = found[k];
            if (j == i) continue;
            var (dx, dy, distance) = Offset(X[i], Y[i], X[j], Y[j]);
            if (IsBehindRock(i, dx, dy) || !See(senses, Senses.Neighbour, i, dx, dy, distance, range, fov)) continue;
            float weight = pace?[j] ?? 1;
            sin += weight * (_sin[j] * _cos[i] - _cos[j] * _sin[i]);
            cos += weight * (_cos[j] * _cos[i] + _sin[j] * _sin[i]);
            if (pace != null)
            {
                ref float motion = ref senses[Senses.Motion + SectorOf(i, dx, dy)];
                motion = MathF.Max(motion, weight * (1 - distance / range));
            }
            seen++;
        }
        if (seen == 0) return;
        senses[Senses.NeighbourHeading] = sin / seen;
        senses[Senses.NeighbourHeading + 1] = cos / seen;
    }

    private void Hear(int i, Span<float> senses, Span<int> found, float[] heard)
    {
        float range = _recipe.Signals.Range, loudness = 0, ahead = 0, left = 0;
        int n = Near(X, Y, 0, PredatorStart, X[i], Y[i], range, found);
        for (int k = 0; k < n; k++)
        {
            int j = found[k];
            if (j == i || heard[j] <= 0) continue;
            var (dx, dy, distance) = Offset(X[i], Y[i], X[j], Y[j]);
            float volume = heard[j] * (1 - distance / range), scale = volume / (distance + 1e-3f);
            loudness += volume;
            ahead += scale * (dx * _cos[i] + dy * _sin[i]);
            left += scale * (dy * _cos[i] - dx * _sin[i]);
        }
        if (loudness <= 0) return;
        senses[Senses.Hearing] = MathF.Tanh(loudness);
        senses[Senses.Hearing + 1] = ahead / loudness;
        senses[Senses.Hearing + 2] = left / loudness;
    }

    private void Smell(int i, Span<float> senses)
    {
        if (Scent == null) return;
        const float spread = 0.6f;
        float reach = _recipe.Scent.Reach;
        var (leftSin, leftCos) = MathF.SinCos(Heading[i] + spread);
        var (rightSin, rightCos) = MathF.SinCos(Heading[i] - spread);
        for (int kind = 0; kind < ScentField.Kinds; kind++)
        {
            float left = Scent.At(kind, X[i] + reach * leftCos, Y[i] + reach * leftSin);
            float right = Scent.At(kind, X[i] + reach * rightCos, Y[i] + reach * rightSin);
            float level = left + right;
            senses[Senses.Scent + 2 * kind] = level / (1 + level);
            senses[Senses.Scent + 2 * kind + 1] = (left - right) / (level + 1e-3f);
        }
    }

    private void EmitScent()
    {
        for (int i = 0; i < _recipe.Food.Items; i++)
            Scent!.Emit(ScentField.Food, ItemX[i], ItemY[i], 0.1f);
        for (int i = 0; i < Slots; i++)
            if (Alive[i] && !Hidden[i])
                Scent!.Emit(IsPrey(i) ? ScentField.Prey : ScentField.Predator, X[i], Y[i], 0.1f);
        Scent!.Advance(Time);
    }

    /// <summary>What others perceive of a changing value: the value itself, or how it was a while ago if they are handicapped.</summary>
    private float[] Perceived(float[] current, bool delayed, ref float[][]? history)
    {
        if (!delayed) return current;
        history ??= [.. Enumerable.Range(0, Delay).Select(_ => new float[current.Length])];
        var old = history[Time % Delay];
        history[Time % Delay] = (float[])current.Clone();
        return old;
    }

    private (float Dx, float Dy, float Distance) Offset(float x, float y, float toX, float toY)
    {
        float dx = Wrap(toX - x), dy = Wrap(toY - y);
        return (dx, dy, MathF.Sqrt(dx * dx + dy * dy));
    }

    private int SectorOf(int i, float dx, float dy) => Senses.Sector(dx * _cos[i] + dy * _sin[i], dy * _cos[i] - dx * _sin[i]);

    /// <summary>Marks something in the eye sector facing it. Returns false if it is outside the field of view.</summary>
    private bool See(Span<float> senses, int eye, int i, float dx, float dy, float distance, float range, float fov)
    {
        float ahead = dx * _cos[i] + dy * _sin[i], left = dy * _cos[i] - dx * _sin[i];
        if (ahead < fov * distance) return false;
        ref float sector = ref senses[eye + Senses.Sector(ahead, left)];
        sector = MathF.Max(sector, 1 - distance / range);
        return true;
    }

    /// <summary>Hand-written strategies: predators chase the nearest prey, prey flee from predators and otherwise look for food.</summary>
    private void FollowScript(int i, bool prey, View view, SpeciesRecipe species, Span<float> actions)
    {
        float speed, x, y;
        if (prey && view.Threatened)
            (speed, x, y) = (1, view.FleeX, view.FleeY);
        else if (view.HasGoal)
            (speed, x, y) = (prey ? species.ScriptedPace : 1, view.GoalX, view.GoalY);
        else
        {
            float drift = _rng.Range(-0.15f, 0.15f);
            (speed, x, y) = (species.ScriptedPace, _cos[i] - _sin[i] * drift, _sin[i] + _cos[i] * drift);
        }
        float turn = MathF.Atan2(y * _cos[i] - x * _sin[i], x * _cos[i] + y * _sin[i]);
        actions.Clear();
        actions[Actions.Turn] = Math.Clamp(turn / species.MaxTurn, -1, 1);
        actions[Actions.Throttle] = 2 * speed - 1;
    }
}
