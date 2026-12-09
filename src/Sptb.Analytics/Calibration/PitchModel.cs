using Sptb.Domain;

namespace Sptb.Analytics.Calibration;

/// <summary>What a ready-made pitch point is.</summary>
public enum LandmarkKind
{
    /// <summary>A corner of the pitch.</summary>
    Corner,

    /// <summary>An end of the halfway line, on a touchline.</summary>
    HalfwayLineEnd,

    /// <summary>The centre spot.</summary>
    CentreSpot,

    /// <summary>A penalty mark.</summary>
    PenaltySpot,

    /// <summary>A corner of the penalty area on the goal line.</summary>
    PenaltyBoxGoalLineCorner,

    /// <summary>A corner of the penalty area on the pitch side (16.5 m from the goal line).</summary>
    PenaltyBoxInnerCorner,

    /// <summary>A corner of the goal area on the goal line.</summary>
    GoalAreaGoalLineCorner,

    /// <summary>A corner of the goal area on the pitch side (5.5 m from the goal line).</summary>
    GoalAreaInnerCorner,

    /// <summary>Where the centre circle crosses the halfway line.</summary>
    CentreCircleHalfway,
}

/// <summary>A goal of the pitch (domain-v1 section 3): G1 is at X = 0, G2 at X = length.</summary>
public enum PitchGoal
{
    /// <summary>The goal at X = 0.</summary>
    G1 = 1,

    /// <summary>The goal at X = length.</summary>
    G2 = 2,
}

/// <summary>A touchline side (domain-v1 section 3): T1 is at Y = 0 (on the left when standing at G1 facing G2), T2 is the other one.</summary>
public enum PitchSide
{
    /// <summary>The side at Y = 0.</summary>
    T1 = 1,

    /// <summary>The side at Y = width.</summary>
    T2 = 2,
}

/// <summary>A ready-made pitch point with a stable id (<c>corner.g1.t1</c>), what it is, which goal and side it belongs to (null when it means neither), and its place in metres.</summary>
/// <param name="Id">Stable id, ASCII, never changes.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Goal">The goal it belongs to, null for points that belong to neither.</param>
/// <param name="Side">The touchline side it is on, null for points on the middle line of the pitch.</param>
/// <param name="Point">Place in pitch metres (X from G1 to G2, Y from T1).</param>
public sealed record PitchLandmark(string Id, LandmarkKind Kind, PitchGoal? Goal, PitchSide? Side, PitchPoint Point);

/// <summary>
/// The marks of a football pitch of length L and width W (metres, IFAB laws): 27 ready-made points and the lines to draw. Axes follow domain-v1 section 3: X runs from the G1 goal line (0) to the G2
/// goal line (L), Y from the touchline T1 (0) to the other one (W).
/// </summary>
public sealed class PitchModel
{
    /// <summary>Depth of the penalty area.</summary>
    public const double PenaltyAreaDepthM = 16.5;

    /// <summary>Width of the penalty area (40.32 m).</summary>
    public const double PenaltyAreaWidthM = 40.32;

    /// <summary>Depth of the goal area.</summary>
    public const double GoalAreaDepthM = 5.5;

    /// <summary>Width of the goal area (18.32 m).</summary>
    public const double GoalAreaWidthM = 18.32;

    /// <summary>Distance of the penalty mark from the goal line.</summary>
    public const double PenaltyMarkM = 11.0;

    /// <summary>Radius of the centre circle and of the penalty arc.</summary>
    public const double CircleRadiusM = 9.15;

    /// <summary>Shortest length that can hold the markings.</summary>
    public const double MinLengthM = 40;

    /// <summary>Narrowest width that can hold the markings.</summary>
    public const double MinWidthM = 41;

    /// <summary>Largest size taken as a pitch.</summary>
    public const double MaxSizeM = 200;

    private const double MaxSegmentM = 5.0;

    private readonly Dictionary<string, PitchLandmark> _byId;

    private PitchModel(double length, double width)
    {
        Length = length;
        Width = width;
        Landmarks = BuildLandmarks(length, width);
        _byId = Landmarks.ToDictionary(l => l.Id, StringComparer.Ordinal);
        Lines = BuildLines(length, width);
    }

