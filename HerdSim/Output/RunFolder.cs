using System.Globalization;
using System.Text;
using System.Text.Json;
using HerdSim.Brains;
using HerdSim.Evolution;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Output;

/// <summary>
/// Everything one run leaves behind: recipe.json (complete, reproducible), metrics.csv, assays.csv, summary.json
/// and genomes/*.bin.
/// </summary>
public sealed class RunFolder(string path)
{
    private const string RecipeFile = "recipe.json", MetricsFile = "metrics.csv", AssaysFile = "assays.csv", SummaryFile = "summary.json", DuelFile = "duel.csv";
    private const string GenomeMagic = "HERDSIM1", CheckpointPrefix = "gen-";
    public const string FinalGenomes = "final";

    public string Location { get; } = path;

    public static bool IsRun(string path) => File.Exists(Path.Combine(path, RecipeFile)) && File.Exists(Path.Combine(path, MetricsFile));

    /// <summary>All finished runs in a folder tree, in name order.</summary>
    public static List<RunFolder> Find(string root)
    {
        if (!Directory.Exists(root)) throw new UserError($"Folder not found: {root}");
        var runs = Directory.EnumerateFiles(root, SummaryFile, SearchOption.AllDirectories)
            .Select(f => Path.GetDirectoryName(f)!).Where(IsRun).Order(StringComparer.OrdinalIgnoreCase).Select(p => new RunFolder(p)).ToList();
        return runs.Count > 0 ? runs : throw new UserError($"No finished runs in {root}");
    }

    /// <summary>Deletes the files a run writes, and nothing else that may be in the folder.</summary>
    public static void Clear(string path)
    {
        foreach (string name in new[] { RecipeFile, MetricsFile, AssaysFile, SummaryFile, DuelFile })
            File.Delete(Path.Combine(path, name));
        foreach (string file in Directory.EnumerateFiles(path, $"assays-{CheckpointPrefix}*.csv").ToList())
            File.Delete(file);
        string genomes = Path.Combine(path, "genomes");
        if (Directory.Exists(genomes))
            foreach (string file in Directory.EnumerateFiles(genomes, "*.bin").ToList())
                File.Delete(file);
    }

    public Recipe LoadRecipe() => RecipeLoader.Load(At(RecipeFile));

    public void SaveRecipe(Recipe recipe)
    {
        Directory.CreateDirectory(Location);
        File.WriteAllText(At(RecipeFile), RecipeLoader.ToJson(recipe));
    }

    public StreamWriter OpenMetrics()
    {
        var writer = new StreamWriter(At(MetricsFile)) { AutoFlush = true };
        writer.WriteLine("generation," + string.Join(',', Tally.Columns.Select(c => c.Name)));
        return writer;
    }

    public static string MetricsRow(int generation, Tally tally) =>
        generation + "," + string.Join(',', Tally.Columns.Select(c => Number(c.Value(tally))));

    public Dictionary<string, double[]> LoadMetrics() => LoadColumns(At(MetricsFile));

    /// <summary>Assays of the final genomes go to assays.csv, those of a checkpoint to a file of their own.</summary>
    public void SaveAssays(IEnumerable<AssayResult> results, string genomes = FinalGenomes)
    {
        var text = new StringBuilder("assay,hazardRatio,low,high,scoreChange,scoreLow,scoreHigh,").AppendJoin(',', Tally.Columns.Select(c => c.Name)).AppendLine();
        foreach (var r in results)
            text.Append(r.Name).Append(',').AppendJoin(',', new[] { r.HazardRatio, r.Low, r.High, r.ScoreChange, r.ScoreLow, r.ScoreHigh }.Select(Number)).Append(',')
                .AppendJoin(',', Tally.Columns.Select(c => Number(c.Value(r.Total)))).AppendLine();
        File.WriteAllText(At(genomes == FinalGenomes ? AssaysFile : $"assays-{genomes}.csv"), text.ToString());
    }

