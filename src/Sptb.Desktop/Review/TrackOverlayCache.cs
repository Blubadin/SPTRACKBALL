using System.Diagnostics;
using System.Globalization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Review;

/// <summary>Reads track metadata and points for overlay rendering (abstraction for testing).</summary>
internal interface ITrackOverlaySource
{
    IReadOnlyList<Track> ListTracks(VideoId videoId);
    IReadOnlyList<CvRun> ListCvRuns(VideoId videoId);
    IReadOnlyList<Domain.Match> ListMatches();
    /// <summary>Points of every track of the video in the frames <paramref name="startFrame"/>..<paramref name="endFrame"/> (both included). Never a whole track (T18a, S2-3).</summary>
    IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame);

    /// <summary>Ball points of the video in the frames <paramref name="startFrame"/>..<paramref name="endFrame"/> (both included).</summary>
    IReadOnlyList<BallPoint> ListBallPointsInRange(VideoId videoId, long startFrame, long endFrame) => [];

    /// <summary>Teams of the project (their main kit colour colours the dot of a track on the mini map, T16m). A source that does not know teams gives none: the dots are then neutral grey.</summary>
    IReadOnlyList<Team> ListTeams() => [];
}

internal sealed class ProjectStoreTrackOverlaySource(ProjectStore store) : ITrackOverlaySource
{
    public IReadOnlyList<Track> ListTracks(VideoId videoId) => store.ListTracks(videoId);
    public IReadOnlyList<CvRun> ListCvRuns(VideoId videoId) => store.ListCvRuns(videoId);
    public IReadOnlyList<Domain.Match> ListMatches() => store.ListMatches();
    public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame) => store.ListTrackPointsInRange(videoId, startFrame, endFrame);
    public IReadOnlyList<BallPoint> ListBallPointsInRange(VideoId videoId, long startFrame, long endFrame) => store.ListBallPointsInRange(videoId, startFrame, endFrame);
    public IReadOnlyList<Team> ListTeams() => store.ListTeams();
}

/// <summary>One track on the mini map in one frame (T16m): everything the dot needs, taken from the same frame window as the boxes.</summary>
/// <param name="TrackId">The track.</param>
/// <param name="Label">Short label (the CV track number), or null.</param>
/// <param name="Role">Role of the track; UNKNOWN is drawn like "other".</param>
/// <param name="Kit">Main kit colour of the track's team when the team is known and its colour is known; otherwise UNKNOWN (drawn neutral grey).</param>
/// <param name="Pitch">The derived pitch position of the foot in this frame, or UNKNOWN with the reason (no calibration, ambiguous).</param>
/// <param name="InPitch">The stored answer "inside the lines" that goes with <paramref name="Pitch"/> (the map draws a point outside hollow from this, it does not work it out again).</param>
public sealed record MiniMapDot(Guid TrackId, string? Label, Known<TrackRole> Role, Known<Rgb> Kit, Known<PitchPoint> Pitch, Known<bool> InPitch);

/// <summary>What the mini map needs besides the dots: the pitch size the active match has confirmed (UNKNOWN until a person confirms it).</summary>
/// <param name="PitchLength">Length in metres.</param>
/// <param name="PitchWidth">Width in metres.</param>
public sealed record MiniMapContext(Known<double> PitchLength, Known<double> PitchWidth)
{
    /// <summary>The context of a project with no confirmed size.</summary>
    public static MiniMapContext Unconfirmed { get; } = new(Known.Unknown<double>(UnknownReason.NotTagged), Known.Unknown<double>(UnknownReason.NotTagged));
}

/// <summary>Everything the page shows for one frame, from one cached frame window: the boxes over the video and the dots of the mini map.</summary>
/// <param name="Boxes">Boxes over the video.</param>
/// <param name="Dots">Dots of the mini map (one per box).</param>
/// <param name="Context">The pitch size.</param>
/// <param name="BallVideo">Ball marker + trail in video pixels (null = empty).</param>
/// <param name="BallPitch">Ball marker + trail in pitch metres (null = empty).</param>
public sealed record FrameOverlay(
    IReadOnlyList<OverlayBox> Boxes,
    IReadOnlyList<MiniMapDot> Dots,
    MiniMapContext Context,
    BallOverlay? BallVideo = null,
    BallOverlay? BallPitch = null)
{
    /// <summary>Gets the video ball overlay, never null.</summary>
    public BallOverlay EffectiveBallVideo => BallVideo ?? BallOverlay.Empty;

    /// <summary>Gets the mini-map ball overlay, never null.</summary>
    public BallOverlay EffectiveBallPitch => BallPitch ?? BallOverlay.Empty;
}