    /// <summary>Gets the length in metres.</summary>
    public double Length { get; }

    /// <summary>Gets the width in metres.</summary>
    public double Width { get; }

    /// <summary>Gets the 27 ready-made points in a fixed order (corners first).</summary>
    public IReadOnlyList<PitchLandmark> Landmarks { get; }

    /// <summary>Gets the lines of the markings as polylines in pitch metres, every segment at most 5 m long (so a line that goes behind the camera is cut in small pieces).</summary>
    public IReadOnlyList<IReadOnlyList<PitchPoint>> Lines { get; }

    /// <summary>True when the size is finite and large enough for the markings (and not absurdly large).</summary>
    public static bool IsUsableSize(double length, double width) =>
        double.IsFinite(length) && double.IsFinite(width) && length >= MinLengthM && width >= MinWidthM && length <= MaxSizeM && width <= MaxSizeM;

    /// <summary>The model of a pitch; null when the size is not usable (see <see cref="IsUsableSize"/>).</summary>
    public static PitchModel? Create(double length, double width) => IsUsableSize(length, width) ? new PitchModel(length, width) : null;

    /// <summary>The point with this id, or null.</summary>
    public PitchLandmark? Find(string? id) => id is not null && _byId.TryGetValue(id, out var landmark) ? landmark : null;

