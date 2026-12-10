using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests;

/// <summary>T16p phase B, acceptance 2 (held-out landmarks), 3 (maths, degenerate data) and 4 (kind and parameters through the evaluator). Written before the code (red first).</summary>
public sealed class CylinderModelTests
{
    private const double TrueFocal = 1500;
    private const double TrueCentreY = 500;

    /// <summary>A made-up camera: pitch (app frame) -> ideal plane is the matrix below, then the cylinder with f = 1500 px and axis row 500.</summary>
    private static CylinderModel TrueModel()
    {
        double[] centredPitchToPlane = [30, 4, 40, 1, 12, -120, 0.0004, 0.012, 1];
        double[] shift = [1, 0, -52.5, 0, 1, -34, 0, 0, 1]; // app frame (0..105, 0..68) -> centred
        var pitchToPlane = Mul(centredPitchToPlane, shift);
        var planeToPitch = Inv(pitchToPlane);
        return CylinderModel.FromStored(planeToPitch, [TrueFocal, TrueCentreY], PanoramaClipData.Width)!;
    }

    private static double[] Mul(double[] a, double[] b)
    {
        var r = new double[9];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                for (var k = 0; k < 3; k++)
                    r[(i * 3) + j] += a[(i * 3) + k] * b[(k * 3) + j];
        return r;
    }

    private static double[] Inv(double[] m)
    {
        var det = (m[0] * ((m[4] * m[8]) - (m[5] * m[7]))) - (m[1] * ((m[3] * m[8]) - (m[5] * m[6]))) + (m[2] * ((m[3] * m[7]) - (m[4] * m[6])));
        return
        [
            ((m[4] * m[8]) - (m[5] * m[7])) / det, ((m[2] * m[7]) - (m[1] * m[8])) / det, ((m[1] * m[5]) - (m[2] * m[4])) / det,
            ((m[5] * m[6]) - (m[3] * m[8])) / det, ((m[0] * m[8]) - (m[2] * m[6])) / det, ((m[2] * m[3]) - (m[0] * m[5])) / det,
            ((m[3] * m[7]) - (m[4] * m[6])) / det, ((m[1] * m[6]) - (m[0] * m[7])) / det, ((m[0] * m[4]) - (m[1] * m[3])) / det,
        ];
    }

    private static PointCorrespondence[] SyntheticPairs(CylinderModel truth, double noisePx = 0, int seed = 1)
    {
        var rng = new Random(seed);
        double Noise() => noisePx == 0 ? 0 : (rng.NextDouble() - 0.5) * 2 * noisePx;
        return
        [
            .. PanoramaClipData.Fit.Select(p =>
            {
                var pitch = PanoramaClipData.Pitch.Find(p.Id)!.Point;
                var image = truth.PitchToImage(pitch.X, pitch.Y)!.Value;
                return new PointCorrespondence(image.X + Noise(), image.Y + Noise(), pitch.X, pitch.Y);
            }),
        ];
    }

    // ---------------------------------------------------------------- maths

    [Fact]
    public void Picture_to_pitch_to_picture_comes_back_within_half_a_pixel()
    {
        var model = TrueModel();
        var count = 0;
        for (double x = 100; x < 4000; x += 137)
        {
            for (double y = 150; y < 750; y += 53)
            {
                if (model.ImageToPitch(x, y) is not { } pitch)
                {
                    continue;
                }

                var back = model.PitchToImage(pitch.X, pitch.Y);
                Assert.NotNull(back);
                Assert.True(double.Hypot(back.Value.X - x, back.Value.Y - y) <= 0.5, $"({x},{y}) -> ({back.Value.X},{back.Value.Y})");
                count++;
            }
        }

        Assert.True(count > 100);
    }

    [Fact]
    public void A_straight_touchline_is_curved_in_the_picture()
    {
        var model = TrueModel();
        var ends = (A: model.PitchToImage(0, 68)!.Value, B: model.PitchToImage(105, 68)!.Value);
        var mid = model.PitchToImage(52.5, 68)!.Value;
        var chordY = (ends.A.Y + ends.B.Y) / 2;
        Assert.True(Math.Abs(mid.Y - chordY) > 5, $"sagitta {mid.Y - chordY}");
    }

