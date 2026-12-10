using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sptb.Storage.Export;

/// <summary>
/// Makes the manifest of a CV run safe to leave the project (T23, privacy): a CV manifest holds the path of the video on the machine that ran the CV and may hold other paths in its settings, and those paths name people
/// and folders. The path of the video (<c>video.path</c>) is removed, and every other string that is a full path is reduced to its file name. Nothing else is changed (order, numbers and text are kept as they were).
/// The export keeps the SHA-256 of the original text in its own column, so a person who has the project can still check where the cleaned copy came from.
/// </summary>
internal static class CvManifestPrivacy
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The cleaned manifest as compact JSON text. A manifest that is not a JSON object cannot be cleaned and is refused (an unreadable manifest must not be exported as it is).</summary>
    public static string Sanitize(string manifestJson)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(manifestJson);
        }
        catch (JsonException error)
        {
            throw new StorageException(StorageErrorCodes.Corrupt, "A CV manifest in the project is not valid JSON, so it cannot be exported safely.", error);
        }

        if (root is not JsonObject obj) throw new StorageException(StorageErrorCodes.Corrupt, "A CV manifest in the project is not a JSON object, so it cannot be exported safely.");
        if (obj["video"] is JsonObject video && video.ContainsKey("path")) video["path"] = null;
        Walk(obj);
        return obj.ToJsonString(Compact);
    }

    /// <summary>True for a string that is a full path on Windows (drive letter or UNC) or on Unix (two or more segments from the root).</summary>
    internal static bool IsFullPath(string text)
    {
        if (text.Length >= 3 && char.IsAsciiLetter(text[0]) && text[1] == ':' && (text[2] == '\\' || text[2] == '/')) return true;
        if (text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("//", StringComparison.Ordinal)) return true;
        return text.Length > 2 && text[0] == '/' && text.IndexOf('/', 1) > 0;
    }

    /// <summary>The last part of a path; the text itself when it has no separator.</summary>
    internal static string FileName(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        var name = cut < 0 ? trimmed : trimmed[(cut + 1)..];
        return name.Length == 0 || name.EndsWith(':') ? "(path removed)" : name;
    }

    private static void Walk(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (obj[key] is JsonValue value && Clean(value) is { } cleaned) obj[key] = cleaned;
                    else if (obj[key] is { } child) Walk(child);
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue value && Clean(value) is { } cleaned) array[i] = cleaned;
                    else if (array[i] is { } child) Walk(child);
                }

                break;
        }
    }

    private static JsonValue? Clean(JsonValue value) =>
        value.TryGetValue<string>(out var text) && IsFullPath(text) ? JsonValue.Create(FileName(text)) : null;
}
