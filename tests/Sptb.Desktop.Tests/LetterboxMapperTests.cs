using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>Overlay coordinates: source pixels (top-left corner of the top-left pixel = 0,0) to control units of a uniformly scaled, centred video, and back.</summary>
public sealed class LetterboxMapperTests
{
    [Fact]
    public void Same_aspect_fills_the_control_with_no_bars()
    {
        var map = new LetterboxMapper(1920, 1080, 960, 540);
        Assert.Equal(0.5, map.Scale, 12);
        Assert.Equal((0.0, 0.0, 960.0, 540.0), map.VideoRect);
        Assert.Equal((960.0, 540.0), map.SourceToControl(1920, 1080));
    }

    [Fact]
    public void Wider_control_gets_pillarbox_bars_left_and_right()
    {
        var map = new LetterboxMapper(1920, 1080, 1000, 300);
        var scale = 300.0 / 1080.0;
        Assert.Equal(scale, map.Scale, 12);
        var (x, y, w, h) = map.VideoRect;
        Assert.Equal((1000 - (1920 * scale)) / 2, x, 9);
        Assert.Equal(0, y, 9);
        Assert.Equal(1920 * scale, w, 9);
        Assert.Equal(300, h, 9);
    }

    [Fact]
    public void Taller_control_gets_letterbox_bars_top_and_bottom()
    {
        var map = new LetterboxMapper(1920, 1080, 800, 800);
        var (x, y, w, h) = map.VideoRect;
        Assert.Equal(0, x, 9);
        Assert.Equal((800 - 450) / 2.0, y, 9);
        Assert.Equal(800, w, 9);
        Assert.Equal(450, h, 9);
        Assert.Equal((400.0, 400.0), map.SourceToControl(960, 540));
    }

    [Theory]
    [InlineData(1920, 1080, 1280, 720, 0)]
    [InlineData(1920, 1080, 1000, 300, 0)]
    [InlineData(1920, 1080, 640, 900, 0)]
    [InlineData(3840, 2160, 1366, 700, 90)]
    [InlineData(1280, 720, 333, 777, 180)]
    [InlineData(1280, 720, 777, 333, 270)]
    public void Control_to_source_is_the_inverse_of_source_to_control(double sw, double sh, double cw, double ch, int rotation)
    {
        var map = new LetterboxMapper(sw, sh, cw, ch, rotation);
        foreach (var (x, y) in new[] { (0.0, 0.0), (sw, sh), (12.5, 700.25), (sw / 3, sh / 7) })
        {
            var (u, v) = map.SourceToControl(x, y);
            var back = map.ControlToSource(u, v);
            Assert.NotNull(back);
            Assert.Equal(x, back.Value.X, 6);
            Assert.Equal(y, back.Value.Y, 6);
        }
    }

    [Fact]
    public void A_rectangle_keeps_its_place_on_the_picture_when_the_window_is_resized()
    {
        // The box covers source x 400..800, y 200..500 on a 1280x720 frame: the same fraction of the shown picture at any control size.
        foreach (var (cw, ch) in new[] { (1280.0, 720.0), (640.0, 360.0), (1600.0, 500.0), (500.0, 1600.0) })
        {
            var map = new LetterboxMapper(1280, 720, cw, ch);
            var (vx, vy, vw, vh) = map.VideoRect;
            var (left, top) = map.SourceToControl(400, 200);
            var (right, bottom) = map.SourceToControl(800, 500);
            Assert.Equal(vx + (vw * 400 / 1280), left, 9);
            Assert.Equal(vy + (vh * 200 / 720), top, 9);
            Assert.Equal(vx + (vw * 800 / 1280), right, 9);
            Assert.Equal(vy + (vh * 500 / 720), bottom, 9);
        }
    }

    [Fact]
    public void Rotation_90_turns_the_frame_clockwise()
    {
        // A 200x100 frame turned 90 degrees clockwise is shown 100 wide, 200 tall; its top-left corner goes to the top-right.
        var map = new LetterboxMapper(200, 100, 100, 200, 90);
        Assert.Equal(100, map.DisplayWidth, 9);
        Assert.Equal(200, map.DisplayHeight, 9);
        var (x, y) = map.SourceToControl(0, 0);
        Assert.Equal(100, x, 9);
        Assert.Equal(0, y, 9);
    }

    [Fact]
    public void Empty_control_or_frame_has_no_scale_and_no_inverse()
    {
        Assert.Equal(0, new LetterboxMapper(1920, 1080, 0, 500).Scale, 12);
        Assert.Equal(0, new LetterboxMapper(0, 0, 500, 500).Scale, 12);
        Assert.Null(new LetterboxMapper(1920, 1080, 0, 0).ControlToSource(10, 10));
    }
}
