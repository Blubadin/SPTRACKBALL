using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests;

/// <summary>T16 item 1: the ready-made pitch points follow the IFAB markings and the axes of domain-v1 section 3 (X from G1 to G2, Y from T1).</summary>
public sealed class PitchModelTests
{
    [Fact]
    public void There_are_27_points_with_unique_stable_ids()
    {
        var model = PitchModel.Create(105, 68)!;
        Assert.Equal(27, model.Landmarks.Count);
        Assert.Equal(27, model.Landmarks.Select(l => l.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, model.Landmarks.Count(l => l.Kind == LandmarkKind.Corner));
        Assert.Equal(2, model.Landmarks.Count(l => l.Kind == LandmarkKind.HalfwayLineEnd));
        Assert.Single(model.Landmarks, l => l.Kind == LandmarkKind.CentreSpot);
        Assert.Equal(2, model.Landmarks.Count(l => l.Kind == LandmarkKind.PenaltySpot));
        Assert.Equal(8, model.Landmarks.Count(l => l.Kind is LandmarkKind.PenaltyBoxGoalLineCorner or LandmarkKind.PenaltyBoxInnerCorner));
        Assert.Equal(8, model.Landmarks.Count(l => l.Kind is LandmarkKind.GoalAreaGoalLineCorner or LandmarkKind.GoalAreaInnerCorner));
        Assert.Equal(2, model.Landmarks.Count(l => l.Kind == LandmarkKind.CentreCircleHalfway));
        Assert.Equal("corner.g1.t1", model.Landmarks[0].Id);
    }

    [Theory]
    [InlineData("corner.g1.t1", 0, 0)]
    [InlineData("corner.g1.t2", 0, 68)]
    [InlineData("corner.g2.t1", 105, 0)]
    [InlineData("corner.g2.t2", 105, 68)]
    [InlineData("halfway.t1", 52.5, 0)]
    [InlineData("halfway.t2", 52.5, 68)]
    [InlineData("centre.spot", 52.5, 34)]
    [InlineData("penalty.spot.g1", 11, 34)]
    [InlineData("penalty.spot.g2", 94, 34)]
    [InlineData("penalty_box.g1.goal_line.t1", 0, 34 - 20.16)]
    [InlineData("penalty_box.g1.inner.t2", 16.5, 34 + 20.16)]
    [InlineData("penalty_box.g2.inner.t1", 105 - 16.5, 34 - 20.16)]
    [InlineData("penalty_box.g2.goal_line.t2", 105, 34 + 20.16)]
    [InlineData("goal_area.g1.goal_line.t1", 0, 34 - 9.16)]
    [InlineData("goal_area.g1.inner.t2", 5.5, 34 + 9.16)]
    [InlineData("goal_area.g2.inner.t1", 105 - 5.5, 34 - 9.16)]
    [InlineData("centre_circle.t1", 52.5, 34 - 9.15)]
    [InlineData("centre_circle.t2", 52.5, 34 + 9.15)]
    public void Points_sit_where_the_laws_of_the_game_put_them(string id, double x, double y)
    {
        var point = PitchModel.Create(105, 68)!.Find(id)!.Point;
        Assert.Equal(x, point.X, 9);
        Assert.Equal(y, point.Y, 9);
    }

    [Fact]
    public void Points_follow_the_pitch_size()
    {
        var model = PitchModel.Create(100, 64)!;
        Assert.Equal(new PitchPoint(100, 64), model.Find("corner.g2.t2")!.Point);
        Assert.Equal(new PitchPoint(50, 32), model.Find("centre.spot")!.Point);
        Assert.Equal(100 - 11, model.Find("penalty.spot.g2")!.Point.X, 9);
    }

    [Fact]
    public void Every_point_has_a_goal_and_a_side_where_it_means_something()
    {
        var model = PitchModel.Create(105, 68)!;
        var corner = model.Find("corner.g2.t1")!;
        Assert.Equal(PitchGoal.G2, corner.Goal);
        Assert.Equal(PitchSide.T1, corner.Side);
        var spot = model.Find("centre.spot")!;
        Assert.Null(spot.Goal);
        Assert.Null(spot.Side);
        Assert.Null(model.Find("halfway.t2")!.Goal);
        Assert.Equal(PitchSide.T2, model.Find("halfway.t2")!.Side);
        Assert.Null(model.Find("penalty.spot.g1")!.Side);
    }

    [Fact]
    public void FindByPoint_matches_within_the_tolerance_only()
    {
        var model = PitchModel.Create(105, 68)!;
        Assert.Equal("centre.spot", model.FindByPoint(new PitchPoint(52.5, 34), 1e-6)!.Id);
        Assert.Equal("centre.spot", model.FindByPoint(new PitchPoint(52.5 + 5e-7, 34), 1e-6)!.Id);
        Assert.Null(model.FindByPoint(new PitchPoint(52.6, 34), 1e-6));
        Assert.Null(model.Find("no.such.point"));
    }

    [Theory]
    [InlineData(105, 68, true)]
    [InlineData(90, 45, true)]
    [InlineData(120, 90, true)]
    [InlineData(0, 68, false)]
    [InlineData(105, -1, false)]
    [InlineData(105, 30, false)]
    [InlineData(20, 68, false)]
    [InlineData(double.NaN, 68, false)]
    [InlineData(105, double.PositiveInfinity, false)]
    public void Only_sizes_that_can_hold_the_markings_make_a_model(double length, double width, bool ok)
    {
        Assert.Equal(ok, PitchModel.IsUsableSize(length, width));
        Assert.Equal(ok, PitchModel.Create(length, width) is not null);
    }

    [Fact]
    public void The_drawing_has_the_outline_the_halfway_line_both_boxes_and_the_circle_and_stays_on_the_pitch_lines()
    {
        var model = PitchModel.Create(105, 68)!;
        Assert.True(model.Lines.Count >= 8);
        Assert.All(model.Lines, line => Assert.True(line.Count >= 2));
        Assert.Contains(model.Lines, line => line.Any(p => p == new PitchPoint(0, 0)) && line.Any(p => p == new PitchPoint(105, 68)));
        // the centre circle is drawn with points 9.15 m from the centre spot
        Assert.Contains(model.Lines, line => line.Count > 20 && line.All(p => Math.Abs(double.Hypot(p.X - 52.5, p.Y - 34) - 9.15) < 1e-9));
        // no drawn segment is longer than 6 m, so a line that crosses the horizon of the picture is cut in small pieces
        Assert.All(model.Lines, line => Assert.All(line.Zip(line.Skip(1)), pair => Assert.True(double.Hypot(pair.First.X - pair.Second.X, pair.First.Y - pair.Second.Y) <= 6.0 + 1e-9)));
    }

    [Fact]
    public void Our_synthetic_camera_sees_every_point_of_the_pitch_inside_the_picture()
    {
        var camera = SyntheticCamera.Typical();
        var model = PitchModel.Create(105, 68)!;
        foreach (var landmark in model.Landmarks)
        {
            var image = camera.ToImage(landmark.Point);
            Assert.InRange(image.X, 0, SyntheticCamera.ImageWidth);
            Assert.InRange(image.Y, 0, SyntheticCamera.ImageHeight);
        }
    }
}
