using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>The test player paints the frame number into every frame as a barcode, so a test can read back which frame is really on screen.</summary>
public sealed class FrameBarcodeTests
{
    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(1499L)]
    [InlineData(123_456L)]
    [InlineData(4_000_000_000L)]
    public void Painted_frame_number_reads_back(long frame)
    {
        foreach (var (width, height) in new[] { (1280, 720), (320, 180), (1920, 1080) })
        {
            var stride = width * 4;
            var pixels = new byte[stride * height];
            FakeFrameRenderer.Render(pixels, width, height, stride, frame);
            Assert.Equal(frame, FrameBarcode.Decode(pixels, width, height, stride));
        }
    }

    [Fact]
    public void A_blank_picture_is_not_read_as_a_frame_number()
    {
        var pixels = new byte[320 * 4 * 180];
        Assert.Null(FrameBarcode.Decode(pixels, 320, 180, 320 * 4));
    }

    [Fact]
    public void Neighbouring_frames_look_different()
    {
        var a = new byte[640 * 4 * 360];
        var b = new byte[640 * 4 * 360];
        FakeFrameRenderer.Render(a, 640, 360, 640 * 4, 41);
        FakeFrameRenderer.Render(b, 640, 360, 640 * 4, 42);
        Assert.NotEqual(a, b);
    }
}