    /// <summary>One row for every pair of generations that met.</summary>
    public void SaveDuel(Duel duel)
    {
        var text = new StringBuilder("predators,prey,preyScore,").AppendJoin(',', Tally.Columns.Select(c => c.Name)).AppendLine();
        for (int predators = 0; predators < duel.Generations.Count; predators++)
            for (int prey = 0; prey < duel.Generations.Count; prey++)
                text.Append(duel.Generations[predators]).Append(',').Append(duel.Generations[prey]).Append(',').Append(Number(duel.PreyScores[predators, prey])).Append(',')
                    .AppendJoin(',', Tally.Columns.Select(c => Number(c.Value(duel.Totals[predators, prey])))).AppendLine();
        File.WriteAllText(At(DuelFile), text.ToString());
    }

    public void SaveSummary(Summary summary) =>
        File.WriteAllText(At(SummaryFile), JsonSerializer.Serialize(summary, RecipeLoader.Json));

    public Summary LoadSummary() => JsonSerializer.Deserialize<Summary>(File.ReadAllText(At(SummaryFile)), RecipeLoader.Json)!;

    public string SaveGenomes(string name, Genomes genomes)
    {
        string file = GenomeFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var writer = new BinaryWriter(File.Create(file));
        writer.Write(GenomeMagic);
        foreach (var group in new[] { genomes.Prey, genomes.Predators })
        {
            writer.Write(group.Length);
            writer.Write(group.Length > 0 ? group[0].Length : 0);
            foreach (var genome in group)
                foreach (float gene in genome)
                    writer.Write(gene);
        }
        return file;
    }

    public Genomes LoadGenomes(string name)
    {
        string file = GenomeFile(name);
        if (!File.Exists(file))
            throw new UserError($"No genomes \"{name}\" in {Location}. Available: {string.Join(", ", SavedGenomes())}");
        using var reader = new BinaryReader(File.OpenRead(file));
        if (reader.ReadString() != GenomeMagic)
            throw new UserError($"{file} is not a herdsim genome file.");
        float[][] Read()
        {
            var group = new float[reader.ReadInt32()][];
            int size = reader.ReadInt32();
            for (int i = 0; i < group.Length; i++)
            {
                group[i] = new float[size];
                for (int k = 0; k < size; k++) group[i][k] = reader.ReadSingle();
            }
            return group;
        }
        var prey = Read();
        return new Genomes(prey, Read());
    }

    /// <summary>Checks that genomes fit the recipe, which fails if a recipe.json was edited afterwards.</summary>
    public static void CheckFit(Recipe recipe, Genomes genomes)
    {
        bool Fits(float[][] group, IBrain brain) => group.All(g => g.Length == brain.GenomeSize);
        if (!Fits(genomes.Prey, Brain.ForPrey(recipe)) || !Fits(genomes.Predators, Brain.ForPredators(recipe)))
            throw new UserError("The saved genomes do not match the brains in recipe.json.");
    }

    public static string CheckpointName(int generation) => $"{CheckpointPrefix}{generation:D5}";

    public static int? CheckpointGeneration(string name) =>
        name.StartsWith(CheckpointPrefix) && int.TryParse(name[CheckpointPrefix.Length..], out int generation) ? generation : null;

    public static Dictionary<string, double[]> LoadColumns(string file)
    {
        var lines = File.ReadAllLines(file);
        var names = lines[0].Split(',');
        var rows = lines.Skip(1).Select(l => l.Split(',')).ToArray();
        return names.Select((name, k) => (name, values: rows.Select(r => double.TryParse(r[k], CultureInfo.InvariantCulture, out double v) ? v : double.NaN).ToArray()))
            .ToDictionary(c => c.name, c => c.values);
    }

    /// <summary>The generations with saved genomes, oldest first. The final genomes are not among them.</summary>
    public List<int> Checkpoints() => [.. SavedGenomes().Select(CheckpointGeneration).OfType<int>().Order()];

    private IEnumerable<string> SavedGenomes() => Directory.Exists(At("genomes"))
        ? Directory.EnumerateFiles(At("genomes"), "*.bin").Select(f => Path.GetFileNameWithoutExtension(f)!).Order()
        : [];

    private string GenomeFile(string name) => Path.Combine(Location, "genomes", name + ".bin");

    private string At(string name) => Path.Combine(Location, name);

    private static string Number(double value) => value.ToString("G6", CultureInfo.InvariantCulture);
}
