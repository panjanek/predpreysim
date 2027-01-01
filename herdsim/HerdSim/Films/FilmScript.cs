using System.Text.Json;
using System.Text.Json.Serialization;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Films;

/// <summary>plain: prey are blue, in worlds with poisonous prey coloured by their looks. alertness: dim while calm, bright while running, white if they see a predator.</summary>
public enum PreyColors { Plain, Alertness }
public enum CameraTarget { Creature, Herd }

/// <summary>
/// A film file: which moments of which evolved creatures to show, and how. All times are simulation steps, so slow motion, captions
/// and zoom stay on the events they belong to, whatever the playing speed.
/// </summary>
public sealed class FilmScript
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    /// <summary>Run folder, relative to the film file. Parts can name another one.</summary>
    public string Run { get; set; } = "";
    public PreyColors PreyColors { get; set; } = PreyColors.Plain;
    /// <summary>Seconds in which one part dissolves into the next. Both keep playing meanwhile.</summary>
    public float Transition { get; set; } = 1.5f;
    public List<PartScript> Parts { get; set; } = [];

    public static FilmScript Load(string path)
    {
        FilmScript script;
        try { script = RecipeLoader.ReadObject(path).Deserialize<FilmScript>(RecipeLoader.Json)!; }
        catch (JsonException e) { throw new UserError($"{path}: {e.Message}"); }
        if (script.Parts.Count == 0) throw new UserError($"{path}: \"parts\" is empty.");
        if (script.Transition < 0) throw new UserError($"{path}: transition must not be negative.");
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        foreach (var (k, part) in script.Parts.Index())
        {
            string run = part.Run ?? script.Run;
            if (run.Length == 0) throw new UserError($"{path}: \"run\" is missing.");
            part.Run = Path.GetFullPath(Path.Combine(folder, run));
            try { part.Check(); }
            catch (UserError e) { throw new UserError($"{path}: part {k + 1}: {e.Message}"); }
        }
        return script;
    }
}

/// <summary>One continuous shot of one world.</summary>
public sealed class PartScript
{
    public string? Run { get; set; }
    /// <summary>"final" or a checkpoint such as "gen-00050".</summary>
    public string Genomes { get; set; } = "final";
    public int World { get; set; } = 1;
    /// <summary>Whom the camera follows, e.g. "prey 3" or "predator 0". Without it the camera stands still and shows the whole world.</summary>
    public string? Follow { get; set; }
    /// <summary>creature: that creature stays in the middle. herd: the prey around it do.</summary>
    public CameraTarget Camera { get; set; } = CameraTarget.Creature;
    public int From { get; set; } = 0;
    /// <summary>Last step to show. 0 = the end.</summary>
    public int To { get; set; } = 0;
    /// <summary>Steps per second.</summary>
    public Track Speed { get; set; } = new(36);
    /// <summary>How much of the world fits from top to bottom, in units. Small = close. Default: close if a creature is followed.</summary>
    public Track? Height { get; set; }
    /// <summary>Shows the brain of the creature we follow in close shots.</summary>
    public bool Brain { get; set; } = true;
    public string? Label { get; set; }
    public List<CaptionScript> Captions { get; set; } = [];
    public List<ChartScript> Charts { get; set; } = [];
    public BesideScript? Beside { get; set; }

    /// <summary>Finds mistakes that show without looking at the run.</summary>
    internal void Check()
    {
        if (Speed.Least <= 0) throw new UserError("speed must be above 0.");
        if (Height?.Least <= 0) throw new UserError("height must be above 0.");
        int shown = From;
        foreach (var caption in Captions)
        {
            if (caption.From < shown || caption.To <= caption.From) throw new UserError($"The caption \"{caption.Text}\" starts before the part or before the previous caption ends, or has no duration.");
            shown = caption.To;
        }
        foreach (var chart in Charts)
        {
            if ((chart.Lines.Length > 0 ? 1 : 0) + (chart.Events is null ? 0 : 1) + (chart.Generations is null ? 0 : 1) != 1)
                throw new UserError($"The chart \"{chart.Title}\" needs either \"lines\", \"events\" or \"generations\".");
            if (chart.Events is { } events && !Measures.EventNames.Contains(events)) throw new UserError($"Unknown events \"{events}\". Known: {string.Join(", ", Measures.EventNames)}");
            if (Follow is null && (chart.Events ?? chart.Lines.FirstOrDefault(l => Measures.Find(l).Hero)) is { } lonely)
                throw new UserError($"The chart \"{chart.Title}\" shows \"{lonely}\" of one creature, so the part needs \"follow\".");
            foreach (string line in chart.Lines) Measures.Find(line);
        }
    }
}

public sealed class CaptionScript
{
    public int From { get; set; }
    public int To { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>A small chart over the life of the creatures, or, with "generations", over their evolution.</summary>
public sealed class ChartScript
{
    public string Title { get; set; } = "";
    /// <summary>Names of <see cref="Measures"/>.</summary>
    public string[] Lines { get; set; } = [];
    /// <summary>Single events instead of lines: "meals" or "bites" of the creature we follow.</summary>
    public string? Events { get; set; }
    /// <summary>A column of metrics.csv. The chart marks the generation on screen.</summary>
    public string? Generations { get; set; }
    /// <summary>The steps it spans. Default: the whole life.</summary>
    public int From { get; set; } = 0;
    public int To { get; set; } = 0;
    /// <summary>Top of the chart. 0 = fits the values.</summary>
    public float Max { get; set; } = 0;
}

/// <summary>Shows the same world once more on the right, with something taken away from the creatures.</summary>
public sealed class BesideScript
{
    public string Label { get; set; } = "";
    public Handicap Without { get; set; }
}

/// <summary>A value that changes smoothly along the steps, written as a number or as values at certain steps: { "100": 40, "180": 10 }.</summary>
[JsonConverter(typeof(Converter))]
public sealed class Track
{
    private readonly (int Step, float Value)[] _keys;

    public Track(float value) : this([(0, value)]) { }

    public Track(IEnumerable<(int Step, float Value)> keys) => _keys = [.. keys.OrderBy(k => k.Step)];

    public float Least => _keys.Min(k => k.Value);

    public float At(float step) => Between(step, (a, b, share) => a + (b - a) * share);

    /// <summary>For sizes: changes by the same factor in the same time, which looks like an even movement.</summary>
    public float ScaleAt(float step) => Between(step, (a, b, share) => a * MathF.Pow(b / a, share));

    private float Between(float step, Func<float, float, float, float> mix)
    {
        if (step <= _keys[0].Step) return _keys[0].Value;
        for (int k = 1; k < _keys.Length; k++)
            if (step < _keys[k].Step)
                return mix(_keys[k - 1].Value, _keys[k].Value, Look.Smooth((step - _keys[k - 1].Step) / (_keys[k].Step - _keys[k - 1].Step)));
        return _keys[^1].Value;
    }

    private sealed class Converter : JsonConverter<Track>
    {
        public override Track Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number) return new Track(reader.GetSingle());
            Dictionary<int, float>? keys = null;
            try { keys = JsonSerializer.Deserialize<Dictionary<int, float>>(ref reader, options); }
            catch (JsonException) { }
            return keys is { Count: > 0 } ? new Track(keys.Select(k => (k.Key, k.Value))) : throw new JsonException(); // without a text it names the place in the file
        }

        public override void Write(Utf8JsonWriter writer, Track track, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, track._keys.ToDictionary(k => k.Step, k => k.Value), options);
    }
}
