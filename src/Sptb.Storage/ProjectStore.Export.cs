using Sptb.Storage.Export;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    /// <summary>
    /// Exports the raw data of a match (T23, docs/contracts/export-v1.md): CSV and/or Parquet tables, a data dictionary (Thai and English), a manifest with SHA-256 of every file, and optionally Hudl Sportscode XML.
    /// Read-only: it changes nothing in the project, and it reads everything in ONE read transaction, so the files agree with each other. Synchronous: call it off the UI thread. The files are written to a hidden folder next
    /// to <see cref="ExportRequest.DestinationFolder"/> and that folder is renamed at the very end, so a cancelled (<see cref="OperationCanceledException"/>) or failed export leaves nothing in the destination.
    /// </summary>
    /// <param name="request">What to export and where.</param>
    /// <param name="progress">Receives progress (null: none).</param>
    /// <param name="cancellationToken">Cancels the export; it is looked at every few thousand rows and before the last rename.</param>
    /// <returns>The files written.</returns>
    public ExportResult ExportData(ExportRequest request, IProgress<ExportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Derivations);
        cancellationToken.ThrowIfCancellationRequested();
        if (!request.Csv && !request.Parquet) throw new StorageException(ExportErrorCodes.NothingToWrite, "Choose CSV, Parquet or both.");
        if (string.IsNullOrWhiteSpace(request.DestinationFolder) || !Path.IsPathRooted(request.DestinationFolder))
            throw new StorageException(ExportErrorCodes.DestinationInvalid, "The destination folder must be a full path.");

        var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.DestinationFolder));
        var parent = Path.GetDirectoryName(destination) ?? throw new StorageException(ExportErrorCodes.DestinationInvalid, "The destination folder has no parent folder.");
        CheckDestination(destination);
        try
        {
            Directory.CreateDirectory(parent);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new StorageException(ExportErrorCodes.DestinationInvalid, "The parent folder of the destination cannot be made.", error);
        }

        var temp = Path.Combine(parent, ".sptb-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            var sink = new ExportProgressSink(progress);
            var now = Now;
            var result = _db.Read((c, t) => new ExportJob(c, t, request, now, sink, temp, cancellationToken).Run());
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new ExportProgress("finishing", null, 0, 0));
            Place(temp, destination, parent);
            return result with { Folder = destination };
        }
        catch
        {
            DeleteQuietly(temp);
            throw;
        }
    }

    /// <summary>The destination may be missing, empty, or an earlier export of this format (replaced as a whole). Anything else is refused before any work is done.</summary>
    private static void CheckDestination(string destination)
    {
        if (File.Exists(destination)) throw new StorageException(ExportErrorCodes.DestinationNotEmpty, "The destination is a file, not a folder.");
        if (!Directory.Exists(destination)) return;
        if (!Directory.EnumerateFileSystemEntries(destination).Any()) return;
        if (!IsEarlierExport(destination))
            throw new StorageException(ExportErrorCodes.DestinationNotEmpty, "The destination folder is not empty and is not an earlier export of this program; nothing was written. Choose an empty or new folder.");
    }

    private static bool IsEarlierExport(string folder)
    {
        var manifest = Path.Combine(folder, ExportConstants.ManifestFileName);
        if (!File.Exists(manifest)) return false;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(manifest));
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty("export_format", out var format)
                && format.ValueKind == System.Text.Json.JsonValueKind.String
                && (format.GetString() ?? string.Empty).StartsWith("sptb-export-", StringComparison.Ordinal);
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Moves the finished folder to its name. An earlier export (or an empty folder) there is moved aside first and deleted after the new one is in place.</summary>
    private static void Place(string temp, string destination, string parent)
    {
        CheckDestination(destination);
        string? aside = null;
        if (Directory.Exists(destination))
        {
            if (Directory.EnumerateFileSystemEntries(destination).Any())
            {
                aside = Path.Combine(parent, ".sptb-old-" + Guid.NewGuid().ToString("N"));
                Directory.Move(destination, aside);
            }
            else
            {
                Directory.Delete(destination);
            }
        }

        try
        {
            Directory.Move(temp, destination);
        }
        catch
        {
            if (aside is not null && !Directory.Exists(destination)) Directory.Move(aside, destination);
            throw;
        }

        if (aside is not null) DeleteQuietly(aside);
    }

    private static void DeleteQuietly(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A hidden leftover folder is harmless; the export itself already succeeded or failed with its own error.
        }
    }
}
