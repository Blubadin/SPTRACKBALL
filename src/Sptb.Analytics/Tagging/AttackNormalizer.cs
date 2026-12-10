using Sptb.Domain;

namespace Sptb.Analytics.Tagging;

/// <summary>A point as stored and the same point turned so the team attacks left to right (X toward the attacked goal at X = L).</summary>
/// <param name="Raw">The stored point (untouched).</param>
/// <param name="AttackLeftToRight">The turned point, or UNKNOWN when the point, the direction or (for TowardG1) the pitch size is unknown.</param>
public readonly record struct PitchPointPair(Known<PitchPoint> Raw, Known<PitchPoint> AttackLeftToRight);

/// <summary>The one function that turns pitch points to "attacking left to right" (domain-v1 section 3 and v1.6). It never changes its inputs.</summary>
public static class AttackNormalizer
{
    /// <summary>Turns a point. TowardG2 keeps it, TowardG1 gives (L - X, W - Y), an unknown direction gives UNKNOWN.</summary>
    /// <param name="raw">The stored point.</param>
    /// <param name="direction">The direction of the team that made the event in that period.</param>
    /// <param name="pitchLength">Pitch length L in metres.</param>
    /// <param name="pitchWidth">Pitch width W in metres.</param>
    /// <returns>The turned point: unknown with the reason of <paramref name="raw"/> when it is unknown, UNKNOWN(NotTagged) for an unknown direction, or (TowardG1 only) UNKNOWN with the reason of the unknown pitch size.</returns>
    public static Known<PitchPoint> Normalize(Known<PitchPoint> raw, Known<PlayDirection> direction, Known<double> pitchLength, Known<double> pitchWidth)
    {
        if (!raw.TryGetValue(out var p)) return Known.Unknown<PitchPoint>(raw.Reason!.Value);
        if (!direction.TryGetValue(out var d)) return Known.Unknown<PitchPoint>(UnknownReason.NotTagged);
        if (d == PlayDirection.TowardG2) return raw;
        if (!pitchLength.TryGetValue(out var l) || !pitchWidth.TryGetValue(out var w)) return Known.Unknown<PitchPoint>(PitchSizeReason(pitchLength, pitchWidth));
        return Known.Of(new PitchPoint(l - p.X, w - p.Y));
    }

    /// <summary>The reason to report when the pitch size is not known: that of the length if it is unknown, else that of the width (never called when both are known).</summary>
    /// <param name="pitchLength">Pitch length L.</param>
    /// <param name="pitchWidth">Pitch width W.</param>
    /// <returns>The reason of the first unknown value.</returns>
    internal static UnknownReason PitchSizeReason(Known<double> pitchLength, Known<double> pitchWidth) =>
        pitchLength.Reason ?? pitchWidth.Reason ?? UnknownReason.MissingData;

    /// <summary>Returns the raw point together with its turned point.</summary>
    /// <param name="raw">The stored point.</param>
    /// <param name="direction">The direction of the team that made the event in that period.</param>
    /// <param name="pitchLength">Pitch length L in metres.</param>
    /// <param name="pitchWidth">Pitch width W in metres.</param>
    /// <returns>Both points.</returns>
    public static PitchPointPair Pair(Known<PitchPoint> raw, Known<PlayDirection> direction, Known<double> pitchLength, Known<double> pitchWidth) =>
        new(raw, Normalize(raw, direction, pitchLength, pitchWidth));
}

/// <summary>Distance and viewing angle of a shot, measured on a point that was already turned to attack left to right.</summary>
public static class ShotGeometry
{
    /// <summary>Goal width between the posts (IFAB) in metres.</summary>
    public const double GoalWidthMetres = 7.32;

    /// <summary>Distance from the point to the middle of the goal line it attacks (L, W/2) in metres.</summary>
    /// <param name="p">The turned point.</param>
    /// <param name="length">Pitch length L.</param>
    /// <param name="width">Pitch width W.</param>
    /// <returns>The distance.</returns>
    public static double DistanceToGoal(PitchPoint p, double length, double width) => Math.Sqrt(Square(length - p.X) + Square(width / 2 - p.Y));

    /// <summary>The angle in radians between the lines from the point to the two posts; 0 outside the posts on the goal line, pi in the goal mouth on the line.</summary>
    /// <param name="p">The turned point.</param>
    /// <param name="length">Pitch length L.</param>
    /// <param name="width">Pitch width W.</param>
    /// <returns>The angle in [0, pi].</returns>
    public static double GoalAngle(PitchPoint p, double length, double width)
    {
        var half = GoalWidthMetres / 2;
        var dx = length - p.X;
        var y1 = width / 2 - half - p.Y;
        var y2 = width / 2 + half - p.Y;
        var cross = dx * y2 - y1 * dx;
        var dot = dx * dx + y1 * y2;
        return Math.Atan2(Math.Abs(cross), dot);
    }

    /// <summary>Distance and angle of a turned point, UNKNOWN when the point or the pitch size is unknown.</summary>
    /// <param name="attackPoint">The turned point.</param>
    /// <param name="pitchLength">Pitch length L.</param>
    /// <param name="pitchWidth">Pitch width W.</param>
    /// <returns>The distance and the angle.</returns>
    public static (Known<double> DistanceMetres, Known<double> AngleRadians) Measure(Known<PitchPoint> attackPoint, Known<double> pitchLength, Known<double> pitchWidth)
    {
        if (!attackPoint.TryGetValue(out var p)) return (Known.Unknown<double>(attackPoint.Reason!.Value), Known.Unknown<double>(attackPoint.Reason!.Value));
        if (!pitchLength.TryGetValue(out var l) || !pitchWidth.TryGetValue(out var w))
        {
            var reason = AttackNormalizer.PitchSizeReason(pitchLength, pitchWidth);
            return (Known.Unknown<double>(reason), Known.Unknown<double>(reason));
        }

        return (Known.Of(DistanceToGoal(p, l, w)), Known.Of(GoalAngle(p, l, w)));
    }

    private static double Square(double v) => v * v;
}
