using System.Text.Json.Nodes;
using HerdSim.Recipes;

namespace HerdSim.Commands;

/// <summary>Command-line words after the command: positional values and --options. Unknown options are errors.</summary>
public sealed class Arguments
{
    private readonly List<string> _values = [];
    private readonly Dictionary<string, List<string>> _options = [];

    public Arguments(IEnumerable<string> words, string[] options, string[] flags)
    {
        using var word = words.GetEnumerator();
        while (word.MoveNext())
        {
            if (!word.Current.StartsWith("--"))
            {
                _values.Add(word.Current);
                continue;
            }
            string name = word.Current[2..];
            if (flags.Contains(name))
                _options[name] = [];
            else if (!options.Contains(name))
                throw new UserError($"Unknown option --{name}. Known: {string.Join(", ", options.Concat(flags).Select(o => "--" + o))}");
            else if (!word.MoveNext())
                throw new UserError($"--{name} needs a value.");
            else
            {
                if (!_options.TryGetValue(name, out var given))
                    _options[name] = given = [];
                given.Add(word.Current);
            }
        }
    }

    public string Single(string what) => _values.Count == 1 ? _values[0] : throw new UserError($"Expected exactly one {what}, got {_values.Count}.");

    public bool Has(string flag) => _options.ContainsKey(flag);

    public string? Text(string option) => _options.TryGetValue(option, out var given) ? given[^1] : null;

    public int Number(string option, int otherwise) =>
        Text(option) is not { } text ? otherwise
        : int.TryParse(text, out int value) && value >= 0 ? value
        : throw new UserError($"--{option} needs a whole number, got \"{text}\".");

    /// <summary>Every --set name=value given.</summary>
    public List<KeyValuePair<string, JsonNode?>> Settings()
    {
        var settings = new List<KeyValuePair<string, JsonNode?>>();
        foreach (string text in _options.GetValueOrDefault("set") ?? [])
        {
            int split = text.IndexOf('=');
            if (split <= 0) throw new UserError($"--set needs name=value, got \"{text}\".");
            settings.Add(new(text[..split], RecipeLoader.ParseValue(text[(split + 1)..])));
        }
        return settings;
    }

    public static int[] Seeds(string text) => List(text, "seeds");

    /// <summary>Parses lists such as 1-4,7.</summary>
    public static int[] List(string text, string what)
    {
        var numbers = new List<int>();
        foreach (string part in text.Split(','))
        {
            var ends = part.Split('-');
            if (ends.Length > 2 || !int.TryParse(ends[0], out int from) || !int.TryParse(ends[^1], out int to) || to < from)
                throw new UserError($"Cannot read {what} \"{text}\". Use for example 1-4,7.");
            numbers.AddRange(Enumerable.Range(from, to - from + 1));
        }
        return [.. numbers.Distinct()];
    }
}
