using System.Text.RegularExpressions;
using Sptb.Analytics.Calibration;
using Sptb.Analytics.Projection;
using Sptb.Domain;
using Xunit;
using StoredCalibration = Sptb.Domain.Calibration;

namespace Sptb.Analytics.Tests.Projection;

/// <summary>T16m acceptance 2 and 3: the pure conversion from a foot point to pitch metres, and every case that must stay UNKNOWN.</summary>
public sealed partial class TrackPitchProjectorTests
{
    private const int W = SyntheticCamera.ImageWidth;
    private const int H = SyntheticCamera.ImageHeight;
    private static readonly VideoId Video = VideoId.Parse(new string('a', 64));
    private static readonly PitchModel Model = PitchModel.Create(105, 68)!;

    private static readonly string[] EightIds =
    [
        "corner.g1.t1", "corner.g2.t1", "corner.g2.t2", "corner.g1.t2", "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2",
    ];

    /// <summary>A calibration the way the Calibrate page stores it: the evaluator decides IsValid and the matrix (zeros when invalid).</summary>
    private static StoredCalibration Calibrate(SyntheticCamera camera, ImageSide g1, long start, long end, Guid? id = null, double length = 105, double width = 68, bool? forceValid = null)
    {
        var pairs = EightIds.Select(landmark =>
        {
            var truth = Model.Find(landmark)!.Point;
            return new CalibrationPair(camera.ToImage(truth), truth);
        }).ToList();
        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(pairs, Known.Of(g1), Known.Of(length), Known.Of(width), W, H));
        return new StoredCalibration
        {
            Id = id ?? Guid.NewGuid(),
            VideoId = Video,
            ValidSpan = new FrameSpan(start, end),
            G1Side = Known.Of(g1),
            Pairs = pairs,
            Homography = evaluation.HomographyValues,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = forceValid ?? evaluation.IsValid,
            ConfirmedBy = Known.Of("user"),
        };
    }

    private static TrackPitchProjector Projector(IEnumerable<StoredCalibration> calibrations, double? length = 105, double? width = 68) => TrackPitchProjector.Create(
        [.. calibrations],
        length is { } l ? Known.Of(l) : Known.Unknown<double>(UnknownReason.NotTagged),
        width is { } w ? Known.Of(w) : Known.Unknown<double>(UnknownReason.NotTagged),
        W,
        H);

    public static TheoryData<string, ImageSide> Cameras() => new()
    {
        { "typical", ImageSide.Left },
        { "typical", ImageSide.Right },
        { "low", ImageSide.Left },
        { "low", ImageSide.Right },
    };

    private static SyntheticCamera CameraOf(string name, ImageSide side) => name == "low" ? SyntheticCamera.Low(side) : SyntheticCamera.Typical(side);

    [Theory]
    [MemberData(nameof(Cameras))]
    public void Every_point_of_the_pitch_comes_out_at_its_true_place_within_a_micrometre_and_in_pitch_is_true(string cameraName, ImageSide side)
    {
        var camera = CameraOf(cameraName, side);
        var projector = Projector([Calibrate(camera, side, 0, 99)]);
        Assert.Equal(1, projector.UsableCalibrationCount);
        var checkedCount = 0;
        for (var x = 0.0; x <= 105.0; x += 3.5)
        {
            for (var y = 0.0; y <= 68.0; y += 2.0)
            {
                var truth = new PitchPoint(x, y);
                var result = projector.Project(40, camera.ToImage(truth));
                Assert.True(result.Pitch.IsKnown, $"({x}, {y})");
                Assert.Equal(x, result.Pitch.Value.X, 6);
                Assert.Equal(y, result.Pitch.Value.Y, 6);
                Assert.True(result.InPitch.IsKnown && result.InPitch.Value, $"({x}, {y}) is on the pitch or on its line");
                checkedCount++;
            }
        }

        Assert.True(checkedCount > 500);
    }

    [Theory]
    [MemberData(nameof(Cameras))]
    public void A_point_outside_the_pitch_keeps_its_real_coordinates_and_is_not_in_pitch(string cameraName, ImageSide side)
    {
        var camera = CameraOf(cameraName, side);
        var projector = Projector([Calibrate(camera, side, 0, 99)]);
        foreach (var truth in new[] { new PitchPoint(-3, 34), new PitchPoint(108, 20), new PitchPoint(50, 72), new PitchPoint(50, -1.5), new PitchPoint(105.01, 68), new PitchPoint(-0.01, 0) })
        {
            var result = projector.Project(0, camera.ToImage(truth));
            Assert.True(result.Pitch.IsKnown, truth.ToString());
            Assert.Equal(truth.X, result.Pitch.Value.X, 6); // outside the pitch is real data and is kept (domain-v1 section 3)
            Assert.Equal(truth.Y, result.Pitch.Value.Y, 6);
            Assert.True(result.InPitch.IsKnown);
            Assert.False(result.InPitch.Value, truth.ToString());
        }
    }

    [Theory]
    [MemberData(nameof(Cameras))]
    public void A_point_on_a_line_counts_as_in_the_pitch_even_with_a_micrometre_of_rounding(string cameraName, ImageSide side)
    {
        var camera = CameraOf(cameraName, side);
        var projector = Projector([Calibrate(camera, side, 0, 99)]);
        foreach (var truth in new[] { new PitchPoint(0, 0), new PitchPoint(105, 68), new PitchPoint(0, 68), new PitchPoint(105, 0), new PitchPoint(52.5, 0), new PitchPoint(0, 34), new PitchPoint(105, 34), new PitchPoint(52.5, 68) })
        {
            var result = projector.Project(10, camera.ToImage(truth));
            Assert.True(result.InPitch.IsKnown && result.InPitch.Value, truth.ToString());
        }
    }

    // ------------------------------------------------------------------ UNKNOWN (acceptance 3)

    private static void AssertNoCalibration(PitchProjection result)
    {
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), result.Pitch);
        Assert.Equal(Known.Unknown<bool>(UnknownReason.NoCalibration), result.InPitch);
    }

    [Fact]
    public void No_calibration_at_all_is_NoCalibration()
    {
        var projector = Projector([]);
        Assert.Equal(0, projector.UsableCalibrationCount);
        AssertNoCalibration(projector.Project(0, new ImagePoint(1000, 1000)));
    }

    [Fact]
    public void An_invalid_calibration_is_never_used_even_with_a_real_matrix_in_it()
    {
        var camera = SyntheticCamera.Typical();
        var good = Calibrate(camera, ImageSide.Left, 0, 99);
        var flaggedInvalid = good with { IsValid = false };
        var projector = Projector([flaggedInvalid]);
        Assert.Equal(0, projector.UsableCalibrationCount);
        AssertNoCalibration(projector.Project(10, camera.ToImage(new PitchPoint(30, 30))));
    }

    [Fact]
    public void Nine_zeros_are_no_matrix_even_when_the_row_says_valid()
    {
        var camera = SyntheticCamera.Typical();
        var zero = Calibrate(camera, ImageSide.Left, 0, 99) with { Homography = new double[9], IsValid = true };
        var projector = Projector([zero]);
        Assert.Equal(0, projector.UsableCalibrationCount);
        AssertNoCalibration(projector.Project(10, camera.ToImage(new PitchPoint(30, 30))));
    }

    [Fact]
    public void A_matrix_that_is_not_nine_numbers_is_no_matrix()
    {
        var camera = SyntheticCamera.Typical();
        var good = Calibrate(camera, ImageSide.Left, 0, 99);
        var broken = new[] { good with { Homography = [.. good.Homography.Take(8)] }, good with { Homography = [.. good.Homography.Select((v, i) => i == 4 ? double.NaN : v)] } };
        foreach (var calibration in broken)
        {
            var projector = Projector([calibration]);
            AssertNoCalibration(projector.Project(10, camera.ToImage(new PitchPoint(30, 30))));
        }
    }

    [Fact]
    public void A_calibration_valid_for_the_old_size_is_not_used_for_the_current_size()
    {
        var camera = SyntheticCamera.Typical();
        var stored = Calibrate(camera, ImageSide.Left, 0, 99); // IsValid = true: it was valid for 105 x 68 when it was saved
        Assert.True(stored.IsValid);
        var projector = Projector([stored], length: 100, width: 66);
        Assert.Equal(0, projector.UsableCalibrationCount);
        AssertNoCalibration(projector.Project(10, camera.ToImage(new PitchPoint(30, 30))));
    }

    [Fact]
    public void An_unknown_pitch_size_means_no_calibration()
    {
        var camera = SyntheticCamera.Typical();
        var stored = Calibrate(camera, ImageSide.Left, 0, 99);
        foreach (var projector in new[] { Projector([stored], null, null), Projector([stored], 105, null), Projector([stored], null, 68) })
        {
            Assert.Equal(0, projector.UsableCalibrationCount);
            AssertNoCalibration(projector.Project(10, camera.ToImage(new PitchPoint(30, 30))));
        }
    }

    [Fact]
    public void A_frame_outside_every_span_is_NoCalibration_and_the_span_ends_are_inclusive()
    {
        var camera = SyntheticCamera.Typical();
        var projector = Projector([Calibrate(camera, ImageSide.Left, 100, 199)]);
        var foot = camera.ToImage(new PitchPoint(30, 30));
        AssertNoCalibration(projector.Project(99, foot));
        AssertNoCalibration(projector.Project(200, foot));
        AssertNoCalibration(projector.Project(0, foot));
        Assert.True(projector.Project(100, foot).Pitch.IsKnown);
        Assert.True(projector.Project(199, foot).Pitch.IsKnown);
        Assert.True(projector.Covers(100) && projector.Covers(199) && !projector.Covers(99) && !projector.Covers(200));
    }

    [Fact]
    public void A_point_beyond_the_horizon_has_w_not_positive_and_is_Ambiguous_never_a_guess()
    {
        var camera = SyntheticCamera.Typical();
        var calibration = Calibrate(camera, ImageSide.Left, 0, 99);
        var h = Homography.FromValues(calibration.Homography)!;
        var projector = Projector([calibration]);
        var behind = Enumerable.Range(0, 40).Select(i => new ImagePoint(W / 2.0, -i * 400.0)).First(p => h.W(p.X, p.Y) <= 0);
        var result = projector.Project(5, behind);
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.Ambiguous), result.Pitch);
        Assert.Equal(Known.Unknown<bool>(UnknownReason.Ambiguous), result.InPitch);
    }

    [Fact]
    public void A_foot_that_is_not_a_number_is_Ambiguous()
    {
        var camera = SyntheticCamera.Typical();
        var projector = Projector([Calibrate(camera, ImageSide.Left, 0, 99)]);
        foreach (var foot in new[] { new ImagePoint(double.NaN, 100), new ImagePoint(100, double.PositiveInfinity), new ImagePoint(double.NegativeInfinity, double.NaN) })
        {
            var result = projector.Project(5, foot);
            Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.Ambiguous), result.Pitch);
            Assert.Equal(Known.Unknown<bool>(UnknownReason.Ambiguous), result.InPitch);
        }
    }

    [Fact]
    public void Two_calibrations_of_different_spans_each_convert_their_own_frames()
    {
        var first = SyntheticCamera.Typical();
        var second = SyntheticCamera.Low(ImageSide.Right);
        var projector = Projector([Calibrate(second, ImageSide.Right, 100, 199), Calibrate(first, ImageSide.Left, 0, 99)]); // the list order does not matter
        Assert.Equal(2, projector.UsableCalibrationCount);
        var truth = new PitchPoint(70, 20);

        var a = projector.Project(50, first.ToImage(truth)).Pitch;
        var b = projector.Project(150, second.ToImage(truth)).Pitch;
        Assert.Equal(truth.X, a.Value.X, 6);
        Assert.Equal(truth.Y, a.Value.Y, 6);
        Assert.Equal(truth.X, b.Value.X, 6);
        Assert.Equal(truth.Y, b.Value.Y, 6);

        // The picture point of camera one, read in frames of camera two, is somewhere else: a calibration is never used outside its span.
        var wrong = projector.Project(150, first.ToImage(truth)).Pitch;
        Assert.True(!wrong.IsKnown || Math.Abs(wrong.Value.X - truth.X) > 1 || Math.Abs(wrong.Value.Y - truth.Y) > 1);
    }

    [Fact]
    public void An_invalid_calibration_between_two_valid_ones_leaves_its_own_frames_unknown()
    {
        var camera = SyntheticCamera.Typical();
        var projector = Projector([Calibrate(camera, ImageSide.Left, 0, 99), Calibrate(camera, ImageSide.Left, 100, 199, forceValid: false), Calibrate(camera, ImageSide.Left, 200, 299)]);
        Assert.Equal(2, projector.UsableCalibrationCount);
        var foot = camera.ToImage(new PitchPoint(30, 30));
        Assert.True(projector.Project(50, foot).Pitch.IsKnown);
        AssertNoCalibration(projector.Project(150, foot));
        Assert.True(projector.Project(250, foot).Pitch.IsKnown);
    }

    [Fact]
    public void Two_usable_calibrations_that_share_a_frame_make_that_frame_Ambiguous()
    {
        var camera = SyntheticCamera.Typical();
        var projector = Projector([Calibrate(camera, ImageSide.Left, 0, 120), Calibrate(camera, ImageSide.Left, 100, 199)]);
        var foot = camera.ToImage(new PitchPoint(30, 30));
        Assert.True(projector.Project(50, foot).Pitch.IsKnown);
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.Ambiguous), projector.Project(110, foot).Pitch);
        Assert.Equal(Known.Unknown<bool>(UnknownReason.Ambiguous), projector.Project(110, foot).InPitch);
        Assert.True(projector.Project(150, foot).Pitch.IsKnown);
    }

    // ------------------------------------------------------------------ fingerprint

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Hex();

    [Fact]
    public void The_fingerprint_is_a_64_digit_hex_that_does_not_change_between_runs_or_with_the_order_of_the_list()
    {
        var camera = SyntheticCamera.Typical();
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        var a = Calibrate(camera, ImageSide.Left, 0, 99, idA);
        var b = Calibrate(SyntheticCamera.Low(), ImageSide.Left, 100, 199, idB);
        var one = Projector([a, b]).Fingerprint;
        var two = Projector([b, a]).Fingerprint;
        var three = Projector([a with { }, b with { }]).Fingerprint;
        Assert.Matches(Sha256Hex(), one);
        Assert.Equal(one, two);
        Assert.Equal(one, three);
    }

    [Fact]
    public void The_fingerprint_changes_with_every_input_that_changes_the_result()
    {
        var camera = SyntheticCamera.Typical();
        var id = Guid.NewGuid();
        var a = Calibrate(camera, ImageSide.Left, 0, 99, id);
        var baseline = Projector([a]).Fingerprint;

        Assert.NotEqual(baseline, Projector([a with { ValidSpan = new FrameSpan(0, 100) }]).Fingerprint); // span
        Assert.NotEqual(baseline, Projector([Calibrate(SyntheticCamera.Low(), ImageSide.Left, 0, 99, id)]).Fingerprint); // matrix
        Assert.NotEqual(baseline, Projector([a with { Id = Guid.NewGuid() }]).Fingerprint); // id
        Assert.NotEqual(baseline, Projector([a, Calibrate(camera, ImageSide.Left, 100, 199)]).Fingerprint); // one more
        Assert.NotEqual(baseline, Projector([]).Fingerprint); // none
        Assert.NotEqual(Projector([]).Fingerprint, Projector([], null, null).Fingerprint); // the size is an input even when nothing is usable
        Assert.NotEqual(Projector([]).Fingerprint, Projector([], 100, 64).Fingerprint);
        Assert.NotEqual(baseline, TrackPitchProjector.Create([a], Known.Of(105.0), Known.Of(68.0), W + 1, H).Fingerprint); // picture size decides validity
    }

    [Fact]
    public void A_calibration_that_cannot_be_used_does_not_change_the_fingerprint()
    {
        var camera = SyntheticCamera.Typical();
        var a = Calibrate(camera, ImageSide.Left, 0, 99);
        var invalid = Calibrate(camera, ImageSide.Left, 100, 199, forceValid: false);
        var zero = Calibrate(camera, ImageSide.Left, 300, 399) with { Homography = new double[9] };
        Assert.Equal(Projector([a]).Fingerprint, Projector([a, invalid, zero]).Fingerprint);
        Assert.Equal(Projector([]).Fingerprint, Projector([invalid, zero]).Fingerprint);
    }

    [Fact]
    public void The_fingerprint_names_the_algorithm_version_so_a_change_of_method_recomputes()
    {
        Assert.Matches("^pitch-projection-v[0-9]+$", TrackPitchProjector.AlgorithmVersion);
        Assert.Contains(TrackPitchProjector.AlgorithmVersion, Projector([]).FingerprintInput, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_refuses_nothing_it_cannot_explain_and_never_throws_for_bad_data()
    {
        Assert.Throws<ArgumentNullException>(() => TrackPitchProjector.Create(null!, Known.Of(105.0), Known.Of(68.0), W, H));
        var projector = TrackPitchProjector.Create([], Known.Of(double.NaN), Known.Of(-5.0), 0, 0);
        AssertNoCalibration(projector.Project(0, new ImagePoint(1, 1)));
    }
}
