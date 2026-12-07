using System.Text.Json;

namespace Sptb.Desktop.Project;

/// <summary>The list of recently used project files (most recent first).</summary>
public interface IRecentProjects
{
    /// <summary>Gets the saved paths, most recent first. A missing or damaged file gives an empty list.</summary>
    IReadOnlyList<string> Load();

    /// <summary>Puts <paramref name="path"/> at the top (an earlier entry for the same file is removed; the list keeps the newest few).</summary>
    void Add(string path);

    /// <summary>Removes <paramref name="path"/> (for example when the file is gone).</summary>
    void Remove(string path);
}

/// <summary>
/// <see cref="IRecentProjects"/> in <c>%LOCALAPPDATA%\SPTRACKBALL\recent.json</c> (T31). The file only remembers where projects are; losing it loses nothing. Every save writes a
/// new file next to it, flushes it to disk and swaps it in (never a half-written <c>recent.json</c>).
/// </summary>
public sealed class RecentProjectsStore : IRecentProjects
{
    /// <summary>How many projects the list keeps.</summary>
    public const int MaxEntries = 10;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _file;
    private readonly Lock _gate = new();

    /// <summary>Creates the store over <paramref name="filePath"/>.</summary>
    public RecentProjectsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _file = filePath;
    }

    /// <summary>Gets the default file: <c>%LOCALAPPDATA%\SPTRACKBALL\recent.json</c>.</summary>
    public static string DefaultPath => Path.Combine(AppDataFolder, "recent.json");

    /// <summary>Gets <c>%LOCALAPPDATA%\SPTRACKBALL</c> (the app's per-user settings folder, outside OneDrive).</summary>
    public static string AppDataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SPTRACKBALL");

    /// <inheritdoc/>
    public IReadOnlyList<string> Load()
    {
        lock (_gate)
        {
            return ReadAll();
        }
    }

    /// <inheritdoc/>
    public void Add(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            var list = ReadAll().Where(p => !Same(p, path)).ToList();
            list.Insert(0, path);
            Write(list.Take(MaxEntries).ToList());
        }
    }

    /// <inheritdoc/>
    public void Remove(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            var list = ReadAll();
            var kept = list.Where(p => !Same(p, path)).ToList();
            if (kept.Count != list.Count)
            {
                Write(kept);
            }
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private List<string> ReadAll()
    {
        try
        {
            if (!File.Exists(_file))
            {
                return [];
            }

            var document = JsonSerializer.Deserialize<RecentDocument>(File.ReadAllText(_file));
            return [.. (document?.Projects ?? []).Select(e => e?.Path).OfType<string>().Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p)).Take(MaxEntries)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged or unreadable list is only a convenience that is lost: start again empty.
            return [];
        }
    }

    private void Write(List<string> paths)
    {
        var directory = Path.GetDirectoryName(_file)!;
        Directory.CreateDirectory(directory);
        var document = new RecentDocument { Version = 1, Projects = [.. paths.Select(p => new RecentEntry { Path = p })] };
        var temp = Path.Combine(directory, Path.GetFileName(_file) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, document, Json);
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

    private sealed class RecentDocument
    {
        public int Version { get; set; }

        public List<RecentEntry> Projects { get; set; } = [];
    }

    private sealed class RecentEntry
    {
        public string Path { get; set; } = string.Empty;
    }
}
