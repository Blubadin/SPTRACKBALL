using System.Diagnostics;
using System.Globalization;
using Sptb.Analytics.Projection;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Domain;
using Sptb.Storage;
using StoredVideo = Sptb.Domain.Video;

namespace Sptb.Desktop.Projection;

/// <summary>Where the background calculation of pitch positions stands (T16m).</summary>
public enum PitchProjectionPhase
{
    /// <summary>Nothing has been asked yet (no project open).</summary>
    Idle,

    /// <summary>The positions are being calculated.</summary>
    Computing,

    /// <summary>Every video's positions were calculated for the current inputs.</summary>
    UpToDate,

    /// <summary>Calculated, but no calibration can be used (yet), so every position is UNKNOWN(NoCalibration).</summary>
    NoCalibration,

    /// <summary>A person stopped the calculation; the positions are partly new and partly old until it is run again.</summary>
    Cancelled,

    /// <summary>The calculation failed (the project file could not be read or written); it can be run again.</summary>
    Failed,
}

/// <summary>The frames of a video whose pitch positions were just written (so a cache that holds them must forget them).</summary>
/// <param name="VideoId">The video.</param>
/// <param name="StartFrame">First frame written.</param>
/// <param name="EndFrame">Last frame written.</param>
public sealed class PitchFramesWrittenEventArgs(VideoId videoId, long startFrame, long endFrame) : EventArgs
{
    /// <summary>Gets the video.</summary>
    public VideoId VideoId { get; } = videoId;

    /// <summary>Gets the first frame written.</summary>
    public long StartFrame { get; } = startFrame;

    /// <summary>Gets the last frame written.</summary>
    public long EndFrame { get; } = endFrame;
}

/// <summary>
/// Works out the pitch position (metres) of every track point from its foot point and the calibrations that are valid for the pitch size the match has confirmed, in the background (T16m, domain-v1.6).
/// <list type="bullet">
/// <item>Never on the UI thread: every Storage call and all arithmetic run on a pool thread. State changes reach the UI through <see cref="IUiDispatcher"/>.</item>
/// <item>One calculation at a time. <see cref="RequestRecompute"/> only sets a flag; the calculation compares the inputs (calibrations, pitch size, method version) with what each video was last
/// computed for (a SHA-256 fingerprint kept in the project) and skips a video whose fingerprint is the same. The fingerprint is stored only after every row of the video was written, so a
/// calculation that is cancelled or cut off by closing leaves none and the next one starts that video again and gets the same result.</item>
/// <item>A person's edit or a CV import that happens while a video is being calculated (<see cref="ProjectStore.GetTrackDataRevision"/>) makes the calculation refuse to claim it is complete; it runs again.</item>
/// </list>
/// </summary>
public sealed class PitchProjectionService : LocalizedObject, IDisposable
{
    /// <summary>Name written into the audit trail for the calculation.</summary>
    public const string Actor = "app:pitch-projection";

    /// <summary>Frames read and written at a time (about 44,000 rows for 22 tracks: well under the 50,000 rows of one write transaction).</summary>
    internal const int WindowFrames = 2000;

    private const int MaxAttemptsPerRequest = 5;
    private const int CancelCheckEveryRows = 2048;

    private readonly Func<ProjectStore?> _store;
    private readonly IUiDispatcher? _ui;
    private readonly object _gate = new();
    private readonly string _actor;
    private readonly Action<string> _log;

    private Task _loop = Task.CompletedTask;
    private CancellationTokenSource? _runCts;
    private bool _requested;
    private bool _userCancelled;
    private bool _stoppedQuietly;
    private long _requestSeq;
    private bool _shutdown;
    private bool _disposed;
    private bool _supersede;
    private bool _running;

    private PitchProjectionPhase _phase = PitchProjectionPhase.Idle;
    private double _progress;
    private int _percentShown = -1;
    private int _computedVideos;
    private int _skippedVideos;
    private int _runs;
    private int _failedWrites;
    private Func<string> _status = () => string.Empty;

