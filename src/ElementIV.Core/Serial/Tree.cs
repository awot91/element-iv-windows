using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ElementIV.Serial;

/// <summary>How a value is written into a settings patch: as it is, or wrapped the way Describe shows it.</summary>
public enum ValueForm { Bare, Current }

/// <summary>
/// How this firmware wants settings written. JDS Labs' own app sends one setting at a time, as a
/// plain value, and uses "Audition" for what should not be stored; these are those conventions.
/// The self-test finds out on the amp itself whether they hold.
/// </summary>
public sealed record Capabilities
{
    /// <summary>A patch may hold a single setting; its neighbours stay as they are.</summary>
    public bool PartialUpdates { get; init; } = true;

    public ValueForm ValueForm { get; init; } = ValueForm.Bare;

    /// <summary>"Audition" also works for settings other than the EQ, which spares the amp's flash memory.</summary>
    public bool Audition { get; init; } = true;
}

/// <summary>
/// The amp's settings as "Describe" returns them: a tree whose leaves look like
/// { "Elements": ["RCA", "Headphone"], "Current": "RCA" } for a choice and
/// { "Min": -127.5, "Max": 0, "Current": 0 } for a number. "Update" and "Audition" take the same
/// tree with plain values at the leaves.
/// </summary>
public static class Tree
{
    public static readonly string[] OutputMode = ["General", "Output Mode"];
    public static readonly string[] InputMode = ["General", "Input Mode"];
    public static readonly string[] DacFilter = ["DAC", "DAC Filter"];
    public static readonly string[] LedMode = ["UI", "LED Mode"];
    public static readonly string[] ScreenContrast = ["UI", "Screen Contrast"];

    /// <summary>The settings below are kept per output.</summary>
    public static string[] OutputOffset(string output) => ["DSP", output, "Output Offset", "Offset"];
    public static string[] Loudness(string output) => ["DSP", output, "Loudness", "Enabled"];
    public static string[] Crossfeed(string output) => ["DSP", output, "Crossfeed", "Enabled"];

    public static bool IsLeaf(JsonNode? node) =>
        node is JsonObject leaf && leaf.ContainsKey("Current") && (leaf.ContainsKey("Elements") || leaf.ContainsKey("Min") || leaf.ContainsKey("Max"));

    /// <summary>The node at a path, or null when any part of the path is missing.</summary>
    public static JsonNode? Node(JsonNode? tree, IReadOnlyList<string> path)
    {
        foreach (var part in path)
        {
            if (tree is not JsonObject branch || !branch.TryGetPropertyValue(part, out tree)) return null;
        }
        return tree;
    }

    /// <summary>The value at a path: the leaf's "Current", or the node itself where it is already plain.</summary>
    public static JsonNode? Current(JsonNode? tree, IReadOnlyList<string> path)
    {
        var node = Node(tree, path);
        return IsLeaf(node) ? node!["Current"] : node;
    }

    public static string? Text(JsonNode? tree, IReadOnlyList<string> path) => AsText(Current(tree, path));

    public static double? Number(JsonNode? tree, IReadOnlyList<string> path) => AsNumber(Current(tree, path));

    public static string? AsText(JsonNode? value)
    {
        if (value is not JsonValue plain) return null;
        if (plain.TryGetValue<string>(out var text)) return text;
        return plain.ToJsonString();
    }

    /// <summary>
    /// A number, whether it came as one or as text. Null for anything that is not a finite number.
    /// It is read from the way it is written rather than from how it is held, because that differs:
    /// a number from the amp is held as the text it arrived in, one made here as a double or an int.
    /// </summary>
    public static double? AsNumber(JsonNode? value)
    {
        if (value is not JsonValue plain) return null;
        var text = plain.GetValueKind() switch
        {
            JsonValueKind.Number => plain.ToJsonString(),
            JsonValueKind.String => plain.GetValue<string>(),
            _ => null,
        };
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
    }

    /// <summary>Whether two values are the same setting: numbers by what they are worth (the amp may write 0 as 0.0), anything else by its text.</summary>
    public static bool Same(JsonNode? one, JsonNode? other) =>
        one?.GetValueKind() == JsonValueKind.Number && other?.GetValueKind() == JsonValueKind.Number
            ? AsNumber(one) == AsNumber(other)
            : AsText(one) == AsText(other);

    /// <summary>The same tree with every leaf replaced by its current value.</summary>
    public static JsonNode? StripToCurrents(JsonNode? node)
    {
        if (IsLeaf(node)) return node!["Current"]?.DeepClone();
        if (node is not JsonObject branch) return node?.DeepClone();
        var plain = new JsonObject();
        foreach (var (key, value) in branch) plain[key] = StripToCurrents(value);
        return plain;
    }

    /// <summary>{a:{b:{c: value}}} for the path a, b, c.</summary>
    public static JsonObject Nested(IReadOnlyList<string> path, JsonNode? value)
    {
        for (var i = path.Count - 1; i >= 0; i--) value = new JsonObject { [path[i]] = value };
        return (JsonObject)value!;
    }

    /// <summary>The smallest patch: only the setting that changes.</summary>
    public static JsonObject LeafPatch(IReadOnlyList<string> path, JsonNode value, ValueForm form) => Nested(path, Wrapped(value, form));

    /// <summary>
    /// The careful patch, for firmware that resets what a patch leaves out: every neighbour of the
    /// setting goes along with the value it has. For a setting directly in General, UI or DAC that
    /// is the whole group; for one of an output's DSP items it is the whole item.
    /// </summary>
    public static JsonObject GroupPatch(JsonNode? tree, IReadOnlyList<string> path, JsonNode value, ValueForm form)
    {
        var containerPath = path.Take(path[0] == "DSP" ? 3 : 1).ToArray();
        if (StripToCurrents(Node(tree, containerPath)) is not JsonObject container) return LeafPatch(path, value, form);
        var cursor = container;
        foreach (var key in path.Skip(containerPath.Length).SkipLast(1))
        {
            if (cursor[key] is not JsonObject inner) cursor[key] = inner = [];
            cursor = inner;
        }
        cursor[path[^1]] = Wrapped(value, form);
        return Nested(containerPath, container);
    }

    /// <summary>The patch that changes one setting, written the way this firmware takes it.</summary>
    public static JsonObject Patch(JsonNode? tree, IReadOnlyList<string> path, JsonNode value, Capabilities caps) =>
        caps.PartialUpdates ? LeafPatch(path, value, caps.ValueForm) : GroupPatch(tree, path, value, caps.ValueForm);

    private static JsonNode Wrapped(JsonNode value, ValueForm form) => form == ValueForm.Current ? new JsonObject { ["Current"] = value } : value;
}
