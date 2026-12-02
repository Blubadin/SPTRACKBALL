using System.Windows.Media.Imaging;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Acceptance 4 (stepping) and the contract review items 4 and 5: frames are copied in the player's handler and painted on the UI thread through BeginInvoke;
/// <see cref="VideoViewModel.PresentedFrame"/> is the frame of the bitmap that was really painted, and changes only when the UI thread paints it.
/// </summary>
public sealed class VideoViewModelTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-t05-{Guid.NewGuid():N}.bin");

    public VideoViewModelTests()
    {
        File.WriteAllBytes(_file, [9, 8, 7]);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    private static long? DecodeShown(VideoViewModel video)
    {
        var bitmap = Assert.IsType<WriteableBitmap>(video.Frame);
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        return FrameBarcode.Decode(pixels, bitmap.PixelWidth, bitmap.PixelHeight, stride);
    }

    [Fact]
    public Task Stepping_frame_by_frame_shows_and_reports_the_same_frame() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        Assert.Equal(-1, video.PresentedFrame);
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();
        Assert.Equal(0, video.PresentedFrame);
        Assert.Equal(0, DecodeShown(video));

        for (var i = 1; i <= 30; i++)
        {
            await video.StepAsync(1);
            await Sta.DrainAsync();
            Assert.Equal(i, video.PresentedFrame);
            Assert.Equal(i, DecodeShown(video));
            Assert.Equal(player.CurrentFrame, video.PresentedFrame);
        }

        await video.StepAsync(-10);
        await Sta.DrainAsync();
        Assert.Equal(20, video.PresentedFrame);
        Assert.Equal(20, DecodeShown(video));

        // Stepping past either end stops at the end instead of throwing.
        await video.StepAsync(-1000);
        await Sta.DrainAsync();
        Assert.Equal(0, video.PresentedFrame);
        await video.GoToFrameAsync(199);
        await Sta.DrainAsync();
        await video.StepAsync(10);
        await Sta.DrainAsync();
        Assert.Equal(199, video.PresentedFrame);
        Assert.Equal(199, DecodeShown(video));
    });

    [Fact]
    public Task Presented_frame_changes_only_after_the_ui_thread_paints() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        // The decoder is already on 57 (the player raised FrameShown and the seek completed) but the UI thread has not run the paint yet.
        await player.SeekAsync(57, CancellationToken.None);
        Assert.Equal(57, player.CurrentFrame);
        Assert.Equal(0, video.PresentedFrame);
        Assert.Equal(0, DecodeShown(video));

        await Sta.DrainAsync();
        Assert.Equal(57, video.PresentedFrame);
        Assert.Equal(57, DecodeShown(video));
    });

    [Fact]
    public Task The_frame_handler_never_waits_for_the_ui_thread() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        await video.OnOpenedAsync(info); // frames of a video the view model did not open are ignored
        await Sta.DrainAsync();

        // The UI thread is blocked while the player delivers a frame: a handler that used Dispatcher.Invoke would deadlock here.
        var seek = Task.Run(() => player.SeekAsync(3, CancellationToken.None));
#pragma warning disable xUnit1031 // blocking the UI thread on purpose: that is the situation under test
        var finished = seek.Wait(TimeSpan.FromSeconds(5));
#pragma warning restore xUnit1031
        Assert.True(finished, "FrameShown handler blocked on the UI thread");
        await Sta.DrainAsync();
        Assert.Equal(3, video.PresentedFrame);
    });

    [Fact]
    public Task Typed_frame_numbers_outside_the_video_are_refused_with_a_message() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        video.FrameInput = "150";
        await video.GoToTypedFrameAsync();
        await Sta.DrainAsync();
        Assert.Equal(150, video.PresentedFrame);
        Assert.Null(video.InputError);

        foreach (var bad in new[] { "200", "-1", "abc", "" })
        {
            video.FrameInput = bad;
            await video.GoToTypedFrameAsync();
            await Sta.DrainAsync();
            Assert.Equal(150, video.PresentedFrame);
            Assert.False(string.IsNullOrEmpty(video.InputError));
        }
    });

    [Fact]
    public Task Without_a_video_nothing_is_presented_and_commands_are_off() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        Assert.False(video.HasVideo);
        Assert.Equal(-1, video.PresentedFrame);
        Assert.False(video.StepForwardCommand.CanExecute(null));
        Assert.False(video.PlayPauseCommand.CanExecute(null));
        Assert.False(string.IsNullOrEmpty(video.Message));
        await video.StepAsync(1); // no throw
        Assert.Equal(-1, video.PresentedFrame);
    });
}