    /// <summary>Creates the service.</summary>
    /// <param name="store">Gives the open project's store, or null when no project is open. It is called on pool threads.</param>
    /// <param name="ui">Queues property changes for the UI thread; null (tests) raises them where they happen.</param>
    /// <param name="actor">The name written in the audit trail.</param>
    /// <param name="log">Where the details of a failure go (one line per failure); null writes to the application log file <see cref="ProjectionLog"/>.</param>
    public PitchProjectionService(Func<ProjectStore?> store, IUiDispatcher? ui = null, string actor = Actor, Action<string>? log = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _ui = ui;
        _actor = actor;
        _log = log ?? ProjectionLog.Write;
        CancelCommand = new RelayCommand(_ => Cancel(), _ => IsBusy);
        RetryCommand = new RelayCommand(_ => Retry(), _ => CanRetry);
        _status = () => Text[Strings.ProjectionStatusIdle];
    }

    /// <summary>Raised on a pool thread right after the pitch positions of some frames were written (before the calculation is finished).</summary>
    public event EventHandler<PitchFramesWrittenEventArgs>? FramesWritten;

    /// <summary>Gets the command that stops the calculation (a person's wish: nothing runs again until <see cref="RetryCommand"/> or a change of the inputs).</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Gets the command that runs the calculation again after it was stopped or failed.</summary>
    public RelayCommand RetryCommand { get; }

    /// <summary>Gets the phase.</summary>
    public PitchProjectionPhase Phase => _phase;

    /// <summary>Gets a value indicating whether a calculation is running.</summary>
    public bool IsBusy => _phase == PitchProjectionPhase.Computing;

    /// <summary>Gets a value indicating whether the calculation was stopped or failed and can be run again.</summary>
    public bool CanRetry => _phase is PitchProjectionPhase.Cancelled or PitchProjectionPhase.Failed;

    /// <summary>Gets the progress of the calculation, 0 to 100 (whole percent), for a progress bar.</summary>
    public double ProgressPercent => Math.Clamp(Math.Floor(_progress * 100), 0, 100);

    /// <summary>Gets the status line in the current language.</summary>
    public string StatusText => _status();

    /// <summary>Gets a value indicating whether something is running that closing the window must wait for.</summary>
    public bool HasPendingWork
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    /// <summary>Gets how many videos were calculated (not skipped) since the service was made. For tests.</summary>
    internal int ComputedVideoCount => Volatile.Read(ref _computedVideos);

    /// <summary>Gets how many videos were skipped because their fingerprint was already stored. For tests.</summary>
    internal int SkippedVideoCount => Volatile.Read(ref _skippedVideos);

    /// <summary>Gets how many passes ran. For tests.</summary>
    internal int RunCount => Volatile.Read(ref _runs);

    /// <summary>Gets how many writes the project refused or failed. For tests.</summary>
    internal int FailedWriteCount => Volatile.Read(ref _failedWrites);

    /// <summary>
    /// Asks for the positions to be made current. Returns at once. Cheap to call too often: a video whose inputs did not change is skipped, and a call while a calculation runs only
    /// stops that calculation when the inputs really are different now.
    /// </summary>
    public void RequestRecompute()
    {
        lock (_gate)
        {
            if (_disposed || _shutdown)
            {
                return;
            }

            _userCancelled = false;
            _stoppedQuietly = false;
            _requested = true;
            _requestSeq++;
            if (!_running)
            {
                _running = true; // set here and cleared where the loop decides to stop, both under the lock: a request can never be left unanswered
                _loop = Task.Run(RunLoopAsync);
            }
        }
    }

