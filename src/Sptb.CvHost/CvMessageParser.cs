using System.Globalization;
using System.Text.Json;

namespace Sptb.CvHost;

/// <summary>What <see cref="CvMessageParser.Parse"/> made of one stdout line.</summary>
internal enum CvLineKind
{
    /// <summary>Empty line: nothing to do, no sign of life.</summary>
    Empty,

    /// <summary>A valid message of a known type.</summary>
    Message,

    /// <summary>Valid JSON object with a <c>type</c> this host does not know (a later v1.x message): ignored, but it is a sign of life.</summary>
    UnknownType,

    /// <summary>Not a valid cv-io-v1 message.</summary>
    Invalid,
}

/// <summary>Reads one JSON Lines message of cv-io-v1 §4. Never throws on bad input.</summary>
internal static class CvMessageParser
{
    private const int MaxReportedLine = 200;

    /// <summary>Parses <paramref name="line"/>; <paramref name="event"/> is set for <see cref="CvLineKind.Message"/> and <paramref name="reason"/> for <see cref="CvLineKind.Invalid"/>.</summary>
    public static CvLineKind Parse(string? line, out CvEvent? @event, out string? reason)
    {
        @event = null;
        reason = null;
        if (string.IsNullOrWhiteSpace(line))
        {
            return CvLineKind.Empty;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException error)
        {
            reason = "not JSON: " + error.Message;
            return CvLineKind.Invalid;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                reason = "a message must be a JSON object";
                return CvLineKind.Invalid;
            }

            if (!root.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
            {
                reason = "the message has no string 'type'";
                return CvLineKind.Invalid;
            }

            try
            {
                @event = typeElement.GetString() switch
                {
                    "progress" => new CvProgress(
                        RequiredString(root, "stage"),
                        OptionalLong(root, "done"),
                        OptionalLong(root, "total"),
                        OptionalLong(root, "frame"),
                        OptionalDouble(root, "fps"),
                        OptionalDouble(root, "eta_s")),
                    "started" => new CvStarted(
                        RequiredString(root, "contract"),
                        RequiredString(root, "video_id"),
                        RequiredLong(root, "total_frames"),
                        OptionalString(root, "device") ?? string.Empty,
                        OptionalStrings(root, "providers"),
                        OptionalLong(root, "resume_from") ?? 0),
                    "warning" => new CvWarning(RequiredString(root, "code"), OptionalString(root, "message") ?? string.Empty),
                    "completed" => new CvCompleted(RequiredString(root, "out_dir"), RequiredLong(root, "frames_done"), OptionalDouble(root, "elapsed_s") ?? 0.0),
                    "cancelled" => new CvCancelled(RequiredLong(root, "frames_done"), OptionalBool(root, "resumable") ?? false),
                    "failed" => new CvFailed(RequiredString(root, "code"), OptionalString(root, "message") ?? string.Empty, OptionalBool(root, "resumable") ?? false),
                    _ => null,
                };
            }
            catch (FormatException error)
            {
                reason = error.Message;
                return CvLineKind.Invalid;
            }

            return @event is null ? CvLineKind.UnknownType : CvLineKind.Message;
        }
    }

    /// <summary>A line cut to what an error report should carry.</summary>
    public static string Shorten(string? line)
    {
        var text = line ?? string.Empty;
        return text.Length <= MaxReportedLine ? text : text[..MaxReportedLine] + "...";
    }

    private static string RequiredString(JsonElement root, string name) =>
        OptionalString(root, name) ?? throw new FormatException($"field '{name}' is missing or null");

    private static string? OptionalString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new FormatException($"field '{name}' must be a string");
    }

    private static long RequiredLong(JsonElement root, string name) =>
        OptionalLong(root, name) ?? throw new FormatException($"field '{name}' is missing or null");

    private static long? OptionalLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number) throw new FormatException($"field '{name}' must be a number");
        if (value.TryGetInt64(out var whole)) return whole;
        // The CV may write a whole number as 12.0; anything else is not a count.
        if (value.TryGetDouble(out var real) && Math.Abs(real) < 9e15 && real == Math.Floor(real)) return (long)real;
        throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"field '{name}' must be a whole number"));
    }

    private static double? OptionalDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || !double.IsFinite(number))
            throw new FormatException($"field '{name}' must be a finite number");
        return number;
    }

    private static bool? OptionalBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw new FormatException($"field '{name}' must be true or false");
    }

    private static List<string> OptionalStrings(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return [];
        if (value.ValueKind != JsonValueKind.Array) throw new FormatException($"field '{name}' must be an array");
        var items = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw new FormatException($"field '{name}' must contain strings only");
            items.Add(item.GetString()!);
        }

        return items;
    }
}
