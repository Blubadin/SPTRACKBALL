namespace Sptb.Analytics.Tracking;

/// <summary>
/// Savitzky-Golay smoothing: weights for evenly spaced samples and a local least-squares fit for uneven ones (edges, short gaps). The fit gives the smoothed value and
/// the slope of the fitted polynomial at the centre; the slope is the velocity (it is far less noisy than the difference of two neighbouring smoothed positions).
/// </summary>
internal static class SavitzkyGolay
{
    /// <summary>Scratch space for the fits; one per thread of work.</summary>
    internal sealed class Scratch
    {
        internal double[] Gram { get; } = new double[25];

        internal double[] Rhs0 { get; } = new double[5];

        internal double[] Rhs1 { get; } = new double[5];

        internal double[] Value { get; } = new double[5];

        internal double[] Slope { get; } = new double[5];

        internal double[] Powers { get; } = new double[9];

        internal double[] Bx { get; } = new double[5];

        internal double[] By { get; } = new double[5];
    }

    /// <summary>Weights of the centre value for a symmetric window of <c>2 * halfWindow + 1</c> samples: the smoothed centre is the sum of weight times sample.</summary>
    /// <param name="halfWindow">Samples on each side of the centre.</param>
    /// <param name="order">Polynomial order (1 to 4).</param>
    /// <returns>The weights, first sample first.</returns>
    internal static double[] Weights(int halfWindow, int order) => SymmetricWeights(halfWindow, order, derivative: false);

    /// <summary>Weights of the slope at the centre, per sample step (the derivative of the fitted polynomial).</summary>
    /// <param name="halfWindow">Samples on each side of the centre.</param>
    /// <param name="order">Polynomial order (1 to 4).</param>
    /// <returns>The weights, first sample first.</returns>
    internal static double[] DerivativeWeights(int halfWindow, int order) => SymmetricWeights(halfWindow, order, derivative: true);

    private static double[] SymmetricWeights(int halfWindow, int order, bool derivative)
    {
        var m = order + 1;
        var scratch = new Scratch();
        var h = (double)halfWindow;
        var g = scratch.Gram;
        var p = scratch.Powers;
        Array.Clear(g);
        for (var t = -halfWindow; t <= halfWindow; t++)
        {
            var s = t / h;
            var pw = 1.0;
            for (var k = 0; k <= 2 * order; k++)
            {
                p[k] = pw;
                pw *= s;
            }

            for (var a = 0; a < m; a++)
            {
                for (var b = 0; b < m; b++) g[a * m + b] += p[a + b];
            }
        }

        if (!Solve(scratch, m)) throw new InvalidOperationException("The smoothing window is too small for the polynomial order.");
        var c = derivative ? scratch.Slope : scratch.Value;
        var w = new double[2 * halfWindow + 1];
        for (var t = -halfWindow; t <= halfWindow; t++)
        {
            var s = t / h;
            double v = 0, pw = 1;
            for (var j = 0; j < m; j++)
            {
                v += c[j] * pw;
                pw *= s;
            }

            w[t + halfWindow] = derivative ? v / h : v;
        }

        return w;
    }

    /// <summary>Least-squares polynomial through the samples; returns its value and its slope (per sample step) at relative time 0.</summary>
    /// <param name="relTimes">Sample times relative to the centre, in sample steps divided by <paramref name="half"/>.</param>
    /// <param name="xs">First coordinate of each sample.</param>
    /// <param name="ys">Second coordinate of each sample.</param>
    /// <param name="count">Number of samples (at least <c>order + 1</c>).</param>
    /// <param name="order">Polynomial order.</param>
    /// <param name="half">The half window in samples (the scale of the relative times).</param>
    /// <param name="scratch">Scratch space.</param>
    /// <returns>The fit, or null when the fit is degenerate.</returns>
    internal static Fit? TryFitCentre(double[] relTimes, double[] xs, double[] ys, int count, int order, int half, Scratch scratch)
    {
        var m = order + 1;
        if (count < m) return null;
        var g = scratch.Gram;
        var p = scratch.Powers;
        var bx = scratch.Bx;
        var by = scratch.By;
        Array.Clear(g, 0, m * m);
        Array.Clear(bx);
        Array.Clear(by);
        for (var i = 0; i < count; i++)
        {
            var s = relTimes[i];
            var pw = 1.0;
            for (var k = 0; k <= 2 * order; k++)
            {
                p[k] = pw;
                pw *= s;
            }

            for (var a = 0; a < m; a++)
            {
                for (var b = 0; b < m; b++) g[a * m + b] += p[a + b];
                bx[a] += p[a] * xs[i];
                by[a] += p[a] * ys[i];
            }
        }

        if (!Solve(scratch, m)) return null;
        double vx = 0, vy = 0, dx = 0, dy = 0;
        for (var j = 0; j < m; j++)
        {
            vx += scratch.Value[j] * bx[j];
            vy += scratch.Value[j] * by[j];
            dx += scratch.Slope[j] * bx[j];
            dy += scratch.Slope[j] * by[j];
        }

        dx /= half;
        dy /= half;
        return double.IsFinite(vx) && double.IsFinite(vy) && double.IsFinite(dx) && double.IsFinite(dy) ? new Fit(vx, vy, dx, dy) : null;
    }

    /// <summary>The smoothed position and the velocity (per sample step) of a fit.</summary>
    /// <param name="X">Smoothed first coordinate.</param>
    /// <param name="Y">Smoothed second coordinate.</param>
    /// <param name="Dx">Slope of the first coordinate per sample step.</param>
    /// <param name="Dy">Slope of the second coordinate per sample step.</param>
    internal readonly record struct Fit(double X, double Y, double Dx, double Dy);

    /// <summary>Solves G a = e0 (value) and G b = e1 (slope) for the m x m matrix in <c>scratch.Gram</c> (Gaussian elimination, partial pivoting).</summary>
    private static bool Solve(Scratch scratch, int m)
    {
        var a = scratch.Gram;
        var r0 = scratch.Rhs0;
        var r1 = scratch.Rhs1;
        Array.Clear(r0);
        Array.Clear(r1);
        r0[0] = 1;
        r1[1] = 1;
        for (var col = 0; col < m; col++)
        {
            var pivot = col;
            for (var r = col + 1; r < m; r++)
            {
                if (Math.Abs(a[r * m + col]) > Math.Abs(a[pivot * m + col])) pivot = r;
            }

            if (Math.Abs(a[pivot * m + col]) < 1e-12) return false;
            if (pivot != col)
            {
                for (var k = 0; k < m; k++) (a[col * m + k], a[pivot * m + k]) = (a[pivot * m + k], a[col * m + k]);
                (r0[col], r0[pivot]) = (r0[pivot], r0[col]);
                (r1[col], r1[pivot]) = (r1[pivot], r1[col]);
            }

            for (var r = col + 1; r < m; r++)
            {
                var f = a[r * m + col] / a[col * m + col];
                for (var k = col; k < m; k++) a[r * m + k] -= f * a[col * m + k];
                r0[r] -= f * r0[col];
                r1[r] -= f * r1[col];
            }
        }

        for (var r = m - 1; r >= 0; r--)
        {
            double s0 = r0[r], s1 = r1[r];
            for (var k = r + 1; k < m; k++)
            {
                s0 -= a[r * m + k] * scratch.Value[k];
                s1 -= a[r * m + k] * scratch.Slope[k];
            }

            scratch.Value[r] = s0 / a[r * m + r];
            scratch.Slope[r] = s1 / a[r * m + r];
        }

        return true;
    }
}
