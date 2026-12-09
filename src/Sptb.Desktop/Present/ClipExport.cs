using System.Globalization;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;

namespace Sptb.Desktop.Present;

/// <summary>An event read from the project together with the button and video its clip depends on, and the clip. Call it off the UI thread: it reads the store.</summary>
/// <param name="EventId">The event the playlist item points at.</param>
/// <param name="Event">The newest stored event (deleted ones included); null when it is gone.</param>
/// <param name="Plan">The clip, or why there is none.</param>
public sealed record ResolvedClip(Guid EventId, Event? Event, ClipPlan Plan)
{
    /// <summary>Reads the newest stored event, the button version it was tagged with and its video, and plans the clip.</summary>
    public static ResolvedClip Read(ProjectStore store, Guid eventId)
    {
        ArgumentNullException.ThrowIfNull(store);
        var ev = store.GetEvent(eventId);
        var button = ev is null ? null : store.GetButton(ev.TemplateId, ev.TemplateVersion, ev.Code);
        var video = ev is null ? null : store.GetVideo(ev.VideoId);
        return new ResolvedClip(eventId, ev, ClipPlanBuilder.Plan(ev, button, video));
    }
}

/// <summary>One clip to write: frames [<see cref="StartFrame"/>, <see cref="EndFrame"/>] of the video, into <see cref="OutputPath"/>.</summary>
/// <param name="Sequence">1, 2, 3, ... among the clips that are written (it is the number in the file name).</param>
/// <param name="EventId">The event.</param>
/// <param name="Code">Button code of the event.</param>
/// <param name="VideoId">The video the frames come from.</param>
/// <param name="StartFrame">First frame of the clip.</param>
/// <param name="EndFrame">Last frame of the clip.</param>
/// <param name="EventFrame">First frame of the event (the file name's time).</param>
/// <param name="FileName">File name: <c>&lt;sequence&gt;_&lt;code&gt;_&lt;minutes&gt;-&lt;seconds&gt;.mp4</c>.</param>
/// <param name="OutputPath">Absolute path of the file.</param>
public sealed record ClipExportJob(int Sequence, Guid EventId, string Code, VideoId VideoId, long StartFrame, long EndFrame, long EventFrame, string FileName, string OutputPath);

/// <summary>A playlist item that is not exported, and why.</summary>
/// <param name="EventId">The event.</param>
/// <param name="Code">Button code (the stored one, or the playlist's copy when the event is gone).</param>
/// <param name="Problem">The reason.</param>
public sealed record SkippedClip(Guid EventId, string Code, ClipPlanProblem Problem);

/// <summary>What an export of a playlist will write and what it leaves out.</summary>
/// <param name="Jobs">The clips, in playlist order.</param>
/// <param name="Skipped">Playlist items without a clip (deleted event, video not in the project, ...).</param>
public sealed record ClipExportPlan(IReadOnlyList<ClipExportJob> Jobs, IReadOnlyList<SkippedClip> Skipped)
{
    /// <summary>Plans an export of <paramref name="entries"/> into <paramref name="folder"/>. Every event is read again from the store, so a clip never uses an old copy of its span.</summary>
    public static ClipExportPlan Build(ProjectStore store, IEnumerable<PlaylistEntry> entries, string folder)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var jobs = new List<ClipExportJob>();
        var skipped = new List<SkippedClip>();
        foreach (var entry in entries)
        {
            var resolved = ResolvedClip.Read(store, entry.Item.EventId);
            if (!resolved.Plan.IsPlayable || resolved.Event is not { } ev || resolved.Plan.Range is not { } range || resolved.Plan.Timing is not { } timing)
            {
                skipped.Add(new SkippedClip(entry.Item.EventId, resolved.Event?.Code ?? entry.Event.Code, resolved.Plan.Problem));
                continue;
            }

            // An existing file is never overwritten: the clip gets the first free name "<name> (2).mp4", "<name> (3).mp4", ...
            var fileName = FreeName(folder, ClipPlanner.FileName(jobs.Count + 1, ev.Code, ev.Span.Start, timing));
            jobs.Add(new ClipExportJob(jobs.Count + 1, ev.Id, ev.Code, ev.VideoId, range.Span.Start, range.Span.End, ev.Span.Start, fileName, Path.Combine(folder, fileName)));
        }

