using System.Diagnostics;
using System.Globalization;
using Sptb.Media.Ffmpeg;
using Sptb.Media.Indexing;
using Sptb.Media.Playback;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Media.Tests;

[CollectionDefinition("Video")]
public sealed class VideoFilesGroup
{
}

/// <summary>VideoInfo values, index checks, cache, rotation, threading rules and playback on real files.</summary>
[Collection("Video")]
public sealed class VideoBehaviourTests(ITestOutputHelper output)
{
    private const string LongGop = "fixtures-video/cfr-long-gop.mp4";
    private const string BFrames = "fixtures-video/cfr-bframes.mp4";
    private const string EditList = "fixtures-video/edit-list.mp4";
    private const string Vfr = "fixtures-video/vfr.mp4";
    private const string FourK = "fixtures-video/cfr-4k-60s.mp4";
    private const string Rotated = "fixtures-video/rotated.mp4";

    private static string Data(string relative) => Path.Combine(TestPaths.DataDir, relative);

    [MediaFact]
    public void Loader_uses_the_lgpl_dlls_from_the_data_folder()
    {
        FfmpegLibrary.EnsureLoaded();
        Assert.NotNull(FfmpegLibrary.BinDirectory);
        Assert.StartsWith(MediaPaths.FfmpegSearchRoot, FfmpegLibrary.BinDirectory, StringComparison.OrdinalIgnoreCase);
        output.WriteLine($"FFmpeg {FfmpegLibrary.Version} from {FfmpegLibrary.BinDirectory}");
    }

