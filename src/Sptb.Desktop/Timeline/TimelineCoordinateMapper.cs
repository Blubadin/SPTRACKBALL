using System.Globalization;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;

namespace Sptb.Desktop.Timeline;

/// <summary>One labelled tick on the frame-based timeline ruler (mm:ss only).</summary>
/// <param name="Frame">Video frame index of this tick.</param>
/// <param name="ViewportX">Horizontal position in viewport DIPs.</param>
/// <param name="Label">Formatted mm:ss label.</param>
public readonly record struct TimelineTick(long Frame, double ViewportX, string Label);

/// <summary>
/// Pure-C# coordinate mapper between video frames and timeline DIP coordinates (no WPF dependencies).
/// Guarantees exact frame round-tripping across zoom levels and clamping of spans inside <c>[0, FrameCount - 1]</c> with <c>Start &lt;= End</c>.
/// </summary>
public sealed class TimelineCoordinateMapper
{
    private const double Epsilon = 1e-7;
    private readonly double _minZoom = 1.0;
    private long _frameCount;
    private double _viewportWidth;
    private double _zoom = 1.0;
    private double _scrollOffsetPx;

    /// <summary>Creates a coordinate mapper for a video of <paramref name="frameCount"/> frames and <paramref name="viewportWidth"/> DIPs.</summary>
    public TimelineCoordinateMapper(long frameCount, double viewportWidth)
    {
        _frameCount = Math.Max(0, frameCount);
        _viewportWidth = Math.Max(1.0, viewportWidth);
    }

    /// <summary>Total number of frames in the bound video.</summary>
    public long FrameCount => _frameCount;

    /// <summary>Viewport width in DIPs.</summary>
    public double ViewportWidth => _viewportWidth;

    /// <summary>Minimum zoom factor (full video fits viewport).</summary>
    public double MinZoom => _minZoom;

    /// <summary>Maximum zoom factor (allows zooming down to individual frames).</summary>
    public double MaxZoom => Math.Max(64.0, _frameCount <= 0 ? 64.0 : (_frameCount * 32.0) / _viewportWidth);

    /// <summary>Current zoom factor in <c>[MinZoom, MaxZoom]</c>.</summary>
    public double Zoom => _zoom;

    /// <summary>Total scrollable content width in DIPs.</summary>
    public double TotalContentWidth => _viewportWidth * _zoom;

    /// <summary>Pixels per frame at current zoom and viewport width.</summary>
    public double PixelsPerFrame => _frameCount <= 0 ? _viewportWidth : TotalContentWidth / _frameCount;

    /// <summary>Maximum valid horizontal scroll offset in DIPs.</summary>
    public double MaxScrollOffsetPx => Math.Max(0.0, TotalContentWidth - _viewportWidth);

    /// <summary>Current horizontal scroll offset in DIPs.</summary>
    public double ScrollOffsetPx => _scrollOffsetPx;

    /// <summary>Updates frame count and clamps scroll/zoom.</summary>
    public void SetFrameCount(long frameCount)
    {
        _frameCount = Math.Max(0, frameCount);
        _zoom = Math.Clamp(_zoom, MinZoom, MaxZoom);
        _scrollOffsetPx = Math.Clamp(_scrollOffsetPx, 0.0, MaxScrollOffsetPx);
    }

    /// <summary>Updates viewport width while preserving relative scroll position.</summary>
    public void SetViewportWidth(double viewportWidth)
    {
        var nextWidth = Math.Max(1.0, viewportWidth);
        if (Math.Abs(nextWidth - _viewportWidth) < 1e-6) return;
        var ratio = _viewportWidth > 0 ? _scrollOffsetPx / _viewportWidth : 0;
        _viewportWidth = nextWidth;
        _zoom = Math.Clamp(_zoom, MinZoom, MaxZoom);
        _scrollOffsetPx = Math.Clamp(ratio * _viewportWidth, 0.0, MaxScrollOffsetPx);
    }

    /// <summary>Sets zoom directly and clamps scroll offset.</summary>
    public void SetZoom(double zoom)
    {
        _zoom = double.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : MinZoom;
        _scrollOffsetPx = Math.Clamp(_scrollOffsetPx, 0.0, MaxScrollOffsetPx);
    }

