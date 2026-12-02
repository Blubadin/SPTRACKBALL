using System.Diagnostics;
using System.Globalization;
using Sptb.Media.Indexing;
using Sptb.Media.Playback;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Media.Tests;

/// <summary>Fixes from the independent T05m review (S1, S3, S4, S5 and the cache-version nit).</summary>
[Collection("Video")]
public sealed class ReviewFixTests(ITestOutputHelper output)
{
    private const string LongGop = "fixtures-video/cfr-long-gop.mp4";
    private const string BFrames = "fixtures-video/cfr-bframes.mp4";
    private const string EditList = "fixtures-video/edit-list.mp4";

    private static string Data(string relative) => Path.Combine(TestPaths.DataDir, relative);

    [MediaFact(LongGop)]
    public async Task S1_dispose_during_a_full_verify_returns_quickly()
    {
        using var h = new PlayerHarness();
        await h.Player.OpenAsync(Data(LongGop), null, CancellationToken.None);
        var verify = h.Player.VerifyDecodedFrameCountAsync(null, CancellationToken.None);
        await Task.Delay(700);
        Assert.False(verify.IsCompleted);
        var sw = Stopwatch.StartNew();
        h.Player.Dispose();
        sw.Stop();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Dispose during verify took {sw.Elapsed.TotalMilliseconds:0} ms"));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1.5), $"Dispose took {sw.Elapsed}");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => verify);
    }

