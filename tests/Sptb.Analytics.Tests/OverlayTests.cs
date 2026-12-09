using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests;

/// <summary>The pitch lines drawn back over the picture land on the real marks and are cut where they would pass behind the camera.</summary>
public sealed class OverlayTests
{
    [Fact]
    public void Projected_pitch_lines_pass_through_the_clicked_points()
    {
        var camera = SyntheticCamera.Typical();
        var model = PitchModel.Create(105, 68)!;
        var pairs = model.Landmarks.Take(8).Select(l => camera.Correspondence(l.Point)).ToList();
        var h = Homography.Fit(pairs).Homography!;
        var lines = CalibrationOverlay.ProjectLines(h, model.Lines);
        Assert.NotEmpty(lines);

        var corner = camera.ToImage(new PitchPoint(0, 0));
        Assert.Contains(lines, line => line.Any(p => double.Hypot(p.X - corner.X, p.Y - corner.Y) < 1e-3));
    }

    [Fact]
    public void Points_behind_the_camera_are_dropped_and_split_the_line()
    {
        // pitch -> image is (x, y) -> (x / (y + 5), y / (y + 5)): points with y < -5 are behind the camera. ProjectLines takes image -> pitch.
        var imageToPitch = Homography.FromValues([1, 0, 0, 0, 1, 0, 0, 1, 5])!.Inverse()!;
        IReadOnlyList<IReadOnlyList<PitchPoint>> line = [[new PitchPoint(0, -20), new PitchPoint(0, -10), new PitchPoint(0, 0), new PitchPoint(0, 10)]];
        var pieces = CalibrationOverlay.ProjectLines(imageToPitch, line);
        var piece = Assert.Single(pieces);
        Assert.Equal(2, piece.Count);
        Assert.Equal(0, piece[0].Y, 9);
        Assert.Equal(10.0 / 15.0, piece[1].Y, 9);

        IReadOnlyList<IReadOnlyList<PitchPoint>> cut = [[new PitchPoint(0, 10), new PitchPoint(0, -10), new PitchPoint(0, 10)]];
        Assert.Empty(CalibrationOverlay.ProjectLines(imageToPitch, cut)); // two lone points are not a line
    }
}
