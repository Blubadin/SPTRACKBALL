using Sptb.Desktop.Pages;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T16: zoom and pan of the Calibrate picture area are plain maths.</summary>
public sealed class CalibrateViewMapperTests
{
    private static CalibrateViewMapper Wide() => new(1280, 384, 800, 600);

    [Fact]
    public void Whole_picture_is_centred_and_letterboxed_at_zoom_one()
    {
        var m = Wide();
        Assert.Equal(800.0 / 1280, m.Scale, 12);
        var (x0, y0) = m.SourceToControl(0, 0);
        var (x1, y1) = m.SourceToControl(1280, 384);
        Assert.Equal(0, x0, 9);
        Assert.Equal(800, x1, 9);
        Assert.Equal((600 - (384 * m.Scale)) / 2, y0, 9);
        Assert.Equal(600 - y0, y1, 9);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(640, 192)]
    [InlineData(1279.5, 383.5)]
    public void Control_and_picture_points_convert_back_and_forth_at_any_zoom_and_pan(double x, double y)
    {
        foreach (var m in new[] { Wide(), Wide().ZoomedAt(300, 200, 4).PannedBy(-40, 25), Wide().ZoomedAt(10, 10, 32) })
        {
            var c = m.SourceToControl(x, y);
            var back = m.ControlToSource(c.X, c.Y)!.Value;
            Assert.Equal(x, back.X, 6);
            Assert.Equal(y, back.Y, 6);
        }
    }

    [Fact]
    public void Zooming_keeps_the_point_under_the_pointer_where_it_was()
    {
        var m = Wide();
        var before = m.ControlToSource(250, 310)!.Value;
        var zoomed = m.ZoomedAt(250, 310, 6);
        Assert.Equal(6, zoomed.Zoom, 9);
        var after = zoomed.ControlToSource(250, 310)!.Value;
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
    }

    [Fact]
    public void Zoom_is_limited_and_fit_goes_back_to_the_whole_picture()
    {
        var m = Wide().ZoomedAt(400, 300, 1000);
        Assert.Equal(CalibrateViewMapper.MaxZoom, m.Zoom, 9);
        Assert.Equal(CalibrateViewMapper.MinZoom, Wide().ZoomedAt(400, 300, 0.001).Zoom, 9);
        var fitted = m.Fitted();
        Assert.Equal(1, fitted.Zoom, 9);
        Assert.Equal(0, fitted.PanX, 9);
        Assert.Equal(0, fitted.PanY, 9);
    }

    [Fact]
    public void The_picture_can_never_be_panned_out_of_sight()
    {
        var m = Wide().ZoomedAt(400, 300, 4).PannedBy(1e9, -1e9);
        var (left, top) = m.SourceToControl(0, 0);
        var (right, bottom) = m.SourceToControl(1280, 384);
        Assert.True(left <= 800 - CalibrateViewMapper.KeepVisible + 1e-6, $"left {left}");
        Assert.True(bottom >= CalibrateViewMapper.KeepVisible - 1e-6, $"bottom {bottom}");
        Assert.True(right > left && bottom > top);
    }

    [Theory]
    [InlineData(0, 0, 800, 600)]
    [InlineData(1280, 384, 0, 600)]
    [InlineData(1280, 384, 800, 0)]
    [InlineData(double.NaN, 384, 800, 600)]
    public void An_empty_or_unknown_size_gives_no_mapping_and_does_not_throw(double sw, double sh, double cw, double ch)
    {
        var m = new CalibrateViewMapper(sw, sh, cw, ch);
        Assert.Equal(0, m.Scale);
        Assert.Null(m.ControlToSource(10, 10));
        _ = m.ZoomedAt(5, 5, 2);
        _ = m.PannedBy(3, 3);
        _ = m.Clamped();
    }

    [Fact]
    public void Inside_picture_test_uses_picture_pixels()
    {
        var m = Wide();
        Assert.True(m.IsInsidePicture(0, 0));
        Assert.True(m.IsInsidePicture(1280, 384));
        Assert.False(m.IsInsidePicture(-0.1, 10));
        Assert.False(m.IsInsidePicture(10, 384.1));
    }
}
