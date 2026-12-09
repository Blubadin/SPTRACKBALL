using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests;

/// <summary>T16 acceptance 4: every rule of IsValid (domain-v1 section 4), one at a time.</summary>
public sealed class CalibrationEvaluatorTests
{
    private static readonly SyntheticCamera Camera = SyntheticCamera.Typical();
    private static readonly PitchModel Model = PitchModel.Create(105, 68)!;

    private static readonly string[] EightIds =
    [
        "corner.g1.t1", "corner.g2.t1", "corner.g2.t2", "corner.g1.t2", "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2",
    ];

    private static CalibrationPair Pair(string id, bool check = false, double dx = 0, double dy = 0)
    {
        var point = Model.Find(id)!.Point;
        var image = Camera.ToImage(point);
        return new CalibrationPair(new ImagePoint(image.X + dx, image.Y + dy), point, check);
    }

    private static CalibrationInput Input(IEnumerable<CalibrationPair> pairs, Known<ImageSide>? g1 = null, Known<double>? length = null, Known<double>? width = null) => new(
        [.. pairs], g1 ?? Known.Of(ImageSide.Left), length ?? Known.Of(105.0), width ?? Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);

    [Fact]
    public void A_clean_calibration_with_check_points_is_valid_and_reports_both_errors()
    {
        var pairs = EightIds.Select(id => Pair(id)).Append(Pair("centre.spot", check: true)).Append(Pair("centre_circle.t1", check: true));
        var result = CalibrationEvaluator.Evaluate(Input(pairs));
        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
        Assert.Equal(8, result.UsedPairCount);
        Assert.Equal(2, result.CheckPairCount);
        Assert.True(result.ReprojectionErrorPx.Value < 1e-6);
        Assert.True(result.CheckErrorM.Value < 1e-6);
        Assert.Equal(9, result.HomographyValues.Count);
        Assert.NotNull(result.Homography);
    }

    private static CalibrationInput LabelledInput(SyntheticCamera camera, ImageSide g1, Func<PitchPoint, PitchPoint> label, IEnumerable<string>? ids = null)
    {
        var pairs = (ids ?? EightIds).Select(id =>
        {
            var truth = Model.Find(id)!.Point;
            var image = camera.ToImage(truth);
            return new CalibrationPair(image, label(truth));
        });
        return new CalibrationInput([.. pairs], Known.Of(g1), Known.Of(105.0), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);
    }

    [Fact]
    public void G1_on_the_left_with_T1_at_the_top_is_valid_and_keeps_the_orientation()
    {
        var result = CalibrationEvaluator.Evaluate(LabelledInput(SyntheticCamera.Typical(ImageSide.Left), ImageSide.Left, p => p));
        Assert.True(result.IsValid, string.Join(", ", result.Issues));
        Assert.True(result.Homography!.Determinant > 0);
        var corner = Camera.ToImage(new PitchPoint(0, 0));
        var far = Camera.ToImage(new PitchPoint(0, 68));
        Assert.True(corner.Y < far.Y, "T1 is the far (top) side");
        Assert.True(corner.X < Camera.ToImage(new PitchPoint(105, 0)).X, "G1 is on the left");
    }

    [Fact]
    public void G1_on_the_right_the_half_turn_is_valid_too_and_gives_the_same_pitch_coordinates()
    {
        var right = SyntheticCamera.Typical(ImageSide.Right);
        var result = CalibrationEvaluator.Evaluate(LabelledInput(right, ImageSide.Right, p => p));
        Assert.True(result.IsValid, string.Join(", ", result.Issues));
        Assert.True(result.Homography!.Determinant > 0);
        Assert.True(right.ToImage(new PitchPoint(0, 0)).X > right.ToImage(new PitchPoint(105, 0)).X, "G1 is on the right");
        Assert.True(right.ToImage(new PitchPoint(0, 0)).Y > right.ToImage(new PitchPoint(0, 68)).Y, "T1 is the near (bottom) side");
        foreach (var p in new[] { new PitchPoint(10, 10), new PitchPoint(52.5, 34), new PitchPoint(99, 60) })
        {
            var image = right.ToImage(p);
            var back = result.Homography.Apply(image.X, image.Y)!.Value;
            Assert.Equal(p.X, back.X, 6);
            Assert.Equal(p.Y, back.Y, 6);
        }
    }