    [Fact]
    public void A_picture_point_far_round_the_cylinder_is_not_used()
    {
        var model = TrueModel();
        Assert.Null(model.ImageToPitch(double.NaN, 300));
        Assert.Null(model.ImageToPitch(model.CentreXPx + (model.FocalPx * 1.7), 300)); // more than a quarter turn away
        Assert.Null(model.PitchToImage(double.PositiveInfinity, 3));
    }

    // ---------------------------------------------------------------- fitting

    [Fact]
    public void A_fit_of_exact_points_finds_the_made_up_camera()
    {
        var truth = TrueModel();
        var fit = CylinderModel.Fit(SyntheticPairs(truth), PanoramaClipData.Width, PanoramaClipData.Height);
        Assert.Null(fit.Error);
        var model = fit.Model!;
        Assert.True(fit.RmsPx < 0.05, $"rms {fit.RmsPx}");
        Assert.InRange(model.FocalPx, TrueFocal * 0.995, TrueFocal * 1.005);
        Assert.InRange(model.CentreYPx, TrueCentreY - 3, TrueCentreY + 3);
        for (double x = 0; x <= 105; x += 7)
        {
            for (double y = 0; y <= 68; y += 6.8)
            {
                var image = truth.PitchToImage(x, y)!.Value;
                var pitch = model.ImageToPitch(image.X, image.Y)!.Value;
                Assert.True(double.Hypot(pitch.X - x, pitch.Y - y) < 0.05, $"({x},{y}) came back as ({pitch.X},{pitch.Y})");
            }
        }
    }

    [Fact]
    public void Clicks_off_by_half_a_pixel_still_give_a_model_good_to_half_a_metre_inside_the_pitch()
    {
        var truth = TrueModel();
        var fit = CylinderModel.Fit(SyntheticPairs(truth, noisePx: 0.5), PanoramaClipData.Width, PanoramaClipData.Height);
        Assert.Null(fit.Error);
        var errors = new List<double>();
        for (double x = 5; x <= 100; x += 5)
        {
            for (double y = 5; y <= 63; y += 5.8)
            {
                var image = truth.PitchToImage(x, y)!.Value;
                var pitch = fit.Model!.ImageToPitch(image.X, image.Y)!.Value;
                errors.Add(double.Hypot(pitch.X - x, pitch.Y - y));
            }
        }

        errors.Sort();
        Assert.True(errors[errors.Count / 2] < 0.3, $"median {errors[errors.Count / 2]}");
        Assert.True(errors[(int)(errors.Count * 0.95)] < 1.0, $"p95 {errors[(int)(errors.Count * 0.95)]}");
    }

    [Fact]
    public void Real_clip_117093_held_out_landmarks_are_within_one_metre_and_at_least_three_times_better_than_one_homography()
    {
        // F-40 acceptance 2: fit from the 13 clicked points, measure on 12 other labelled points of the same lines.
        var fit = CylinderModel.Fit(PanoramaClipData.Correspondences(PanoramaClipData.Fit), PanoramaClipData.Width, PanoramaClipData.Height);
        Assert.Null(fit.Error);
        var cylinder = fit.Model!;
        Assert.InRange(fit.RmsPx, 2.4, 2.8); // phase A (Python, per coordinate 1.82 px) = 2.58 px as a distance
        Assert.InRange(cylinder.FocalPx, 1500, 1540); // phase A: 1519.3
        Assert.InRange(cylinder.CentreYPx, 490, 530); // phase A: 511.1

        var homographyFit = Homography.Fit(PanoramaClipData.Correspondences(PanoramaClipData.Fit));
        var homography = homographyFit.Homography!;
        var cylinderErrors = new List<double>();
        var homographyErrors = new List<double>();
        foreach (var held in PanoramaClipData.HeldOut)
        {
            var truth = PanoramaClipData.Pitch.Find(held.Id)!.Point;
            var c = cylinder.ImageToPitch(held.X, held.Y)!.Value;
            var h = homography.Apply(held.X, held.Y)!.Value;
            cylinderErrors.Add(double.Hypot(c.X - truth.X, c.Y - truth.Y));
            homographyErrors.Add(double.Hypot(h.X - truth.X, h.Y - truth.Y));
        }

        cylinderErrors.Sort();
        homographyErrors.Sort();
        var cylinderMedian = (cylinderErrors[5] + cylinderErrors[6]) / 2;
        var homographyMedian = (homographyErrors[5] + homographyErrors[6]) / 2;
        Assert.True(cylinderMedian <= 1.0, $"cylinder median {cylinderMedian}");
        Assert.Equal(0.56, cylinderMedian, 0.02); // the number of `python -I cv/tools/t16p_panorama.py --net13` (FIT_SETS["NET13"]: these 13 points, 105 x 68 fixed, these 12 held-out landmarks)
        Assert.True(cylinderMedian <= 0.65, $"cylinder median {cylinderMedian}"); // same Python run: 0.560
        Assert.True(cylinderErrors[^1] <= 1.3, $"cylinder max {cylinderErrors[^1]}"); // phase A: 1.11
        Assert.True(homographyMedian >= 3 * cylinderMedian, $"homography {homographyMedian} vs cylinder {cylinderMedian}");
    }