    [MediaFact(BFrames)]
    public async Task Cfr_info_comes_from_the_file()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        Assert.Equal(1920, info.Width);
        Assert.Equal(1080, info.Height);
        Assert.Equal(15000, info.FrameCount);
        Assert.Equal((25, 1), (info.FrameRateNumerator, info.FrameRateDenominator));
        Assert.True(info.IsConstantFrameRate);
        Assert.Equal(TimeSpan.FromSeconds(600), info.Duration);
        Assert.Equal(64, info.VideoId.Length);
        Assert.Equal(FrameIndexHash.Compute(h.Player.FramePts), info.PtsSha256);
        Assert.Equal(info.FrameCount, h.Player.FramePts.Count);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{BFrames}: {info}"));
    }

    [MediaFact(Vfr)]
    public async Task Vfr_file_is_not_constant_and_keeps_its_frames()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Data(Vfr), null, CancellationToken.None);
        Assert.False(info.IsConstantFrameRate);
        Assert.Equal(17142, info.FrameCount);
        Assert.Equal(FrameIndexHash.Compute(h.Player.FramePts), info.PtsSha256);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Vfr}: {info}"));
    }

    [MediaFact(EditList)]
    public async Task Edit_list_frames_start_at_the_edit()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
        Assert.Equal(1388, info.FrameCount);
        Assert.True(info.IsConstantFrameRate);
        Assert.Equal(FrameAccuracyTests.EditListOffset, (await h.SeekAsync(0)).Barcode);
        Assert.Equal(FrameAccuracyTests.EditListOffset + 1387, (await h.SeekAsync(1387)).Barcode);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{EditList}: {info}"));
    }

    [MediaFact(Rotated)]
    public async Task Rotated_video_is_refused()
    {
        using var h = new PlayerHarness();
        await Assert.ThrowsAsync<NotSupportedException>(() => h.Player.OpenAsync(Data(Rotated), null, CancellationToken.None));
        Assert.Null(h.Player.Info);
    }

    [MediaFact("soccertrack-v2/mot/clips/132877.mp4")]
    public async Task Size_is_the_display_size_not_the_coded_size()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(TestPaths.Clip132877, null, CancellationToken.None);
        Assert.Equal(4096, info.Width);
        Assert.Equal(1084, info.Height);
        var shown = await h.SeekAsync(info.FrameCount - 1);
        Assert.Equal(1084, shown.Height);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"132877: {info}"));
    }

    [MediaFact(EditList, FourK, BFrames, Vfr, LongGop, Slow = true)]
    public async Task Decoded_frame_count_equals_index_count_on_every_fixture()
    {
        foreach (var fixture in new[] { EditList, FourK, BFrames, Vfr, LongGop })
        {
            using var h = new PlayerHarness();
            var info = await h.Player.OpenAsync(Data(fixture), null, CancellationToken.None);
            var sw = Stopwatch.StartNew();
            var decoded = await h.Player.VerifyDecodedFrameCountAsync(null, CancellationToken.None);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{fixture}: decoded {decoded} = index {info.FrameCount} in {sw.Elapsed.TotalSeconds:0.0} s"));
            Assert.Equal(info.FrameCount, decoded);
        }
    }

    [MediaFact(EditList)]
    public async Task Index_cache_makes_the_second_open_skip_the_scan()
    {
        var cacheDir = PlayerHarness.NewTempDir();
        try
        {
            VideoInfo first;
            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var progress = new List<double>();
                first = await h.Player.OpenAsync(Data(EditList), new SyncProgress(progress), CancellationToken.None);
                Assert.False(h.Player.LastOpenReport!.IndexFromCache);
                Assert.NotEmpty(progress);
                Assert.Equal(1.0, progress[^1]);
                Assert.True(File.Exists(Path.Combine(cacheDir, first.VideoId + ".bin")));
            }

            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var second = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                Assert.True(h.Player.LastOpenReport!.IndexFromCache);
                Assert.True(h.Player.LastOpenReport.VideoIdFromFingerprint);
                Assert.Equal(first, second);
                Assert.Equal(FrameAccuracyTests.EditListOffset + 700, (await h.SeekAsync(700)).Barcode);
            }

            using (var h = new PlayerHarness(reuseVideoId: false, cacheDir: cacheDir))
            {
                var third = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                Assert.True(h.Player.LastOpenReport!.IndexFromCache);
                Assert.False(h.Player.LastOpenReport.VideoIdFromFingerprint);
                Assert.Equal(first, third);
            }

            var bin = Path.Combine(cacheDir, first.VideoId + ".bin");
            var bytes = File.ReadAllBytes(bin);
            bytes[100] ^= 0x55;
            File.WriteAllBytes(bin, bytes);
            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var rebuilt = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
                Assert.False(h.Player.LastOpenReport!.IndexFromCache);
                Assert.Equal(first, rebuilt);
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

    [MediaFact(LongGop)]
    public async Task A_new_seek_supersedes_a_pending_one()
    {
        using var h = new PlayerHarness();
        await h.Player.OpenAsync(Data(LongGop), null, CancellationToken.None);
        await h.SeekAsync(0);
        var first = h.Player.SeekAsync(14_240, CancellationToken.None);
        var second = h.Player.SeekAsync(7_123, CancellationToken.None);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await second;
        Assert.Equal(7_123, h.Last!.Barcode);
        Assert.Equal(7_123, h.Player.CurrentFrame);
        Assert.DoesNotContain(h.Frames, f => f.FrameIndex == 14_240);

        var step = h.Player.StepAsync(-1, CancellationToken.None);
        var seek = h.Player.SeekAsync(10, CancellationToken.None);
        try
        {
            await step;
        }
        catch (OperationCanceledException)
        {
            // superseded (allowed: it may also have finished first, which the contract does not forbid)
        }

        await seek;
        Assert.Equal(10, h.Last!.Barcode);
    }

    [MediaFact(BFrames)]
    public async Task Out_of_range_targets_and_speeds_are_refused()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = h.Player.SeekAsync(-1, CancellationToken.None); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = h.Player.SeekAsync(info.FrameCount, CancellationToken.None); });
        await h.SeekAsync(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = h.Player.StepAsync(-1, CancellationToken.None); });
        await h.SeekAsync(info.FrameCount - 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = h.Player.StepAsync(1, CancellationToken.None); });
        Assert.Equal(info.FrameCount - 1, h.Player.CurrentFrame);
        Assert.Throws<ArgumentOutOfRangeException>(() => h.Player.Speed = 0.2);
        Assert.Throws<ArgumentOutOfRangeException>(() => h.Player.Speed = 2.01);
        Assert.Throws<ArgumentOutOfRangeException>(() => h.Player.Speed = double.NaN);
        h.Player.Speed = 0.25;
        h.Player.Speed = 2.0;
        Assert.Equal(2.0, h.Player.Speed);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Player.ExportClipAsync(10, 5, Path.Combine(Path.GetTempPath(), "x.mp4"), ClipEncoder.MediaFoundation, null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Player.ExportClipAsync(0, info.FrameCount, Path.Combine(Path.GetTempPath(), "x.mp4"), ClipEncoder.MediaFoundation, null, CancellationToken.None));
    }

    [MediaFact(BFrames)]
    public async Task Playback_shows_every_frame_in_order_and_buffers_are_never_overwritten_during_a_handler()
    {
        using var h = new PlayerHarness();
        await h.Player.OpenAsync(Data(BFrames), null, CancellationToken.None);
        await h.SeekAsync(1000);
        var overwritten = 0;
        var enough = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = 0;
        h.InHandler = e =>
        {
            // Read the barcode, hold the buffer as a slow copy would, read it again: the decoder must not touch it.
            var before = Barcode.Read(e.Bgra.Span, e.Stride, e.Width, e.Height);
            Thread.Sleep(15);
            var after = Barcode.Read(e.Bgra.Span, e.Stride, e.Width, e.Height);
            if (before != after || after != e.FrameIndex)
            {
                Interlocked.Increment(ref overwritten);
            }

            if (Interlocked.Increment(ref seen) == 60)
            {
                enough.TrySetResult();
            }
        };
        h.Frames.Clear();
        h.Player.Speed = 2.0;
        h.Player.Play();
        Assert.True(h.Player.IsPlaying);
        await enough.Task.WaitAsync(TimeSpan.FromSeconds(30));
        h.Player.Pause();
        Assert.False(h.Player.IsPlaying);
        var frames = h.Frames.ToArray();
        Assert.True(frames.Length >= 60);
        for (var i = 0; i < frames.Length; i++)
        {
            Assert.Equal(1001 + i, frames[i].FrameIndex);
            Assert.Equal(1001 + i, frames[i].Barcode);
        }

        Assert.Equal(0, overwritten);
        Assert.Equal([(true, false), (false, false)], h.States.ToArray()[..2]);

        // Seek while playing pauses first, then shows the frame.
        h.InHandler = null;
        h.Player.Play();
        await Task.Delay(300);
        await h.SeekAsync(500);
        Assert.False(h.Player.IsPlaying);
        Assert.Equal(500, h.Last!.Barcode);
        Assert.Equal(500, h.Player.CurrentFrame);
        Assert.Equal((false, false), h.States.ToArray()[^1]);
    }

    [MediaFact(EditList)]
    public async Task Playback_stops_at_the_last_frame_and_says_so()
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Data(EditList), null, CancellationToken.None);
        await h.SeekAsync(info.FrameCount - 20);
        var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Player.PlaybackStateChanged += (_, e) =>
        {
            if (!e.IsPlaying)
            {
                ended.TrySetResult(e.ReachedEnd);
            }
        };
        h.Player.Speed = 2.0;
        h.Player.Play();
        Assert.True(await ended.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.False(h.Player.IsPlaying);
        Assert.Equal(info.FrameCount - 1, h.Player.CurrentFrame);
        Assert.Equal(FrameAccuracyTests.EditListOffset + info.FrameCount - 1, h.Last!.Barcode);
        Assert.Null(h.Player.LastPlaybackError);

        // Play at the last frame changes nothing but reports the end again.
        h.Player.Play();
        Assert.False(h.Player.IsPlaying);
        Assert.Equal((false, true), h.States.ToArray()[^1]);
    }

    [MediaFact("soccertrack-v2/videos/117093/117093_panorama_1st_half.mp4", Slow = true)]
    public async Task Long_match_open_time_first_and_cached()
    {
        var cacheDir = PlayerHarness.NewTempDir();
        try
        {
            VideoInfo first;
            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var sw = Stopwatch.StartNew();
                first = await h.Player.OpenAsync(TestPaths.LongMatch, null, CancellationToken.None);
                var r = h.Player.LastOpenReport!;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"117093 1st half, first open: {sw.Elapsed.TotalMilliseconds:0} ms (hash {r.HashMilliseconds:0}, scan {r.ScanMilliseconds:0}, edge check {r.EdgeCheckMilliseconds:0}); {first}"));
                Assert.False(r.IndexFromCache);
                Assert.Equal(67625, first.FrameCount);
                var shown = await h.SeekAsync(first.FrameCount / 2);
                Assert.Equal(first.FrameCount / 2, shown.FrameIndex);
            }

            using (var h = new PlayerHarness(cacheDir: cacheDir))
            {
                var sw = Stopwatch.StartNew();
                var second = await h.Player.OpenAsync(TestPaths.LongMatch, null, CancellationToken.None);
                var r = h.Player.LastOpenReport!;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"117093 1st half, second open (cached index, id from fingerprint): {sw.Elapsed.TotalMilliseconds:0} ms"));
                Assert.True(r.IndexFromCache);
                Assert.True(r.VideoIdFromFingerprint);
                Assert.Equal(first, second);
            }

            using (var h = new PlayerHarness(reuseVideoId: false, cacheDir: cacheDir))
            {
                var sw = Stopwatch.StartNew();
                var third = await h.Player.OpenAsync(TestPaths.LongMatch, null, CancellationToken.None);
                var r = h.Player.LastOpenReport!;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"117093 1st half, third open (cached index, file re-hashed): {sw.Elapsed.TotalMilliseconds:0} ms (hash {r.HashMilliseconds:0})"));
                Assert.True(r.IndexFromCache);
                Assert.Equal(first, third);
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

    private sealed class SyncProgress(List<double> values) : IProgress<double>
    {
        public void Report(double value)
        {
            lock (values)
            {
                values.Add(value);
            }
        }
    }
}