/// <summary>One cached window of frames: boxes, dots, and ball overlays per frame.</summary>
internal sealed class FrameWindow(
    Dictionary<long, IReadOnlyList<OverlayBox>> boxes,
    Dictionary<long, IReadOnlyList<MiniMapDot>> dots,
    MiniMapContext context,
    Dictionary<long, BallOverlay>? ballVideo = null,
    Dictionary<long, BallOverlay>? ballPitch = null)
{
    public Dictionary<long, IReadOnlyList<OverlayBox>> Boxes { get; } = boxes;

    public Dictionary<long, IReadOnlyList<MiniMapDot>> Dots { get; } = dots;

    public MiniMapContext Context { get; } = context;

    public Dictionary<long, BallOverlay> BallVideo { get; } = ballVideo ?? [];

    public Dictionary<long, BallOverlay> BallPitch { get; } = ballPitch ?? [];

    public FrameOverlay At(long frame) =>
        new(
            Boxes.TryGetValue(frame, out var b) ? b : [],
            Dots.TryGetValue(frame, out var d) ? d : [],
            Context,
            BallVideo.TryGetValue(frame, out var bv) ? bv : BallOverlay.Empty,
            BallPitch.TryGetValue(frame, out var bp) ? bp : BallOverlay.Empty);
}

/// <summary>
/// Reads <see cref="Track"/> and <see cref="TrackPoint"/> rows off the UI thread and caches overlay boxes
/// by frame window (LRU bounded) for fast scrubbing and playback over <see cref="VideoSurface.PresentedFrame"/>.
/// </summary>
public sealed class TrackOverlayCache
{
    /// <summary>Default number of consecutive frames cached per window.</summary>
    public const int DefaultWindowSize = 250;

    /// <summary>Default maximum number of frame windows kept in memory.</summary>
    public const int DefaultMaxCachedWindows = 8;

    /// <summary>Fraction of a window after which playback starts reading the next window ahead of time.</summary>
    private const double PrefetchFromFraction = 0.75;

    private readonly object _gate = new();
    private readonly object _looksBuildGate = new();
    private readonly Dictionary<long, FrameWindow> _windows = [];
    private readonly LinkedList<long> _lru = [];
    private VideoId? _cachedVideoId;
    private long _cachedRevision = -1;
    private long _revision;
    private int _storeReadCount;
    private int _trackListReadCount;
    private LookSet? _looks;
    private VideoId? _looksVideoId;
    private long _looksRevision = -1;
    private readonly Dictionary<(VideoId VideoId, long Revision, long Window, long Stamp), Task<FrameWindow?>> _inFlight = [];
    private readonly Dictionary<(VideoId VideoId, long Window), long> _windowStamps = [];
    private long _stampCounter;
    private long? _lastLoadedWindowIndex;
    private Action<string>? _storageObserver;