    // ---------------------------------------------------------------- bad data: never a guess

    [Fact]
    public void Too_few_points_give_no_model()
    {
        var pairs = PanoramaClipData.Correspondences(PanoramaClipData.Fit.Take(CylinderModel.MinPairs - 1));
        var fit = CylinderModel.Fit(pairs, PanoramaClipData.Width, PanoramaClipData.Height);
        Assert.Null(fit.Model);
        Assert.Equal(HomographyErrorCode.TooFewPairs, fit.Error);
    }

    [Fact]
    public void A_number_that_is_not_finite_gives_no_model()
    {
        var pairs = PanoramaClipData.Correspondences(PanoramaClipData.Fit);
        pairs[3] = pairs[3] with { X = double.NaN };
        Assert.Equal(HomographyErrorCode.NonFinite, CylinderModel.Fit(pairs, PanoramaClipData.Width, PanoramaClipData.Height).Error);
        Assert.Equal(HomographyErrorCode.NonFinite, CylinderModel.Fit(PanoramaClipData.Correspondences(PanoramaClipData.Fit), 0, PanoramaClipData.Height).Error);
        Assert.Equal(HomographyErrorCode.NonFinite, CylinderModel.Fit(PanoramaClipData.Correspondences(PanoramaClipData.Fit), PanoramaClipData.Width, double.NaN).Error);
    }

    [Fact]
    public void Points_on_one_line_give_no_model()
    {
        var pairs = Enumerable.Range(0, 9).Select(i => new PointCorrespondence(200 + (i * 400), 300 + (i * 20), 5 + (i * 11), 10 + (i * 2))).ToArray();
        var fit = CylinderModel.Fit(pairs, PanoramaClipData.Width, PanoramaClipData.Height);
        Assert.Null(fit.Model);
        Assert.Equal(HomographyErrorCode.CollinearPoints, fit.Error);
    }

    [Fact]
    public void A_picture_with_no_curve_fits_as_a_flat_cylinder_the_largest_focal_length_not_a_failure()
    {
        // an ordinary pinhole camera (T16 test camera): straight lines stay straight, so the best cylinder is the one with no curve
        var camera = SyntheticCamera.Typical();
        var model = PitchModel.Create(105, 68)!;
        string[] ids = ["corner.g1.t1", "corner.g2.t1", "corner.g2.t2", "corner.g1.t2", "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2"];
        var pairs = ids.Select(i => { var t = model.Find(i)!.Point; var im = camera.ToImage(t); return new PointCorrespondence(im.X, im.Y, t.X, t.Y); }).ToList();
        var fit = CylinderModel.Fit(pairs, SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);
        Assert.Null(fit.Error);
        Assert.True(fit.Model!.FocalPx > 0.9 * CylinderModel.MaxFocalPx, $"f {fit.Model.FocalPx}");
        Assert.True(fit.RmsPx < 1.0, $"rms {fit.RmsPx}");
        // and it maps a point inside the pitch to where the true camera sees it, within a few centimetres
        var truth = new PitchPoint(30, 20);
        var seen = camera.ToImage(truth);
        var back = fit.Model.ImageToPitch(seen.X, seen.Y)!.Value;
        Assert.True(double.Hypot(back.X - truth.X, back.Y - truth.Y) < 0.05, $"({back.X}, {back.Y})");
    }

