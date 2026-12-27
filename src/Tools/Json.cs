using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace IsraelRailMcp.Tools;

/// <summary>Small helpers for reading the rail API's loosely typed JSON and writing compact answers.</summary>
internal static partial class Json
{
    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = ToolJson.Default,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,

        // Keep Hebrew station names readable instead of \u05xx escapes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Write(object value) => JsonSerializer.Serialize(value, Options.GetTypeInfo(value.GetType()));

    public static string? Str(JsonNode? node) => node switch
    {
        null => null,
        JsonValue v when v.TryGetValue(out string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim(),
        _ => node.ToJsonString()
    };

    public static long? Long(JsonNode? node)
    {
        if (node is not JsonValue v)
        {
            return null;
        }

        if (v.TryGetValue(out long l))
        {
            return l;
        }

        if (v.TryGetValue(out double d))
        {
            return (long)d;
        }

        if (v.TryGetValue(out bool b))
        {
            return b ? 1 : 0;
        }

        return v.TryGetValue(out string? s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long p) ? p : null;
    }

    public static int? Int(JsonNode? node) => Long(node) is long l ? (int)l : null;

    public static double? Double(JsonNode? node)
    {
        if (node is not JsonValue v)
        {
            return null;
        }

        if (v.TryGetValue(out double d))
        {
            return d;
        }

        return v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double p) ? p : null;
    }

    public static bool Bool(JsonNode? node) =>
        node is JsonValue v && (v.TryGetValue(out bool b) ? b : Long(node) is long l && l != 0);

    public static IEnumerable<JsonNode> Items(JsonNode? node) =>
        node is JsonArray a ? a.Where(n => n is not null).Select(n => n!) : [];

    /// <summary>The rail API's naive local times, e.g. "2026-12-15T12:30:00", always Israel time.</summary>
    public static DateTime? LocalTime(JsonNode? node) =>
        Str(node) is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t) ? t : null;

    /// <summary>Plain text from the rail API's HTML snippets.</summary>
    public static string? Text(JsonNode? node)
    {
        string? html = Str(node);
        if (html is null)
        {
            return null;
        }

        string text = BreakTags().Replace(html, "\n");
        text = AnyTag().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = Blank().Replace(text, "\n").Trim();
        return text.Length == 0 ? null : text;
    }

    [GeneratedRegex(@"<\s*(br|/p|/div|/li)\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTags();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"\s*\n\s*")]
    private static partial Regex Blank();
}