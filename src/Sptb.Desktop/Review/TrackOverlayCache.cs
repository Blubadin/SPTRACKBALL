using System.Globalization;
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
    IReadOnlyList<TrackPoint> ListTrackPoints(Guid trackId);
}

internal sealed class ProjectStoreTrackOverlaySource(ProjectStore store) : ITrackOverlaySource
{
    public IReadOnlyList<Track> ListTracks(VideoId videoId) => store.ListTracks(videoId);
    public IReadOnlyList<CvRun> ListCvRuns(VideoId videoId) => store.ListCvRuns(videoId);
    public IReadOnlyList<Domain.Match> ListMatches() => store.ListMatches();
    public IReadOnlyList<TrackPoint> ListTrackPoints(Guid trackId) => store.ListTrackPoints(trackId);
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

    private readonly object _gate = new();
    private readonly Dictionary<long, Dictionary<long, IReadOnlyList<OverlayBox>>> _windows = [];
    private readonly LinkedList<long> _lru = [];
    private VideoId? _cachedVideoId;
    private long _cachedRevision = -1;
    private long _revision;
    private int _storeReadCount;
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

        if (TryGetCached(videoId, frame, out var cached))
        {
            return cached;
        }

        long targetRevision;
        lock (_gate)
        {
            targetRevision = _revision;
        }

        var windowIndex = frame / WindowSize;
        var windowMap = await Task.Run(() => ReadWindowFromSource(source, videoId, windowIndex, cancellationToken), cancellationToken).ConfigureAwait(false);

        lock (_gate)
        {
            if (targetRevision != _revision)
            {
                // Cache was invalidated while reading; still return what was read if not cancelled, or empty?
                // Returning empty prompts a clean reload at the new revision.
                return [];
            }

            if (_cachedVideoId != videoId || _cachedRevision != targetRevision)
            {
                _windows.Clear();
                _lru.Clear();
                _cachedVideoId = videoId;
                _cachedRevision = targetRevision;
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
            return windowMap.TryGetValue(frame, out var found) ? found : [];
        }
    }

    private Dictionary<long, IReadOnlyList<OverlayBox>> ReadWindowFromSource(
        ITrackOverlaySource source,
        VideoId videoId,
        long windowIndex,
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

        var tracks = source.ListTracks(videoId);
        if (tracks.Count == 0)
        {
            return [];
        }

        var runs = source.ListCvRuns(videoId).ToDictionary(r => r.Id);
        var matches = source.ListMatches();
        var activeMatch = matches.FirstOrDefault(m => !string.Equals(m.Title, ReviewTracksConfigFactory.PlaceholderMatchTitle, StringComparison.Ordinal))
                          ?? (matches.Count > 0 ? matches[0] : null);
        var fallbackTeamA = activeMatch?.HomeTeamId;
        var fallbackTeamB = activeMatch?.AwayTeamId;

        var perFrame = new Dictionary<long, List<OverlayBox>>();
        foreach (var track in tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var kind = ResolveTeamKind(track, runs, fallbackTeamA, fallbackTeamB);
            var label = track.CvTrackId is { } cvId ? "#" + cvId.ToString(CultureInfo.InvariantCulture) : null;
            var points = source.ListTrackPoints(track.Id);
            foreach (var point in points)
            {
                if (point.Frame < startFrame || point.Frame > endFrame)
                {
                    continue;
                }

                if (!perFrame.TryGetValue(point.Frame, out var list))
                {
                    list = [];
                    perFrame[point.Frame] = list;
                }

                var width = Math.Max(0, point.BBox.X2 - point.BBox.X1);
                var height = Math.Max(0, point.BBox.Y2 - point.BBox.Y1);
                list.Add(new OverlayBox(kind, point.BBox.X1, point.BBox.Y1, width, height, label));
            }
        }

        var result = new Dictionary<long, IReadOnlyList<OverlayBox>>(perFrame.Count);
        foreach (var (f, list) in perFrame)
        {
            result[f] = list;
        }

        return result;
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
