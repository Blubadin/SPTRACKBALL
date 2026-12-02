using Sptb.Media.Export;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Media.Tests;

public sealed class BufferAndOrderTests
{
    [Fact]
    public void Writer_never_gets_a_buffer_the_reader_still_holds()
    {
        using var exchange = new FrameBufferExchange(bufferBytes: 16, count: 2);
        var a = exchange.RentForWrite(CancellationToken.None);
        exchange.PublishWritten(a, 0, 0);
        var b = exchange.RentForWrite(CancellationToken.None);
        Assert.NotSame(a, b);
        exchange.PublishWritten(b, 1, 1);

        Assert.True(exchange.TryTakeForRead(CancellationToken.None, out var first));
        Assert.Same(a, first.Buffer);
        Assert.Equal(0, first.FrameIndex);

        // Both buffers are out (one ready, one with the reader): the writer must wait.
        using (var shortWait = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
        {
            Assert.ThrowsAny<OperationCanceledException>(() => exchange.RentForWrite(shortWait.Token));
        }

        exchange.ReturnAfterRead(first.Buffer);
        var again = exchange.RentForWrite(CancellationToken.None);
        Assert.Same(a, again);
    }

    [Fact]
    public void Returning_a_buffer_that_is_not_held_by_the_reader_is_an_error()
    {
        using var exchange = new FrameBufferExchange(16, 2);
        var a = exchange.RentForWrite(CancellationToken.None);
        Assert.Throws<InvalidOperationException>(() => exchange.ReturnAfterRead(a));
        Assert.Throws<InvalidOperationException>(() => exchange.ReturnAfterRead(new byte[16]));
    }

    [Fact]
    public void Completed_exchange_ends_the_reader_after_pending_frames()
    {
        using var exchange = new FrameBufferExchange(16, 2);
        var a = exchange.RentForWrite(CancellationToken.None);
        exchange.PublishWritten(a, 7, 70);
        exchange.CompleteWriting();
        Assert.True(exchange.TryTakeForRead(CancellationToken.None, out var f));
        Assert.Equal(7, f.FrameIndex);
        Assert.Equal(70, f.Pts);
        exchange.ReturnAfterRead(f.Buffer);
        Assert.False(exchange.TryTakeForRead(CancellationToken.None, out _));
    }

    [Theory]
    [InlineData(ClipEncoder.MediaFoundation, new[] { ClipEncoder.MediaFoundation, ClipEncoder.Nvenc, ClipEncoder.Amf, ClipEncoder.Qsv })]
    [InlineData(ClipEncoder.Amf, new[] { ClipEncoder.Amf, ClipEncoder.MediaFoundation, ClipEncoder.Nvenc, ClipEncoder.Qsv })]
    [InlineData(ClipEncoder.Qsv, new[] { ClipEncoder.Qsv, ClipEncoder.MediaFoundation, ClipEncoder.Nvenc, ClipEncoder.Amf })]
    public void Encoder_fallback_is_preferred_first_then_enum_order(ClipEncoder preferred, ClipEncoder[] expected)
    {
        Assert.Equal(expected, ClipEncoderOrder.For(preferred));
    }

    [Fact]
    public void Encoder_names_are_the_lgpl_hardware_or_os_encoders()
    {
        Assert.Equal("h264_mf", ClipEncoderOrder.FfmpegName(ClipEncoder.MediaFoundation));
        Assert.Equal("h264_nvenc", ClipEncoderOrder.FfmpegName(ClipEncoder.Nvenc));
        Assert.Equal("h264_amf", ClipEncoderOrder.FfmpegName(ClipEncoder.Amf));
        Assert.Equal("h264_qsv", ClipEncoderOrder.FfmpegName(ClipEncoder.Qsv));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipEncoderOrder.FfmpegName((ClipEncoder)99));
    }

    [Fact]
    public void Frame_cache_evicts_least_recently_used_by_bytes()
    {
        var cache = new FrameCache(maxBytes: 30);
        cache.Put(1, new byte[10]);
        cache.Put(2, new byte[10]);
        cache.Put(3, new byte[10]);
        Assert.True(cache.TryGet(1, out _));
        cache.Put(4, new byte[10]);
        Assert.False(cache.TryGet(2, out _));
        Assert.True(cache.TryGet(1, out _));
        Assert.True(cache.TryGet(3, out _));
        Assert.True(cache.TryGet(4, out _));
        cache.Clear();
        Assert.False(cache.TryGet(1, out _));
        Assert.Equal(0, cache.Bytes);
    }

    [Fact]
    public void Media_source_never_starts_a_process_or_names_ffmpeg_exe()
    {
        var dir = Path.Combine(TestPaths.RepoRoot, "src", "Sptb.Media");
        foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Process.Start", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ProcessStartInfo", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ffmpeg.exe", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ffprobe", text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
