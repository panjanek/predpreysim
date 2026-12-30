namespace HerdSim.Simulation;

public sealed partial class Arena
{
    private const int MeasureEvery = 25;
    private const float NeighbourhoodRadius = 30, PackRadius = 60, SurroundRadius = 80;
    /// <summary>Prey closer than this belong to the same herd.</summary>
    private const float HerdLink = 20;
    /// <summary>A prey can take a hint from a neighbour this close.</summary>
    private const float WarningRadius = 40;

    private void CountBehaviour(bool threatened, float loudness, float call, bool hiding)
    {
        Tally[threatened ? Count.Threatened : Count.Calm]++;
        Tally[threatened ? Count.SignalsThreatened : Count.SignalsCalm] += loudness;
        Tally[threatened ? Count.CallsThreatened : Count.CallsCalm] += call;
        if (hiding) Tally[threatened ? Count.HidingThreatened : Count.HidingCalm]++;
    }

    /// <summary>
    /// How fast prey are about to run, depending on what they know: they see a predator, only a neighbour nearby sees one,
    /// or neither.
    /// </summary>
    private void CountPreyPace(Span<int> found)
    {
        for (int i = 0; i < PreySlots; i++)
        {
            if (!Alive[i]) continue;
            var (sum, steps) = (Count.PaceThreatened, Count.Threatened);
            if (!_seesPredator[i])
            {
                bool warned = false;
                int n = Near(X, Y, 0, PredatorStart, X[i], Y[i], WarningRadius, found);
                for (int k = 0; k < n; k++)
                    warned |= _seesPredator[found[k]];
                (sum, steps) = warned ? (Count.PaceWarned, Count.Warned) : (Count.PaceUnaware, Count.Unaware);
                Tally[steps]++;
            }
            Tally[sum] += _nextPace[i];
            if (!IsPoisonous(i) || !_seesPredator[i]) continue;
            Tally[Count.PacePoisonousThreatened] += _nextPace[i];
            Tally[Count.PoisonousThreatened]++;
        }
    }

    /// <summary>How fast predators approach a target far away, at medium range and close by, measured by how far prey can see.</summary>
    private void CountHuntPace(float distance, float throttle)
    {
        float share = distance / _recipe.Prey.Vision;
        var (sum, steps) = share > 1 ? (Count.HuntPaceFar, Count.HuntFar)
            : share > 0.5f ? (Count.HuntPaceMiddle, Count.HuntMiddle)
            : (Count.HuntPaceClose, Count.HuntClose);
        Tally[sum] += throttle;
        Tally[steps]++;
    }

    private void Measure()
    {
        MeasurePrey();
        if (Rocks.Count > 0) MeasureCover();
        if (PredatorsAlive < 2) return;
        double neighbours = 0;
        Span<int> found = stackalloc int[_foundCapacity];
        for (int i = PredatorStart; i < Slots; i++)
            if (Alive[i])
                neighbours += Near(X, Y, PredatorStart, Alive.Length, X[i], Y[i], PackRadius, found) - 1;
        Tally[Count.PredatorDensity] += neighbours / PredatorsAlive / Expected(PredatorsAlive, PackRadius);
        Tally[Count.PredatorSamples]++;
    }

    private void MeasurePrey()
    {
        const int fewest = 5; // too few prey say nothing about herding
        if (PreyAlive < fewest) return;
        double neighbours = 0, spacing = 0, alignment = 0;
        Span<int> found = stackalloc int[_foundCapacity];
        for (int i = 0; i < PreySlots; i++)
        {
            if (!Alive[i]) continue;
            neighbours += Near(X, Y, 0, PredatorStart, X[i], Y[i], NeighbourhoodRadius, found) - 1;
            float nearest = float.MaxValue;
            int closest = -1;
            for (int j = 0; j < PreySlots; j++)
            {
                if (j == i || !Alive[j]) continue;
                float dx = Wrap(X[j] - X[i]), dy = Wrap(Y[j] - Y[i]), squared = dx * dx + dy * dy;
                if (squared < nearest) (nearest, closest) = (squared, j);
            }
            spacing += Math.Sqrt(nearest);
            alignment += Math.Cos(Heading[closest] - Heading[i]);
        }
        double randomSpacing = 0.5 * _size / Math.Sqrt(PreyAlive - 1);
        Tally[Count.PreyDensity] += neighbours / PreyAlive / Expected(PreyAlive, NeighbourhoodRadius);
        Tally[Count.PreySpacing] += spacing / PreyAlive / randomSpacing;
        Tally[Count.PreyAlignment] += alignment / PreyAlive;
        Tally[Count.HerdSize] += TypicalHerdSize(found);
        Tally[Count.PreySamples]++;
    }

    /// <summary>Neighbours within the radius if creatures were placed at random.</summary>
    private double Expected(int alive, float radius) => (alive - 1) * Math.PI * radius * radius / (_size * _size);

    /// <summary>Average, over prey, of the size of the herd each one is in.</summary>
    private double TypicalHerdSize(Span<int> found)
    {
        Span<bool> visited = stackalloc bool[PreySlots];
        Span<int> queue = stackalloc int[PreySlots];
        visited.Clear();
        double sum = 0;
        for (int start = 0; start < PreySlots; start++)
        {
            if (!Alive[start] || visited[start]) continue;
            int size = 0, head = 0;
            queue[size++] = start;
            visited[start] = true;
            while (head < size)
            {
                int i = queue[head++];
                int n = Near(X, Y, 0, PredatorStart, X[i], Y[i], HerdLink, found);
                for (int k = 0; k < n; k++)
                {
                    if (visited[found[k]]) continue;
                    visited[found[k]] = true;
                    queue[size++] = found[k];
                }
            }
            sum += (double)size * size;
        }
        return sum / PreyAlive;
    }
}
