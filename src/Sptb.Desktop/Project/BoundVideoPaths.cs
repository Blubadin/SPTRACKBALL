using System.Text.Json;
using Sptb.Domain;

namespace Sptb.Desktop.Project;

/// <summary>Where this computer keeps the videos of a project (the files are not inside the project file).</summary>
public interface IBoundVideoPaths
{
    /// <summary>Gets the videos this computer bound to project <paramref name="projectId"/>: id (64 lower-case hex) to the file path last known to be right.</summary>
    IReadOnlyDictionary<string, string> VideosOf(Guid projectId);

    /// <summary>Remembers where <paramref name="videoId"/> of project <paramref name="projectId"/> is on this computer.</summary>
    void Remember(Guid projectId, VideoId videoId, string path);
}

/// <summary>
/// <see cref="IBoundVideoPaths"/> in <c>%LOCALAPPDATA%\SPTRACKBALL\video-paths.json</c>. This is a per-computer index, not project data: Storage (T06) has no call that lists
/// the bound videos or changes the path of one, so the app remembers which videos it bound here and where they are, then asks Storage for the facts of each
/// (<c>GetVideo</c>). A video Storage does not know is ignored, so a wrong entry can never make the app show or trust a video the project does not have.
/// Saved atomically like the recent list.
/// </summary>
public sealed class BoundVideoPaths : IBoundVideoPaths
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _file;
    private readonly Lock _gate = new();

    /// <summary>Creates the index over <paramref name="filePath"/>.</summary>
    public BoundVideoPaths(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _file = filePath;
    }

    /// <summary>Gets the default file: <c>%LOCALAPPDATA%\SPTRACKBALL\video-paths.json</c>.</summary>
    public static string DefaultPath => Path.Combine(RecentProjectsStore.AppDataFolder, "video-paths.json");

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> VideosOf(Guid projectId)
    {
        lock (_gate)
        {
            var all = ReadAll();
            return all.TryGetValue(projectId.ToString("D"), out var videos)
                ? new Dictionary<string, string>(videos, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    /// <inheritdoc/>
    public void Remember(Guid projectId, VideoId videoId, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            var all = ReadAll();
            var key = projectId.ToString("D");
            if (!all.TryGetValue(key, out var videos))
            {
                videos = new Dictionary<string, string>(StringComparer.Ordinal);
                all[key] = videos;
            }

            videos[videoId.Hex] = path;
            Write(all);
        }
    }

    private Dictionary<string, Dictionary<string, string>> ReadAll()
    {
        try
        {
            if (!File.Exists(_file))
            {
                return new(StringComparer.Ordinal);
            }

            var document = JsonSerializer.Deserialize<Document>(File.ReadAllText(_file));
            return document?.Projects ?? new(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(StringComparer.Ordinal);
        }
    }

    private void Write(Dictionary<string, Dictionary<string, string>> all)
    {
        var directory = Path.GetDirectoryName(_file)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetFileName(_file) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new Document { Version = 1, Projects = all }, Json);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, _file, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch (IOException)
            {
                // The temporary file stays; it is never read.
            }

            throw;
        }
    }

    private sealed class Document
    {
        public int Version { get; set; }

        public Dictionary<string, Dictionary<string, string>> Projects { get; set; } = new(StringComparer.Ordinal);
    }
}
