using HerdSim.Recipes;

namespace HerdSim.Simulation;

/// <summary>Coarse grids of food, prey and predator scent that fade and spread.</summary>
public sealed class ScentField(ScentRecipe recipe, float worldSize)
{
    public const int Food = 0, Prey = 1, Predator = 2, Kinds = 3;

    /// <summary>Spreading is slow and costs a full pass over the grid, so it runs every few steps.</summary>
    private const int UpdateEvery = 4;

    private readonly int _n = recipe.Cells;
    private readonly float _scale = recipe.Cells / worldSize;
    private readonly float _keep = MathF.Pow(recipe.Persistence, UpdateEvery);
    private float[][] _grids = [.. Enumerable.Range(0, Kinds).Select(_ => new float[recipe.Cells * recipe.Cells])];
    private float[] _spare = new float[recipe.Cells * recipe.Cells];

    public int Cells => _n;

    public ReadOnlySpan<float> Grid(int kind) => _grids[kind];

    public void Emit(int kind, float x, float y, float amount) => _grids[kind][Cell(x, y)] += amount;

    public float At(int kind, float x, float y) => _grids[kind][Cell(x, y)];

    public void Advance(int step)
    {
        if (step % UpdateEvery != 0) return;
        float stay = _keep * (1 - recipe.Spread), spread = _keep * recipe.Spread / 4;
        for (int kind = 0; kind < Kinds; kind++)
        {
            var from = _grids[kind];
            for (int y = 0; y < _n; y++)
            {
                int row = y * _n, up = (y + _n - 1) % _n * _n, down = (y + 1) % _n * _n;
                for (int x = 0; x < _n; x++)
                {
                    int left = x == 0 ? _n - 1 : x - 1, right = x == _n - 1 ? 0 : x + 1;
                    _spare[row + x] = stay * from[row + x] + spread * (from[row + left] + from[row + right] + from[up + x] + from[down + x]);
                }
            }
            (_grids[kind], _spare) = (_spare, from);
        }
    }

    private int Cell(float x, float y)
    {
        int cx = (int)MathF.Floor(x * _scale) % _n, cy = (int)MathF.Floor(y * _scale) % _n;
        return (cy < 0 ? cy + _n : cy) * _n + (cx < 0 ? cx + _n : cx);
    }
}
