using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests;

/// <summary>T16 acceptance 5: the side-on pitch diagram is drawn as the camera sees it: G1 left puts T1 on top, G1 right turns the pitch by 180 degrees. The pitch coordinates of a point never change.</summary>
public sealed class PitchDiagramMapperTests
{
    private static PitchDiagramMapper Make(ImageSide side) => new(105, 68, side, 1050, 680, 0);

    [Fact]
    public void G1_on_the_left_draws_G1_at_the_left_and_T1_at_the_top()
    {
        var map = Make(ImageSide.Left);
        Assert.Equal((0, 0), map.ToDiagram(new PitchPoint(0, 0)));          // G1, T1 corner: top left
        Assert.Equal((1050, 0), map.ToDiagram(new PitchPoint(105, 0)));     // G2, T1: top right
        Assert.Equal((0, 680), map.ToDiagram(new PitchPoint(0, 68)));       // G1, other side: bottom left
        Assert.Equal((1050, 680), map.ToDiagram(new PitchPoint(105, 68)));
    }

    [Fact]
    public void G1_on_the_right_turns_the_pitch_by_180_degrees()
    {
        var map = Make(ImageSide.Right);
        Assert.Equal((1050, 680), map.ToDiagram(new PitchPoint(0, 0)));     // G1, T1 corner: bottom right
        Assert.Equal((0, 680), map.ToDiagram(new PitchPoint(105, 0)));      // G2, T1: bottom left
        Assert.Equal((1050, 0), map.ToDiagram(new PitchPoint(0, 68)));      // G1, other side: top right
        Assert.Equal((0, 0), map.ToDiagram(new PitchPoint(105, 68)));
    }

    [Theory]
    [InlineData(ImageSide.Left)]
    [InlineData(ImageSide.Right)]
    public void A_click_on_the_diagram_gives_back_the_same_pitch_point(ImageSide side)
    {
        var map = Make(side);
        foreach (var point in new[] { new PitchPoint(0, 0), new PitchPoint(16.5, 13.84), new PitchPoint(52.5, 34), new PitchPoint(105, 68), new PitchPoint(-2, 70) })
        {
            var (x, y) = map.ToDiagram(point);
            var back = map.ToPitch(x, y);
            Assert.Equal(point.X, back.X, 9);
            Assert.Equal(point.Y, back.Y, 9);
        }
    }

    [Fact]
    public void The_same_landmark_has_the_same_pitch_point_whichever_side_G1_is_on_and_is_drawn_in_the_right_place()
    {
        var model = PitchModel.Create(105, 68)!;
        var landmark = model.Find("penalty_box.g1.inner.t1")!;
        var left = Make(ImageSide.Left).ToDiagram(landmark.Point);
        var right = Make(ImageSide.Right).ToDiagram(landmark.Point);
        Assert.Equal(16.5 / 105 * 1050, left.X, 9);                 // near G1, which is on the left
        Assert.Equal((34 - 20.16) / 68 * 680, left.Y, 9);           // T1 is the top half
        Assert.Equal(1050 - left.X, right.X, 9);                     // near G1, which is now on the right
        Assert.Equal(680 - left.Y, right.Y, 9);                      // T1 is the bottom half
        Assert.Equal(new PitchPoint(16.5, 34 - 20.16), landmark.Point);
    }

    [Fact]
    public void The_diagram_keeps_the_proportions_and_centres_the_pitch()
    {
        var map = new PitchDiagramMapper(105, 68, ImageSide.Left, 1200, 400, 10);
        var (x0, y0) = map.ToDiagram(new PitchPoint(0, 0));
        var (x1, y1) = map.ToDiagram(new PitchPoint(105, 68));
        Assert.Equal(105.0 / 68.0, (x1 - x0) / (y1 - y0), 9);
        Assert.Equal(10, y0, 9);
        Assert.Equal(390, y1, 9);
        Assert.Equal(1200 - x1, x0, 9);
    }

    [Fact]
    public void An_empty_diagram_maps_nothing_and_never_throws()
    {
        var map = new PitchDiagramMapper(105, 68, ImageSide.Left, 0, 0, 0);
        Assert.False(map.IsUsable);
        _ = map.ToDiagram(new PitchPoint(1, 1));
        _ = map.ToPitch(5, 5);
    }
}
