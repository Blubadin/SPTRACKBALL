namespace Sptb.Analytics.Calibration;

/// <summary>Why a homography could not be made. Never an exception: the page shows the matching text (domain-v1 section 4, T16 item 1).</summary>
public enum HomographyErrorCode
{
    /// <summary>Fewer than four pairs.</summary>
    TooFewPairs = 1,

    /// <summary>A coordinate is not a finite number.</summary>
    NonFinite = 2,

    /// <summary>No four of the points stand in general position (three on one line, or two on the same spot), on the pitch or in the picture.</summary>
    CollinearPoints = 3,

    /// <summary>The fitted matrix is (nearly) singular or the solution is not unique.</summary>
    NearSingular = 4,

    /// <summary>Some clicked point would be behind the camera (the signs of w differ, or w is zero): the horizon runs through the clicks.</summary>
    PointBehindCamera = 5,

    /// <summary>The iterative fit of a curved (cylinder) model did not settle on an answer (T16p). The homography fit never gives this.</summary>
    NoConvergence = 6,

    /// <summary>The picture columns of the clicked points span less than half the picture width, so the curve cannot be measured (T16p). The homography fit never gives this.</summary>
    ClicksTooNarrow = 7,

    /// <summary>The fit settled on a focal length or axis row that cannot be right (outside the accepted range, or not a number) (T16p). The homography fit never gives this.</summary>
    ModelImplausible = 8,

    /// <summary>The fit settled, but some clicked point lies further round the cylinder than the field of view the model can use (about 160 degrees across) (T16p). The homography fit never gives this.</summary>
    OutsideFieldOfView = 9,
}

/// <summary>One correspondence: the source point (X, Y) and the point (U, V) it must map to. For a calibration the source is a picture point (pixels) and the target a pitch point (metres).</summary>
/// <param name="X">Source x.</param>
/// <param name="Y">Source y.</param>
/// <param name="U">Target x.</param>
/// <param name="V">Target y.</param>
public readonly record struct PointCorrespondence(double X, double Y, double U, double V);

/// <summary>The outcome of <see cref="Homography.Fit"/>: a homography, or the code of the reason there is none.</summary>
/// <param name="Homography">The homography, null on failure.</param>
/// <param name="Error">The reason, null on success.</param>
public sealed record HomographyFit(Homography? Homography, HomographyErrorCode? Error);

/// <summary>
/// A 3×3 projective map between two planes, row-major. <see cref="Fit"/> finds it from four or more pairs (direct linear transform with Hartley normalisation, least squares in
/// the algebraic sense when there are more than four); <see cref="Apply"/> maps a point and <see cref="Inverse"/> gives the way back.
/// </summary>
public sealed class Homography
{
    /// <summary>Highest condition number of the normalised matrix of a fit (a unit-free number: far beyond what a camera looking at a pitch gives).</summary>
    public const double MaxFitCondition = 1e7;

    /// <summary>Highest condition number of a matrix taken from stored values.</summary>
    public const double MaxStoredCondition = 1e12;

    /// <summary>Smallest allowed ratio of the altitude of a triangle to its longest side; below it the three points count as on one line (PROPOSED: tuned on real clips).</summary>
    public const double CollinearityRatio = 2e-3;

    private readonly double[] _h;

    private Homography(double[] values)
    {
        _h = values;
    }

    /// <summary>Gets the nine values, row-major.</summary>
    public IReadOnlyList<double> Values => _h;

    /// <summary>Takes nine stored values; null when they are not nine finite numbers or the matrix is (nearly) singular.</summary>
    public static Homography? FromValues(IReadOnlyList<double>? values)
    {
        if (values is null || values.Count != 9 || values.Any(v => !double.IsFinite(v)))
        {
            return null;
        }

        var copy = values.ToArray();
        if (LinearAlgebra.Invert3(copy) is null)
        {
            return null; // determinant zero: not invertible
        }

        return LinearAlgebra.Condition3(copy) <= MaxStoredCondition ? new Homography(copy) : null;
    }

