using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HerdSim.Recipes;
using HerdSim.Simulation;

namespace HerdSim.Films;

/// <summary>plain: prey are blue, in worlds with poisonous prey coloured by their looks. alertness: dim while calm, bright while running, white if they see a predator.</summary>
public enum PreyColors { Plain, Alertness }
public enum CameraTarget { Creature, Herd }

/// <summary>A title and the parts that belong to it.</summary>
public class ChapterScript
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    /// <summary>Run folder, relative to the film file. Parts can name another one.</summary>
    public string Run { get; set; } = "";
    public PreyColors PreyColors { get; set; } = PreyColors.Plain;
    public List<PartScript> Parts { get; set; } = [];
}

/// <summary>
/// A film file: which moments of which evolved creatures to show, and how. All times are simulation steps, so slow motion, captions
/// and zoom stay on the events they belong to, whatever the playing speed.
/// </summary>
public sealed class FilmScript : ChapterScript
{
    /// <summary>Seconds in which one part dissolves into the next. Both keep playing meanwhile.</summary>
    public float Transition { get; set; } = 1.5f;
    /// <summary>Seconds in which the film appears from black and disappears again.</summary>
    public float Curtain { get; set; } = 0.8f;
    /// <summary>A song that sets the lengths of the parts.</summary>
    public MusicScript? Music { get; set; }
    /// <summary>
    /// For a film of several chapters, instead of "parts". A chapter is written like a film, or takes one over with "film": what else it
    /// says, also in "parts", then adds to that film or replaces it.
    /// </summary>
    public List<ChapterScript> Chapters { get; set; } = [];

    public static FilmScript Load(string path)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var json = RecipeLoader.ReadObject(path);
        FindRuns(json, folder);
        if (json["chapters"] is JsonArray chapters)
            for (int k = 0; k < chapters.Count; k++)
                if (chapters[k] is JsonObject chapter)
                {
                    FindRuns(chapter, folder);
                    if (chapter["film"] is { } film) chapters[k] = TakeOver(Path.Combine(folder, film.ToString()), chapter);
                }

        FilmScript script;
        try { script = json.Deserialize<FilmScript>(RecipeLoader.Json)!; }
        catch (JsonException e) { throw new UserError($"{path}: {e.Message}"); }
        try { script.Check(); }
        catch (UserError e) { throw new UserError($"{path}: {e.Message}"); }
        if (script.Music is { } music) music.File = Path.GetFullPath(Path.Combine(folder, music.File));
        return script;
    }

    /// <summary>Run folders are relative to the file that names them, so they are resolved before files are combined.</summary>
    private static void FindRuns(JsonObject chapter, string folder)
    {
        foreach (var place in (chapter["parts"] as JsonArray ?? []).OfType<JsonObject>().Append(chapter))
            if (place["run"] is JsonValue run && run.TryGetValue(out string? name) && name.Length > 0)
                place["run"] = Path.GetFullPath(Path.Combine(folder, name));
    }

    private static JsonObject TakeOver(string path, JsonObject changes)
    {
        var film = RecipeLoader.ReadObject(path);
        FindRuns(film, Path.GetDirectoryName(Path.GetFullPath(path))!);
        film.Remove("transition");
        changes.Remove("film");
        if (changes["parts"] is JsonArray own)
        {
            if (film["parts"] is not JsonArray parts || parts.Count != own.Count) throw new UserError($"A chapter changes {own.Count} parts of {path}, but that film has {(film["parts"] as JsonArray)?.Count ?? 0}.");
            foreach (var (part, change) in parts.Zip(own))
                if (part is JsonObject into && change is JsonObject from) RecipeLoader.Merge(into, from);
            changes.Remove("parts");
        }
        RecipeLoader.Merge(film, changes);
        return film;
    }

    private void Check()
    {
        if (Chapters.Count == 0) Chapters = [this];
        else if (Parts.Count > 0) throw new UserError("A film has either \"parts\" or \"chapters\".");
        if (Transition < 0 || Curtain < 0) throw new UserError("transition and curtain must not be negative.");
        Music?.Check();
        foreach (var (c, chapter) in Chapters.Index())
        {
            string where = Chapters.Count > 1 ? $"chapter {c + 1}: " : "";
            if (chapter.Parts.Count == 0) throw new UserError($"{where}\"parts\" is empty.");
            foreach (var (k, part) in chapter.Parts.Index())
            {
                if (string.IsNullOrEmpty(part.Run ??= chapter.Run)) throw new UserError($"{where}\"run\" is missing.");
                try { part.Check(Music is not null); }
                catch (UserError e) { throw new UserError($"{where}part {k + 1}: {e.Message}"); }
            }
        }
        float bars = Chapters.Sum(c => c.Parts.Sum(p => p.Bars));
        if (Music is { Play.Length: > 0 } music && music.Bars != bars) throw new UserError($"The parts take {bars} bars, but the music plays {music.Bars}.");
    }
}

