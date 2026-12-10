using Sptb.Analytics.Calibration;
using Sptb.Analytics.Projection;
using Sptb.Domain;
using Xunit;
using StoredCalibration = Sptb.Domain.Calibration;

namespace Sptb.Analytics.Tests.Projection;

/// <summary>T16p acceptance 5: the projector (T16m) uses the model of each calibration by its kind; kind and parameters are part of the fingerprint; speed against the homography.</summary>
public sealed class TrackPitchProjectorCylinderTests
{
    private static readonly VideoId Video = VideoId.Parse(new string('c', 64));

    private static StoredCalibration Stored(CalibrationModelKind kind, long start = 0, long end = 99, Guid? id = null)
    {
        var input = PanoramaClipData.Input() with { ModelKind = kind };
        var evaluation = CalibrationEvaluator.Evaluate(input);
        return new StoredCalibration
        {
            Id = id ?? Guid.Parse("00000000-0000-0000-0000-0000000000c1"),
            VideoId = Video,
            ValidSpan = new FrameSpan(start, end),
            G1Side = Known.Of(ImageSide.Left),
            Pairs = input.Pairs,
            Homography = evaluation.HomographyValues,
            ModelKind = kind,
            ModelParams = evaluation.ModelParameters,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = evaluation.IsValid,
            ConfirmedBy = Known.Of("user"),
        };
    }

    private static TrackPitchProjector Projector(params StoredCalibration[] calibrations) =>
        TrackPitchProjector.Create(calibrations, Known.Of(105.0), Known.Of(68.0), PanoramaClipData.Width, PanoramaClipData.Height);

    [Fact]
    public void A_cylinder_calibration_is_used_and_gives_the_position_the_model_gives()
    {
        var calibration = Stored(CalibrationModelKind.Cylinder);
        Assert.True(calibration.IsValid);
        var projector = Projector(calibration);
        Assert.Equal(1, projector.UsableCalibrationCount);
        var model = CylinderModel.FromStored(calibration.Homography, calibration.ModelParams, PanoramaClipData.Width)!;
        foreach (var held in PanoramaClipData.HeldOut)
        {
            var result = projector.Project(10, new ImagePoint(held.X, held.Y));
            Assert.True(result.Pitch.IsKnown, held.Id);
            var expected = model.ImageToPitch(held.X, held.Y)!.Value;
            Assert.Equal(expected.X, result.Pitch.Value.X);
            Assert.Equal(expected.Y, result.Pitch.Value.Y);
            var truth = PanoramaClipData.Pitch.Find(held.Id)!.Point;
            Assert.True(double.Hypot(result.Pitch.Value.X - truth.X, result.Pitch.Value.Y - truth.Y) < 1.3, held.Id);
            Assert.True(result.InPitch.IsKnown);
        }
    }

    [Fact]
    public void The_same_picture_point_gets_a_different_place_with_the_cylinder_than_with_a_homography()
    {
        var cylinder = Projector(Stored(CalibrationModelKind.Cylinder)).Project(0, new ImagePoint(1034.319, 258.436)).Pitch.Value;
        var homography = Projector(Stored(CalibrationModelKind.Homography)).Project(0, new ImagePoint(1034.319, 258.436));
        // the homography of this clip is not valid, so it is never used: the frame stays UNKNOWN(NoCalibration)
        Assert.False(homography.Pitch.IsKnown);
        Assert.Equal(UnknownReason.NoCalibration, homography.Pitch.Reason);
        var truth = PanoramaClipData.Pitch.Find("penalty_box.g1.goal_line.t1")!.Point;
        Assert.True(double.Hypot(cylinder.X - truth.X, cylinder.Y - truth.Y) < 1.3);
    }

    [Fact]
    public void A_cylinder_row_with_missing_or_broken_parameters_is_never_used()
    {
        var good = Stored(CalibrationModelKind.Cylinder);
        foreach (IReadOnlyList<double> broken in new IReadOnlyList<double>[] { [], [1500], [0, 500], [double.NaN, 500], [1500, 500, 3] })
        {
            var projector = Projector(good with { ModelParams = broken });
            Assert.Equal(0, projector.UsableCalibrationCount);
            Assert.Equal(UnknownReason.NoCalibration, projector.Project(0, new ImagePoint(2000, 300)).Pitch.Reason);
        }
    }

    [Fact]
    public void Kind_and_parameters_are_part_of_the_fingerprint()
    {
        var cylinder = Stored(CalibrationModelKind.Cylinder);
        var baseline = Projector(cylinder).Fingerprint;
        Assert.Equal(baseline, Projector(cylinder).Fingerprint);
        Assert.Contains("kind=Cylinder", Projector(cylinder).FingerprintInput, StringComparison.Ordinal);
        var otherFocal = Projector(cylinder with { ModelParams = [cylinder.ModelParams[0] + 1, cylinder.ModelParams[1]] });
        Assert.Equal(1, otherFocal.UsableCalibrationCount);
        Assert.NotEqual(baseline, otherFocal.Fingerprint);
        var otherAxis = Projector(cylinder with { ModelParams = [cylinder.ModelParams[0], cylinder.ModelParams[1] + 1] });
        Assert.NotEqual(baseline, otherAxis.Fingerprint);
        Assert.NotEqual(baseline, otherFocal.Fingerprint + otherAxis.Fingerprint);
    }

    [Fact]
    public void A_homography_row_has_the_fingerprint_line_it_always_had()
    {
        // a valid homography calibration (the synthetic camera of T16): no "kind" in the text, so stored claims of videos with old calibrations stay true
        var camera = SyntheticCamera.Typical();
        var model = PitchModel.Create(105, 68)!;
        string[] ids = ["corner.g1.t1", "corner.g2.t1", "corner.g2.t2", "corner.g1.t2", "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2"];
        var pairs = ids.Select(i => new CalibrationPair(camera.ToImage(model.Find(i)!.Point), model.Find(i)!.Point)).ToList();
        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(pairs, Known.Of(ImageSide.Left), Known.Of(105.0), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight));
        var id = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
        var stored = new StoredCalibration
        {
            Id = id, VideoId = Video, ValidSpan = new FrameSpan(0, 9), G1Side = Known.Of(ImageSide.Left), Pairs = pairs, Homography = evaluation.HomographyValues,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx, CheckErrorM = evaluation.CheckErrorM, IsValid = true, ConfirmedBy = Known.Of("user"),
        };
        var projector = TrackPitchProjector.Create([stored], Known.Of(105.0), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);
        Assert.Equal(1, projector.UsableCalibrationCount);
        Assert.DoesNotContain("kind=", projector.FingerprintInput, StringComparison.Ordinal);
        Assert.Contains($"calibration={id:D}|0-9|", projector.FingerprintInput, StringComparison.Ordinal);
        Assert.Equal(CalibrationModelKind.Homography, stored.ModelKind);
        Assert.Empty(stored.ModelParams);
    }
}
