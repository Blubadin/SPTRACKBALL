using Sptb.Analytics.Tracking;
using Xunit;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>The hand-written helpers: convex hull, polygon area, Savitzky-Golay weights, line clustering. Answers are known without running the code.</summary>
public sealed class TrackGeometryTests
{
    [Fact]
    public void A_square_with_points_inside_has_a_hull_of_exactly_its_area()
    {
        var pts = new List<(double X, double Y)> { (0, 0), (10, 0), (10, 10), (0, 10), (5, 5), (2, 7), (9, 1), (5, 0), (10, 5) };
        var hull = Geometry2D.ConvexHull(pts);
        Assert.Equal(4, hull.Count);
        Assert.Equal(100.0, Geometry2D.PolygonArea(hull), 9);
    }

    [Fact]
    public void Points_on_a_circle_give_the_area_of_the_inscribed_polygon()
    {
        const int n = 36;
        const double r = 20;
        var pts = Enumerable.Range(0, n).Select(i => (X: 50 + r * Math.Cos(2 * Math.PI * i / n), Y: 30 + r * Math.Sin(2 * Math.PI * i / n))).ToList();
        pts.Add((50, 30));
        var hull = Geometry2D.ConvexHull(pts);
        Assert.Equal(n, hull.Count);
        var expected = 0.5 * n * r * r * Math.Sin(2 * Math.PI / n);
        Assert.Equal(expected, Geometry2D.PolygonArea(hull), 8);
        // and it is close to the circle: within 0.7% of pi r^2
        Assert.InRange(Geometry2D.PolygonArea(hull) / (Math.PI * r * r), 0.99, 1.0);
    }

    [Fact]
    public void Collinear_and_repeated_points_have_zero_area()
    {
        Assert.Equal(0.0, Geometry2D.PolygonArea(Geometry2D.ConvexHull([(0, 0), (1, 1), (2, 2), (3, 3), (1, 1)])));
        Assert.Equal(0.0, Geometry2D.PolygonArea(Geometry2D.ConvexHull([(4, 4), (4, 4), (4, 4)])));
        Assert.Equal(0.0, Geometry2D.PolygonArea(Geometry2D.ConvexHull([])));
    }

    [Fact]
    public void A_triangle_has_the_area_of_a_triangle_whatever_the_order_of_the_points()
    {
        var hull = Geometry2D.ConvexHull([(6, 0), (0, 0), (0, 8)]);
        Assert.Equal(24.0, Geometry2D.PolygonArea(hull), 9);
        var hull2 = Geometry2D.ConvexHull([(0, 8), (6, 0), (0, 0)]);
        Assert.Equal(24.0, Geometry2D.PolygonArea(hull2), 9);
    }

    [Fact]
    public void Savitzky_Golay_weights_of_window_5_order_2_are_the_textbook_values()
    {
        var w = SavitzkyGolay.Weights(2, 2);
        double[] expected = [-3.0 / 35, 12.0 / 35, 17.0 / 35, 12.0 / 35, -3.0 / 35];
        Assert.Equal(5, w.Length);
        for (var i = 0; i < 5; i++) Assert.Equal(expected[i], w[i], 12);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(6, 2)]
    [InlineData(12, 2)]
    [InlineData(12, 3)]
    public void Savitzky_Golay_weights_sum_to_one_and_reproduce_a_polynomial_of_their_order(int half, int order)
    {
        var w = SavitzkyGolay.Weights(half, order);
        Assert.Equal(1.0, w.Sum(), 10);
        // data = 3 + 2t - 0.5 t^2 (order >= 2) or 3 + 2t (order 1): the smoothed centre value is the value at t = 0, which is 3
        double Poly(int t) => order >= 2 ? 3 + 2 * t - 0.5 * t * t : 3 + 2 * t;
        var centre = 0.0;
        for (var i = 0; i < w.Length; i++) centre += w[i] * Poly(i - half);
        Assert.Equal(3.0, centre, 8);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(6, 2)]
    [InlineData(12, 2)]
    [InlineData(12, 3)]
    public void Savitzky_Golay_derivative_weights_sum_to_zero_and_give_the_slope_of_a_polynomial_of_their_order(int half, int order)
    {
        var w = SavitzkyGolay.DerivativeWeights(half, order);
        Assert.Equal(0.0, w.Sum(), 10);
        // data = 3 + 2t - 0.5 t^2 (order >= 2) or 3 + 2t (order 1): the slope at t = 0 is 2 per sample step
        double Poly(int t) => order >= 2 ? 3 + 2 * t - 0.5 * t * t : 3 + 2 * t;
        var slope = 0.0;
        for (var i = 0; i < w.Length; i++) slope += w[i] * Poly(i - half);
        Assert.Equal(2.0, slope, 8);
    }

    [Fact]
    public void Savitzky_Golay_derivative_of_window_5_order_2_is_the_textbook_value()
    {
        var w = SavitzkyGolay.DerivativeWeights(2, 2);
        double[] expected = [-2.0 / 10, -1.0 / 10, 0, 1.0 / 10, 2.0 / 10];
        for (var i = 0; i < 5; i++) Assert.Equal(expected[i], w[i], 12);
    }

    [Fact]
    public void The_uneven_fit_agrees_with_the_weights_on_an_even_window()
    {
        const int half = 6;
        const int order = 2;
        var rel = Enumerable.Range(-half, 2 * half + 1).Select(t => (double)t / half).ToArray();
        var xs = Enumerable.Range(-half, 2 * half + 1).Select(t => 3 + 2.0 * t - 0.5 * t * t + Math.Sin(t)).ToArray();
        var ys = xs.Select(v => -v).ToArray();
        var fit = SavitzkyGolay.TryFitCentre(rel, xs, ys, xs.Length, order, half, new SavitzkyGolay.Scratch());
        Assert.NotNull(fit);
        var w = SavitzkyGolay.Weights(half, order);
        var wd = SavitzkyGolay.DerivativeWeights(half, order);
        Assert.Equal(xs.Select((v, i) => v * w[i]).Sum(), fit.Value.X, 9);
        Assert.Equal(xs.Select((v, i) => v * wd[i]).Sum(), fit.Value.Dx, 9);
        Assert.Equal(-fit.Value.X, fit.Value.Y, 9);
        Assert.Equal(-fit.Value.Dx, fit.Value.Dy, 9);
    }

    [Fact]
    public void Three_clear_clusters_give_three_line_means()
    {
        double[] xs = [20, 20, 20, 20, 45, 45, 45, 45, 70, 70];
        var means = LineClustering.LineMeans(xs, 3);
        Assert.Equal([20.0, 45.0, 70.0], means);
    }

    [Fact]
    public void Lines_are_split_where_the_gaps_are_largest()
    {
        double[] xs = [10, 12, 14, 40, 42, 44, 46, 80, 82];
        var means = LineClustering.LineMeans(xs, 3);
        Assert.Equal(3, means.Length);
        Assert.Equal(12.0, means[0], 9);
        Assert.Equal(43.0, means[1], 9);
        Assert.Equal(81.0, means[2], 9);
    }
}
