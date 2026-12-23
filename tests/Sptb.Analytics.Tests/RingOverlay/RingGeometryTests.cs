using Sptb.Analytics.Calibration;
using Sptb.Analytics.RingOverlay;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using StoredCalibration = Sptb.Domain.Calibration;

namespace Sptb.Analytics.Tests.RingOverlay;

/// <summary>T40a: where the ring goes in the picture.</summary>
public sealed class RingGeometryTests
{
    private const double R = 0.9;

    private static StoredCalibration Stored(SyntheticCamera camera, ImageSide side = ImageSide.Left, long start = 0, long end = 99)
    {
        var model = PitchModel.Create(105, 68)!;
        string[] ids = ["corner.g1.t1", "corner.g2.t1", "corner.g2.t2", "corner.g1.t2", "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2"];
        var pairs = ids.Select(i => new CalibrationPair(camera.ToImage(model.Find(i)!.Point), model.Find(i)!.Point)).ToList();
        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(pairs, Known.Of(side), Known.Of(105.0), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight));
        Assert.True(evaluation.IsValid);
        return new StoredCalibration
        {
            Id = Guid.NewGuid(),
            VideoId = V1,
            ValidSpan = new FrameSpan(start, end),
            G1Side = Known.Of(side),
            Pairs = pairs,
            Homography = evaluation.HomographyValues,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = true,
            ConfirmedBy = Known.Of("user"),
        };
    }

    private static RingCalibrations Calibrations(params StoredCalibration[] calibrations) =>
        RingCalibrations.Create(calibrations, Known.Of(105.0), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);

    private static RingCalibrations Typical() => Calibrations(Stored(SyntheticCamera.Typical()));

    private static TrackPoint Point(ImagePoint foot, ImageBox? box = null, long frame = 10) => new()
    {
        TrackId = G(2001),
        Frame = frame,
        BBox = box ?? new ImageBox(100, 200, 140, 300),
        Foot = foot,
        Pitch = U<PitchPoint>(UnknownReason.NoCalibration),
        InPitch = U<bool>(UnknownReason.NoCalibration),
        Source = Source.Cv,
        Confidence = U<double>(),
    };

    /// <summary>The pitch point the camera shows at a picture point: Newton's method on the camera itself, so the truth does not come from the library.</summary>
    private static PitchPoint Truth(SyntheticCamera camera, ImagePoint image, PitchPoint guess)
    {
        var (x, y) = (guess.X, guess.Y);
        for (var i = 0; i < 30; i++)
        {
            const double d = 1e-5;
            var at = camera.ToImage(new PitchPoint(x, y));
            var px = camera.ToImage(new PitchPoint(x + d, y));
            var py = camera.ToImage(new PitchPoint(x, y + d));
            double a = (px.X - at.X) / d, b = (py.X - at.X) / d, c = (px.Y - at.Y) / d, e = (py.Y - at.Y) / d;
            var det = a * e - b * c;
            var ex = image.X - at.X;
            var ey = image.Y - at.Y;
            x += (e * ex - b * ey) / det;
            y += (a * ey - c * ex) / det;
        }

        var back = camera.ToImage(new PitchPoint(x, y));
        Assert.True(double.Hypot(back.X - image.X, back.Y - image.Y) < 1e-6, "the inversion did not settle");
        return new PitchPoint(x, y);
    }

    /// <summary>The samples go once round the centre, in order, without repeating one.</summary>
    private static void AssertOnceRound(IReadOnlyList<(double X, double Y)> offsets)
    {
        var total = 0.0;
        var sign = 0;
        for (var i = 0; i < offsets.Count; i++)
        {
            var a = offsets[i];
            var b = offsets[(i + 1) % offsets.Count];
            var turn = Math.Atan2(a.X * b.Y - a.Y * b.X, a.X * b.X + a.Y * b.Y);
            if (sign == 0) sign = Math.Sign(turn);
            Assert.Equal(sign, Math.Sign(turn));
            total += turn;
        }

        Assert.Equal(2 * Math.PI, Math.Abs(total), 6);
    }

    [Theory]
    [InlineData(ImageSide.Left, 30, 5)]
    [InlineData(ImageSide.Left, 80, 63)]
    [InlineData(ImageSide.Right, 30, 5)]
    [InlineData(ImageSide.Right, 80, 63)]
    public void Every_outline_point_of_a_pitch_circle_is_the_radius_from_the_foot_on_the_real_pitch(ImageSide side, double x, double y)
    {
        var camera = SyntheticCamera.Typical(side);
        var centre = new PitchPoint(x, y);
        var foot = camera.ToImage(centre);
        var shape = RingGeometry.Create(Point(foot), Calibrations(Stored(camera, side)))!;
        Assert.Equal(RingShapeKind.PitchCircle, shape.Kind);
        Assert.Equal(foot, shape.Foot);
        Assert.Equal(48, shape.Outline.Count);
        var offsets = new List<(double X, double Y)>();
        foreach (var image in shape.Outline)
        {
            var truth = Truth(camera, image, centre);
            Assert.Equal(R, double.Hypot(truth.X - x, truth.Y - y), 6);
            offsets.Add((truth.X - x, truth.Y - y));
        }

        AssertOnceRound(offsets);
    }

    [Fact]
    public void Radius_and_point_count_follow_the_options()
    {
        var camera = SyntheticCamera.Typical();
        var centre = new PitchPoint(52.5, 34);
        var shape = RingGeometry.Create(Point(camera.ToImage(centre)), Typical(), new RingGeometryOptions { RadiusMetres = 2, OutlinePoints = 8 })!;
        Assert.Equal(8, shape.Outline.Count);
        foreach (var image in shape.Outline)
        {
            var truth = Truth(camera, image, centre);
            Assert.Equal(2.0, double.Hypot(truth.X - 52.5, truth.Y - 34), 6);
        }
    }

    [Fact]
    public void A_farther_ring_is_smaller_than_a_nearer_one()
    {
        var camera = SyntheticCamera.Typical();
        double Width(double y)
        {
            var shape = RingGeometry.Create(Point(camera.ToImage(new PitchPoint(52.5, y))), Typical())!;
            Assert.Equal(RingShapeKind.PitchCircle, shape.Kind);
            return shape.Outline.Max(p => p.X) - shape.Outline.Min(p => p.X);
        }

        // with G1 on the left T1 (small Y) is the far touchline
        Assert.True(Width(63) > 1.4 * Width(5), $"near {Width(63)}, far {Width(5)}");
    }

    [Fact]
    public void A_cylinder_calibration_gives_a_circle_on_the_pitch()
    {
        var input = PanoramaClipData.Input() with { ModelKind = CalibrationModelKind.Cylinder };
        var evaluation = CalibrationEvaluator.Evaluate(input);
        var stored = new StoredCalibration
        {
            Id = Guid.NewGuid(),
            VideoId = V1,
            ValidSpan = new FrameSpan(0, 99),
            G1Side = Known.Of(ImageSide.Left),
            Pairs = input.Pairs,
            Homography = evaluation.HomographyValues,
            ModelKind = CalibrationModelKind.Cylinder,
            ModelParams = evaluation.ModelParameters,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = evaluation.IsValid,
            ConfirmedBy = Known.Of("user"),
        };
        var model = CylinderModel.FromStored(stored.Homography, stored.ModelParams, PanoramaClipData.Width)!;
        var calibrations = RingCalibrations.Create([stored], Known.Of(105.0), Known.Of(68.0), PanoramaClipData.Width, PanoramaClipData.Height);
        var foot = model.PitchToImage(20, 20)!.Value;
        var shape = RingGeometry.Create(Point(foot), calibrations)!;
        Assert.Equal(RingShapeKind.PitchCircle, shape.Kind);
        var offsets = new List<(double X, double Y)>();
        foreach (var image in shape.Outline)
        {
            var p = model.ImageToPitch(image.X, image.Y)!.Value;
            Assert.Equal(R, double.Hypot(p.X - 20, p.Y - 20), 3);
            offsets.Add((p.X - 20, p.Y - 20));
        }

        AssertOnceRound(offsets);
    }

    private static void AssertBoxEllipse(RingShape? shape, ImagePoint foot)
    {
        // the default box is 40 px wide: ellipse 48 wide and 16.8 high
        Assert.NotNull(shape);
        Assert.Equal(RingShapeKind.BoxEllipse, shape.Kind);
        Assert.Equal(foot, shape.Foot);
        Assert.Equal(48, shape.Outline.Count);
        Assert.Equal(foot.X - 24, shape.Outline.Min(p => p.X), 9);
        Assert.Equal(foot.X + 24, shape.Outline.Max(p => p.X), 9);
        Assert.Equal(foot.Y - 8.4, shape.Outline.Min(p => p.Y), 9);
        Assert.Equal(foot.Y + 8.4, shape.Outline.Max(p => p.Y), 9);
        var offsets = new List<(double X, double Y)>();
        foreach (var p in shape.Outline)
        {
            var (dx, dy) = ((p.X - foot.X) / 24, (p.Y - foot.Y) / 8.4);
            Assert.Equal(1.0, dx * dx + dy * dy, 9);
            offsets.Add((dx, dy));
        }

        AssertOnceRound(offsets);
    }

    [Fact]
    public void Without_a_calibration_it_is_an_ellipse_from_the_box_width_at_the_foot()
    {
        // the foot is deliberately not the bottom centre of the box
        var foot = new ImagePoint(333, 444);
        AssertBoxEllipse(RingGeometry.Create(Point(foot), Calibrations()), foot);
    }

    [Fact]
    public void A_calibration_that_cannot_be_used_gives_the_ellipse()
    {
        var camera = SyntheticCamera.Typical();
        var good = Stored(camera);
        var foot = camera.ToImage(new PitchPoint(52.5, 34));
        Assert.Equal(RingShapeKind.PitchCircle, RingGeometry.Create(Point(foot), Calibrations(good))!.Kind);

        AssertBoxEllipse(RingGeometry.Create(Point(foot), Calibrations(good with { IsValid = false })), foot);
        AssertBoxEllipse(RingGeometry.Create(Point(foot), Calibrations(good with { Homography = new double[9] })), foot);
        var noSize = RingCalibrations.Create([good], U<double>(), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);
        AssertBoxEllipse(RingGeometry.Create(Point(foot), noSize), foot);
        AssertBoxEllipse(RingGeometry.Create(Point(foot, frame: 100), Calibrations(good)), foot);
    }

    [Fact]
    public void Two_calibrations_that_hold_one_frame_choose_none()
    {
        var camera = SyntheticCamera.Typical();
        var a = Stored(camera, start: 0, end: 50);
        var b = Stored(camera, start: 40, end: 99);
        var calibrations = Calibrations(a, b);
        Assert.NotNull(calibrations.MapAt(39));
        Assert.Null(calibrations.MapAt(40));
        Assert.Null(calibrations.MapAt(50));
        Assert.NotNull(calibrations.MapAt(51));
        Assert.Null(calibrations.MapAt(100));
        var foot = camera.ToImage(new PitchPoint(52.5, 34));
        AssertBoxEllipse(RingGeometry.Create(Point(foot, frame: 45), calibrations), foot);
        // an unusable second calibration does not claim the frame
        Assert.NotNull(Calibrations(a, b with { IsValid = false }).MapAt(45));
    }

    [Theory]
    [InlineData(-9.9, 34, RingShapeKind.PitchCircle)]
    [InlineData(-10.1, 34, RingShapeKind.BoxEllipse)]
    [InlineData(114.9, 34, RingShapeKind.PitchCircle)]
    [InlineData(115.1, 34, RingShapeKind.BoxEllipse)]
    [InlineData(50, -10.1, RingShapeKind.BoxEllipse)]
    [InlineData(50, 78.1, RingShapeKind.BoxEllipse)]
    [InlineData(-8, -8, RingShapeKind.BoxEllipse)]
    public void A_foot_far_outside_the_pitch_gets_the_ellipse(double x, double y, RingShapeKind expected)
    {
        var foot = SyntheticCamera.Typical().ToImage(new PitchPoint(x, y));
        var shape = RingGeometry.Create(Point(foot), Typical())!;
        Assert.Equal(expected, shape.Kind);
        if (expected == RingShapeKind.BoxEllipse) AssertBoxEllipse(shape, foot);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(640)]
    public void A_foot_at_or_beyond_the_horizon_gets_the_ellipse(double imageY)
    {
        // the horizon of the typical camera is near picture row 633
        var foot = new ImagePoint(1920, imageY);
        AssertBoxEllipse(RingGeometry.Create(Point(foot), Typical()), foot);
    }

    [Fact]
    public void A_circle_that_cannot_be_drawn_whole_is_not_drawn_in_part()
    {
        // 200 m round the centre spot reaches behind the camera
        var foot = SyntheticCamera.Typical().ToImage(new PitchPoint(52.5, 34));
        AssertBoxEllipse(RingGeometry.Create(Point(foot), Typical(), new RingGeometryOptions { RadiusMetres = 200 }), foot);
    }

    [Theory]
    [InlineData(double.NaN, 900)]
    [InlineData(900, double.PositiveInfinity)]
    public void A_foot_that_is_not_a_number_gives_no_ring(double x, double y)
    {
        Assert.Null(RingGeometry.Create(Point(new ImagePoint(x, y)), Typical()));
        Assert.Null(RingGeometry.Create(Point(new ImagePoint(x, y)), Calibrations()));
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(140, 100)]
    [InlineData(100, double.NaN)]
    public void A_bad_box_stops_the_ellipse_but_not_the_circle(double x1, double x2)
    {
        var box = new ImageBox(x1, 200, x2, 300);
        var foot = SyntheticCamera.Typical().ToImage(new PitchPoint(52.5, 34));
        Assert.Null(RingGeometry.Create(Point(foot, box), Calibrations()));
        Assert.Equal(RingShapeKind.PitchCircle, RingGeometry.Create(Point(foot, box), Typical())!.Kind);
    }

    [Fact]
    public void The_defaults_are_the_proposed_ones_and_bad_options_are_refused()
    {
        var d = new RingGeometryOptions();
        Assert.Equal(0.9, d.RadiusMetres);
        Assert.Equal(48, d.OutlinePoints);
        Assert.Equal(1.2, d.BoxWidthFactor);
        Assert.Equal(0.35, d.BoxHeightRatio);
        Assert.Equal(10, d.MaxOutsidePitchMetres);
        d.Validate();
        new RingGeometryOptions { OutlinePoints = 8, MaxOutsidePitchMetres = 0 }.Validate();
        RingGeometryOptions[] bad =
        [
            new() { RadiusMetres = 0 }, new() { RadiusMetres = double.NaN }, new() { OutlinePoints = 7 }, new() { BoxWidthFactor = 0 },
            new() { BoxHeightRatio = double.PositiveInfinity }, new() { BoxHeightRatio = -1 }, new() { MaxOutsidePitchMetres = -1 }, new() { MaxOutsidePitchMetres = double.NaN },
        ];
        foreach (var options in bad)
        {
            Assert.Throws<ArgumentException>(options.Validate);
            Assert.Throws<ArgumentException>(() => RingGeometry.Create(Point(new ImagePoint(1, 1)), Calibrations(), options));
        }
    }
}
