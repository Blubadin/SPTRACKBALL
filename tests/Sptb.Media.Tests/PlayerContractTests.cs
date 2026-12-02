using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Media.Tests;

/// <summary>IVideoPlayer v1.1 rules that need no video file.</summary>
public sealed class PlayerContractTests
{
    [Fact]
    public async Task Every_member_except_getters_throws_before_open()
    {
        using var player = new FfmpegVideoPlayer(new FfmpegPlayerOptions { IndexCacheDirectory = PlayerHarness.NewTempDir() });
        Assert.Null(player.Info);
        Assert.Equal(-1, player.CurrentFrame);
        Assert.False(player.IsPlaying);
        Assert.Throws<InvalidOperationException>(() => { _ = player.SeekAsync(0, CancellationToken.None); });
        Assert.Throws<InvalidOperationException>(() => { _ = player.StepAsync(1, CancellationToken.None); });
        Assert.Throws<InvalidOperationException>(player.Play);
        Assert.Throws<InvalidOperationException>(player.Pause);
        Assert.Throws<InvalidOperationException>(() => player.Speed = 1.0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => player.ExportClipAsync(0, 1, @"C:\x.mp4", ClipEncoder.MediaFoundation, null, CancellationToken.None));
    }

    [Fact]
    public async Task Open_needs_an_absolute_existing_path()
    {
        using var player = new FfmpegVideoPlayer(new FfmpegPlayerOptions { IndexCacheDirectory = PlayerHarness.NewTempDir() });
        await Assert.ThrowsAsync<ArgumentException>(() => player.OpenAsync(@"relative\video.mp4", null, CancellationToken.None));
        await Assert.ThrowsAsync<FileNotFoundException>(() => player.OpenAsync(@"C:\definitely\not\here\video.mp4", null, CancellationToken.None));
    }

    [Fact]
    public void Relative_cache_folder_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new FfmpegVideoPlayer(new FfmpegPlayerOptions { IndexCacheDirectory = "cache" }));
    }

    [Fact]
    public async Task Disposed_player_refuses_calls()
    {
        var player = new FfmpegVideoPlayer(new FfmpegPlayerOptions { IndexCacheDirectory = PlayerHarness.NewTempDir() });
        player.Dispose();
        player.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => player.OpenAsync(@"C:\x.mp4", null, CancellationToken.None));
    }
}