/// <summary>A song under the film. Its bars are the clock of the film: parts begin on them.</summary>
public sealed class MusicScript
{
    /// <summary>The sound file, relative to the film file.</summary>
    public string File { get; set; } = "";
    /// <summary>Beats per minute.</summary>
    public double Tempo { get; set; }
    public int BeatsPerBar { get; set; } = 4;
    /// <summary>The second at which bar 0 begins. What comes before it is played as well.</summary>
    public double Start { get; set; }
    /// <summary>
    /// The bars to play, as pairs of first bar and the bar where it stops: [[0, 44], [12, 52]] plays up to bar 44 and continues at bar 12.
    /// Default: the song as it is.
    /// </summary>
    public int[][] Play { get; set; } = [];

    /// <summary>Length of a bar in seconds.</summary>
    internal double Bar => 60 / Tempo * BeatsPerBar;
    internal int Bars => Play.Sum(p => p[1] - p[0]);

    internal void Check()
    {
        if (File.Length == 0 || Tempo <= 0 || BeatsPerBar < 1 || Start < 0) throw new UserError("music needs \"file\", and \"tempo\" above 0.");
        if (Play.Any(p => p.Length != 2 || p[0] < 0 || p[1] <= p[0]) || Play.Length > 0 && Play[0][0] != 0)
            throw new UserError("music.play lists pairs such as [0, 44], each with the first bar and the bar where it stops. The first pair starts at 0.");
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
    /// <summary>Steps per second. With "bars" it only says where the part plays faster or slower, and is then scaled to fit.</summary>
    public Track Speed { get; set; } = new(36);
    /// <summary>Length of the part in bars of the music.</summary>
    public float Bars { get; set; }
    /// <summary>Steps that must fall on a beat: { "539": 4 } shows step 539 four bars after the part began.</summary>
    public SortedDictionary<int, float> Sync { get; set; } = [];
    /// <summary>How much of the world fits from top to bottom, in units. Small = close. Default: close if a creature is followed.</summary>
    public Track? Height { get; set; }
    /// <summary>Shows the brain of the creature we follow in close shots.</summary>
    public bool Brain { get; set; } = true;
    public string? Label { get; set; }
    public List<CaptionScript> Captions { get; set; } = [];
    /// <summary>Large texts in the middle, for the beginning and the end. Everything else steps back for them.</summary>
    public List<CardScript> Cards { get; set; } = [];
    public List<ChartScript> Charts { get; set; } = [];
    public BesideScript? Beside { get; set; }

    /// <summary>Finds mistakes that show without looking at the run.</summary>
    internal void Check(bool music)
    {
        if (music != Bars > 0) throw new UserError(music ? "With music every part needs \"bars\" above 0." : "\"bars\" needs \"music\".");
        float bar = 0;
        int step = From;
        foreach (var (at, on) in Sync)
        {
            if (at <= step || on <= bar || on >= Bars) throw new UserError($"sync: step {at} cannot be shown {on} bars after the start. Steps and bars must both increase and lie within the part.");
            (step, bar) = (at, on);
        }
        if (To > 0 && step >= To) throw new UserError($"sync: the part ends before step {step}.");
        if (Cards.Any(c => c.To <= c.From)) throw new UserError("A card has no duration.");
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

public sealed class CardScript
{
    public int From { get; set; }
    public int To { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>A line at the bottom, for example who made the music.</summary>
    public string Credits { get; set; } = "";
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
