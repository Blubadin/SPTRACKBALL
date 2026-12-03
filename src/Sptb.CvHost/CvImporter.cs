using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.CvHost;

/// <summary>What <see cref="CvImporter.ImportAsync(ProjectStore, VerifiedVideo, CvRunResult, CvTeamMapping, string, CancellationToken)"/> did.</summary>
public enum CvImportStatus
{
    /// <summary>The run is in the project.</summary>
    Imported,

    /// <summary>Storage refused the run (<see cref="CvImportOutcome.ErrorCode"/> is its ST-* code) or the file system failed (<see cref="CvHostErrorCodes.Io"/>); the project is unchanged.</summary>
    Rejected,

    /// <summary>The run did not end completed or cancelled, so Storage was not asked.</summary>
    NotImportable,
}

/// <summary>Result of an import attempt.</summary>
public sealed record CvImportOutcome
{
    /// <summary>What happened.</summary>
    public required CvImportStatus Status { get; init; }

    /// <summary>Storage's report when <see cref="Status"/> is <see cref="CvImportStatus.Imported"/>.</summary>
    public CvImportResult? Result { get; init; }

    /// <summary>The ST-* code (<see cref="StorageErrorCodes"/>), or <see cref="CvHostErrorCodes.Io"/> for a file system error, when <see cref="Status"/> is <see cref="CvImportStatus.Rejected"/>; the UI maps it to its TH/EN text.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>English diagnostic text.</summary>
    public string? Message { get; init; }
}

/// <summary>
/// Imports a finished run into the project (T15 item 7). Storage holds its single writer lock for the whole transaction, so tag edits from the UI wait
/// until the import is done: show an "importing" state (T06 handoff S4). The call is moved off the caller's thread and synchronization context.
/// </summary>
public static class CvImporter
{
    /// <summary>
    /// Imports <paramref name="run"/> (completed, or cancelled: only the frames done) through <see cref="ProjectStore.ImportCvRunAsync"/>. A run of any other
    /// kind is not imported and Storage is not called. A refusal by Storage is returned as <see cref="CvImportStatus.Rejected"/> with its ST-* code.
    /// A cancelled run is refused with <c>ST-CV-FRAMECOUNT</c> unless <paramref name="video"/> carries the app's own decoded frame count (T06 item 5).
    /// </summary>
    public static Task<CvImportOutcome> ImportAsync(ProjectStore store, VerifiedVideo video, CvRunResult run, CvTeamMapping mapping, string actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        return ImportAsync(store.ImportCvRunAsync, video, run, mapping, actor, cancellationToken);
    }

    internal static async Task<CvImportOutcome> ImportAsync(
        Func<VerifiedVideo, string, CvTeamMapping, string, CancellationToken, Task<CvImportResult>> import,
        VerifiedVideo video,
        CvRunResult run,
        CvTeamMapping mapping,
        string actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(mapping);
        if (!run.IsImportable)
        {
            return new CvImportOutcome { Status = CvImportStatus.NotImportable, Message = $"A run that ended as {run.Kind} is not imported." };
        }

        try
        {
            // Task.Run: the manifest and parts are read and one transaction is written; none of that may run on the UI thread.
            var result = await Task.Run(() => import(video, run.OutDir, mapping, actor, cancellationToken), cancellationToken).ConfigureAwait(false);
            return new CvImportOutcome { Status = CvImportStatus.Imported, Result = result };
        }
        catch (StorageException error)
        {
            return new CvImportOutcome { Status = CvImportStatus.Rejected, ErrorCode = error.Code, Message = error.Message };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Not a Storage refusal (those are StorageException): the file system failed under us (run folder, project file). The project is unchanged
            // because the import is one transaction; the UI shows the text of CvHostErrorCodes.Io.
            return new CvImportOutcome { Status = CvImportStatus.Rejected, ErrorCode = CvHostErrorCodes.Io, Message = error.Message };
        }
    }
}

/// <summary>A run and what happened to its result.</summary>
/// <param name="Run">How the run ended.</param>
/// <param name="Import">What the import did; <see cref="CvImportStatus.NotImportable"/> when the run was not completed or cancelled.</param>
public sealed record CvPipelineResult(CvRunResult Run, CvImportOutcome Import);

/// <summary>Run, then import (what the "run CV" button of T15-UI needs).</summary>
public static class CvPipeline
{
    /// <summary>
    /// Runs the CV and imports the result. <paramref name="cancellationToken"/> only stops the run (the run then ends as cancelled and its finished part is
    /// imported); the import itself is short and transactional and is not interrupted by it.
    /// </summary>
    public static async Task<CvPipelineResult> RunAndImportAsync(
        CvRunRequest request,
        ProjectStore store,
        VerifiedVideo video,
        CvTeamMapping mapping,
        string actor,
        CvHostOptions? options = null,
        IProgress<CvEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        var run = await CvRunner.RunAsync(request, options, progress, cancellationToken).ConfigureAwait(false);
        var import = await CvImporter.ImportAsync(store, video, run, mapping, actor, CancellationToken.None).ConfigureAwait(false);
        return new CvPipelineResult(run, import);
    }
}
