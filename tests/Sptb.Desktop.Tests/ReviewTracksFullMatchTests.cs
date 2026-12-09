using System.Diagnostics;
using Sptb.Desktop.Review;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests;

/// <summary>Builds the synthetic project once for the correctness tests (T18a): 22 tracks x 20,000 frames. A miss reads only 250 frames, so rows per miss do not depend on the match length.</summary>
public sealed class FullMatchFixture : IDisposable
{
    internal SyntheticMatchProject Project { get; } = new(SyntheticMatchProject.TrackCount, 20_000);

    public void Dispose() => Project.Dispose();
}

/// <summary>Builds the synthetic FULL match (22 tracks x 81,000 frames = 45 minutes at 30 fps, 1.78 million points) once, for the timing test only.</summary>
public sealed class FullLengthMatchFixture : IDisposable
{
    internal SyntheticMatchProject Project { get; } = new();

    public void Dispose() => Project.Dispose();
}

/// <summary>
/// T18a (S2-3): Review Tracks with 22 tracks at the same time (here 20,000 frames each; the full 81,000-frame match is in the timing test). A cache miss reads only the frame window it needs, never a whole track.
/// </summary>
public sealed class ReviewTracksFullMatchTests(FullMatchFixture fixture) : IClassFixture<FullMatchFixture>
{
    private SyntheticMatchProject Project => fixture.Project;

    [Fact]
    public async Task A_cache_miss_on_a_full_match_reads_at_most_window_size_times_tracks_rows_and_never_a_whole_track()
    {
        var source = new CountingSource(Project.Store);
        var cache = new TrackOverlayCache();
        var bound = (long)TrackOverlayCache.DefaultWindowSize * SyntheticMatchProject.TrackCount;

        foreach (var frame in FullMatchKit.RandomFramesInDistinctWindows(20, seed: 18, Project.FrameCountUsed))
        {
            var rowsBefore = source.RowsRead;
            var readsBefore = cache.StoreReadCount;

            var boxes = await cache.GetOverlaysAsync(source, Project.VideoId, frame);

            Assert.Equal(1, cache.StoreReadCount - readsBefore); // exactly one read pass per miss
            Assert.Equal(SyntheticMatchProject.TrackCount, boxes.Count); // every synthetic track has a point on every frame
            Assert.True(source.RowsRead - rowsBefore <= bound, $"frame {frame}: {source.RowsRead - rowsBefore} rows read for one miss (limit {bound})");
        }

        // The interface has no whole-track read any more: every read was a range read, one per miss.
        Assert.Equal(20, source.RangeCalls);
    }

    [Fact]
    public async Task The_track_list_is_read_once_per_revision_not_once_per_window()
    {
        var source = new CountingSource(Project.Store);
        var cache = new TrackOverlayCache();

        foreach (var frame in FullMatchKit.RandomFramesInDistinctWindows(6, seed: 7, Project.FrameCountUsed))
        {
            _ = await cache.GetOverlaysAsync(source, Project.VideoId, frame);
        }

        Assert.Equal(6, cache.StoreReadCount);
        Assert.Equal(1, source.ListTracksCalls);

        cache.Invalidate(); // after a CV import the list is read again, once
        foreach (var frame in FullMatchKit.RandomFramesInDistinctWindows(3, seed: 9, Project.FrameCountUsed))
        {
            _ = await cache.GetOverlaysAsync(source, Project.VideoId, frame);
        }

        Assert.Equal(2, source.ListTracksCalls);
    }
}

/// <summary>Test helpers shared by the full-match tests.</summary>
internal static class FullMatchKit
{
    /// <summary>Frames in distinct 250-frame windows, so every one of them is a cache miss.</summary>
    internal static List<long> RandomFramesInDistinctWindows(int count, int seed, long frameCount)
    {
        var random = new Random(seed);
        var windows = new HashSet<long>();
        var frames = new List<long>();
        while (frames.Count < count)
        {
            var frame = random.NextInt64(0, frameCount);
            if (windows.Add(frame / TrackOverlayCache.DefaultWindowSize))
            {
                frames.Add(frame);
            }
        }

        return frames;
    }

}

/// <summary>The real ProjectStore source, counting what it hands to the cache.</summary>
internal sealed class CountingSource(ProjectStore store) : ITrackOverlaySource
{
    private readonly ProjectStoreTrackOverlaySource _inner = new(store);

    public int ListTracksCalls { get; private set; }

    public long RowsRead { get; private set; }

    public int RangeCalls { get; private set; }

    public double RangeMillis { get; private set; }

    public IReadOnlyList<Track> ListTracks(VideoId videoId)
    {
        ListTracksCalls++;
        return _inner.ListTracks(videoId);
    }

    public IReadOnlyList<Sptb.Domain.CvRun> ListCvRuns(VideoId videoId) => _inner.ListCvRuns(videoId);

    public IReadOnlyList<Sptb.Domain.Match> ListMatches() => _inner.ListMatches();

    public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame)
    {
        RangeCalls++;
        var timer = Stopwatch.StartNew();
        var points = _inner.ListTrackPointsInRange(videoId, startFrame, endFrame);
        RangeMillis += timer.Elapsed.TotalMilliseconds;
        RowsRead += points.Count;
        return points;
    }
}

/// <summary>
/// T18a acceptance 3: the time of one cache miss on the full match. Its own xunit collection ("Perf"), so it never shares a fixture or a run with the other classes; the assembly already runs
/// every collection one after another (<c>DisableTestParallelization</c>), so nothing else is running while it measures.
/// </summary>
[Collection("Perf")]
[Trait("Category", "Perf")]
public sealed class ReviewTracksFullMatchPerfTests(FullLengthMatchFixture fixture, ITestOutputHelper output) : IClassFixture<FullLengthMatchFixture>
{
    private SyntheticMatchProject Project => fixture.Project;

    [Fact]
    public async Task A_cache_miss_on_a_full_match_has_p95_within_150_ms()
    {
        var source = new CountingSource(Project.Store);
        var cache = new TrackOverlayCache();

        // Warm-up: the first reads pay for JIT, the SQLite page cache and the thread pool; they are not counted.
        foreach (var frame in FullMatchKit.RandomFramesInDistinctWindows(6, seed: 1, Project.FrameCountUsed))
        {
            _ = await cache.GetOverlaysAsync(source, Project.VideoId, frame);
        }

        cache.Invalidate();
        var millis = new List<double>();
        var rangeBefore = source.RangeMillis;
        foreach (var frame in FullMatchKit.RandomFramesInDistinctWindows(60, seed: 2, Project.FrameCountUsed))
        {
            var timer = Stopwatch.StartNew();
            var boxes = await cache.GetOverlaysAsync(source, Project.VideoId, frame);
            timer.Stop();
            Assert.Equal(SyntheticMatchProject.TrackCount, boxes.Count);
            millis.Add(timer.Elapsed.TotalMilliseconds);
        }

        millis.Sort();
        var p95 = millis[(int)Math.Ceiling(millis.Count * 0.95) - 1];
        output.WriteLine($"cache miss on {SyntheticMatchProject.TrackCount} tracks x {SyntheticMatchProject.FrameCount} frames: n={millis.Count} min={millis[0]:F1} ms median={millis[millis.Count / 2]:F1} ms p95={p95:F1} ms max={millis[^1]:F1} ms; Storage range read alone: mean {(source.RangeMillis - rangeBefore) / millis.Count:F1} ms (generation {Project.GenerationTime.TotalSeconds:F1} s, processors {Environment.ProcessorCount})");
        Assert.True(p95 <= 150, $"p95 = {p95:F1} ms (limit 150 ms)");
    }
}