        return new ClipExportPlan(jobs, skipped);
    }

    /// <summary>Returns <paramref name="fileName"/> when nothing of that name (or of its unfinished <c>.partial</c>) is in <paramref name="folder"/>, else the name with the first free " (n)" before the extension.</summary>
    internal static string FreeName(string folder, string fileName)
    {
        static bool Taken(string folder, string name) => File.Exists(Path.Combine(folder, name)) || File.Exists(Path.Combine(folder, name + ".partial")) || Directory.Exists(Path.Combine(folder, name));
        if (!Taken(folder, fileName))
        {
            return fileName;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var n = 2; ; n++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{stem} ({n}){extension}");
            if (!Taken(folder, candidate))
            {
                return candidate;
            }
        }
    }
}

/// <summary>How a clip of the queue ended.</summary>
public enum ClipJobStatus
{
    /// <summary>The clip was written.</summary>
    Done,

    /// <summary>The clip failed (the error is kept).</summary>
    Failed,

    /// <summary>The clip was being written when the export was cancelled; nothing of it is left.</summary>
    Cancelled,

    /// <summary>The queue ended before this clip.</summary>
    NotStarted,
}

/// <summary>The result of one clip.</summary>
/// <param name="Job">The clip.</param>
/// <param name="Status">How it ended.</param>
/// <param name="EncoderUsed">The encoder that wrote it (can differ from the one asked for); null unless <see cref="ClipJobStatus.Done"/>.</param>
/// <param name="Error">Why it failed; null unless <see cref="ClipJobStatus.Failed"/>. A <see cref="ClipExportException"/> lists every encoder tried.</param>
public sealed record ClipJobResult(ClipExportJob Job, ClipJobStatus Status, ClipEncoder? EncoderUsed, Exception? Error);

/// <summary>Where the queue is.</summary>
/// <param name="JobIndex">0-based index of the clip being written.</param>
/// <param name="JobCount">How many clips the queue has.</param>
/// <param name="JobFraction">0 to 1 within the clip.</param>
public readonly record struct ClipExportProgress(int JobIndex, int JobCount, double JobFraction)
{
    /// <summary>0 to 1 over the whole queue.</summary>
    public double OverallFraction => JobCount <= 0 ? 0 : Math.Clamp((JobIndex + JobFraction) / JobCount, 0, 1);
}

/// <summary>How a run of the queue ended.</summary>
/// <param name="Results">One entry per clip, in order.</param>
/// <param name="WasCancelled">The caller cancelled.</param>
/// <param name="StoppedAfterFailure">No encoder could write a clip, so the rest was not tried.</param>
/// <param name="StoppedAfterRepeatedFailure">Three clips in a row failed with the same error, so the rest was not tried.</param>
public sealed record ClipExportSummary(IReadOnlyList<ClipJobResult> Results, bool WasCancelled, bool StoppedAfterFailure, bool StoppedAfterRepeatedFailure = false)
{
    /// <summary>Clips that were written.</summary>
    public int DoneCount => Results.Count(r => r.Status == ClipJobStatus.Done);
}

/// <summary>Writes one clip: opens the right video if needed and calls <see cref="IVideoPlayer.ExportClipAsync"/>. Returns the encoder that was used.</summary>
/// <param name="job">The clip.</param>
/// <param name="preferred">The encoder to try first.</param>
/// <param name="progress">0 to 1 within the clip; may be called from any thread.</param>
/// <param name="cancellationToken">Cancels the clip; it must then leave no file of that name behind.</param>
public delegate Task<ClipEncoder> ClipExportFunc(ClipExportJob job, ClipEncoder preferred, IProgress<double>? progress, CancellationToken cancellationToken);

/// <summary>
/// Exports clips one at a time (T11 item 4). The work is done by a <see cref="ClipExportFunc"/>; the queue adds the order, the progress, the cancel and the clean-up: after a clip
/// that did not finish, no <c>.partial</c> file and no new file of that name is left. A clip that fails for its own reason does not stop the others; when no encoder can write
/// a clip (<see cref="ClipExportException"/>) the rest would fail the same way, so the queue stops. Context free: it never touches the UI thread.
/// </summary>
public sealed class ClipExportBatch(ClipExportFunc export)
{
    private readonly ClipExportFunc _export = export ?? throw new ArgumentNullException(nameof(export));

