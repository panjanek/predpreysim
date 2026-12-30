using System.Runtime.Intrinsics;
using HerdSim.Brains;
using HerdSim.Recipes;

namespace HerdSim.Simulation;

/// <summary>Rocks: what cannot be seen, walked or grown through.</summary>
public sealed partial class Arena
{
    /// <summary>Room left between two rocks, and between rocks and walls, so that creatures can always pass.</summary>
    public const float Gangway = 12;
    /// <summary>Creatures and food keep at least this far from the surface of a rock.</summary>
    private const float RockSkin = 1;
    /// <summary>Prey this close to the surface of a rock count as being beside it.</summary>
    private const float BesideRock = 8;
    private const int Tries = 50;

    /// <summary>Centres of the rocks, filled up with NaN to a multiple of 8.</summary>
    private readonly float[] _rockX, _rockY;

    public IReadOnlyList<(float X, float Y)> Rocks { get; }

    /// <summary>Rocks have random numbers of their own, so a world without them stays the same.</summary>
    private List<(float X, float Y)> ScatterRocks()
    {
        var rules = _recipe.Rocks;
        var rocks = new List<(float X, float Y)>();
        var rng = new Rng(Rng.Seed((long)_seed, 9001));
        float margin = _recipe.World.Edges == Edges.Walls ? rules.Radius + Gangway : 0, apart = 2 * rules.Radius + Gangway;
        for (int tries = 0; rocks.Count < rules.Count && tries < 10_000; tries++)
        {
            float x = rng.Range(margin, _size - margin), y = rng.Range(margin, _size - margin);
            if (rocks.All(rock => Offset(x, y, rock.X, rock.Y).Distance > apart))
                rocks.Add((x, y));
        }
        return rocks;
    }

    private bool IsInRock(float x, float y)
    {
        foreach (var (rockX, rockY) in Rocks)
            if (Offset(x, y, rockX, rockY).Distance < _recipe.Rocks.Radius + RockSkin)
                return true;
        return false;
    }

    /// <summary>The nearest free place to this one. Rocks are too far apart to push anything into the next one.</summary>
    private (float X, float Y) OutOfRock(float x, float y)
    {
        float nearest = _recipe.Rocks.Radius + RockSkin;
        for (int k = 0; k < Rocks.Count; k++)
        {
            float dx = Wrap(x - _rockX[k]), dy = Wrap(y - _rockY[k]), squared = dx * dx + dy * dy;
            if (squared >= nearest * nearest) continue;
            float distance = MathF.Sqrt(squared);
            return distance < 1e-3f ? (Fit(_rockX[k] + nearest), y) : (Fit(_rockX[k] + dx * nearest / distance), Fit(_rockY[k] + dy * nearest / distance));
        }
        return (x, y);
    }

    /// <summary>Whether a rock hides what lies at this offset from a creature.</summary>
    private bool IsBehindRock(int i, float dx, float dy)
    {
        if (_rockX.Length == 0 || _handicap.GlassRocks) return false;
        float radius = _recipe.Rocks.Radius;
        var size = Vector256.Create(_size);
        var half = Vector256.Create(_half);
        var limit = Vector256.Create(radius * radius);
        var (toX, toY) = (Vector256.Create(dx), Vector256.Create(dy));
        var scale = Vector256.Create(1 / (dx * dx + dy * dy + 1e-6f));
        for (int at = 0; at < _rockX.Length; at += 8)
        {
            var x = Around(Vector256.LoadUnsafe(ref _rockX[at]) - Vector256.Create(X[i]), half, size);
            var y = Around(Vector256.LoadUnsafe(ref _rockY[at]) - Vector256.Create(Y[i]), half, size);
            // The point of the line of sight that comes closest to the centre of the rock.
            var along = Vector256.Min(Vector256.Max((x * toX + y * toY) * scale, Vector256<float>.Zero), Vector256<float>.One);
            x -= along * toX;
            y -= along * toY;
            if (Vector256.LessThanAny(x * x + y * y, limit))
                return true;
        }
        return false;
    }

