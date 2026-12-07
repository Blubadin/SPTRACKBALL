using Sptb.Domain;
using Sptb.Media.Indexing;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Media.Tests;

/// <summary>T31: <see cref="FfmpegVideoPlayer.CreateVerifiedVideoAsync"/> builds the proof that Storage needs (whole-file SHA-256 plus a whole-file frame count).</summary>
[Collection("Video")]
public sealed class CreateVerifiedVideoTests
{
    private const string BFrames = "fixtures-video/cfr-bframes.mp4";
    private const string Vfr = "fixtures-video/vfr.mp4";
    private const string EditList = "fixtures-video/edit-list.mp4";

    private static string Data(string relative) => Path.Combine(TestPaths.DataDir, relative);

    /// <summary>Progress that records every value in order (no thread hop, unlike <see cref="Progress{T}"/>).</summary>
    private sealed class Recorder : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value) => Values.Add(value);
    }

    [MediaFact(BFrames)]
    public async Task The_proof_carries_the_facts_of_the_open_file_and_a_full_decode_count()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        var progress = new Recorder();

        var verified = await h.Player.CreateVerifiedVideoAsync(progress, CancellationToken.None);

        Assert.Equal(info.VideoId, verified.Id.Hex);
        Assert.Equal(info.Width, verified.Width);
        Assert.Equal(info.Height, verified.Height);
        Assert.Equal(info.FrameCount, verified.IndexFrameCount);
        Assert.Equal(info.PtsSha256, verified.PtsSha256);
        Assert.Equal(info.TimeBaseNumerator, verified.TimeBaseNum);
        Assert.Equal(info.TimeBaseDenominator, verified.TimeBaseDen);
        Assert.Equal(info.FrameRateNumerator, verified.FrameRateNum);
        Assert.Equal(info.FrameRateDenominator, verified.FrameRateDen);
        Assert.Equal(info.IsConstantFrameRate, verified.IsConstantFrameRate);
        Assert.Equal(info.Duration.Ticks, verified.DurationTicks);
        Assert.True(verified.DecodedFrameCount.IsKnown);
        Assert.Equal(info.FrameCount, verified.DecodedFrameCount.Value);
        Assert.True(h.Player.VideoIdFullyVerified);

        // One bar for both phases: 0 to 0.5 hashes the file, 0.5 to 1 counts the frames; it never goes backwards and ends at 1.
        Assert.Contains(0.5, progress.Values);
        Assert.Equal(1.0, progress.Values[^1]);
        Assert.Equal(progress.Values.Order().ToList(), progress.Values);
        Assert.All(progress.Values, v => Assert.InRange(v, 0.0, 1.0));
    }

    [MediaFact(Vfr)]
    public async Task A_variable_frame_rate_file_is_verified_and_flagged_not_constant()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Data(Vfr), null, CancellationToken.None);
        Assert.False(info.IsConstantFrameRate);

        var verified = await h.Player.CreateVerifiedVideoAsync(null, CancellationToken.None);

        Assert.False(verified.IsConstantFrameRate);
        Assert.Equal(info.FrameCount, verified.DecodedFrameCount.Value);
    }

    [MediaFact(EditList)]
    public async Task A_wrong_reused_id_is_refused_with_the_mismatch_exception()
    {
        var cacheDir = PlayerHarness.NewTempDir();
        try
        {
            VideoInfo first;
            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                first = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
            }

            // Make the fingerprint of this file point at another id (same index), as a stale cache entry would.
            var identity = FileIdentity.TryRead(Data(EditList));
            Assert.NotNull(identity);
            var key = FileFingerprint.Compute(identity);
            var fake = new string('e', 64);
            var cached = FrameIndexCache.TryRead(FrameIndexCache.IndexPath(cacheDir, first.VideoId));
            Assert.NotNull(cached);
            FrameIndexCache.Write(FrameIndexCache.IndexPath(cacheDir, fake), cached with { VideoId = fake });
            FrameIndexCache.WriteVideoId(cacheDir, key, fake);

            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var info = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                Assert.Equal(fake, info.VideoId);

                var ex = await Assert.ThrowsAsync<VideoIdMismatchException>(() => h.Player.CreateVerifiedVideoAsync(null, CancellationToken.None));
                Assert.Equal(fake, ex.ReportedVideoId);
                Assert.Equal(first.VideoId, ex.ActualVideoId);
            }
        }
        finally
        {
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, recursive: true);
            }
        }
    }

    [MediaFact(BFrames)]
    public async Task A_cancelled_token_stops_the_check()
    {
        using var h = new PlayerHarness();
        await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Player.CreateVerifiedVideoAsync(null, cts.Token));
    }
}
