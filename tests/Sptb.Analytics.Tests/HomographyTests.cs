using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Analytics.Tests;

/// <summary>T16 acceptance 2 and 3: the DLT homography recovers a known camera, and every degenerate input is refused with a code (never an exception).</summary>
public sealed class HomographyTests(ITestOutputHelper output)
{
    private static readonly PitchPoint[] Spread =
    [
        new(0, 0), new(105, 0), new(105, 68), new(0, 68), new(52.5, 0), new(52.5, 68), new(16.5, 13.84), new(88.5, 54.16), new(52.5, 34), new(16.5, 54.16),
    ];

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(10)]
    public void Exact_pairs_give_back_the_pitch_to_under_a_micrometre(int count)
    {
        var camera = SyntheticCamera.Typical();
        var pairs = Spread.Take(count).Select(p => camera.Correspondence(p)).ToList();
        var fit = Homography.Fit(pairs);
        Assert.Null(fit.Error);
        var h = fit.Homography!;

        var worst = 0.0;
        for (var x = 5.0; x <= 100; x += 7.5)
        {
            for (var y = 3.0; y <= 65; y += 6.2)
            {
                var truth = new PitchPoint(x, y);
                var image = camera.ToImage(truth);
                var back = h.Apply(image.X, image.Y)!.Value;
                worst = Math.Max(worst, double.Hypot(back.X - x, back.Y - y));
            }
        }

        output.WriteLine($"{count} exact pairs: worst pitch error {worst:E3} m");
        Assert.True(worst < 1e-6, $"worst error {worst} m");
    }

    [Fact]
    public void The_inverse_goes_back_to_the_image()
    {
        var camera = SyntheticCamera.Typical();
        var h = Homography.Fit(Spread.Take(6).Select(p => camera.Correspondence(p)).ToList()).Homography!;
        var inverse = h.Inverse()!;
        var image = camera.ToImage(new PitchPoint(30, 20));
        var pitch = h.Apply(image.X, image.Y)!.Value;
        var again = inverse.Apply(pitch.X, pitch.Y)!.Value;
        Assert.Equal(image.X, again.X, 6);
        Assert.Equal(image.Y, again.Y, 6);
    }

    [Theory]
    [InlineData("mast 22 m up, 40 m back")]
    [InlineData("low pole 16 m up, 50 m back")]
    public void One_pixel_of_click_noise_keeps_six_mid_pitch_check_points_within_half_a_metre_on_average_and_at_the_95th_percentile(string setup)
    {
        var camera = setup.StartsWith("mast", StringComparison.Ordinal) ? SyntheticCamera.Typical() : SyntheticCamera.Low();
        PitchPoint[] calibrationPoints = [new(0, 0), new(105, 0), new(105, 68), new(0, 68), new(52.5, 0), new(52.5, 68), new(16.5, 13.84), new(88.5, 13.84), new(88.5, 54.16), new(16.5, 54.16)];
        PitchPoint[] checkPoints = [new(35, 20), new(45, 40), new(52.5, 34), new(60, 25), new(70, 45), new(48, 12)];
        var means = new List<double>();
        var worstPoint = 0.0;
        for (var seed = 1; seed <= 200; seed++)
        {
            var noise = new Random(seed);
            var pairs = calibrationPoints.Select(p => camera.Correspondence(p, noise, 1.0)).ToList();
            var h = Homography.Fit(pairs).Homography!;
            var errors = checkPoints.Select(p =>
            {
                var click = camera.Correspondence(p, noise, 1.0);
                var back = h.Apply(click.X, click.Y)!.Value;
                return double.Hypot(back.X - p.X, back.Y - p.Y);
            }).ToList();
            means.Add(errors.Average());
            worstPoint = Math.Max(worstPoint, errors.Max());
        }

        var sorted = means.Order().ToList();
        output.WriteLine($"[{setup}] CheckErrorM over 200 noisy runs (sigma 1 px at 3840x2160, 10 calibration + 6 check points in the middle of the pitch): mean {means.Average():F3} m, median {sorted[100]:F3} m, 95th percentile {sorted[189]:F3} m, worst run {sorted[^1]:F3} m, worst single point {worstPoint:F3} m");
        // The worst run is reported only (it measures the tail of the noise, not the method); the criterion is the mean and the 95th percentile of the 200 run means.
        Assert.True(means.Average() <= 0.5, $"mean {means.Average()} m");
        Assert.True(sorted[189] <= 0.5, $"95th percentile {sorted[189]} m");
    }

    [Theory]
    [InlineData(ImageSide.Left)]
    [InlineData(ImageSide.Right)]
    public void A_fit_of_a_correct_labelling_keeps_the_orientation_and_the_fit_of_a_mirrored_one_reverses_it(ImageSide side)
    {
        var camera = SyntheticCamera.Typical(side);
        var good = Homography.Fit(Spread.Select(p => camera.Correspondence(p)).ToList()).Homography!;
        Assert.True(good.Determinant > 0, $"determinant {good.Determinant}");
        var mirrored = Homography.Fit(Spread.Select(p => camera.Correspondence(p) with { U = p.X, V = 68 - p.Y }).ToList()).Homography!;
        Assert.True(mirrored.Determinant < 0, $"determinant {mirrored.Determinant}");
    }

    [Fact]
    public void Fewer_than_four_pairs_is_refused()
    {
        var camera = SyntheticCamera.Typical();
        var fit = Homography.Fit(Spread.Take(3).Select(p => camera.Correspondence(p)).ToList());
        Assert.Null(fit.Homography);
        Assert.Equal(HomographyErrorCode.TooFewPairs, fit.Error);
        Assert.Equal(HomographyErrorCode.TooFewPairs, Homography.Fit([]).Error);
    }

    [Fact]
    public void Four_pairs_with_three_on_one_line_on_the_pitch_is_refused()
    {
        var camera = SyntheticCamera.Typical();
        PitchPoint[] points = [new(0, 0), new(52.5, 0), new(105, 0), new(0, 68)]; // three on the touchline
        var fit = Homography.Fit(points.Select(p => camera.Correspondence(p)).ToList());
        Assert.Null(fit.Homography);
        Assert.Equal(HomographyErrorCode.CollinearPoints, fit.Error);
    }

    [Fact]
    public void Five_pairs_with_three_on_a_line_still_work_when_four_points_stand_in_general_position()
    {
        var camera = SyntheticCamera.Typical();
        PitchPoint[] points = [new(0, 0), new(52.5, 0), new(105, 0), new(0, 68), new(105, 68)];
        var fit = Homography.Fit(points.Select(p => camera.Correspondence(p)).ToList());
        Assert.Null(fit.Error);
        Assert.NotNull(fit.Homography);
    }

    [Fact]
    public void Four_clicks_on_one_line_in_the_image_is_refused()
    {
        PitchPoint[] points = [new(0, 0), new(105, 0), new(105, 68), new(0, 68)];
        var pairs = points.Select((p, i) => new PointCorrespondence(500 + (i * 800), 700 + (i * 300), p.X, p.Y)).ToList();
        Assert.Equal(HomographyErrorCode.CollinearPoints, Homography.Fit(pairs).Error);
    }

    [Fact]
    public void Two_clicks_on_the_same_image_point_with_four_pairs_is_refused()
    {
        var camera = SyntheticCamera.Typical();
        var pairs = Spread.Take(4).Select(p => camera.Correspondence(p)).ToList();
        pairs[1] = pairs[1] with { X = pairs[0].X, Y = pairs[0].Y };
        Assert.Equal(HomographyErrorCode.CollinearPoints, Homography.Fit(pairs).Error);
    }

    [Fact]
    public void A_twisted_set_of_clicks_puts_a_point_behind_the_camera_and_is_refused()
    {
        var camera = SyntheticCamera.Typical();
        // The pitch corners in order, but the last two image clicks swapped: the exact homography then sends the horizon through the quadrilateral.
        var corners = new[] { new PitchPoint(0, 0), new PitchPoint(105, 0), new PitchPoint(105, 68), new PitchPoint(0, 68) };
        var images = new[] { camera.ToImage(corners[0]), camera.ToImage(corners[1]), camera.ToImage(corners[3]), camera.ToImage(corners[2]) };
        var pairs = corners.Select((c, i) => new PointCorrespondence(images[i].X, images[i].Y, c.X, c.Y)).ToList();
        var fit = Homography.Fit(pairs);
        Assert.Null(fit.Homography);
        Assert.Equal(HomographyErrorCode.PointBehindCamera, fit.Error);
    }

    [Fact]
    public void Not_a_number_input_is_refused_without_throwing()
    {
        var camera = SyntheticCamera.Typical();
        var pairs = Spread.Take(5).Select(p => camera.Correspondence(p)).ToList();
        pairs[2] = pairs[2] with { X = double.NaN };
        Assert.Equal(HomographyErrorCode.NonFinite, Homography.Fit(pairs).Error);
        pairs[2] = pairs[2] with { X = double.PositiveInfinity };
        Assert.Equal(HomographyErrorCode.NonFinite, Homography.Fit(pairs).Error);
    }

    [Fact]
    public void A_singular_matrix_is_not_accepted_as_a_homography()
    {
        Assert.Null(Homography.FromValues([1, 2, 3, 2, 4, 6, 1, 1, 1]));
        Assert.Null(Homography.FromValues([1, 0, 0, 0, 1, 0, 0, 0]));
        Assert.Null(Homography.FromValues([1, 0, 0, 0, 1, 0, 0, 0, double.NaN]));
        Assert.Null(Homography.FromValues([1e-30, 0, 0, 0, 1, 0, 0, 0, 1e-30]));
        Assert.NotNull(Homography.FromValues([1, 0, 0, 0, 1, 0, 0, 0, 1]));
    }

    [Fact]
    public void A_point_on_the_horizon_has_no_image_of_it_and_never_throws()
    {
        var h = Homography.FromValues([1, 0, 0, 0, 0, 1, 0, 1, 0])!; // (x, y) -> (x / y, 1 / y): the line y = 0 maps to infinity
        Assert.Null(h.Apply(5, 0));
        Assert.NotNull(h.Apply(5, 1));
    }

    [Fact]
    public void The_fit_has_the_sign_that_keeps_every_clicked_point_in_front()
    {
        var camera = SyntheticCamera.Typical();
        var pairs = Spread.Select(p => camera.Correspondence(p)).ToList();
        var h = Homography.Fit(pairs).Homography!;
        Assert.All(pairs, p => Assert.True(h.W(p.X, p.Y) > 0));
        var inverse = h.Inverse()!;
        Assert.All(pairs, p => Assert.True(inverse.W(p.U, p.V) > 0));
    }

    [Fact]
    public void Random_nasty_input_never_throws_and_gives_either_a_finite_homography_or_a_code()
    {
        var random = new Random(7);
        double[] extremes = [0, 1, -1, 1e-300, 1e300, 3840, 2160, 105, 68];
        var fits = 0;
        var refusals = 0;
        for (var run = 0; run < 2000; run++)
        {
            var count = random.Next(0, 12);
            var pairs = new List<PointCorrespondence>();
            for (var i = 0; i < count; i++)
            {
                double Pick() => random.Next(4) == 0 ? extremes[random.Next(extremes.Length)] : (random.NextDouble() * 4000) - 200;
                pairs.Add(new PointCorrespondence(Pick(), Pick(), Pick(), Pick()));
            }

            var fit = Homography.Fit(pairs);
            if (fit.Homography is { } h)
            {
                fits++;
                Assert.All(h.Values, v => Assert.True(double.IsFinite(v)));
                Assert.Null(fit.Error);
            }
            else
            {
                refusals++;
                Assert.NotNull(fit.Error);
            }
        }

        output.WriteLine($"2000 random inputs: {fits} fits, {refusals} refusals");
        Assert.True(fits > 0 && refusals > 100);
    }
}