    /// <summary>
    /// Fits the homography that maps each (X, Y) to its (U, V). Needs four or more pairs, no three of the chosen four on a line (on either side); every clicked point must map in front of the camera
    /// (w of the same sign). The sign of the result is chosen so that w is positive for every given point. Never throws for bad data: see <see cref="HomographyErrorCode"/>.
    /// </summary>
    /// <param name="pairs">The pairs.</param>
    /// <returns>The fit.</returns>
    public static HomographyFit Fit(IReadOnlyList<PointCorrespondence> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        if (pairs.Count < 4)
        {
            return Failure(HomographyErrorCode.TooFewPairs);
        }

        foreach (var p in pairs)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.U) || !double.IsFinite(p.V))
            {
                return Failure(HomographyErrorCode.NonFinite);
            }
        }

        if (!HasFourInGeneralPosition(pairs))
        {
            return Failure(HomographyErrorCode.CollinearPoints);
        }

        var tSrc = Normalisation(pairs.Select(p => (p.X, p.Y)).ToList());
        var tDst = Normalisation(pairs.Select(p => (p.U, p.V)).ToList());
        var gram = new double[9, 9];
        foreach (var p in pairs)
        {
            var x = (p.X * tSrc[0]) + tSrc[2];
            var y = (p.Y * tSrc[4]) + tSrc[5];
            var u = (p.U * tDst[0]) + tDst[2];
            var v = (p.V * tDst[4]) + tDst[5];
            double[] row1 = [-x, -y, -1, 0, 0, 0, u * x, u * y, u];
            double[] row2 = [0, 0, 0, -x, -y, -1, v * x, v * y, v];
            for (var i = 0; i < 9; i++)
            {
                for (var j = 0; j < 9; j++)
                {
                    gram[i, j] += (row1[i] * row1[j]) + (row2[i] * row2[j]);
                }
            }
        }

        var (values, vectors, converged) = LinearAlgebra.SymmetricEigen(gram, 9);
        if (!converged || !(values[1] > 1e-12 * values[8]))
        {
            return Failure(HomographyErrorCode.NearSingular); // the solution is not unique: the points do not fix a homography
        }

        var normalised = vectors[0];
        if (!(LinearAlgebra.Condition3(normalised) <= MaxFitCondition))
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        // Undo the normalisation: H = Tdst^-1 · Hn · Tsrc.
        double[] srcT = [tSrc[0], 0, tSrc[2], 0, tSrc[4], tSrc[5], 0, 0, 1];
        var dstInverse = LinearAlgebra.Invert3([tDst[0], 0, tDst[2], 0, tDst[4], tDst[5], 0, 0, 1]);
        if (dstInverse is null)
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        var h = LinearAlgebra.Multiply3(dstInverse, LinearAlgebra.Multiply3(normalised, srcT));
        var norm = LinearAlgebra.FrobeniusNorm(h);
        if (!(norm > 0) || !double.IsFinite(norm))
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        for (var i = 0; i < 9; i++)
        {
            h[i] /= norm;
        }

        // Every clicked point must be in front of the camera: w of one sign and not zero.
        var sign = 0;
        foreach (var p in pairs)
        {
            var terms = Math.Abs(h[6] * p.X) + Math.Abs(h[7] * p.Y) + Math.Abs(h[8]);
            var w = (h[6] * p.X) + (h[7] * p.Y) + h[8];
            if (!double.IsFinite(w) || Math.Abs(w) <= 1e-9 * terms)
            {
                return Failure(HomographyErrorCode.PointBehindCamera);
            }

            var s = w > 0 ? 1 : -1;
            if (sign == 0)
            {
                sign = s;
            }
            else if (sign != s)
            {
                return Failure(HomographyErrorCode.PointBehindCamera);
            }
        }

        if (sign < 0)
        {
            for (var i = 0; i < 9; i++)
            {
                h[i] = -h[i];
            }
        }

        var result = FromValues(h);
        return result is null ? Failure(HomographyErrorCode.NearSingular) : new HomographyFit(result, null);
    }

    /// <summary>The determinant of the matrix. With w &gt; 0 at a point, its sign is the orientation the map gives there (positive keeps it).</summary>
    public double Determinant => LinearAlgebra.Determinant3(_h);

    /// <summary>The homogeneous scale w the point (x, y) gets; positive for points in front of the camera in a fitted homography.</summary>
    public double W(double x, double y) => (_h[6] * x) + (_h[7] * y) + _h[8];

    /// <summary>Maps (x, y); null when the point goes to infinity (w is zero or tiny) or the result is not finite. Never throws.</summary>
    public (double X, double Y)? Apply(double x, double y)
    {
        var w = W(x, y);
        var terms = Math.Abs(_h[6] * x) + Math.Abs(_h[7] * y) + Math.Abs(_h[8]);
        if (!double.IsFinite(w) || w == 0 || Math.Abs(w) <= 1e-12 * terms)
        {
            return null;
        }

        var u = ((_h[0] * x) + (_h[1] * y) + _h[2]) / w;
        var v = ((_h[3] * x) + (_h[4] * y) + _h[5]) / w;
        return double.IsFinite(u) && double.IsFinite(v) ? (u, v) : null;
    }

    /// <summary>The map in the other direction; null when it cannot be worked out.</summary>
    public Homography? Inverse()
    {
        var inverse = LinearAlgebra.Invert3(_h);
        return inverse is null ? null : FromValues(inverse);
    }

    private static HomographyFit Failure(HomographyErrorCode code) => new(null, code);

    /// <summary>Hartley normalisation: translate the centroid to the origin and scale so the mean distance from it is √2. Returns the first two rows of the 3×3 similarity: [s, 0, tx, 0, s, ty].</summary>
    private static double[] Normalisation(IReadOnlyList<(double X, double Y)> points)
    {
        var cx = points.Average(p => p.X);
        var cy = points.Average(p => p.Y);
        var mean = points.Average(p => double.Hypot(p.X - cx, p.Y - cy));
        var s = mean > 0 ? Math.Sqrt(2) / mean : 1;
        return [s, 0, -s * cx, 0, s, -s * cy];
    }

    /// <summary>True when four of the points exist with no three on one line, in both the source and the target.</summary>
    private static bool HasFourInGeneralPosition(IReadOnlyList<PointCorrespondence> pairs)
    {
        var n = pairs.Count;
        var chosen = new int[4];

        bool Fits(int depth, int candidate)
        {
            for (var i = 0; i < depth; i++)
            {
                for (var j = i + 1; j < depth; j++)
                {
                    var a = pairs[chosen[i]];
                    var b = pairs[chosen[j]];
                    var c = pairs[candidate];
                    if (OnOneLine(a.X, a.Y, b.X, b.Y, c.X, c.Y) || OnOneLine(a.U, a.V, b.U, b.V, c.U, c.V))
                    {
                        return false;
                    }
                }
            }

            // two points on the same spot are on one line with every other point, but with only two chosen so far this has to be caught here
            if (depth >= 1)
            {
                for (var i = 0; i < depth; i++)
                {
                    var a = pairs[chosen[i]];
                    var c = pairs[candidate];
                    if ((a.X == c.X && a.Y == c.Y) || (a.U == c.U && a.V == c.V))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        bool Search(int depth, int start)
        {
            if (depth == 4)
            {
                return true;
            }

            for (var i = start; i < n; i++)
            {
                if (!Fits(depth, i))
                {
                    continue;
                }

                chosen[depth] = i;
                if (Search(depth + 1, i + 1))
                {
                    return true;
                }
            }

            return false;
        }

        return Search(0, 0);
    }

    private static bool OnOneLine(double ax, double ay, double bx, double by, double cx, double cy)
    {
        var abx = bx - ax;
        var aby = by - ay;
        var acx = cx - ax;
        var acy = cy - ay;
        var bcx = cx - bx;
        var bcy = cy - by;
        var longest = Math.Max(double.Hypot(abx, aby), Math.Max(double.Hypot(acx, acy), double.Hypot(bcx, bcy)));
        if (!(longest > 0))
        {
            return true;
        }

        var altitude = Math.Abs((abx * acy) - (aby * acx)) / longest;
        return altitude / longest < CollinearityRatio;
    }
}