    [Fact]
    public void The_fast_picture_to_pitch_path_agrees_with_the_exact_formula_within_a_tenth_of_a_millimetre_on_and_near_the_pitch_including_between_columns_and_off_the_picture()
    {
        var fit = CylinderModel.Fit(PanoramaClipData.Correspondences(PanoramaClipData.Fit), PanoramaClipData.Width, PanoramaClipData.Height);
        var model = fit.Model!;
        var rng = new Random(11);
        var worst = 0.0;
        var counted = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var x = (rng.NextDouble() * (PanoramaClipData.Width + 400)) - 200; // also left of 0 and right of the width: the exact fallback
            var y = rng.NextDouble() * PanoramaClipData.Height;
            var fast = model.ImageToPitch(x, y);
            var plane = model.ToPlane(x, y);
            var exact = plane is { } p && model.PlaneToPitch.W(p.X, p.Y) > 0 ? model.PlaneToPitch.Apply(p.X, p.Y) : null;
            if (fast is null || exact is null)
            {
                // only a point right at the edge of the usable angle may differ in whether it is usable
                Assert.True(Math.Abs((x - model.CentreXPx) / model.FocalPx) > CylinderModel.MaxAngle - 0.01 || (fast is null) == (exact is null), $"x={x} y={y}");
                continue;
            }

            if (exact.Value.X is < -20 or > 125 || exact.Value.Y is < -20 or > 90)
            {
                continue; // far past the pitch (towards the horizon) a tiny error in the picture is a large one in metres: only the pitch and a margin round it matter
            }

            counted++;
            worst = Math.Max(worst, double.Hypot(fast.Value.X - exact.Value.X, fast.Value.Y - exact.Value.Y));
        }