    /// <summary>The same as <see cref="Wrap"/> for eight numbers.</summary>
    private static Vector256<float> Around(Vector256<float> d, Vector256<float> half, Vector256<float> size) =>
        d - (Vector256.GreaterThan(d, half) & size) + (Vector256.LessThan(d, -half) & size);

    /// <summary>Marks rocks in the eye, each in all the sectors it covers.</summary>
    private void SeeRocks(int i, Span<float> senses)
    {
        var (radius, sight) = (_recipe.Rocks.Radius, _recipe.Rocks.Sight);
        for (int k = 0; k < Rocks.Count; k++)
        {
            float dx = Wrap(_rockX[k] - X[i]), dy = Wrap(_rockY[k] - Y[i]), centre = MathF.Sqrt(dx * dx + dy * dy);
            if (centre >= radius + sight) continue;
            float close = 1 - MathF.Max(0, centre - radius) / sight;
            float ahead = dx * _cos[i] + dy * _sin[i], left = dy * _cos[i] - dx * _sin[i];
            // Towards both edges of the rock, but a little inside, so that touching it does not fill half of the view.
            float sin = 0.95f * MathF.Min(1, radius / centre), cos = MathF.Sqrt(1 - sin * sin);
            var (leftAhead, leftLeft) = (ahead * cos - left * sin, left * cos + ahead * sin);
            var (rightAhead, rightLeft) = (ahead * cos + left * sin, left * cos - ahead * sin);
            Mark(senses, ahead, left, close);
            Mark(senses, leftAhead, leftLeft, close);
            Mark(senses, rightAhead, rightLeft, close);
            // Halfway to the edges, or a near rock would leave gaps between the sectors.
            Mark(senses, ahead + leftAhead, left + leftLeft, close);
            Mark(senses, ahead + rightAhead, left + rightLeft, close);
        }

        static void Mark(Span<float> senses, float ahead, float left, float close)
        {
            ref float sector = ref senses[Senses.Refuge + Senses.Sector(ahead, left)];
            sector = MathF.Max(sector, close);
        }
    }

    /// <summary>
    /// How many prey are beside a rock, and how often that rock stands between them and a nearby predator. Both are compared with
    /// chance: prey anywhere in the open, and prey anywhere around the same rock.
    /// </summary>
    private void MeasureCover()
    {
        const int turns = 16;
        float radius = _recipe.Rocks.Radius, inner = radius + RockSkin, outer = radius + BesideRock;
        float open = _size * _size - Rocks.Count * MathF.PI * inner * inner;
        Tally[Count.BesideRockChance] += PreyAlive * Rocks.Count * MathF.PI * (outer * outer - inner * inner) / open;
        for (int j = 0; j < PreySlots; j++)
        {
            if (!Alive[j]) continue;
            foreach (var (rockX, rockY) in Rocks)
            {
                var (dx, dy, distance) = Offset(rockX, rockY, X[j], Y[j]);
                if (distance > outer) continue;
                Tally[Count.BesideRock]++;
                for (int i = PredatorStart; i < Slots; i++)
                {
                    if (!Alive[i]) continue;
                    var (px, py, away) = Offset(rockX, rockY, X[i], Y[i]);
                    if (away > SurroundRadius) continue;
                    if (PassesCentre(px, py, dx, dy, radius)) Tally[Count.FarSide]++;
                    for (int k = 0; k < turns; k++)
                    {
                        var (sin, cos) = MathF.SinCos(k * MathF.Tau / turns);
                        if (PassesCentre(px, py, dx * cos - dy * sin, dy * cos + dx * sin, radius)) Tally[Count.FarSideChance] += 1.0 / turns;
                    }
                }
                break;
            }
        }
    }

    /// <summary>Whether the line between two points comes closer to the origin than the radius.</summary>
    private static bool PassesCentre(float ax, float ay, float bx, float by, float radius)
    {
        float dx = bx - ax, dy = by - ay, along = Math.Clamp(-(ax * dx + ay * dy) / (dx * dx + dy * dy + 1e-6f), 0, 1);
        float x = ax + along * dx, y = ay + along * dy;
        return x * x + y * y < radius * radius;
    }
}
