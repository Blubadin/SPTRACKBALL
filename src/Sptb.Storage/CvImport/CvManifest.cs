using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sptb.Storage.CvImport;

/// <summary>The parts of <c>manifest.json</c> (cv-io-v1 §7) the import needs. The whole text is kept in <c>CvRun.ManifestJson</c>.</summary>
internal sealed record CvManifest(
    string Json,
    string Contract,
    int ContractMajor,
    string Status,
    string VideoId,
    long Width,
    long Height,
    long IndexFrameCount,
    long? DecodedFrameCount,
    string PtsSha256,
    long FramesStart,
    long FramesEnd,
    IReadOnlyList<string> TrackParts,
    IReadOnlyList<string> TeamParts,
    IReadOnlyList<string> BallParts)
{
    /// <summary>Parses the manifest; any missing or ill-typed field is <see cref="StorageErrorCodes.CvManifestUnreadable"/>.</summary>
    public static CvManifest Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var contract = root.GetProperty("contract").GetString() ?? throw Bad("contract");
            var video = root.GetProperty("video");
            var frames = root.GetProperty("frames_done");
            var parts = root.GetProperty("parts");
            var decoded = video.TryGetProperty("decoded_frame_count", out var d) && d.ValueKind != JsonValueKind.Null ? d.GetInt64() : (long?)null;
            return new CvManifest(
                json,
                contract,
                ContractMajorOf(contract),
                root.GetProperty("status").GetString() ?? throw Bad("status"),
                video.GetProperty("video_id").GetString() ?? throw Bad("video.video_id"),
                video.GetProperty("width").GetInt64(),
                video.GetProperty("height").GetInt64(),
                video.GetProperty("index_frame_count").GetInt64(),
                decoded,
                video.GetProperty("pts_sha256").GetString() ?? throw Bad("video.pts_sha256"),
                frames.GetProperty("start").GetInt64(),
                frames.GetProperty("end").GetInt64(),
                Names(parts, "tracks"),
                Names(parts, "teams"),
                Names(parts, "ball"));
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new StorageException(StorageErrorCodes.CvManifestUnreadable, "manifest.json is not a cv-io-v1 manifest (missing or ill-typed field).", error);
        }
    }

    /// <summary>Major version of <c>cv-io-vN[.M]</c>; 0 when the text does not have that form.</summary>
    internal static int ContractMajorOf(string contract)
    {
        var match = Regex.Match(contract, @"^cv-io-v(\d+)(\.\d+)?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return match.Success && int.TryParse(match.Groups[1].Value, out var major) ? major : 0;
    }

    private static List<string> Names(JsonElement parts, string kind)
    {
        if (!parts.TryGetProperty(kind, out var list) || list.ValueKind == JsonValueKind.Null) return [];
        return list.EnumerateArray().Select(e => e.GetString() ?? throw Bad("parts." + kind)).ToList();
    }

    private static FormatException Bad(string field) => new($"manifest field {field} is null");
}
