using Sptb.Desktop.Video;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Hand-over of frames from the player's background thread to the UI thread: the player's buffer is only valid during the event, so the mailbox copies it; the UI takes only
/// the newest frame, and a buffer the UI is reading is never written by the next frame (risk (d) of the T04 review).
/// </summary>
public sealed class FrameMailboxTests
{
    private static FrameShownEventArgs Frame(long index, byte fill, int width = 4, int height = 2)
    {
        var bytes = new byte[width * 4 * height];
        Array.Fill(bytes, fill);
        return new FrameShownEventArgs(index, index * 10, width, height, width * 4, bytes);
    }

    [Fact]
    public void Nothing_to_take_before_a_frame_is_posted()
    {
        Assert.Null(new FrameMailbox().TryTake());
    }

    [Fact]
    public void Take_returns_a_copy_of_the_newest_frame_then_nothing()
    {
        var box = new FrameMailbox();
        box.Post(Frame(1, 11));
        box.Post(Frame(2, 22));
        var taken = box.TryTake();
        Assert.NotNull(taken);
        Assert.Equal(2, taken.Index);
        Assert.Equal(4, taken.Width);
        Assert.Equal(2, taken.Height);
        Assert.Equal(16, taken.Stride);
        Assert.All(taken.Pixels.Take(32), b => Assert.Equal(22, b));
        Assert.Null(box.TryTake());
    }

    [Fact]
    public void The_copy_does_not_change_when_the_player_reuses_its_buffer()
    {
        var box = new FrameMailbox();
        var bytes = new byte[32];
        Array.Fill(bytes, (byte)5);
        box.Post(new FrameShownEventArgs(7, 70, 4, 2, 16, bytes));
        Array.Fill(bytes, (byte)99); // the player overwrites its buffer after the event returned
        var taken = box.TryTake();
        Assert.NotNull(taken);
        Assert.All(taken.Pixels.Take(32), b => Assert.Equal(5, b));
    }

    [Fact]
    public void A_frame_the_ui_is_reading_is_not_overwritten_by_later_frames()
    {
        var box = new FrameMailbox();
        box.Post(Frame(1, 1));
        var reading = box.TryTake();
        Assert.NotNull(reading);
        box.Post(Frame(2, 2));
        box.Post(Frame(3, 3));
        Assert.Equal(1, reading.Index);
        Assert.All(reading.Pixels.Take(32), b => Assert.Equal(1, b));
        box.Return(reading);
        var next = box.TryTake();
        Assert.NotNull(next);
        Assert.Equal(3, next.Index);
        Assert.NotSame(reading, next);
    }

    [Fact]
    public void Frames_of_a_new_size_are_copied_whole()
    {
        var box = new FrameMailbox();
        box.Post(Frame(1, 1, 2, 2));
        box.Return(box.TryTake()!);
        box.Post(Frame(2, 9, 8, 4));
        var taken = box.TryTake();
        Assert.NotNull(taken);
        Assert.Equal(8, taken.Width);
        Assert.True(taken.Pixels.Length >= 8 * 4 * 4);
        Assert.All(taken.Pixels.Take(128), b => Assert.Equal(9, b));
    }

    [Fact]
    public async Task Posting_from_many_threads_while_taking_never_tears_a_frame()
    {
        var box = new FrameMailbox();
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var writers = Enumerable.Range(1, 4).Select(_ => Task.Run(() =>
        {
            byte n = 0;
            while (!stop.IsCancellationRequested)
            {
                n++;
                box.Post(Frame(n, n, 64, 64));
            }
        })).ToArray();
        var torn = 0;
        var taken = 0;
        while (!stop.IsCancellationRequested)
        {
            var f = box.TryTake();
            if (f is null)
            {
                continue;
            }

            taken++;
            var first = f.Pixels[0];
            if (f.Pixels.Take(64 * 4 * 64).Any(b => b != first))
            {
                torn++;
            }

            box.Return(f);
        }

        await Task.WhenAll(writers);
        Assert.True(taken > 0);
        Assert.Equal(0, torn);
    }
}