    /// <summary>Zooms around <paramref name="anchorViewportX"/> so the frame under the cursor stays anchored.</summary>
    public void ZoomAt(double newZoom, double anchorViewportX)
    {
        var clampedAnchor = Math.Clamp(anchorViewportX, 0.0, _viewportWidth);
        var oldPpf = PixelsPerFrame;
        var anchorFramePos = oldPpf > 0 ? (clampedAnchor + _scrollOffsetPx) / oldPpf : 0.0;

        _zoom = double.IsFinite(newZoom) ? Math.Clamp(newZoom, MinZoom, MaxZoom) : MinZoom;
        var newPpf = PixelsPerFrame;
        _scrollOffsetPx = Math.Clamp(anchorFramePos * newPpf - clampedAnchor, 0.0, MaxScrollOffsetPx);
    }

    /// <summary>Sets horizontal scroll offset clamped to valid bounds.</summary>
    public void SetScrollOffset(double scrollOffsetPx)
    {
        _scrollOffsetPx = double.IsFinite(scrollOffsetPx) ? Math.Clamp(scrollOffsetPx, 0.0, MaxScrollOffsetPx) : 0.0;
    }

    /// <summary>Pans horizontally by <paramref name="deltaPx"/> clamped to valid bounds.</summary>
    public void PanBy(double deltaPx) => SetScrollOffset(_scrollOffsetPx + deltaPx);

    /// <summary>Returns the content X (left edge) of <paramref name="frame"/>.</summary>
    public double FrameToContentX(long frame) => frame * PixelsPerFrame;

    /// <summary>Returns the viewport X (left edge) of <paramref name="frame"/>.</summary>
    public double FrameToViewportX(long frame) => (frame * PixelsPerFrame) - _scrollOffsetPx;

    /// <summary>Returns the viewport X of the horizontal center of <paramref name="frame"/>.</summary>
    public double FrameCenterToViewportX(long frame) => ((frame + 0.5) * PixelsPerFrame) - _scrollOffsetPx;

    /// <summary>Returns the viewport X of the right edge of inclusive <paramref name="frame"/>.</summary>
    public double FrameEndToViewportX(long frame) => ((frame + 1) * PixelsPerFrame) - _scrollOffsetPx;

    /// <summary>Converts a viewport X position to the exact clamped frame index in <c>[0, FrameCount - 1]</c>.</summary>
    public long ViewportXToFrame(double viewportX)
    {
        if (_frameCount <= 1) return 0;
        var ppf = PixelsPerFrame;
        if (ppf <= 0) return 0;

        var raw = (viewportX + _scrollOffsetPx) / ppf;
        var frame = (long)Math.Floor(raw + Epsilon);
        return Math.Clamp(frame, 0, _frameCount - 1);
    }

    /// <summary>Converts a horizontal drag distance in pixels to a rounded frame delta.</summary>
    public long DeltaPxToDeltaFrames(double deltaPx)
    {
        var ppf = PixelsPerFrame;
        return ppf <= 0 ? 0 : (long)Math.Round(deltaPx / ppf, MidpointRounding.AwayFromZero);
    }

    /// <summary>Returns the inclusive visible frame range <c>(FirstFrame, LastFrame)</c> with optional pixel margin for viewport culling.</summary>
    public (long FirstFrame, long LastFrame) GetVisibleFrameRange(double marginPx = 0.0)
    {
        if (_frameCount <= 0) return (0, -1);
        var ppf = PixelsPerFrame;
        if (ppf <= 0) return (0, _frameCount - 1);

        var left = Math.Max(0.0, _scrollOffsetPx - marginPx);
        var right = _scrollOffsetPx + _viewportWidth + marginPx;
        var first = Math.Clamp((long)Math.Floor(left / ppf), 0, _frameCount - 1);
        var last = Math.Clamp((long)Math.Ceiling(right / ppf), 0, _frameCount - 1);
        return (first, last);
    }