        Assert.True(counted > 3000, $"only {counted} points were on or near the pitch");
        Assert.True(worst < 1e-4, $"worst difference {worst} m");
    }

    [Fact]
    public void Clicks_that_do_not_span_the_panorama_cannot_measure_its_curve_and_give_no_model()
    {
        // only points near the middle of the picture: a flat picture fits them just as well, so f would be a guess
        var middle = PanoramaClipData.Fit.Where(p => p.X is > 1000 and < 3000).ToArray();
        Assert.True(middle.Length >= CylinderModel.MinPairs - 1);
        var pairs = middle.Concat(middle.Select(p => (p.Id, p.X + 1, p.Y + 1))).ToArray();
        var fit = CylinderModel.Fit(PanoramaClipData.Correspondences(pairs), PanoramaClipData.Width, PanoramaClipData.Height);
        Assert.Null(fit.Model);
        Assert.Equal(HomographyErrorCode.ClicksTooNarrow, fit.Error);
        Assert.Contains(CalibrationIssue.ClicksTooNarrow, CalibrationEvaluator.Evaluate(CylinderInput(PanoramaClipData.Pairs(pairs))).Issues);
    }

    [Fact]
    public void Stored_values_that_make_no_model_are_refused()
    {
        var truth = TrueModel();
        var values = truth.PlaneToPitch.Values.ToArray();
        Assert.NotNull(CylinderModel.FromStored(values, [1500, 500], 4096));
        Assert.Null(CylinderModel.FromStored(values, [1500], 4096));
        Assert.Null(CylinderModel.FromStored(values, [], 4096));
        Assert.Null(CylinderModel.FromStored(values, [0, 500], 4096));
        Assert.Null(CylinderModel.FromStored(values, [-1500, 500], 4096));
        Assert.Null(CylinderModel.FromStored(values, [double.NaN, 500], 4096));
        Assert.Null(CylinderModel.FromStored(values, [1500, double.PositiveInfinity], 4096));
        Assert.Null(CylinderModel.FromStored(values, [1500, 500], 0));
        Assert.Null(CylinderModel.FromStored(new double[9], [1500, 500], 4096));
        Assert.Null(CylinderModel.FromStored(values[..8], [1500, 500], 4096));
        Assert.Null(CylinderModel.FromStored(null, [1500, 500], 4096));
    }

    // ---------------------------------------------------------------- follow-up (R1 review): reasons, other starts, limits

    /// <summary>A made-up camera whose clicks reach a given angle: plane = pitch scaled about the pitch centre, then the cylinder of focal length <paramref name="focal"/> (row 500).</summary>
    private static PointCorrespondence[] CurvedPairs(double focal, double width, double scale)
    {
        var cx = width / 2;
        return
        [
            .. PanoramaClipData.Fit.Select(p =>
            {
                var t = PanoramaClipData.Pitch.Find(p.Id)!.Point;
                var x = (t.X - 52.5) * scale;
                var y = (t.Y - 34) * 9;
                return new PointCorrespondence(cx + (focal * Math.Atan(x / focal)), 500 + (focal * y / Math.Sqrt((x * x) + (focal * focal))), t.X, t.Y);
            }),
        ];
    }

    [Fact]
    public void Clicks_past_the_field_of_view_say_so_and_are_not_reported_as_a_fit_that_did_not_settle()
    {
        // f = 500, clicks out to 1.44 rad from the axis: past the 1.4 rad (about 160 degrees across) the model can use
        var fit = CylinderModel.Fit(CurvedPairs(500, 1800, 70), 1800, 1080);
        Assert.Null(fit.Model);
        Assert.Equal(HomographyErrorCode.OutsideFieldOfView, fit.Error);
        var result = CalibrationEvaluator.Evaluate(CylinderInput(CurvedPairs(500, 1800, 70).Select((p, i) => new CalibrationPair(new ImagePoint(p.X, p.Y), new PitchPoint(p.U, p.V), false)), 1800, 1080));
        Assert.Contains(CalibrationIssue.OutsideFieldOfView, result.Issues);
        Assert.DoesNotContain(CalibrationIssue.ModelNotConverged, result.Issues);
    }

    [Fact]
    public void A_focal_length_that_makes_no_sense_gets_its_own_reason_and_an_angle_past_the_limit_another()
    {
        var pairs = CurvedPairs(1500, 4096, 28);
        double[] ok = [1, 0, 0, 0, 1, 0, 0, 0, 1500, 500];
        Assert.Null(CylinderModel.Implausibility(ok, pairs, 2048));
        Assert.Equal(HomographyErrorCode.ModelImplausible, CylinderModel.Implausibility([1, 0, 0, 0, 1, 0, 0, 0, 50, 500], pairs, 2048));
        Assert.Equal(HomographyErrorCode.ModelImplausible, CylinderModel.Implausibility([1, 0, 0, 0, 1, 0, 0, 0, 30_000, 500], pairs, 2048));
        Assert.Equal(HomographyErrorCode.ModelImplausible, CylinderModel.Implausibility([1, 0, 0, 0, 1, 0, 0, 0, 1500, double.NaN], pairs, 2048));
        Assert.Equal(HomographyErrorCode.OutsideFieldOfView, CylinderModel.Implausibility([1, 0, 0, 0, 1, 0, 0, 0, 500, 500], pairs, 2048)); // the click at x = 3935 is 3.8 rad away
    }

    [Fact]
    public void The_other_start_built_from_the_straightened_clicks_finds_the_same_camera_as_the_usual_start()
    {
        var truth = TrueModel();
        var exact = CylinderModel.Fit(SyntheticPairs(truth), PanoramaClipData.Width, PanoramaClipData.Height, CylinderStart.StraightenedOnly);
        Assert.Null(exact.Error);
        Assert.Equal(TrueFocal, exact.Model!.FocalPx, 0.5);
        Assert.True(exact.RmsPx < 0.01, $"rms {exact.RmsPx}");

        var usual = CylinderModel.Fit(PanoramaClipData.Correspondences(PanoramaClipData.Fit), PanoramaClipData.Width, PanoramaClipData.Height);
        var other = CylinderModel.Fit(PanoramaClipData.Correspondences(PanoramaClipData.Fit), PanoramaClipData.Width, PanoramaClipData.Height, CylinderStart.StraightenedOnly);
        Assert.Null(other.Error);
        Assert.Equal(usual.RmsPx, other.RmsPx, 0.01);
        Assert.Equal(usual.Model!.FocalPx, other.Model!.FocalPx, 1.0);
    }

    [Fact]
    public void A_start_that_cannot_be_built_is_not_a_guess()
    {
        // a click further round than the focal length allows has no straightened position: no start, so no model by this route
        var far = CurvedPairs(500, 1800, 70);
        Assert.Null(CylinderModel.StraightenedStart(far, 500, 1800, 1080));
        Assert.NotNull(CylinderModel.StraightenedStart(CurvedPairs(1500, 4096, 28), 1500, 4096, 1080));
    }

    [Fact]
    public void A_stored_picture_width_that_would_need_a_huge_table_is_refused()
    {
        var values = TrueModel().PlaneToPitch.Values.ToArray();
        Assert.NotNull(CylinderModel.FromStored(values, [1500, 500], CylinderModel.MaxImageWidthPx));
        Assert.Null(CylinderModel.FromStored(values, [1500, 500], CylinderModel.MaxImageWidthPx + 1));
        Assert.Null(CylinderModel.FromStored(values, [1500, 500], 1e12));
        Assert.Null(CylinderModel.FromStored(values, [1500, 500], double.PositiveInfinity));
    }

    [Fact]
    public void A_pitch_point_that_lands_past_the_usable_angle_gives_no_picture_point_like_the_other_direction()
    {
        var model = TrueModel();
        var inside = model.PlaneToPitch.Apply(TrueFocal * Math.Tan(1.3), 0)!.Value;
        var outside = model.PlaneToPitch.Apply(TrueFocal * Math.Tan(1.45), 0)!.Value;
        var there = model.PitchToImage(inside.X, inside.Y);
        Assert.NotNull(there);
        Assert.Equal(model.CentreXPx + (TrueFocal * 1.3), there!.Value.X, 1e-6);
        Assert.Null(model.PitchToImage(outside.X, outside.Y));
    }

    [Fact]
    public void A_column_between_the_last_usable_one_and_the_first_unusable_one_is_still_worked_out()
    {
        // f = 800: the usable angle ends at 1.4 * 800 = 1120 px from the axis column, which is not a whole column; the sliver between the last whole usable column and the limit has to follow the exact formula
        var values = TrueModel().PlaneToPitch.Values.ToArray();
        var model = CylinderModel.FromStored(values, [800, 500], PanoramaClipData.Width)!;
        var x = model.CentreXPx + (CylinderModel.MaxAngle * 800) - 0.4; // 3167.6: column 3167 is usable, column 3168 is not
        var seen = 0;
        for (double y = 100; y < 900; y += 25)
        {
            var plane = model.ToPlane(x, y)!.Value;
            var exact = model.PlaneToPitch.W(plane.X, plane.Y) > 0 ? model.PlaneToPitch.Apply(plane.X, plane.Y) : null;
            var fast = model.ImageToPitch(x, y);
            Assert.Equal(exact is null, fast is null);
            if (exact is not null)
            {
                seen++;
                Assert.True(double.Hypot(fast!.Value.X - exact.Value.X, fast.Value.Y - exact.Value.Y) < 1e-4);
            }
        }

        Assert.True(seen > 0, "no row of the sliver was in front of the camera: the test says nothing");
    }

    // ---------------------------------------------------------------- the evaluator with the cylinder kind

    private static CalibrationInput CylinderInput(IEnumerable<CalibrationPair>? pairs = null, double width = PanoramaClipData.Width, double height = PanoramaClipData.Height) => new(
        [.. pairs ?? PanoramaClipData.Input().Pairs], Known.Of(ImageSide.Left), Known.Of(105.0), Known.Of(68.0), width, height, CalibrationModelKind.Cylinder);

    [Fact]
    public void The_real_clip_is_valid_with_the_cylinder_kind_and_reports_both_errors_and_the_parameters()
    {
        var result = CalibrationEvaluator.Evaluate(CylinderInput());
        Assert.True(result.IsValid, string.Join(", ", result.Issues));
        Assert.Equal(CalibrationModelKind.Cylinder, result.ModelKind);
        Assert.Equal(2, result.ModelParameters.Count);
        Assert.Equal(9, result.HomographyValues.Count);
        Assert.Equal(13, result.UsedPairCount);
        Assert.Equal(12, result.CheckPairCount);
        Assert.True(result.ReprojectionErrorPx.Value < 3, $"reprojection {result.ReprojectionErrorPx.Value}");
        Assert.True(result.CheckErrorM.Value is > 0.2 and < 1.0, $"check {result.CheckErrorM.Value}"); // mean of the 12 held-out points: ~0.6 m
        Assert.NotNull(result.Map);

        // what is stored is enough to rebuild the same map, bit for bit
        var rebuilt = CylinderModel.FromStored(result.HomographyValues, result.ModelParameters, PanoramaClipData.Width)!;
        var a = rebuilt.ImageToPitch(1000, 300)!.Value;
        var b = result.Map!.ImageToPitch(1000, 300)!.Value;
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Y, b.Y);
    }

    [Fact]
    public void The_same_clicks_are_not_valid_as_one_homography_and_the_page_can_tell_why()
    {
        var result = CalibrationEvaluator.Evaluate(PanoramaClipData.Input());
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.ReprojectionTooLarge, result.Issues);
    }

    [Fact]
    public void Cylinder_with_too_few_points_is_invalid_with_the_reason()
    {
        var result = CalibrationEvaluator.Evaluate(CylinderInput(PanoramaClipData.Pairs(PanoramaClipData.Fit.Take(7))));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.TooFewPairs, result.Issues);
        Assert.Null(result.Map);
        Assert.All(result.HomographyValues, v => Assert.Equal(0, v));
        Assert.Empty(result.ModelParameters);
    }

    [Fact]
    public void Cylinder_needs_to_know_the_picture_size()
    {
        var result = CalibrationEvaluator.Evaluate(CylinderInput(width: 0));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.ImageSizeUnknown, result.Issues);
        Assert.Null(result.Map);
    }

    [Fact]
    public void Cylinder_with_a_click_that_is_not_a_number_is_invalid()
    {
        var pairs = PanoramaClipData.Input().Pairs.ToArray();
        pairs[2] = pairs[2] with { Image = new ImagePoint(double.NaN, 5) };
        var result = CalibrationEvaluator.Evaluate(CylinderInput(pairs));
        Assert.False(result.IsValid);
        Assert.Contains(CalibrationIssue.NonFiniteInput, result.Issues);
    }

    [Fact]
    public void Cylinder_with_T1_and_T2_swapped_is_a_mirror_image_and_not_valid()
    {
        var pairs = PanoramaClipData.Input().Pairs.Select(p => p with { Pitch = new PitchPoint(p.Pitch.X, 68 - p.Pitch.Y) }).ToArray();
        var result = CalibrationEvaluator.Evaluate(CylinderInput(pairs));
        Assert.False(result.IsValid);
        Assert.True(result.Issues.Contains(CalibrationIssue.MirroredPairs) || result.Issues.Contains(CalibrationIssue.ReprojectionTooLarge) || result.Issues.Contains(CalibrationIssue.ModelNotConverged), string.Join(", ", result.Issues));
    }

    [Fact]
    public void Cylinder_with_clicks_that_do_not_belong_to_the_points_is_not_valid()
    {
        // the pictured points of two landmarks swapped: no cylinder can honour that, whatever the fit settles on
        var pairs = PanoramaClipData.Input().Pairs.ToArray();
        (pairs[0], pairs[5]) = (pairs[0] with { Image = pairs[5].Image }, pairs[5] with { Image = pairs[0].Image });
        var result = CalibrationEvaluator.Evaluate(CylinderInput(pairs));
        Assert.False(result.IsValid);
    }

    // ---------------------------------------------------------------- overlay through the model

    [Fact]
    public void The_overlay_through_the_cylinder_draws_curved_lines_with_many_points()
    {
        var model = TrueModel();
        IReadOnlyList<IReadOnlyList<PitchPoint>> lines = [[new PitchPoint(0, 68), new PitchPoint(105, 68)]];
        var drawn = CalibrationOverlay.ProjectLines(model, lines);
        var line = Assert.Single(drawn);
        Assert.True(line.Count >= 100, $"{line.Count} points");
        var chordY = (line[0].Y + line[^1].Y) / 2;
        Assert.True(line.Max(p => Math.Abs(p.Y - chordY)) > 5);
        Assert.Equal(model.PitchToImage(0, 68)!.Value.X, line[0].X);
    }
}