    [Theory]
    [InlineData(ImageSide.Left)]
    [InlineData(ImageSide.Right)]
    public void Swapping_T1_and_T2_is_a_perfect_fit_but_a_mirror_image_and_is_refused(ImageSide side)
    {
        var camera = SyntheticCamera.Typical(side);
        var result = CalibrationEvaluator.Evaluate(LabelledInput(camera, side, p => new PitchPoint(p.X, 68 - p.Y)));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.MirroredPairs, result.Issues);
        Assert.True(result.Homography!.Determinant < 0);
        Assert.DoesNotContain(CalibrationIssue.PairsNotOnPitchModel, result.Issues);
        Assert.True(result.ReprojectionErrorPx.Value < 1e-6, "the mirrored labelling still fits exactly: that is why it needs its own rule");
    }

    [Fact]
    public void Swapping_G1_and_G2_labels_alone_is_also_a_mirror_image()
    {
        var result = CalibrationEvaluator.Evaluate(LabelledInput(Camera, ImageSide.Left, p => new PitchPoint(105 - p.X, p.Y)));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.MirroredPairs, result.Issues);
    }

    [Fact]
    public void A_mirrored_labelling_with_check_points_has_no_check_error_either_way_but_is_still_refused()
    {
        var input = LabelledInput(Camera, ImageSide.Left, p => new PitchPoint(p.X, 68 - p.Y));
        var checks = new[] { "centre.spot", "centre_circle.t1" }.Select(id =>
        {
            var truth = Model.Find(id)!.Point;
            return new CalibrationPair(Camera.ToImage(truth), new PitchPoint(truth.X, 68 - truth.Y), true);
        });
        var result = CalibrationEvaluator.Evaluate(input with { Pairs = [.. input.Pairs, .. checks] });
        Assert.True(result.CheckErrorM.Value < 1e-6, "CheckErrorM about 0, as the reviewer found");
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.MirroredPairs, result.Issues);
    }

    [Fact]
    public void Exactly_four_pairs_is_valid_with_the_pixel_error_not_applicable_and_no_check_error_observed()
    {
        var result = CalibrationEvaluator.Evaluate(Input(EightIds.Take(4).Select(id => Pair(id))));
        Assert.True(result.IsValid);
        Assert.Equal(UnknownReason.NotApplicable, result.ReprojectionErrorPx.Reason);
        Assert.Equal(UnknownReason.NotObserved, result.CheckErrorM.Reason);
    }

    [Fact]
    public void Five_pairs_with_no_check_point_give_a_pixel_error_and_an_unobserved_check_error()
    {
        var result = CalibrationEvaluator.Evaluate(Input(EightIds.Take(5).Select(id => Pair(id))));
        Assert.True(result.IsValid);
        Assert.True(result.ReprojectionErrorPx.IsKnown);
        Assert.Equal(UnknownReason.NotObserved, result.CheckErrorM.Reason);
    }

    [Fact]
    public void Fewer_than_four_used_pairs_is_invalid_and_does_not_throw()
    {
        // two used pairs and two check points: the check points do not count towards the four
        var pairs = new[] { Pair("corner.g1.t1"), Pair("corner.g2.t1"), Pair("corner.g2.t2", check: true), Pair("corner.g1.t2", check: true) };
        var result = CalibrationEvaluator.Evaluate(Input(pairs));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.TooFewPairs, result.Issues);
        Assert.Equal(9, result.HomographyValues.Count);
        Assert.All(result.HomographyValues, v => Assert.Equal(0.0, v));
        Assert.Null(result.Homography);
        Assert.Equal(UnknownReason.NoCalibration, result.CheckErrorM.Reason);
        Assert.False(CalibrationEvaluator.Evaluate(Input([])).IsValid);
    }

    [Fact]
    public void Three_points_on_one_line_among_four_is_invalid_with_the_degenerate_issue()
    {
        var result = CalibrationEvaluator.Evaluate(Input(new[] { "corner.g1.t1", "halfway.t1", "corner.g2.t1", "corner.g1.t2" }.Select(id => Pair(id))));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.DegeneratePoints, result.Issues);
    }

    [Fact]
    public void A_twisted_set_of_clicks_is_invalid_with_the_behind_camera_issue()
    {
        var pairs = new[] { Pair("corner.g1.t1"), Pair("corner.g2.t1"), Pair("corner.g2.t2") with { Image = Pair("corner.g1.t2").Image }, Pair("corner.g1.t2") with { Image = Pair("corner.g2.t2").Image } };
        var result = CalibrationEvaluator.Evaluate(Input(pairs));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.PointBehindCamera, result.Issues);
    }

    [Fact]
    public void An_unknown_G1_side_makes_it_invalid_but_everything_else_is_still_worked_out()
    {
        var result = CalibrationEvaluator.Evaluate(Input(EightIds.Select(id => Pair(id)), g1: Known.Unknown<ImageSide>(UnknownReason.NotTagged)));
        Assert.False(result.IsValid);
        Assert.Equal([CalibrationIssue.G1SideUnknown], result.Issues);
        Assert.NotNull(result.Homography);
        Assert.True(result.ReprojectionErrorPx.IsKnown);
    }

    [Fact]
    public void An_unknown_pitch_size_makes_it_invalid_even_though_105_by_68_is_what_was_proposed()
    {
        var unknown = Known.Unknown<double>(UnknownReason.NotTagged);
        Assert.Equal([CalibrationIssue.PitchSizeUnknown], CalibrationEvaluator.Evaluate(Input(EightIds.Select(id => Pair(id)), length: unknown, width: unknown)).Issues);
        Assert.Equal([CalibrationIssue.PitchSizeUnknown], CalibrationEvaluator.Evaluate(Input(EightIds.Select(id => Pair(id)), length: Known.Of(105.0), width: unknown)).Issues);
        Assert.Equal([CalibrationIssue.PitchSizeUnknown], CalibrationEvaluator.Evaluate(Input(EightIds.Select(id => Pair(id)), length: Known.Of(-5.0))).Issues);
    }

    [Fact]
    public void Pairs_made_for_another_pitch_size_are_invalid()
    {
        var result = CalibrationEvaluator.Evaluate(Input(EightIds.Select(id => Pair(id)), length: Known.Of(100.0), width: Known.Of(64.0)));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.PairsNotOnPitchModel, result.Issues);
    }

    [Fact]
    public void A_pixel_error_over_half_a_percent_of_the_diagonal_is_invalid()
    {
        // one click 120 px off among eight pairs: the RMS is far above 0.5 % of the 4406 px diagonal (22 px)
        var pairs = EightIds.Select((id, i) => i == 2 ? Pair(id, dx: 120, dy: -90) : Pair(id)).ToList();
        var result = CalibrationEvaluator.Evaluate(Input(pairs));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.ReprojectionTooLarge, result.Issues);
        Assert.True(result.ReprojectionErrorPx.Value > 0.005 * double.Hypot(SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight));
    }

    [Fact]
    public void A_pixel_error_just_under_the_limit_is_still_valid()
    {
        var limit = CalibrationEvaluator.MaxReprojectionFractionOfDiagonal * double.Hypot(SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);
        var pairs = EightIds.Select((id, i) => i == 2 ? Pair(id, dx: 8, dy: 6) : Pair(id)).ToList();
        var result = CalibrationEvaluator.Evaluate(Input(pairs));
        Assert.True(result.ReprojectionErrorPx.Value < limit);
        Assert.True(result.IsValid, string.Join(",", result.Issues));
    }

    [Fact]
    public void A_check_error_over_one_metre_is_invalid()
    {
        var pairs = EightIds.Select(id => Pair(id)).Append(Pair("centre.spot", check: true, dx: 150, dy: 0)).ToList();
        var result = CalibrationEvaluator.Evaluate(Input(pairs));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.CheckErrorTooLarge, result.Issues);
        Assert.True(result.CheckErrorM.Value > CalibrationEvaluator.MaxCheckErrorM);
    }

    [Fact]
    public void A_check_error_under_one_metre_is_valid_and_is_the_mean_over_the_check_points()
    {
        var pairs = EightIds.Select(id => Pair(id)).Append(Pair("centre.spot", check: true)).Append(Pair("centre_circle.t2", check: true, dx: 6, dy: 0)).ToList();
        var result = CalibrationEvaluator.Evaluate(Input(pairs));
        Assert.True(result.IsValid, string.Join(",", result.Issues));
        var h = result.Homography!;
        var shifted = pairs[^1];
        var back = h.Apply(shifted.Image.X, shifted.Image.Y)!.Value;
        var expected = double.Hypot(back.X - shifted.Pitch.X, back.Y - shifted.Pitch.Y) / 2.0;
        Assert.Equal(expected, result.CheckErrorM.Value, 9);
    }

    [Fact]
    public void A_check_point_does_not_change_the_homography()
    {
        var used = EightIds.Select(id => Pair(id)).ToList();
        var without = CalibrationEvaluator.Evaluate(Input(used));
        var with = CalibrationEvaluator.Evaluate(Input(used.Append(Pair("centre.spot", check: true, dx: 300, dy: 300))));
        Assert.Equal(without.HomographyValues, with.HomographyValues);
    }

    [Fact]
    public void An_unusable_picture_size_is_an_issue_not_a_crash()
    {
        var input = Input(EightIds.Select(id => Pair(id))) with { ImageWidthPx = 0, ImageHeightPx = 0 };
        var result = CalibrationEvaluator.Evaluate(input);
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.ImageSizeUnknown, result.Issues);
    }

    [Fact]
    public void The_saved_values_reload_into_the_same_homography()
    {
        var result = CalibrationEvaluator.Evaluate(Input(EightIds.Select(id => Pair(id))));
        var again = Homography.FromValues(result.HomographyValues)!;
        var image = Camera.ToImage(new PitchPoint(30, 20));
        var a = result.Homography!.Apply(image.X, image.Y)!.Value;
        var b = again.Apply(image.X, image.Y)!.Value;
        Assert.Equal(a, b);
    }

    [Fact]
    public void Spans_of_one_video_may_not_overlap()
    {
        var a = new FrameSpan(0, 99);
        Assert.True(CalibrationEvaluator.Overlaps(a, new FrameSpan(99, 150)));
        Assert.True(CalibrationEvaluator.Overlaps(a, new FrameSpan(50, 60)));
        Assert.True(CalibrationEvaluator.Overlaps(new FrameSpan(10, 20), new FrameSpan(0, 99)));
        Assert.False(CalibrationEvaluator.Overlaps(a, new FrameSpan(100, 150)));
        Assert.False(CalibrationEvaluator.Overlaps(new FrameSpan(100, 150), a));
    }
}
