using Sptb.Desktop.Timeline;
using Sptb.Domain;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>Red-first pure logic tests for <see cref="TimelineCoordinateMapper"/> and <see cref="TimelineTimeAxis"/>.</summary>
public sealed class TimelineCoordinateMapperTests
{
    [Theory]
    [InlineData(200, 800.0, 1.0, 0.0)]
    [InlineData(200, 800.0, 2.5, 120.0)]
    [InlineData(200, 800.0, 10.0, 1500.0)]
    [InlineData(500, 937.0, 1.73, 211.25)]
    [InlineData(500, 937.0, 32.0, 8400.0)]
    public void Pixel_and_frame_conversion_round_trips_every_frame_across_zoom_levels(
        long frameCount,
        double viewportWidth,
        double zoom,
        double scrollOffsetPx)
    {
        var mapper = new TimelineCoordinateMapper(frameCount, viewportWidth);
        mapper.SetZoom(zoom);
        mapper.SetScrollOffset(scrollOffsetPx);

        for (long f = 0; f < frameCount; f++)
        {
            var x = mapper.FrameToViewportX(f);
            var back = mapper.ViewportXToFrame(x);
            Assert.Equal(f, back);

            var centerX = mapper.FrameCenterToViewportX(f);
            Assert.Equal(f, mapper.ViewportXToFrame(centerX));
        }
    }

    [Fact]
    public void Pixels_inside_frame_cell_map_to_that_frame_when_zoomed_in()
    {
        var mapper = new TimelineCoordinateMapper(frameCount: 100, viewportWidth: 500);
        mapper.SetZoom(4.0); // TotalWidth = 2000 => 20 px/frame
        mapper.SetScrollOffset(200); // Frame 10 starts at viewport X = 0

        Assert.Equal(10, mapper.ViewportXToFrame(0.0));
        Assert.Equal(10, mapper.ViewportXToFrame(10.0));
        Assert.Equal(10, mapper.ViewportXToFrame(19.99));
        Assert.Equal(11, mapper.ViewportXToFrame(20.0));
        Assert.Equal(0, mapper.ViewportXToFrame(-500.0));
        Assert.Equal(99, mapper.ViewportXToFrame(5000.0));
    }

    [Fact]
    public void MoveSpan_clamps_within_video_bounds_and_preserves_duration()
    {
        var mapper = new TimelineCoordinateMapper(frameCount: 1000, viewportWidth: 800);
        var original = new FrameSpan(100, 150);

        // Move past start -> clamps to [0, 50]
        var movedLeft = mapper.MoveSpan(original, -500);
        Assert.Equal(new FrameSpan(0, 50), movedLeft);

        // Move past end -> clamps to [949, 999]
        var movedRight = mapper.MoveSpan(original, 2000);
        Assert.Equal(new FrameSpan(949, 999), movedRight);

        // Normal move
        var movedMid = mapper.MoveSpan(original, 25);
        Assert.Equal(new FrameSpan(125, 175), movedMid);

        // Instant event
        var instantMoved = mapper.MoveSpan(FrameSpan.Instant(10), -50);
        Assert.Equal(FrameSpan.Instant(0), instantMoved);
    }

    [Fact]
    public void TrimStart_and_TrimEnd_enforce_start_less_or_equal_end_and_video_bounds()
    {
        var mapper = new TimelineCoordinateMapper(frameCount: 1000, viewportWidth: 800);
        var original = new FrameSpan(100, 150);

        // Trim start past end -> clamped to end (150)
        var trimStartPastEnd = mapper.TrimStart(original, 200);
        Assert.Equal(new FrameSpan(150, 150), trimStartPastEnd);
        Assert.True(trimStartPastEnd.Start <= trimStartPastEnd.End);

        // Trim start before 0 -> clamped to 0
        var trimStartBeforeZero = mapper.TrimStart(original, -500);
        Assert.Equal(new FrameSpan(0, 150), trimStartBeforeZero);

        // Trim end before start -> clamped to start (100)
        var trimEndBeforeStart = mapper.TrimEnd(original, -200);
        Assert.Equal(new FrameSpan(100, 100), trimEndBeforeStart);
        Assert.True(trimEndBeforeStart.Start <= trimEndBeforeStart.End);

        // Trim end past FrameCount-1 -> clamped to 999
        var trimEndPastMax = mapper.TrimEnd(original, 5000);
        Assert.Equal(new FrameSpan(100, 999), trimEndPastMax);
    }

    [Fact]
    public void ZoomAt_keeps_anchor_frame_under_cursor_and_clamps_scroll()
    {
        var mapper = new TimelineCoordinateMapper(frameCount: 10000, viewportWidth: 1000);
        mapper.SetZoom(4.0); // 0.4 px/frame, total = 4000
        mapper.SetScrollOffset(1200);

        const double anchorX = 400.0;
        var frameBefore = mapper.ViewportXToFrame(anchorX); // contentX = 1600 => frame 4000

        mapper.ZoomAt(8.0, anchorX);
        var frameAfter = mapper.ViewportXToFrame(anchorX);

        Assert.InRange(Math.Abs(frameAfter - frameBefore), 0, 1);
        Assert.InRange(mapper.ScrollOffsetPx, 0, mapper.MaxScrollOffsetPx);
    }

    [Fact]
    public void TimeAxis_produces_mm_ss_labels_only_for_cfr_and_empty_for_vfr()
    {
        var mapper = new TimelineCoordinateMapper(frameCount: 90000, viewportWidth: 900); // 60 min at 25fps
        mapper.SetZoom(2.0);
        mapper.SetScrollOffset(0);

        var cfr = new VideoInfo(
            VideoId: new string('a', 64),
            Width: 1920,
            Height: 1080,
            FrameCount: 90000,
            TimeBaseNumerator: 1,
            TimeBaseDenominator: 25,
            FrameRateNumerator: 25,
            FrameRateDenominator: 1,
            IsConstantFrameRate: true,
            Duration: TimeSpan.FromMinutes(60),
            PtsSha256: new string('b', 64));

        var ticks = TimelineTimeAxis.BuildTicks(mapper, cfr, minLabelSpacingPx: 80);
        Assert.NotEmpty(ticks);
        Assert.All(ticks, tick => Assert.Matches(@"^\d{2,}:\d{2}$", tick.Label));

        var vfr = cfr with { IsConstantFrameRate = false };
        Assert.Empty(TimelineTimeAxis.BuildTicks(mapper, vfr, minLabelSpacingPx: 80));
    }
}
