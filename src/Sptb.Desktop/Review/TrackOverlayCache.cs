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
}

internal sealed class ProjectStoreTrackOverlaySource(ProjectStore store) : ITrackOverlaySource
{
    public IReadOnlyList<Track> ListTracks(VideoId videoId) => store.ListTracks(videoId);
    public IReadOnlyList<CvRun> ListCvRuns(VideoId videoId) => store.ListCvRuns(videoId);
    public IReadOnlyList<Domain.Match> ListMatches() => store.ListMatches();
    public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame) => store.ListTrackPointsInRange(videoId, startFrame, endFrame);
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
    private readonly Dictionary<long, Dictionary<long, IReadOnlyList<OverlayBox>>> _windows = [];
    private readonly LinkedList<long> _lru = [];
    private VideoId? _cachedVideoId;
    private long _cachedRevision = -1;
    private long _revision;
    private int _storeReadCount;
    private int _trackListReadCount;
    private Dictionary<Guid, TrackLook>? _looks;
    private VideoId? _looksVideoId;
    private long _looksRevision = -1;
    private readonly Dictionary<(VideoId VideoId, long Revision, long Window), Task<Dictionary<long, IReadOnlyList<OverlayBox>>?>> _inFlight = [];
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
        }
    }

    /// <summary>Tries to read overlays for <paramref name="frame"/> synchronously from the in-memory frame-window cache (no Storage access).</summary>
    public bool TryGetCached(VideoId videoId, long frame, out IReadOnlyList<OverlayBox> boxes)
    {
        if (frame < 0)
        {
            boxes = [];
            return true;
        }

        var windowIndex = frame / WindowSize;
        lock (_gate)
        {
            if (_cachedVideoId == videoId
                && _cachedRevision == _revision
                && _windows.TryGetValue(windowIndex, out var windowMap))
            {
                TouchLruLocked(windowIndex);
                boxes = windowMap.TryGetValue(frame, out var found) ? found : [];
                return true;
            }
        }

        boxes = [];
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

    internal async Task<IReadOnlyList<OverlayBox>> GetOverlaysAsync(ITrackOverlaySource source, VideoId videoId, long frame, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (frame < 0)
        {
            return [];
        }

        var windowIndex = frame / WindowSize;
        // When the cache is invalidated while a window is read (a CV import, a project closing), what was read belongs to the old revision and is dropped; read again at the new one.
        // Returning "no boxes" for such a frame would be a guess, so after a few lost races the call ends as cancelled and the caller asks again.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryGetCached(videoId, frame, out var cached))
            {
                return cached;
            }

            long targetRevision;
            lock (_gate)
            {
                targetRevision = _revision;
            }

            Dictionary<long, IReadOnlyList<OverlayBox>>? windowMap;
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
                return windowMap.TryGetValue(frame, out var found) ? found : [];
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
    private Task<Dictionary<long, IReadOnlyList<OverlayBox>>?> StartOrJoinRead(
        ITrackOverlaySource source,
        VideoId videoId,
        long revision,
        long windowIndex,
        bool isPrefetch,
        CancellationToken cancellationToken)
    {
        var key = (videoId, revision, windowIndex);
        lock (_gate)
        {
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

                        return TryStoreWindow(videoId, revision, windowIndex, windowMap, replaceOtherVideo: !isPrefetch) ? windowMap : null;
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
    /// Stores a window read at <paramref name="revision"/>; false (nothing stored) when the cache was invalidated since, or when the window belongs to another video than the cached one and
    /// <paramref name="replaceOtherVideo"/> is false (a read-ahead must not throw away the windows of the video on screen).
    /// </summary>
    private bool TryStoreWindow(VideoId videoId, long revision, long windowIndex, Dictionary<long, IReadOnlyList<OverlayBox>> windowMap, bool replaceOtherVideo)
    {
        lock (_gate)
        {
            if (revision != _revision)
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

    private Dictionary<long, IReadOnlyList<OverlayBox>> ReadWindowFromSource(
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

        var looks = GetTrackLooks(source, videoId, revision, cancellationToken);
        if (looks.Count == 0)
        {
            return [];
        }

        cancellationToken.ThrowIfCancellationRequested();
        var points = source.ListTrackPointsInRange(videoId, startFrame, endFrame); // one read of the window, ordered by frame then track
        var perFrame = new Dictionary<long, List<OverlayBox>>();
        foreach (var point in points)
        {
            if (point.Frame < startFrame || point.Frame > endFrame)
            {
                continue;
            }

            // A track that is not in the list of this revision (it appeared without Invalidate) is drawn as UNKNOWN, without a label.
            var look = looks.TryGetValue(point.TrackId, out var known) ? known : new TrackLook(OverlayKind.Unknown, null);
            if (!perFrame.TryGetValue(point.Frame, out var list))
            {
                list = [];
                perFrame[point.Frame] = list;
            }

            var width = Math.Max(0, point.BBox.X2 - point.BBox.X1);
            var height = Math.Max(0, point.BBox.Y2 - point.BBox.Y1);
            list.Add(new OverlayBox(look.Kind, point.BBox.X1, point.BBox.Y1, width, height, look.Label));
        }

        var result = new Dictionary<long, IReadOnlyList<OverlayBox>>(perFrame.Count);
        foreach (var (f, list) in perFrame)
        {
            result[f] = list;
        }

        return result;
    }

    /// <summary>How a track is drawn (team colour and label). Read once per revision: it does not depend on the frame window.</summary>
    private readonly record struct TrackLook(OverlayKind Kind, string? Label);

    private Dictionary<Guid, TrackLook> GetTrackLooks(ITrackOverlaySource source, VideoId videoId, long revision, CancellationToken cancellationToken)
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
            if (tracks.Count > 0)
            {
                var runs = source.ListCvRuns(videoId).ToDictionary(r => r.Id);
                var activeMatch = ActiveMatchResolver.Resolve(source.ListMatches());
                var fallbackTeamA = activeMatch?.HomeTeamId;
                var fallbackTeamB = activeMatch?.AwayTeamId;
                foreach (var track in tracks)
                {
                    var label = track.CvTrackId is { } cvId ? "#" + cvId.ToString(CultureInfo.InvariantCulture) : null;
                    built[track.Id] = new TrackLook(ResolveTeamKind(track, runs, fallbackTeamA, fallbackTeamB), label);
                }
            }

            lock (_gate)
            {
                _trackListReadCount++;
                if (_revision == revision)
                {
                    _looks = built;
                    _looksVideoId = videoId;
                    _looksRevision = revision;
                }
            }

            return built;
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
