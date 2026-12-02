using System.Security.Cryptography;
using Sptb.Desktop.Video;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>The stand-in for the real player (T05m): same contract, synthetic frames that carry their own frame number.</summary>
public sealed class FakeVideoPlayerTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-t05-{Guid.NewGuid():N}.bin");

    public FakeVideoPlayerTests()
    {
        File.WriteAllBytes(_file, [1, 2, 3, 4, 5, 6, 7, 8, 9]);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    [Fact]
    public async Task Open_reports_the_real_sha256_of_the_file_as_video_id_and_the_simulated_stream_facts()
    {
        using var player = new FakeVideoPlayer(320, 180, 100, 25, 1);
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(_file))), info.VideoId);
        Assert.Equal((320, 180, 100L, 25, 1, true), (info.Width, info.Height, info.FrameCount, info.FrameRateNumerator, info.FrameRateDenominator, info.IsConstantFrameRate));
        Assert.Equal(TimeSpan.FromSeconds(4), info.Duration);
        Assert.Same(info, player.Info);
        Assert.Equal(-1, player.CurrentFrame);
    }

    [Fact]
    public async Task Open_needs_an_absolute_path_of_an_existing_file()
    {
        using var player = new FakeVideoPlayer();
        await Assert.ThrowsAsync<ArgumentException>(() => player.OpenAsync("relative.mp4", null, CancellationToken.None));
        await Assert.ThrowsAsync<FileNotFoundException>(() => player.OpenAsync(_file + ".missing", null, CancellationToken.None));
    }

    [Fact]
    public async Task Seek_and_step_need_an_open_file()
    {
        using var player = new FakeVideoPlayer();
        await Assert.ThrowsAsync<InvalidOperationException>(() => player.SeekAsync(0, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => player.StepAsync(1, CancellationToken.None));
    }

    [Fact]
    public async Task Seek_shows_exactly_that_frame_on_a_background_thread_and_out_of_range_throws()
    {
        using var player = new FakeVideoPlayer(320, 180, 100, 25, 1);
        await player.OpenAsync(_file, null, CancellationToken.None);
        var shown = new List<(long Index, long? Decoded, bool Pool)>();
        player.FrameShown += (_, e) => shown.Add((e.FrameIndex, FrameBarcode.Decode(e.Bgra.Span, e.Width, e.Height, e.Stride), Thread.CurrentThread.IsThreadPoolThread));
        await player.SeekAsync(42, CancellationToken.None);
        await player.StepAsync(1, CancellationToken.None);
        await player.StepAsync(-3, CancellationToken.None);
        Assert.Equal([(42L, (long?)42L, true), (43L, 43L, true), (40L, 40L, true)], shown);
        Assert.Equal(40, player.CurrentFrame);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => player.SeekAsync(100, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => player.StepAsync(-41, CancellationToken.None));
        Assert.Equal(40, player.CurrentFrame);
    }

    [Fact]
    public async Task Play_advances_frame_by_frame_and_stops_at_the_last_frame()
    {
        using var player = new FakeVideoPlayer(64, 36, 12, 200, 1);
        await player.OpenAsync(_file, null, CancellationToken.None);
        await player.SeekAsync(5, CancellationToken.None);
        var shown = new List<long>();
        using var ended = new SemaphoreSlim(0);
        player.FrameShown += (_, e) =>
        {
            lock (shown)
            {
                shown.Add(e.FrameIndex);
            }

            if (e.FrameIndex == 11)
            {
                ended.Release();
            }
        };
        player.Speed = 2.0;
        player.Play();
        Assert.True(await ended.WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.Delay(100);
        Assert.False(player.IsPlaying);
        lock (shown)
        {
            Assert.Equal([6L, 7, 8, 9, 10, 11], shown);
        }
    }

    [Fact]
    public async Task Pause_keeps_the_current_frame_and_speed_outside_the_range_throws()
    {
        using var player = new FakeVideoPlayer(64, 36, 10_000, 100, 1);
        await player.OpenAsync(_file, null, CancellationToken.None);
        player.Play();
        await Task.Delay(80);
        player.Pause();
        var at = player.CurrentFrame;
        await Task.Delay(80);
        Assert.False(player.IsPlaying);
        Assert.Equal(at, player.CurrentFrame);
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Speed = 0.1);
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Speed = 2.5);
    }

    [Fact]
    public async Task Clip_export_is_not_part_of_the_test_player()
    {
        using var player = new FakeVideoPlayer();
        await Assert.ThrowsAsync<NotSupportedException>(() => player.ExportClipAsync(0, 1, "x.mp4", ClipEncoder.MediaFoundation, null, CancellationToken.None));
    }
}
