using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HerdSim.Recipes;

/// <summary>A problem the user can fix; reported without a stack trace.</summary>
public sealed class UserError(string message) : Exception(message);

public static class RecipeLoader
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static readonly JsonDocumentOptions Relaxed = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads a recipe file, applying its "extends" chain and then the overrides.</summary>
    public static Recipe Load(string path, IEnumerable<KeyValuePair<string, JsonNode?>>? overrides = null)
    {
        var merged = Defaults();
        Merge(merged, ReadWithParents(path, []));
        foreach (var (setting, value) in overrides ?? [])
            Set(merged, setting, value);
        return Parse(merged, path);
    }

    public static Recipe FromJson(string json)
    {
        var merged = Defaults();
        Merge(merged, ParseObject(json, "recipe"));
        return Parse(merged, "recipe");
    }

    public static string ToJson(Recipe recipe) => JsonSerializer.Serialize(recipe, Json);

    public static JsonObject ReadObject(string path)
    {
        if (!File.Exists(path))
            throw new UserError($"File not found: {path}");
        return ParseObject(File.ReadAllText(path), path);
    }

    /// <summary>Returns a copy of the recipe with dotted settings replaced.</summary>
    public static Recipe With(Recipe recipe, IEnumerable<KeyValuePair<string, JsonNode?>> settings)
    {
        var node = JsonSerializer.SerializeToNode(recipe, Json)!.AsObject();
        foreach (var (setting, value) in settings)
            Set(node, setting, value);
        return Parse(node, recipe.Name);
    }

    /// <summary>Parses a command-line value: JSON if it is valid JSON, otherwise plain text.</summary>
    public static JsonNode? ParseValue(string text)
    {
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return JsonValue.Create(text); }
    }

    private static JsonObject Defaults() => JsonSerializer.SerializeToNode(new Recipe(), Json)!.AsObject();

    private static JsonObject ReadWithParents(string path, HashSet<string> visited)
    {
        string full = Path.GetFullPath(path);
        if (!visited.Add(full))
            throw new UserError($"Recipe extends itself: {path}");
        var own = ReadObject(full);
        if (own["extends"] is not { } parent)
            return own;
        own.Remove("extends");
        var result = ReadWithParents(Path.Combine(Path.GetDirectoryName(full)!, parent.GetValue<string>()), visited);
        Merge(result, own);
        return result;
    }

    private static JsonObject ParseObject(string json, string source)
    {
        try
        {
            return JsonNode.Parse(json, null, Relaxed) as JsonObject
                   ?? throw new UserError($"{source}: expected a JSON object.");
        }
        catch (JsonException e) { throw new UserError($"{source}: {e.Message}"); }
    }

    /// <summary>Objects merge key by key; anything else, lists included, is replaced.</summary>
    private static void Merge(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source)
        {
            if (value is JsonObject from && target[key] is JsonObject into)
                Merge(into, from);
            else
                target[key] = value?.DeepClone();
        }
    }

    private static void Set(JsonObject root, string setting, JsonNode? value)
    {
        string[] parts = setting.Split('.');
        JsonNode? node = root;
        foreach (string part in parts[..^1])
            node = (node as JsonObject)?[part];
        if (node is not JsonObject owner || !owner.ContainsKey(parts[^1]))
            throw new UserError($"Unknown setting \"{setting}\".");
        if (value is JsonObject from && owner[parts[^1]] is JsonObject into)
            Merge(into, from);
        else
            owner[parts[^1]] = value?.DeepClone();
    }

    private static Recipe Parse(JsonObject node, string source)
    {
        Recipe recipe;
        try { recipe = node.Deserialize<Recipe>(Json)!; }
        catch (JsonException e) { throw new UserError($"{source}: {e.Message}"); }
        var problems = RecipeRules.Problems(recipe);
        if (problems.Count > 0)
            throw new UserError($"{source} is not valid:\n  - " + string.Join("\n  - ", problems));
        return recipe;
    }
}