    [MediaFact(BFrames)]
    public async Task S3_decode_failure_during_playback_stops_cleanly_and_later_calls_work()
    {
        using var h = new PlayerHarness();
        await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        await h.SeekAsync(100);
        var stopped = WaitForStop(h.Player);
        h.Player.FaultInjection = frame => frame == 130;
        h.Player.Play();
        Assert.False(await stopped.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(h.Player.IsPlaying);
        Assert.IsType<InvalidOperationException>(h.Player.LastPlaybackError);
        Assert.Equal((false, false), h.States.ToArray()[^1]);

        h.Player.FaultInjection = null;
        Assert.Equal(129, (await h.SeekAsync(129)).Barcode);
        Assert.Equal(131, (await h.SeekAsync(131)).Barcode);
        Assert.Equal(130, (await h.StepAsync(-1)).Barcode);
        await PlayBriefly(h, 131);
        await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
        Assert.Equal(FrameAccuracyTests.EditListOffset, (await h.SeekAsync(0)).Barcode);
    }

    [MediaFact(BFrames)]
    public async Task S3_throwing_frame_handler_stops_playback_and_later_calls_work()
    {
        using var h = new PlayerHarness();
        await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        await h.SeekAsync(200);
        var stopped = WaitForStop(h.Player);
        h.InHandler = e =>
        {
            if (e.FrameIndex == 210)
            {
                throw new InvalidOperationException("handler failure");
            }
        };
        h.Player.Play();
        Assert.False(await stopped.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(h.Player.IsPlaying);
        Assert.Equal("handler failure", h.Player.LastPlaybackError?.Message);
        h.InHandler = null;
        Assert.Equal(300, (await h.SeekAsync(300)).Barcode);
        await PlayBriefly(h, 301);
    }

    [MediaFact(BFrames)]
    public async Task S3_decode_failure_during_a_seek_forces_a_re_seek()
    {
        using var h = new PlayerHarness();
        await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        await h.SeekAsync(100);
        h.Player.FaultInjection = frame => frame == 103;
        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Player.SeekAsync(105, CancellationToken.None));
        h.Player.FaultInjection = null;
        Assert.Equal(106, (await h.SeekAsync(106)).Barcode);
        Assert.Equal(105, (await h.StepAsync(-1)).Barcode);
        Assert.Equal(104, (await h.StepAsync(-1)).Barcode);
    }

    [MediaFact(EditList)]
    public async Task S4_reused_video_id_is_flagged_until_a_full_verify()
    {
        var cacheDir = PlayerHarness.NewTempDir();
        try
        {
            VideoInfo first;
            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                first = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                Assert.True(h.Player.VideoIdFullyVerified);
            }

            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var second = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                Assert.True(h.Player.LastOpenReport!.VideoIdFromFingerprint);
                Assert.False(h.Player.VideoIdFullyVerified);
                Assert.Equal(first.VideoId, await h.Player.VerifyVideoIdAsync(CancellationToken.None));
                Assert.True(h.Player.VideoIdFullyVerified);
                Assert.Equal(first, second);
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

    [MediaFact(EditList)]
    public async Task S4_a_wrong_reused_video_id_is_caught_by_the_full_verify()
    {
        var cacheDir = PlayerHarness.NewTempDir();
        try
        {
            VideoInfo first;
            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                first = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
            }

            // Simulate a reused id that is wrong: point this file's fingerprint at another id with the same index.
            var identity = FileIdentity.TryRead(Data(EditList));
            Assert.NotNull(identity);
            var key = FileFingerprint.Compute(identity);
            var fake = new string('f', 64);
            var cached = FrameIndexCache.TryRead(FrameIndexCache.IndexPath(cacheDir, first.VideoId));
            Assert.NotNull(cached);
            FrameIndexCache.Write(FrameIndexCache.IndexPath(cacheDir, fake), cached with { VideoId = fake });
            FrameIndexCache.WriteVideoId(cacheDir, key, fake);

            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var info = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                Assert.Equal(fake, info.VideoId);
                Assert.False(h.Player.VideoIdFullyVerified);
                var ex = await Assert.ThrowsAsync<VideoIdMismatchException>(() => h.Player.VerifyVideoIdAsync(CancellationToken.None));
                Assert.Equal(fake, ex.ReportedVideoId);
                Assert.Equal(first.VideoId, ex.ActualVideoId);
                Assert.False(h.Player.VideoIdFullyVerified);
                Assert.Null(FrameIndexCache.TryReadVideoId(cacheDir, key));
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

    [MediaFact(EditList)]
    public async Task Cache_written_by_another_ffmpeg_build_is_rebuilt()
    {
        var cacheDir = PlayerHarness.NewTempDir();
        try
        {
            VideoInfo first;
            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                first = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
            }

            var bin = FrameIndexCache.IndexPath(cacheDir, first.VideoId);
            var cached = FrameIndexCache.TryRead(bin);
            Assert.NotNull(cached);
            Assert.Equal(FrameIndexCache.CurrentDecoderVersion(), cached.DecoderVersion);
            FrameIndexCache.Write(bin, cached with { DecoderVersion = "avformat 0.0.0 / avcodec 0.0.0" });

            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                Assert.Equal(first, await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None));
                Assert.False(h.Player.LastOpenReport!.IndexFromCache);
            }

            Assert.Equal(FrameIndexCache.CurrentDecoderVersion(), FrameIndexCache.TryRead(bin)!.DecoderVersion);
        }
        finally
        {
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, recursive: true);
            }
        }
    }

    [MediaFact(BFrames, EditList)]
    public async Task S5_export_keeps_the_file_it_started_with_when_another_file_is_opened()
    {
        var outDir = PlayerHarness.NewTempDir();
        Directory.CreateDirectory(outDir);
        try
        {
            var outPath = Path.Combine(outDir, "clip.mp4");
            using (var h = new PlayerHarness())
            {
                await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
                var export = h.Player.ExportClipAsync(123, 247, outPath, ClipEncoder.MediaFoundation, null, CancellationToken.None);
                await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                await export;
            }

            using var check = new PlayerHarness();
            var info = await check.Player.OpenAsync(outPath, null, CancellationToken.None);
            Assert.Equal(125, info.FrameCount);
            Assert.Equal(123, (await check.SeekAsync(0)).Barcode);
            Assert.Equal(247, (await check.SeekAsync(124)).Barcode);
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
        }
    }

    private static Task<bool> WaitForStop(FfmpegVideoPlayer player)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStateChanged += (_, e) =>
        {
            if (!e.IsPlaying)
            {
                tcs.TrySetResult(e.ReachedEnd);
            }
        };
        return tcs.Task;
    }

    private static async Task PlayBriefly(PlayerHarness h, long expectedFirst)
    {
        h.Frames.Clear();
        h.Player.Play();
        Assert.True(h.Player.IsPlaying);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (h.Frames.Count < 5 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        h.Player.Pause();
        var frames = h.Frames.ToArray();
        Assert.True(frames.Length >= 5);
        Assert.Equal(expectedFirst, frames[0].FrameIndex);
        Assert.Equal(expectedFirst, frames[0].Barcode);
        Assert.Null(h.Player.LastPlaybackError);
    }
}
