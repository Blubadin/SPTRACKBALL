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

            MoveWriteThrough(temp, destination);
            published = true;
        }
        finally
        {
            if (!published) TryDelete(temp);
        }
    }

    /// <summary>
    /// Replaces <paramref name="destination"/> with <paramref name="source"/> and returns only after the rename itself is on disk
    /// (<c>MoveFileEx</c> with <c>MOVEFILE_WRITE_THROUGH</c>; review nit: <see cref="File.Move(string, string, bool)"/> can return before the directory
    /// entry is flushed, so a power cut right after a migration could lose the backup's new name).
    /// </summary>
    private static void MoveWriteThrough(string source, string destination)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.Move(source, destination, overwrite: true);
            return;
        }

        if (!NativeMethods.MoveFileExW(source, destination, NativeMethods.MoveFileReplaceExisting | NativeMethods.MoveFileWriteThrough))
            throw new IOException("The backup file could not be moved into place.", System.Runtime.InteropServices.Marshal.GetHRForLastWin32Error());
    }

    private static class NativeMethods
    {
        public const uint MoveFileReplaceExisting = 0x1;
        public const uint MoveFileWriteThrough = 0x8;

        [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "SYSLIB1054:Use 'LibraryImportAttribute' instead of 'DllImportAttribute' to generate P/Invoke marshalling code at compile time",
            Justification = "LibraryImport needs AllowUnsafeBlocks; Sptb.Storage stays free of unsafe code (same choice as SportScout v2).")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        public static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);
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