    /// <summary>Runs <paramref name="jobs"/> in order. Never throws for a failed or cancelled clip: the summary says what happened.</summary>
    public async Task<ClipExportSummary> RunAsync(IReadOnlyList<ClipExportJob> jobs, ClipEncoder preferred, IProgress<ClipExportProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var results = new List<ClipJobResult>(jobs.Count);
        var cancelled = false;
        var stoppedAfterFailure = false;
        var stoppedAfterRepeatedFailure = false;
        string? lastFailure = null;
        var sameFailureCount = 0;
        for (var i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            if (cancelled || stoppedAfterFailure || stoppedAfterRepeatedFailure || cancellationToken.IsCancellationRequested)
            {
                cancelled |= cancellationToken.IsCancellationRequested;
                results.Add(new ClipJobResult(job, ClipJobStatus.NotStarted, null, null));
                continue;
            }

            var index = i;
            var existedBefore = File.Exists(job.OutputPath);
            progress?.Report(new ClipExportProgress(index, jobs.Count, 0));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(job.OutputPath) ?? throw new ArgumentException("The output path has no folder.", nameof(jobs)));
                var jobProgress = new DirectProgress(fraction => progress?.Report(new ClipExportProgress(index, jobs.Count, Math.Clamp(fraction, 0, 1))));
                var used = await _export(job, preferred, jobProgress, cancellationToken).ConfigureAwait(false);
                results.Add(new ClipJobResult(job, ClipJobStatus.Done, used, null));
                progress?.Report(new ClipExportProgress(index, jobs.Count, 1));
                lastFailure = null;
                sameFailureCount = 0;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CleanUp(job, existedBefore);
                results.Add(new ClipJobResult(job, ClipJobStatus.Cancelled, null, null));
                cancelled = true;
            }
            catch (ClipExportException error)
            {
                CleanUp(job, existedBefore);
                results.Add(new ClipJobResult(job, ClipJobStatus.Failed, null, error));
                stoppedAfterFailure = true;
            }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // One clip failed for its own reason (video not available, disk full, ...): keep the reason and go on with the next clip.
                CleanUp(job, existedBefore);
                results.Add(new ClipJobResult(job, ClipJobStatus.Failed, null, error));
                var signature = FailureSignature(error, job);
                sameFailureCount = signature == lastFailure ? sameFailureCount + 1 : 1;
                lastFailure = signature;
                stoppedAfterRepeatedFailure = sameFailureCount >= RepeatedFailureLimit;
            }
        }

        return new ClipExportSummary(results, cancelled, stoppedAfterFailure, stoppedAfterRepeatedFailure);
    }

    /// <summary>The same error this many times in a row stops the queue: the rest would fail the same way (a folder that cannot be written, a full disk).</summary>
    private const int RepeatedFailureLimit = 3;

    /// <summary>What makes two failures "the same error": the exception type and its message with this clip's file name taken out (a path error names the file of every clip).</summary>
    private static string FailureSignature(Exception error, ClipExportJob job) =>
        error.GetType().FullName + "|" + error.Message.Replace(job.OutputPath, "<file>", StringComparison.OrdinalIgnoreCase).Replace(job.FileName, "<file>", StringComparison.OrdinalIgnoreCase);

    /// <summary>After a clip that did not finish: no half-written file may stay under a name that looks like a clip.</summary>
    private static void CleanUp(ClipExportJob job, bool targetExistedBefore)
    {
        TryDelete(job.OutputPath + ".partial");
        if (!targetExistedBefore)
        {
            TryDelete(job.OutputPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A file that cannot be removed now (a scanner holds it) is reported by the next run's overwrite, not here.
        }
    }

    private sealed class DirectProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

/// <summary>Text helpers for the clip list and the export result.</summary>
internal static class ClipText
{
    /// <summary>mm:ss at <paramref name="frame"/> from the exact rate; UNKNOWN as "--:--" when the video is not bound.</summary>
    public static string TimeAt(long frame, ClipVideoTiming? timing)
    {
        if (timing is not { } t)
        {
            return "--:--";
        }

        var seconds = ClipPlanner.WholeSecondsAt(frame, t);
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:D2}:{seconds % 60:D2}");
    }
}