    /// <summary>Creates the cache.</summary>
    public TrackOverlayCache(int windowSize = DefaultWindowSize, int maxCachedWindows = DefaultMaxCachedWindows)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCachedWindows);
        WindowSize = windowSize;
        MaxCachedWindows = maxCachedWindows;
    }

    /// <summary>Number of frames in each cache window.</summary>
    public int WindowSize { get; }

    /// <summary>Maximum number of windows retained in the LRU cache.</summary>
    public int MaxCachedWindows { get; }

    /// <summary>Current revision counter (incremented on <see cref="Invalidate"/>).</summary>
    public long Revision
    {
        get
        {
            lock (_gate) return _revision;
        }
    }

    /// <summary>Number of windows currently cached.</summary>
    public int CachedWindowCount
    {
        get
        {
            lock (_gate) return _windows.Count;
        }
    }

    /// <summary>Total number of background Storage read passes executed (for tests).</summary>
    public int StoreReadCount
    {
        get
        {
            lock (_gate) return _storeReadCount;
        }
    }

    /// <summary>Number of times the track list (<see cref="ITrackOverlaySource.ListTracks"/>) was read: once per revision, not once per window (for tests).</summary>
    public int TrackListReadCount
    {
        get
        {
            lock (_gate) return _trackListReadCount;
        }
    }

    /// <summary>Most recently loaded window index (for tests).</summary>
    public long? LastLoadedWindowIndex
    {
        get
        {
            lock (_gate) return _lastLoadedWindowIndex;
        }
    }

    /// <summary>Optional test observer invoked on the worker thread right before Storage reads.</summary>
    public Action<string>? StorageCallObserver
    {
        get
        {
            lock (_gate) return _storageObserver;
        }
        set
        {
            lock (_gate) _storageObserver = value;
        }
    }

    /// <summary>Clears all cached windows and bumps the revision so stale in-flight reads are discarded.</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _revision++;
            _windows.Clear();
            _lru.Clear();
            _cachedVideoId = null;
            _cachedRevision = -1;
            _looks = null;
            _looksVideoId = null;
            _looksRevision = -1;
            _windowStamps.Clear();
        }
    }

    /// <summary>
    /// Forgets only the cached windows that hold a frame of <paramref name="startFrame"/>..<paramref name="endFrame"/> of <paramref name="videoId"/> (T16m: the pitch positions of those frames were just written),
    /// and makes every read of such a window that is still running (it may hold the old positions) refuse to store what it read. The other windows, the track list and the revision are untouched, so the page does not
    /// start again from nothing while a long calculation writes window after window.
    /// </summary>
    /// <param name="videoId">The video.</param>
    /// <param name="startFrame">First frame changed.</param>
    /// <param name="endFrame">Last frame changed.</param>
    public void InvalidateFrames(VideoId videoId, long startFrame, long endFrame)
    {
        if (endFrame < startFrame)
        {
            return;
        }

        lock (_gate)
        {
            var first = Math.Max(0, startFrame) / WindowSize;
            var last = Math.Max(0, endFrame) / WindowSize;
            for (var window = first; window <= last; window++)
            {
                _windowStamps[(videoId, window)] = ++_stampCounter;
                if (_cachedVideoId == videoId && _windows.Remove(window))
                {
                    var node = _lru.Find(window);
                    if (node is not null)
                    {
                        _lru.Remove(node);
                    }
                }
            }
        }
    }

    /// <summary>Tries to read overlays for <paramref name="frame"/> synchronously from the in-memory frame-window cache (no Storage access).</summary>
    public bool TryGetCached(VideoId videoId, long frame, out IReadOnlyList<OverlayBox> boxes)
    {
        var hit = TryGetCachedFrame(videoId, frame, out var overlay);
        boxes = overlay.Boxes;
        return hit;
    }

    /// <summary>Tries to read the boxes and the mini-map dots of <paramref name="frame"/> synchronously from the in-memory frame-window cache (no Storage access).</summary>
    internal bool TryGetCachedFrame(VideoId videoId, long frame, out FrameOverlay overlay)
    {
        if (frame < 0)
        {
            overlay = new FrameOverlay([], [], MiniMapContext.Unconfirmed);
            return true;
        }

        var windowIndex = frame / WindowSize;
        lock (_gate)
        {
            if (_cachedVideoId == videoId
                && _cachedRevision == _revision
                && _windows.TryGetValue(windowIndex, out var window))
            {
                TouchLruLocked(windowIndex);
                overlay = window.At(frame);
                return true;
            }
        }

        overlay = new FrameOverlay([], [], MiniMapContext.Unconfirmed);
        return false;
    }

    /// <summary>
    /// Returns overlay boxes for <paramref name="frame"/> of <paramref name="videoId"/>, using the frame-window cache
    /// when warm and reading <see cref="ProjectStore"/> on a background worker thread via <see cref="Task.Run"/> on a cache miss.
    /// </summary>
    public Task<IReadOnlyList<OverlayBox>> GetOverlaysAsync(ProjectStore store, VideoId videoId, long frame, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        return GetOverlaysAsync(new ProjectStoreTrackOverlaySource(store), videoId, frame, cancellationToken);
    }

    internal async Task<IReadOnlyList<OverlayBox>> GetOverlaysAsync(ITrackOverlaySource source, VideoId videoId, long frame, CancellationToken cancellationToken = default) =>
        (await GetFrameAsync(source, videoId, frame, cancellationToken).ConfigureAwait(false)).Boxes;

    /// <summary>The boxes and mini-map dots of <paramref name="frame"/>: from the cache when warm, otherwise one read of the frame's window on a worker thread (same rules as <see cref="GetOverlaysAsync(ProjectStore, VideoId, long, CancellationToken)"/>).</summary>
    internal async Task<FrameOverlay> GetFrameAsync(ITrackOverlaySource source, VideoId videoId, long frame, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (frame < 0)
        {
            return new FrameOverlay([], [], MiniMapContext.Unconfirmed);
        }

        var windowIndex = frame / WindowSize;
        // When the cache is invalidated while a window is read (a CV import, a project closing), what was read belongs to the old revision and is dropped; read again at the new one.
        // Returning "no boxes" for such a frame would be a guess, so after a few lost races the call ends as cancelled and the caller asks again.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryGetCachedFrame(videoId, frame, out var cached))
            {
                return cached;
            }

            long targetRevision;
            lock (_gate)
            {
                targetRevision = _revision;
            }

            FrameWindow? windowMap;
            try
            {
                windowMap = await StartOrJoinRead(source, videoId, targetRevision, windowIndex, isPrefetch: false, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                continue; // the read we joined was cancelled by whoever started it (a read-ahead of a page that was left): read it ourselves
            }

            if (windowMap is not null)
            {
                return windowMap.At(frame);
            }
        }

        throw new OperationCanceledException("The track cache was invalidated while it was being read.");
    }

    /// <summary>Whether <paramref name="frame"/> is far enough into its window that the next window should be read ahead of time.</summary>
    internal bool IsNearWindowEnd(long frame) => frame >= 0 && (frame % WindowSize) >= (long)(WindowSize * PrefetchFromFraction);

    /// <summary>
    /// Reads the window after the one holding <paramref name="frame"/> in the background so that playback does not hit a cache miss at the window boundary. Does nothing when the frame is not
    /// near the window end, the window is past the last frame, or it is cached. When the same window is already being read, the returned task is that read (so a caller that waits for it, such
    /// as the shutdown of the page, waits for the read that is really running). Never throws: cancellation (the page was left, the program is closing) and read errors end the returned task
    /// quietly, and the frames are then read on demand like any other miss.
    /// </summary>
    internal Task PrefetchNextWindowAsync(ITrackOverlaySource source, VideoId videoId, long frame, long frameCount, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsNearWindowEnd(frame) || cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        var nextWindow = (frame / WindowSize) + 1;
        if (nextWindow * WindowSize >= frameCount)
        {
            return Task.CompletedTask;
        }

        long revision;
        lock (_gate)
        {
            revision = _revision;
            if (_cachedVideoId == videoId && _cachedRevision == revision && _windows.ContainsKey(nextWindow))
            {
                return Task.CompletedTask;
            }
        }

        return AwaitQuietly(StartOrJoinRead(source, videoId, revision, nextWindow, isPrefetch: true, cancellationToken));
    }

    private static async Task AwaitQuietly(Task read)
    {
        try
        {
            await read.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // the page was left or the program is closing
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("TrackOverlayCache prefetch failed: " + error.Message);
        }
    }

    /// <summary>
    /// Starts reading one window, or joins the read of the same (video, revision, window) that is already running, so a cold cache during playback never reads one window several times in
    /// parallel. The read stores its window in the cache; the result is the window, or null when it was not stored (the cache was invalidated meanwhile, or a read-ahead would have replaced
    /// the windows of the video on screen). A read that was started with a token that gets cancelled ends with <see cref="OperationCanceledException"/> for everyone who joined it.
    /// </summary>
    private Task<FrameWindow?> StartOrJoinRead(
        ITrackOverlaySource source,
        VideoId videoId,
        long revision,
        long windowIndex,
        bool isPrefetch,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            // A window whose frames were written meanwhile (InvalidateFrames) has a newer stamp: a read that began before it must neither be joined nor stored.
            var stamp = _windowStamps.GetValueOrDefault((videoId, windowIndex));
            var key = (videoId, revision, windowIndex, stamp);
            if (_inFlight.TryGetValue(key, out var running))
            {
                return running;
            }

            // Created inside the lock: the read's own clean-up takes the same lock, so it cannot run before the task is registered.
            var started = Task.Run(
                () =>
                {
                    try
                    {
                        var windowMap = ReadWindowFromSource(source, videoId, windowIndex, revision, cancellationToken);
                        if (isPrefetch)
                        {
                            cancellationToken.ThrowIfCancellationRequested(); // a read-ahead of a page that was left stores nothing
                        }

                        return TryStoreWindow(videoId, revision, windowIndex, stamp, windowMap, replaceOtherVideo: !isPrefetch) ? windowMap : null;
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            _inFlight.Remove(key);
                        }
                    }
                },
                CancellationToken.None);
            _inFlight[key] = started;
            return started;
        }
    }

    /// <summary>
    /// Stores a window read at <paramref name="revision"/>; false (nothing stored) when the cache was invalidated since (the whole cache, or just this window: <paramref name="stamp"/> is the window's stamp when the read began), or when the window belongs to another video than the cached one and
    /// <paramref name="replaceOtherVideo"/> is false (a read-ahead must not throw away the windows of the video on screen).
    /// </summary>
    private bool TryStoreWindow(VideoId videoId, long revision, long windowIndex, long stamp, FrameWindow windowMap, bool replaceOtherVideo)
    {
        lock (_gate)
        {
            if (revision != _revision || _windowStamps.GetValueOrDefault((videoId, windowIndex)) != stamp)
            {
                return false;
            }

            if (_cachedVideoId != videoId || _cachedRevision != revision)
            {
                if (!replaceOtherVideo && _cachedVideoId is not null && _cachedRevision == revision)
                {
                    return false;
                }

                _windows.Clear();
                _lru.Clear();
                _cachedVideoId = videoId;
                _cachedRevision = revision;
            }

            if (!_windows.ContainsKey(windowIndex))
            {
                while (_windows.Count >= MaxCachedWindows && _lru.First is { } oldest)
                {
                    _lru.RemoveFirst();
                    _windows.Remove(oldest.Value);
                }

                _windows[windowIndex] = windowMap;
                _lru.AddLast(windowIndex);
            }
            else
            {
                TouchLruLocked(windowIndex);
            }

            _lastLoadedWindowIndex = windowIndex;
            return true;
        }
    }

    private FrameWindow ReadWindowFromSource(
        ITrackOverlaySource source,
        VideoId videoId,
        long windowIndex,
        long revision,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageCallObserver?.Invoke("ReadTrackWindow");
        lock (_gate)
        {
            _storeReadCount++;
        }

        var startFrame = windowIndex * WindowSize;
        var endFrame = startFrame + WindowSize - 1;

        var lookSet = GetTrackLooks(source, videoId, revision, cancellationToken);
        var looks = lookSet.Looks;
        cancellationToken.ThrowIfCancellationRequested();

        var ballPoints = source.ListBallPointsInRange(videoId, Math.Max(0, startFrame - 12), endFrame);
        var ballVideo = new Dictionary<long, BallOverlay>();
        var ballPitch = new Dictionary<long, BallOverlay>();
        foreach (var bp in ballPoints)
        {
            if (bp.Frame < startFrame || bp.Frame > endFrame || !bp.State.TryGetValue(out var st) || st != BallState.Visible)
            {
                continue;
            }

            if (bp.Image.IsKnown)
            {
                ballVideo[bp.Frame] = BallOverlay.FromPoints(bp.Frame, ballPoints);
            }

            if (bp.Pitch.IsKnown)
            {
                ballPitch[bp.Frame] = BallOverlay.FromPitchPoints(bp.Frame, ballPoints);
            }
        }

        if (looks.Count == 0)
        {
            return new FrameWindow([], [], lookSet.Context, ballVideo, ballPitch);
        }

        var points = source.ListTrackPointsInRange(videoId, startFrame, endFrame); // one read of the window, ordered by frame then track
        var perFrame = new Dictionary<long, List<OverlayBox>>();
        var dotsPerFrame = new Dictionary<long, List<MiniMapDot>>();
        foreach (var point in points)
        {
            if (point.Frame < startFrame || point.Frame > endFrame)
            {
                continue;
            }

            // A track that is not in the list of this revision (it appeared without Invalidate) is drawn as UNKNOWN, without a label.
            var look = looks.TryGetValue(point.TrackId, out var known) ? known : TrackLook.Unlisted;
            if (!perFrame.TryGetValue(point.Frame, out var list))
            {
                list = [];
                perFrame[point.Frame] = list;
                dotsPerFrame[point.Frame] = [];
            }

            var width = Math.Max(0, point.BBox.X2 - point.BBox.X1);
            var height = Math.Max(0, point.BBox.Y2 - point.BBox.Y1);
            list.Add(new OverlayBox(look.Kind, point.BBox.X1, point.BBox.Y1, width, height, look.Label));
            dotsPerFrame[point.Frame].Add(new MiniMapDot(point.TrackId, look.Label, look.Role, look.Kit, point.Pitch, point.InPitch));
        }

        var boxes = new Dictionary<long, IReadOnlyList<OverlayBox>>(perFrame.Count);
        var dots = new Dictionary<long, IReadOnlyList<MiniMapDot>>(perFrame.Count);
        foreach (var (f, list) in perFrame)
        {
            boxes[f] = list;
            dots[f] = dotsPerFrame[f];
        }

        return new FrameWindow(boxes, dots, lookSet.Context, ballVideo, ballPitch);
    }

    /// <summary>How a track is drawn (team colour, label, role and kit colour for the mini map). Read once per revision: it does not depend on the frame window.</summary>
    private readonly record struct TrackLook(OverlayKind Kind, string? Label, Known<TrackRole> Role, Known<Rgb> Kit)
    {
        /// <summary>A track that is not in the list of this revision: drawn as UNKNOWN, without a label, a role or a colour.</summary>
        public static TrackLook Unlisted { get; } = new(OverlayKind.Unknown, null, Known.Unknown<TrackRole>(UnknownReason.MissingData), Known.Unknown<Rgb>(UnknownReason.MissingData));
    }

    /// <summary>The looks of every track of a video and the pitch size, built together once per revision.</summary>
    private sealed record LookSet(Dictionary<Guid, TrackLook> Looks, MiniMapContext Context);

    private LookSet GetTrackLooks(ITrackOverlaySource source, VideoId videoId, long revision, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_looks is not null && _looksVideoId == videoId && _looksRevision == revision)
            {
                return _looks;
            }
        }

        // Two readers (a miss and a prefetch) must not both read the list: the second waits for the first and then finds the result.
        lock (_looksBuildGate)
        {
            lock (_gate)
            {
                if (_looks is not null && _looksVideoId == videoId && _looksRevision == revision)
                {
                    return _looks;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var tracks = source.ListTracks(videoId);
            var built = new Dictionary<Guid, TrackLook>(tracks.Count);
            var activeMatch = ActiveMatchResolver.Resolve(source.ListMatches());
            if (tracks.Count > 0)
            {
                var runs = source.ListCvRuns(videoId).ToDictionary(r => r.Id);
                var teams = source.ListTeams().ToDictionary(team => team.Id);
                var fallbackTeamA = activeMatch?.HomeTeamId;
                var fallbackTeamB = activeMatch?.AwayTeamId;
                foreach (var track in tracks)
                {
                    var label = track.CvTrackId is { } cvId ? "#" + cvId.ToString(CultureInfo.InvariantCulture) : null;
                    var kind = ResolveTeamKind(track, runs, fallbackTeamA, fallbackTeamB);
                    // The dot has the colour of the team the box has been resolved to: a track whose box is drawn UNKNOWN (its team is neither in the CV run mapping nor home or away) is neutral on the map too.
                    var kit = kind != OverlayKind.Unknown && track.TeamId.TryGetValue(out var teamId) && teams.TryGetValue(teamId, out var team) ? team.KitPrimary : Known.Unknown<Rgb>(UnknownReason.NotTagged);
                    built[track.Id] = new TrackLook(kind, label, track.Role, kit);
                }
            }

            var context = activeMatch is null ? MiniMapContext.Unconfirmed : new MiniMapContext(activeMatch.PitchLength, activeMatch.PitchWidth);
            var set = new LookSet(built, context);
            lock (_gate)
            {
                _trackListReadCount++;
                if (_revision == revision)
                {
                    _looks = set;
                    _looksVideoId = videoId;
                    _looksRevision = revision;
                }
            }

            return set;
        }
    }

    private static OverlayKind ResolveTeamKind(
        Track track,
        Dictionary<Guid, Sptb.Domain.CvRun> runs,
        Guid? fallbackTeamA,
        Guid? fallbackTeamB)
    {
        if (!track.TeamId.TryGetValue(out var teamId))
        {
            return OverlayKind.Unknown;
        }

        if (track.CvRunId is { } runId && runs.TryGetValue(runId, out var run))
        {
            if (run.TeamA.TryGetValue(out var runA) && runA == teamId)
            {
                return OverlayKind.TeamA;
            }

            if (run.TeamB.TryGetValue(out var runB) && runB == teamId)
            {
                return OverlayKind.TeamB;
            }
        }

        if (fallbackTeamA == teamId)
        {
            return OverlayKind.TeamA;
        }

        if (fallbackTeamB == teamId)
        {
            return OverlayKind.TeamB;
        }

        return OverlayKind.Unknown;
    }

    private void TouchLruLocked(long windowIndex)
    {
        var node = _lru.Find(windowIndex);
        if (node is not null && node != _lru.Last)
        {
            _lru.Remove(node);
            _lru.AddLast(node);
        }
    }
}
