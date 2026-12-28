namespace HerdSim.Output;

public static class Statistics
{
    /// <summary>97.5% points of Student's t distribution for 1, 2, 3... degrees of freedom.</summary>
    private static readonly double[] StudentT =
        [12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228, 2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086];

    /// <summary>Mean over independent runs with its 95% interval. One run has no interval (not a number).</summary>
    public static (double Mean, double Low, double High) Average(IReadOnlyList<double> values)
    {
        double mean = values.Average();
        if (values.Count < 2) return (mean, double.NaN, double.NaN);
        int freedom = values.Count - 1;
        double t = freedom <= StudentT.Length ? StudentT[freedom - 1] : 1.96 + 2.5 / freedom;
        double margin = t * Math.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / freedom / values.Count);
        return (mean, mean - margin, mean + margin);
    }

    /// <summary>The same for ratios, where twice and half as much are equally far from 1 (geometric mean).</summary>
    public static (double Mean, double Low, double High) AverageRatio(IReadOnlyList<double> ratios)
    {
        var (mean, low, high) = Average([.. ratios.Select(r => Math.Log(r))]);
        return (Math.Exp(mean), Math.Exp(low), Math.Exp(high));
    }
}
