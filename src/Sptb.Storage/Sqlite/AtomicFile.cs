// Adapted from SportScout v2 src/SportScout.EngineHost/Startup/AtomicFile.cs (read-only reference, F-01): namespace changed, made internal,
// the temp sweep and stage hooks removed, and a "publish an already written temp file" entry added for the SQLite backup.
namespace Sptb.Storage.Sqlite;

/// <summary>
/// Writes a file that is not the live project database atomically: a temp file next to the destination is flushed to disk and then replaces the
/// destination in one step. A failure at any point leaves the old destination whole and removes the temp file.
/// </summary>
internal static class AtomicFile
{
    /// <summary>A temp path next to <paramref name="destination"/>: <c>.&lt;name&gt;.&lt;32 hex&gt;.tmp</c>.</summary>
    public static string TempPathFor(string destination)
    {
        var folder = Path.GetDirectoryName(destination) ?? throw new ArgumentException("The destination must be a file path.", nameof(destination));
        return Path.Combine(folder, "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
    }

    /// <summary>Flushes <paramref name="temp"/> to disk and moves it over <paramref name="destination"/>; removes the temp file on failure.</summary>
    public static void Publish(string temp, string destination)
    {
        var published = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, destination, overwrite: true);
            published = true;
        }
        finally
        {
            if (!published) TryDelete(temp);
        }
    }

    /// <summary>Deletes a file and its SQLite sidecars, ignoring failures (the original failure is the one that matters).</summary>
    public static void TryDelete(string path)
    {
        foreach (var file in new[] { path, path + "-journal", path + "-wal", path + "-shm" })
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Left behind: a hidden ".*.tmp" file next to the project; never hides the original failure.
            }
        }
    }
}