    /// <summary>Moves <paramref name="span"/> by <paramref name="deltaFrames"/>, preserving span length and clamping within <c>[0, FrameCount - 1]</c>.</summary>
    public FrameSpan MoveSpan(FrameSpan span, long deltaFrames)
    {
        if (_frameCount <= 0) return span;
        var maxFrame = _frameCount - 1;
        var len = Math.Min(span.End - span.Start, maxFrame);
        var newStart = span.Start + deltaFrames;
        if (newStart < 0) newStart = 0;
        var newEnd = newStart + len;
        if (newEnd > maxFrame)
        {
            newEnd = maxFrame;
            newStart = Math.Max(0, newEnd - len);
        }

        return new FrameSpan(newStart, newEnd);
    }

    /// <summary>Trims the start of <paramref name="span"/> by <paramref name="deltaFrames"/>, clamped to <c>[0, span.End]</c>.</summary>
    public FrameSpan TrimStart(FrameSpan span, long deltaFrames)
    {
        if (_frameCount <= 0) return span;
        var maxEnd = Math.Min(span.End, _frameCount - 1);
        var newStart = Math.Clamp(span.Start + deltaFrames, 0, maxEnd);
        return new FrameSpan(newStart, maxEnd);
    }

    /// <summary>Trims the end of <paramref name="span"/> by <paramref name="deltaFrames"/>, clamped to <c>[span.Start, FrameCount - 1]</c>.</summary>
    public FrameSpan TrimEnd(FrameSpan span, long deltaFrames)
    {
        if (_frameCount <= 0) return span;
        var maxFrame = _frameCount - 1;
        var clampedStart = Math.Clamp(span.Start, 0, maxFrame);
        var newEnd = Math.Clamp(span.End + deltaFrames, clampedStart, maxFrame);
        return new FrameSpan(clampedStart, newEnd);
    }
}

/// <summary>Builds frame-derived <c>mm:ss</c> time-axis ticks (T10: mm:ss labels only; CFR required per MASTER §3 invariant 2).</summary>
public static class TimelineTimeAxis
{
    private static readonly int[] StepSeconds = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800];

    /// <summary>Generates visible ticks with <c>mm:ss</c> labels for a CFR video; returns empty when <paramref name="info"/> is null or VFR.</summary>
    public static IReadOnlyList<TimelineTick> BuildTicks(TimelineCoordinateMapper mapper, VideoInfo? info, double minLabelSpacingPx = 80.0)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        if (info is null || !info.IsConstantFrameRate || info.FrameRateNumerator <= 0 || info.FrameRateDenominator <= 0 || mapper.FrameCount <= 0)
        {
            return [];
        }

        var fps = (double)info.FrameRateNumerator / info.FrameRateDenominator;
        var pxPerSecond = mapper.PixelsPerFrame * fps;
        if (pxPerSecond <= 0 || !double.IsFinite(pxPerSecond)) return [];

        var stepSec = StepSeconds[^1];
        foreach (var candidate in StepSeconds)
        {
            if (candidate * pxPerSecond >= minLabelSpacingPx)
            {
                stepSec = candidate;
                break;
            }
        }

        var (firstFrame, lastFrame) = mapper.GetVisibleFrameRange(minLabelSpacingPx);
        var firstTime = Timecode.FrameTime(firstFrame, info);
        var lastTime = Timecode.FrameTime(lastFrame, info);
        if (firstTime is null || lastTime is null) return [];

        var startSec = Math.Max(0L, (long)Math.Floor(firstTime.Value.TotalSeconds / stepSec) * stepSec);
        var endSec = (long)Math.Ceiling(lastTime.Value.TotalSeconds);
        var ticks = new List<TimelineTick>();
        var lastDrawnX = double.NegativeInfinity;

        for (var sec = startSec; sec <= endSec; sec += stepSec)
        {
            // ceil, not floor: the first frame AT OR AFTER the labelled second, so "00:01" never sits before one real second (29.97 fps: 30, not 29).
            var frame = (long)((((Int128)sec * info.FrameRateNumerator) + info.FrameRateDenominator - 1) / info.FrameRateDenominator);
            if (frame < 0 || frame >= mapper.FrameCount) continue;

            var x = mapper.FrameToViewportX(frame);
            if (x - lastDrawnX < minLabelSpacingPx * 0.75) continue;

            var mins = sec / 60;
            var remSec = sec % 60;
            var label = string.Create(CultureInfo.InvariantCulture, $"{mins:00}:{remSec:00}");
            ticks.Add(new TimelineTick(frame, x, label));
            lastDrawnX = x;
        }

        return ticks;
    }
}