    /// <summary>Stops the running calculation (it ends within a second); the positions stay as they were last written and no completed-for-these-inputs claim is made.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _userCancelled = true;
            _requested = false;
            _runCts?.Cancel();
        }
    }

    /// <summary>
    /// Stops the running calculation because the project is closing (not a person's wish): it ends within a second, no claim is made, nothing is queued, and the state goes back to idle instead of
    /// "stopped" (a person did not stop anything, and the next project must not start in a stopped state).
    /// </summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stoppedQuietly = true;
            _requested = false;
            _supersede = false;
            _runCts?.Cancel();
            if (!_running)
            {
                _percentShown = -1;
                SetPhase(PitchProjectionPhase.Idle, 0, () => Text[Strings.ProjectionStatusIdle]);
            }
        }
    }

    /// <summary>Runs the calculation again after it was stopped or failed.</summary>
    public void Retry() => RequestRecompute();

    /// <summary>Waits until no calculation is running or queued (for tests and for closing). Never throws.</summary>
    /// <returns>A task that ends then.</returns>
    public async Task WaitIdleAsync()
    {
        while (true)
        {
            Task loop;
            lock (_gate)
            {
                loop = _loop;
            }

            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Report("wait", error);
            }

            lock (_gate)
            {
                if (!_running)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Stops the calculation for good (the window is closing, a project is closing) and waits, at most 10 seconds, until it has ended. Nothing is written after it returns, and no completed claim is made
    /// for a video that was not finished. Never throws.
    /// </summary>
    /// <returns>A task that ends when the calculation has ended or the wait ran out.</returns>
    public async Task PrepareForShutdownAsync()
    {
        Task loop;
        lock (_gate)
        {
            _shutdown = true;
            _requested = false;
            _runCts?.Cancel();
            loop = _loop;
        }

        try
        {
            await loop.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Report("shutdown wait", error);
        }
    }

    /// <summary>
    /// Works out the pitch position of one track point at once (a person has just edited it, so it was reset to UNKNOWN), then asks for a full pass that makes the whole video current again.
    /// Returns false when the point could not be found or no calibration can be used for it (it stays UNKNOWN with its reason).
    /// </summary>
    /// <param name="videoId">The video.</param>
    /// <param name="trackId">The track.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>True when a known position was written.</returns>
    public async Task<bool> RecomputePointAsync(VideoId videoId, Guid trackId, long frame)
    {
        var done = await Task.Run(() =>
        {
            var store = _store();
            if (store is null || _disposed || _shutdown)
            {
                return false;
            }

            var projector = CreateProjector(store, videoId);
            if (projector is null)
            {
                return false;
            }

            var point = store.ListTrackPointsInRange(videoId, frame, frame).FirstOrDefault(p => p.TrackId == trackId);
            if (point is null)
            {
                return false;
            }

            var result = projector.Project(point.Frame, point.Foot);
            store.UpdatePitchPositions(videoId, [new PitchUpdate(point.TrackId, point.Frame, point.Foot, result.Pitch, result.InPitch)]);
            FramesWritten?.Invoke(this, new PitchFramesWrittenEventArgs(videoId, frame, frame));
            return result.Pitch.IsKnown;
        }).ConfigureAwait(false);
        RequestRecompute();
        return done;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _shutdown = true;
            _requested = false;
            _runCts?.Cancel();
        }
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged() => Raise(string.Empty);

    private static TrackPitchProjector? CreateProjector(ProjectStore store, VideoId videoId)
    {
        var video = store.GetVideo(videoId);
        return video is null ? null : CreateProjector(store, video);
    }

    private static TrackPitchProjector CreateProjector(ProjectStore store, StoredVideo video)
    {
        var match = ActiveMatchResolver.Resolve(store.ListMatches());
        var length = match?.PitchLength ?? Known.Unknown<double>(UnknownReason.NotTagged);
        var width = match?.PitchWidth ?? Known.Unknown<double>(UnknownReason.NotTagged);
        return TrackPitchProjector.Create(store.ListCalibrations(video.Id), length, width, video.Width, video.Height);
    }

    private async Task RunLoopAsync()
    {
        var attempts = 0;
        try
        {
            while (true)
            {
                CancellationTokenSource cts;
                lock (_gate)
                {
                    if (!_requested || _shutdown || _disposed)
                    {
                        _running = false;
                        return;
                    }

                    _requested = false;
                    _supersede = false;
                    cts = new CancellationTokenSource();
                    _runCts = cts;
                }

                Outcome outcome;
                try
                {
                    Interlocked.Increment(ref _runs);
                    outcome = await Task.Run(() => RunOnce(cts.Token), CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    lock (_gate)
                    {
                        _runCts = null;
                    }

                    cts.Dispose();
                }

                lock (_gate)
                {
                    if (_shutdown || _disposed)
                    {
                        _running = false;
                        return;
                    }

                    if (outcome == Outcome.Retry && attempts + 1 < MaxAttemptsPerRequest)
                    {
                        attempts++;
                        _requested = true;
                        continue;
                    }

                    if (outcome == Outcome.Retry)
                    {
                        outcome = Outcome.Failed; // edited again and again while it ran: give up and let a person run it again
                    }

                    if (_supersede && outcome == Outcome.Cancelled && !_userCancelled)
                    {
                        _requested = true;
                        continue; // the inputs changed while it ran: start again
                    }

                    if (_requested)
                    {
                        continue; // asked again while it ran, with inputs that were the same: one more cheap pass settles it
                    }

                    Finish(outcome);
                    _running = false;
                    return;
                }
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Report("loop failed", error);
            lock (_gate)
            {
                if (!_shutdown && !_disposed)
                {
                    Finish(Outcome.Failed);
                }

                _running = false;
            }
        }
    }

    private enum Outcome
    {
        UpToDate,
        NoCalibration,
        Cancelled,
        Failed,
        Retry,
    }

    private Outcome RunOnce(CancellationToken token)
    {
        var store = _store();
        if (store is null)
        {
            return Outcome.UpToDate;
        }

        try
        {
            SetPhase(PitchProjectionPhase.Computing, 0, () => Text[Strings.ProjectionStatusChecking]);
            var videos = store.ListVideos();
            var anyUsable = false;
            var plans = new List<(StoredVideo Video, TrackPitchProjector Projector)>();
            foreach (var video in videos)
            {
                token.ThrowIfCancellationRequested();
                var projector = CreateProjector(store, video);
                anyUsable |= projector.UsableCalibrationCount > 0;
                if (store.GetPitchProjection(video.Id)?.Fingerprint == projector.Fingerprint)
                {
                    Interlocked.Increment(ref _skippedVideos);
                    continue;
                }

                plans.Add((video, projector));
            }

            var retry = false;
            for (var i = 0; i < plans.Count; i++)
            {
                var (video, projector) = plans[i];
                var baseFraction = (double)i / plans.Count;
                var span = 1.0 / plans.Count;
                var completed = ComputeVideo(store, video, projector, fraction => ReportProgress(baseFraction + (fraction * span)), token);
                if (completed)
                {
                    Interlocked.Increment(ref _computedVideos);
                }
                else
                {
                    retry = true; // a person or an import changed track points meanwhile: the claim was refused
                }
            }

            if (retry)
            {
                return Outcome.Retry;
            }

            return anyUsable ? Outcome.UpToDate : Outcome.NoCalibration;
        }
        catch (OperationCanceledException)
        {
            return Outcome.Cancelled;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (token.IsCancellationRequested)
            {
                return Outcome.Cancelled; // the project was closed under it: not a failure
            }

            Report("run failed", error);
            Interlocked.Increment(ref _failedWrites);
            return Outcome.Failed;
        }
    }

    private bool ComputeVideo(ProjectStore store, StoredVideo video, TrackPitchProjector projector, Action<double> progress, CancellationToken token)
    {
        var revision = store.GetTrackDataRevision(video.Id);
        var seenRequest = RequestSequence();
        var rows = 0L;
        var frameCount = Math.Max(1, video.FrameCount);
        for (long start = 0; start < video.FrameCount; start += WindowFrames)
        {
            token.ThrowIfCancellationRequested();
            if (InputsChanged(store, video, projector, ref seenRequest))
            {
                lock (_gate)
                {
                    _supersede = true;
                }

                throw new OperationCanceledException("The inputs changed while the positions were being calculated.");
            }

            var end = Math.Min(video.FrameCount - 1, start + WindowFrames - 1);
            var points = store.ListTrackPointsInRange(video.Id, start, end);
            rows += points.Count;
            var updates = new List<PitchUpdate>();
            for (var i = 0; i < points.Count; i++)
            {
                if ((i % CancelCheckEveryRows) == 0)
                {
                    token.ThrowIfCancellationRequested();
                }

                var point = points[i];
                var result = projector.Project(point.Frame, point.Foot);
                if (!result.Pitch.Equals(point.Pitch) || !result.InPitch.Equals(point.InPitch))
                {
                    updates.Add(new PitchUpdate(point.TrackId, point.Frame, point.Foot, result.Pitch, result.InPitch));
                }
            }

            var ballPoints = store.ListBallPointsInRange(video.Id, start, end);
            var ballUpdates = new List<BallPitchUpdate>();
            for (var i = 0; i < ballPoints.Count; i++)
            {
                var bp = ballPoints[i];
                if (!bp.State.TryGetValue(out var state) || state != BallState.Visible || !bp.Image.IsKnown) continue;
                var result = projector.Project(bp.Frame, bp.Image.Value);
                if (!result.Pitch.Equals(bp.Pitch))
                {
                    ballUpdates.Add(new BallPitchUpdate(bp.Frame, bp.Image.Value, result.Pitch));
                }
            }

            token.ThrowIfCancellationRequested();
            if (updates.Count > 0)
            {
                store.UpdatePitchPositions(video.Id, updates);
            }

            if (ballUpdates.Count > 0)
            {
                store.UpdateBallPitchPositions(video.Id, ballUpdates);
            }

            if (updates.Count > 0 || ballUpdates.Count > 0)
            {
                FramesWritten?.Invoke(this, new PitchFramesWrittenEventArgs(video.Id, start, end));
            }

            progress((double)(end + 1) / frameCount);
        }

        token.ThrowIfCancellationRequested();
        return store.CompletePitchProjection(video.Id, projector.Fingerprint, rows, revision, _actor);
    }

    private long RequestSequence()
    {
        lock (_gate)
        {
            return _requestSeq;
        }
    }

    /// <summary>
    /// Only looked at when somebody asked again while a video is being calculated: true when the inputs of THIS video are not the ones this calculation uses (then it stops and starts again). When they are the
    /// same the request is kept (<c>_requested</c> stays set): the change may belong to another video, and the pass that follows this run settles it (a video whose inputs did not change is skipped there).
    /// </summary>
    private bool InputsChanged(ProjectStore store, StoredVideo video, TrackPitchProjector projector, ref long seenRequest)
    {
        lock (_gate)
        {
            if (!_requested || _requestSeq == seenRequest)
            {
                return false; // nobody asked since the last look: nothing to compare
            }

            seenRequest = _requestSeq;
        }

        return CreateProjector(store, video).Fingerprint != projector.Fingerprint;
    }

    private void Report(string what, Exception error) => _log("PitchProjectionService " + what + ": " + error.GetType().Name + ": " + error.Message + Environment.NewLine + error);

    private void ReportProgress(double fraction)
    {
        var percent = (int)Math.Floor(Math.Clamp(fraction, 0, 1) * 100);
        if (percent == _percentShown)
        {
            return;
        }

        _percentShown = percent;
        SetPhase(PitchProjectionPhase.Computing, fraction, () => Text.Format(Strings.ProjectionStatusComputing, percent.ToString(CultureInfo.InvariantCulture)));
    }

    private void Finish(Outcome outcome)
    {
        _percentShown = -1;
        switch (outcome)
        {
            case Outcome.UpToDate:
                SetPhase(PitchProjectionPhase.UpToDate, 1, () => Text[Strings.ProjectionStatusUpToDate]);
                break;
            case Outcome.NoCalibration:
                SetPhase(PitchProjectionPhase.NoCalibration, 1, () => Text[Strings.ProjectionStatusNoCalibration]);
                break;
            case Outcome.Cancelled when _stoppedQuietly && !_userCancelled:
                SetPhase(PitchProjectionPhase.Idle, 0, () => Text[Strings.ProjectionStatusIdle]);
                break;
            case Outcome.Cancelled:
                SetPhase(PitchProjectionPhase.Cancelled, _progress, () => Text[Strings.ProjectionStatusCancelled]);
                break;
            default:
                SetPhase(PitchProjectionPhase.Failed, _progress, () => Text[Strings.ProjectionStatusFailed]);
                break;
        }
    }

    private void SetPhase(PitchProjectionPhase phase, double progress, Func<string> status)
    {
        _phase = phase;
        _progress = progress;
        _status = status;
        Raise(string.Empty);
    }

    private void Raise(string property)
    {
        void Notify()
        {
            OnPropertyChanged(property);
            CancelCommand.RaiseCanExecuteChanged();
            RetryCommand.RaiseCanExecuteChanged();
        }

        if (_ui is null)
        {
            Notify();
        }
        else
        {
            _ui.Post(Notify);
        }
    }
}
