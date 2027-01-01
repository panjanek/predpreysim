using System.Text.Json;
using System.Text.Json.Nodes;
using HerdSim.Recipes;

namespace HerdSim.Commands;

/// <summary>
/// A sweep file: one base recipe, several named variants, every combination of the varied settings, and seeds.
/// </summary>
public sealed class Sweep
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Recipe file, relative to the sweep file.</summary>
    public string Recipe { get; set; } = "";
    public int[] Seeds { get; set; } = [1, 2, 3];
    /// <summary>Named sets of settings, e.g. "noConfusion": { "attack.confusion": 0 }.</summary>
    public Dictionary<string, Dictionary<string, JsonNode?>> Variants { get; set; } = [];
    /// <summary>Settings with a list of values; all combinations are run.</summary>
    public Dictionary<string, JsonNode?[]> Vary { get; set; } = [];

    public static Sweep Load(string path)
    {
        Sweep sweep;
        try { sweep = RecipeLoader.ReadObject(path).Deserialize<Sweep>(RecipeLoader.Json)!; }
        catch (JsonException e) { throw new UserError($"{path}: {e.Message}"); }
        if (sweep.Recipe.Length == 0) throw new UserError($"{path}: \"recipe\" is missing.");
        if (sweep.Seeds.Length == 0) throw new UserError($"{path}: \"seeds\" is empty.");
        if (sweep.Name.Length == 0) sweep.Name = Path.GetFileNameWithoutExtension(path);
        sweep.Recipe = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, sweep.Recipe);
        return sweep;
    }

    /// <summary>All combinations as (name, settings).</summary>
    public List<(string Name, List<KeyValuePair<string, JsonNode?>> Settings)> Combinations()
    {
        var all = Variants.Count == 0
            ? [("", new List<KeyValuePair<string, JsonNode?>>())]
            : Variants.Select(v => (v.Key, v.Value.ToList())).ToList();
        foreach (var (setting, values) in Vary)
            all = [.. all.SelectMany(a => values.Select(v => (
                $"{a.Item1}{(a.Item1.Length > 0 ? "_" : "")}{setting.Split('.')[^1]}={v}",
                a.Item2.Append(new(setting, v)).ToList())))];
        return [.. all.Select(a => (a.Item1.Length > 0 ? a.Item1 : "base", a.Item2))];
    }
}
