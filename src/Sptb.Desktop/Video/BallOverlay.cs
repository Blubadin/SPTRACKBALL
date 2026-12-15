using Sptb.Domain;

namespace Sptb.Desktop.Video;

/// <summary>One visible, known ball position in source image pixels.</summary>
/// <param name="Frame">Frame number.</param>
/// <param name="X">Source image X.</param>
/// <param name="Y">Source image Y.</param>
/// <param name="IsInterpolated">True when <c>Source == Source.Interpolated</c>; false for <c>Cv</c>/<c>Human</c>.</param>
public sealed record BallOverlayPoint(long Frame, double X, double Y, bool IsInterpolated);

/// <summary>A contiguous trail segment of visible ball points with uniform style (solid or dashed).</summary>
/// <param name="Points">Ordered points in the segment (at least 2 points to draw a line).</param>
/// <param name="IsInterpolated">True when this segment represents interpolated points.</param>
public sealed record BallTrailSegment(IReadOnlyList<BallOverlayPoint> Points, bool IsInterpolated);

/// <summary>Current ball marker + recent trail for one frame. Null <see cref="Current"/> means UNKNOWN/NotVisible (draw nothing).</summary>
/// <param name="Current">Current frame ball point, or null when UNKNOWN / NotVisible.</param>
/// <param name="Segments">Contiguous trail segments; always broken across UNKNOWN / NotVisible gaps.</param>
public sealed record BallOverlay(BallOverlayPoint? Current, IReadOnlyList<BallTrailSegment> Segments)
{
    /// <summary>An empty overlay (nothing drawn).</summary>
    public static BallOverlay Empty { get; } = new(null, []);

    /// <summary>Builds a <see cref="BallOverlay"/> for <paramref name="frame"/> in source image pixels.</summary>
    public static BallOverlay FromPoints(long frame, IReadOnlyList<BallPoint> points, int trailFrames = 12) =>
        Build(frame, points, trailFrames, static bp => bp.Image.TryGetValue(out var p) ? (p.X, p.Y) : null);

    /// <summary>Builds a <see cref="BallOverlay"/> for <paramref name="frame"/> in pitch metres (for the 2D mini map).</summary>
    public static BallOverlay FromPitchPoints(long frame, IReadOnlyList<BallPoint> points, int trailFrames = 12) =>
        Build(frame, points, trailFrames, static bp => bp.Pitch.TryGetValue(out var p) ? (p.X, p.Y) : null);

    private static BallOverlay Build(long frame, IReadOnlyList<BallPoint> points, int trailFrames, Func<BallPoint, (double X, double Y)?> coords)
    {
        if (points.Count == 0)
        {
            return Empty;
        }

        var minFrame = Math.Max(0, frame - Math.Max(0, trailFrames));
        BallOverlayPoint? current = null;
        var visible = new List<BallOverlayPoint>();
        foreach (var bp in points)
        {
            if (bp.Frame < minFrame || bp.Frame > frame)
            {
                continue;
            }

            if (!bp.State.TryGetValue(out var st) || st != BallState.Visible || coords(bp) is not { } pos || !double.IsFinite(pos.X) || !double.IsFinite(pos.Y))
            {
                continue;
            }

            var pt = new BallOverlayPoint(bp.Frame, pos.X, pos.Y, bp.Source == Source.Interpolated);
            visible.Add(pt);
            if (bp.Frame == frame)
            {
                current = pt;
            }
        }

        if (current is null)
        {
            return Empty;
        }

        visible.Sort(static (a, b) => a.Frame.CompareTo(b.Frame));
        return new BallOverlay(current, BuildSegments(visible));
    }

    /// <summary>Splits visible trail points into contiguous segments, breaking across any missing/UNKNOWN frame gap.</summary>
    public static IReadOnlyList<BallTrailSegment> BuildSegments(IReadOnlyList<BallOverlayPoint> visible)
    {
        if (visible.Count < 2)
        {
            return [];
        }

        var segments = new List<BallTrailSegment>();
        var run = new List<BallOverlayPoint> { visible[0] };
        for (var i = 1; i < visible.Count; i++)
        {
            var prev = visible[i - 1];
            var cur = visible[i];
            if (cur.Frame - prev.Frame > 1)
            {
                if (run.Count >= 2)
                {
                    segments.Add(new BallTrailSegment([.. run], run[^1].IsInterpolated));
                }

                run.Clear();
                run.Add(cur);
            }
            else if (cur.IsInterpolated != prev.IsInterpolated)
            {
                // Keep endpoint continuity when transitioning between solid (Cv) and dashed (Interpolated);
                // a segment touching an interpolated point is drawn dashed.
                run.Add(cur);
                if (run.Count >= 2)
                {
                    segments.Add(new BallTrailSegment([.. run], true));
                }

                run.Clear();
                run.Add(cur);
            }
            else
            {
                run.Add(cur);
            }
        }

        if (run.Count >= 2)
        {
            segments.Add(new BallTrailSegment([.. run], run[^1].IsInterpolated));
        }

        return segments;
    }
}