    /// <summary>The landmark within <paramref name="tolerance"/> metres of <paramref name="point"/> (the nearest), or null.</summary>
    public PitchLandmark? FindByPoint(PitchPoint point, double tolerance)
    {
        PitchLandmark? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var landmark in Landmarks)
        {
            var distance = double.Hypot(landmark.Point.X - point.X, landmark.Point.Y - point.Y);
            if (distance <= tolerance && distance < bestDistance)
            {
                best = landmark;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static string GoalId(PitchGoal goal) => goal == PitchGoal.G1 ? "g1" : "g2";

    private static string SideId(PitchSide side) => side == PitchSide.T1 ? "t1" : "t2";

    private static List<PitchLandmark> BuildLandmarks(double length, double width)
    {
        var list = new List<PitchLandmark>(27);
        var mid = width / 2;
        PitchGoal[] goals = [PitchGoal.G1, PitchGoal.G2];
        PitchSide[] sides = [PitchSide.T1, PitchSide.T2];
        double GoalLineX(PitchGoal g) => g == PitchGoal.G1 ? 0 : length;
        double InnerX(PitchGoal g, double depth) => g == PitchGoal.G1 ? depth : length - depth;
        double SideY(PitchSide s, double halfWidth) => s == PitchSide.T1 ? mid - halfWidth : mid + halfWidth;

        foreach (var goal in goals)
        {
            foreach (var side in sides)
            {
                list.Add(new PitchLandmark($"corner.{GoalId(goal)}.{SideId(side)}", LandmarkKind.Corner, goal, side, new PitchPoint(GoalLineX(goal), side == PitchSide.T1 ? 0 : width)));
            }
        }

        foreach (var side in sides)
        {
            list.Add(new PitchLandmark($"halfway.{SideId(side)}", LandmarkKind.HalfwayLineEnd, null, side, new PitchPoint(length / 2, side == PitchSide.T1 ? 0 : width)));
        }

        list.Add(new PitchLandmark("centre.spot", LandmarkKind.CentreSpot, null, null, new PitchPoint(length / 2, mid)));
        foreach (var goal in goals)
        {
            list.Add(new PitchLandmark($"penalty.spot.{GoalId(goal)}", LandmarkKind.PenaltySpot, goal, null, new PitchPoint(InnerX(goal, PenaltyMarkM), mid)));
        }

        foreach (var goal in goals)
        {
            foreach (var side in sides)
            {
                list.Add(new PitchLandmark($"penalty_box.{GoalId(goal)}.goal_line.{SideId(side)}", LandmarkKind.PenaltyBoxGoalLineCorner, goal, side, new PitchPoint(GoalLineX(goal), SideY(side, PenaltyAreaWidthM / 2))));
                list.Add(new PitchLandmark($"penalty_box.{GoalId(goal)}.inner.{SideId(side)}", LandmarkKind.PenaltyBoxInnerCorner, goal, side, new PitchPoint(InnerX(goal, PenaltyAreaDepthM), SideY(side, PenaltyAreaWidthM / 2))));
            }
        }

        foreach (var goal in goals)
        {
            foreach (var side in sides)
            {
                list.Add(new PitchLandmark($"goal_area.{GoalId(goal)}.goal_line.{SideId(side)}", LandmarkKind.GoalAreaGoalLineCorner, goal, side, new PitchPoint(GoalLineX(goal), SideY(side, GoalAreaWidthM / 2))));
                list.Add(new PitchLandmark($"goal_area.{GoalId(goal)}.inner.{SideId(side)}", LandmarkKind.GoalAreaInnerCorner, goal, side, new PitchPoint(InnerX(goal, GoalAreaDepthM), SideY(side, GoalAreaWidthM / 2))));
            }
        }

        foreach (var side in sides)
        {
            list.Add(new PitchLandmark($"centre_circle.{SideId(side)}", LandmarkKind.CentreCircleHalfway, null, side, new PitchPoint(length / 2, side == PitchSide.T1 ? mid - CircleRadiusM : mid + CircleRadiusM)));
        }

        return list;
    }

    private static List<IReadOnlyList<PitchPoint>> BuildLines(double length, double width)
    {
        var lines = new List<IReadOnlyList<PitchPoint>>();
        var mid = width / 2;
        lines.Add(Densify([new(0, 0), new(length, 0), new(length, width), new(0, width), new(0, 0)]));
        lines.Add(Densify([new(length / 2, 0), new(length / 2, width)]));
        foreach (var goal in new[] { PitchGoal.G1, PitchGoal.G2 })
        {
            double X(double depth) => goal == PitchGoal.G1 ? depth : length - depth;
            foreach (var (depth, boxWidth) in new[] { (PenaltyAreaDepthM, PenaltyAreaWidthM), (GoalAreaDepthM, GoalAreaWidthM) })
            {
                lines.Add(Densify([new(X(0), mid - (boxWidth / 2)), new(X(depth), mid - (boxWidth / 2)), new(X(depth), mid + (boxWidth / 2)), new(X(0), mid + (boxWidth / 2))]));
            }

            // the arc of the penalty area: the part of the circle round the penalty mark that lies outside the area
            var markX = X(PenaltyMarkM);
            var limit = Math.Acos((PenaltyAreaDepthM - PenaltyMarkM) / CircleRadiusM);
            var arc = new List<PitchPoint>();
            const int arcSteps = 24;
            for (var i = 0; i <= arcSteps; i++)
            {
                var angle = -limit + (2 * limit * i / arcSteps);
                var dx = CircleRadiusM * Math.Cos(angle);
                arc.Add(new PitchPoint(goal == PitchGoal.G1 ? markX + dx : markX - dx, mid + (CircleRadiusM * Math.Sin(angle))));
            }

            lines.Add(arc);
        }

        var circle = new List<PitchPoint>();
        const int circleSteps = 72;
        for (var i = 0; i <= circleSteps; i++)
        {
            var angle = 2 * Math.PI * i / circleSteps;
            circle.Add(new PitchPoint((length / 2) + (CircleRadiusM * Math.Cos(angle)), mid + (CircleRadiusM * Math.Sin(angle))));
        }

        lines.Add(circle);
        return lines;
    }

    private static List<PitchPoint> Densify(IReadOnlyList<PitchPoint> corners)
    {
        var result = new List<PitchPoint> { corners[0] };
        for (var i = 1; i < corners.Count; i++)
        {
            var a = corners[i - 1];
            var b = corners[i];
            var steps = Math.Max(1, (int)Math.Ceiling(double.Hypot(b.X - a.X, b.Y - a.Y) / MaxSegmentM));
            for (var k = 1; k <= steps; k++)
            {
                result.Add(k == steps ? b : new PitchPoint(a.X + ((b.X - a.X) * k / steps), a.Y + ((b.Y - a.Y) * k / steps)));
            }
        }

        return result;
    }
}
