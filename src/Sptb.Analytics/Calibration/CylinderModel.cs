using Sptb.Domain;

namespace Sptb.Analytics.Calibration;

/// <summary>The outcome of <see cref="CylinderModel.Fit"/>: a model, or the reason there is none. Never an exception for bad data.</summary>
/// <param name="Model">The model, null on failure.</param>
/// <param name="Error">The reason, null on success.</param>
/// <param name="RmsPx">Root mean square distance in pixels between the clicked points and the pitch points mapped to the picture; NaN on failure.</param>
public sealed record CylinderFit(CylinderModel? Model, HomographyErrorCode? Error, double RmsPx);

/// <summary>
/// The model of a curved (cylindrical) panorama (T16p): pitch → one homography → an ideal flat picture (x, y) → the cylinder
/// <c>u = cx + f·atan(x / f)</c>, <c>v = cy + f·y / √(x² + f²)</c>. The cylinder axis is vertical in the ideal picture and runs through the picture column <c>cx = width / 2</c>
/// (a different axis column is the same model with another homography). Two numbers describe the curve: the focal length <c>f</c> and the row <c>cy</c> (both in pixels).
/// <see cref="Fit"/> finds the homography, <c>f</c> and <c>cy</c> from the clicked pairs (Levenberg–Marquardt on the pixel error, several starting values for <c>f</c>); the pitch size is not
/// fitted, it is known. Plain .NET, no library.
/// </summary>
public sealed class CylinderModel : ICalibrationMap
{
    /// <summary>Fewest pairs a fit needs (the model has 10 numbers; 8 pairs give 16 equations).</summary>
    public const int MinPairs = 8;

    /// <summary>Smallest share of the picture width the clicked points must span: a curve cannot be measured from clicks in the middle only.</summary>
    public const double MinSpreadFraction = 0.5;

    /// <summary>Smallest accepted focal length in pixels.</summary>
    public const double MinFocalPx = 100;

    /// <summary>Largest accepted focal length in pixels.</summary>
    public const double MaxFocalPx = 20_000;

    /// <summary>Largest angle (radians) from the axis column a picture point may have and still be used (a little under a quarter turn).</summary>
    public const double MaxAngle = 1.4;

    private const double FlatFocalFraction = 0.999;
    private const int ParameterTotal = 10; // 8 homography numbers, f, cy
    private const int MaxIterations = 400;
    private const double Penalty = 1e4;
    private static readonly double[] FocalStarts = [500, 800, 1200, 1800, 2600, 4000, 6000];

    private readonly Homography _planeToPitch;
    private readonly Homography _pitchToPlane;
    private readonly double[] _columnX;       // per whole picture column u: f tan((u - cx) / f), NaN where the angle is past MaxAngle
    private readonly double[] _columnInvCos;  // per whole picture column u: 1 / cos((u - cx) / f)
    private readonly double _h0, _h1, _h2, _h3, _h4, _h5, _h6, _h7, _h8; // the nine values of PlaneToPitch, as plain fields: the picture-to-pitch direction is the hot path of the projector

    private CylinderModel(Homography planeToPitch, Homography pitchToPlane, double focal, double centreY, double centreX)
    {
        _planeToPitch = planeToPitch;
        _pitchToPlane = pitchToPlane;
        var h = planeToPitch.Values;
        (_h0, _h1, _h2, _h3, _h4, _h5, _h6, _h7, _h8) = (h[0], h[1], h[2], h[3], h[4], h[5], h[6], h[7], h[8]);

        // The straightening depends only on the picture column, so it is worked out once per whole column and the projector (one call per tracked foot) only interpolates between two columns:
        // the error is far below a thousandth of a pixel, the cost is no sin/cos/tan per point.
        var columns = (int)Math.Ceiling(centreX * 2) + 2;
        _columnX = new double[columns];
        _columnInvCos = new double[columns];
        for (var u = 0; u < columns; u++)
        {
            var angle = (u - centreX) / focal;
            var ok = Math.Abs(angle) < MaxAngle;
            _columnX[u] = ok ? focal * Math.Tan(angle) : double.NaN;
            _columnInvCos[u] = ok ? 1 / Math.Cos(angle) : double.NaN;
        }
        FocalPx = focal;
        CentreYPx = centreY;
        CentreXPx = centreX;
    }

    /// <summary>Gets the focal length of the cylinder in pixels.</summary>
    public double FocalPx { get; }

    /// <summary>Gets the picture row the ideal picture's y = 0 lands on, in pixels.</summary>
    public double CentreYPx { get; }

    /// <summary>Gets the picture column of the cylinder axis (half the picture width), in pixels.</summary>
    public double CentreXPx { get; }

    /// <summary>Gets the homography from the straightened picture to the pitch: what is stored as the nine values of the calibration.</summary>
    public Homography PlaneToPitch => _planeToPitch;

    /// <summary>Gets the two stored model numbers: [focal length, row of the axis].</summary>
    public IReadOnlyList<double> Parameters => [FocalPx, CentreYPx];

    /// <summary>
    /// Rebuilds a model from what a calibration stores. Null when anything is wrong: not nine finite values or a matrix that cannot be inverted, not exactly two finite parameters, a focal length outside
    /// <see cref="MinFocalPx"/>..<see cref="MaxFocalPx"/>, or a picture width that is not a positive number.
    /// </summary>
    /// <param name="planeToPitchValues">The nine values (<see cref="PlaneToPitch"/>).</param>
    /// <param name="parameters">[focal length, row of the axis].</param>
    /// <param name="imageWidthPx">Picture width in pixels.</param>
    /// <returns>The model, or null.</returns>
    public static CylinderModel? FromStored(IReadOnlyList<double>? planeToPitchValues, IReadOnlyList<double>? parameters, double imageWidthPx)
    {
        if (parameters is null || parameters.Count != 2 || !double.IsFinite(parameters[0]) || !double.IsFinite(parameters[1])
            || parameters[0] < MinFocalPx || parameters[0] > MaxFocalPx || Math.Abs(parameters[1]) > 1e6
            || !double.IsFinite(imageWidthPx) || !(imageWidthPx > 0))
        {
            return null;
        }

        if (Homography.FromValues(planeToPitchValues) is not { } planeToPitch || planeToPitch.Inverse() is not { } pitchToPlane)
        {
            return null;
        }

        return new CylinderModel(planeToPitch, pitchToPlane, parameters[0], parameters[1], imageWidthPx / 2);
    }

    /// <summary>
    /// Fits a model to <paramref name="pairs"/> (source = picture pixel, target = pitch metre, like <see cref="Homography.Fit"/>). Fails, with no model and no guess, when: there are fewer than
    /// <see cref="MinPairs"/> pairs, anything is not a finite number (or the picture size is not positive), no four points stand in general position, the picture columns of the points span less than
    /// <see cref="MinSpreadFraction"/> of the width, a point lands behind the camera, or the iteration does not settle.
    /// </summary>
    /// <param name="pairs">The pairs.</param>
    /// <param name="imageWidthPx">Picture width in pixels.</param>
    /// <param name="imageHeightPx">Picture height in pixels.</param>
    /// <returns>The fit.</returns>
    public static CylinderFit Fit(IReadOnlyList<PointCorrespondence> pairs, double imageWidthPx, double imageHeightPx)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        if (pairs.Count < MinPairs)
        {
            return Failure(HomographyErrorCode.TooFewPairs);
        }

        if (!(imageWidthPx > 0) || !(imageHeightPx > 0) || !double.IsFinite(imageWidthPx) || !double.IsFinite(imageHeightPx)
            || pairs.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.U) || !double.IsFinite(p.V)))
        {
            return Failure(HomographyErrorCode.NonFinite);
        }

        var start = Homography.Fit(pairs);
        if (start.Error is { } startError)
        {
            return Failure(startError);
        }

        if (pairs.Max(p => p.X) - pairs.Min(p => p.X) < MinSpreadFraction * imageWidthPx)
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        // Start from the plain homography (picture -> pitch), turned round to pitch -> picture and moved so the picture centre is the origin of the ideal picture.
        var h0 = start.Homography!.Inverse()?.Values.ToArray();
        if (h0 is null)
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        var cx = imageWidthPx / 2;
        var centred = LinearAlgebra.Multiply3([1, 0, -cx, 0, 1, -imageHeightPx / 2, 0, 0, 1], h0);
        if (!(Math.Abs(centred[8]) > 1e-12))
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        var best = default(double[]);
        var bestCost = double.PositiveInfinity;
        foreach (var focal in FocalStarts)
        {
            double[] theta = [centred[0] / centred[8], centred[1] / centred[8], centred[2] / centred[8], centred[3] / centred[8], centred[4] / centred[8], centred[5] / centred[8],
                centred[6] / centred[8], centred[7] / centred[8], focal, imageHeightPx / 2];
            var (solution, cost, settled) = LevenbergMarquardt(theta, pairs, cx);
            // a picture with no curve (a pinhole camera) fits better and better as f grows until it reaches the limit: that is a flat picture, a result, not a failure to converge
            settled |= solution[8] >= FlatFocalFraction * MaxFocalPx;
            if (settled && double.IsFinite(cost) && cost < bestCost && IsPlausible(solution, pairs, cx))
            {
                best = solution;
                bestCost = cost;
            }
        }

        if (best is null)
        {
            return Failure(HomographyErrorCode.NoConvergence);
        }

        // Stored form: the homography from the ideal picture to the pitch (the inverse), scaled to norm 1 with w positive at the clicked points.
        var pitchToPlane = LinearAlgebra.Invert3([best[0], best[1], best[2], best[3], best[4], best[5], best[6], best[7], 1]);
        if (pitchToPlane is null)
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        var norm = LinearAlgebra.FrobeniusNorm(pitchToPlane);
        if (!(norm > 0) || !double.IsFinite(norm))
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        for (var i = 0; i < 9; i++)
        {
            pitchToPlane[i] /= norm;
        }

        if (Homography.FromValues(pitchToPlane) is not { } planeToPitch || planeToPitch.Inverse() is not { } backToPlane)
        {
            return Failure(HomographyErrorCode.NearSingular);
        }

        var model = new CylinderModel(planeToPitch, backToPlane, best[8], best[9], cx);
        double sum = 0;
        foreach (var p in pairs)
        {
            if (model.PitchToImage(p.U, p.V) is not { } image)
            {
                return Failure(HomographyErrorCode.PointBehindCamera);
            }

            var d = double.Hypot(image.X - p.X, image.Y - p.Y);
            sum += d * d;
        }

        var rms = Math.Sqrt(sum / pairs.Count);
        return double.IsFinite(rms) ? new CylinderFit(model, null, rms) : Failure(HomographyErrorCode.NoConvergence);
    }

    /// <summary>Maps a picture point to the ideal flat picture (undoes the cylinder); null when it cannot be used.</summary>
    /// <param name="x">Picture x.</param>
    /// <param name="y">Picture y.</param>
    /// <returns>The point in the ideal picture, or null.</returns>
    public (double X, double Y)? ToPlane(double x, double y)
    {
        var angle = (x - CentreXPx) / FocalPx;
        if (!(Math.Abs(angle) < MaxAngle) || !double.IsFinite(y))
        {
            return null;
        }

        var px = FocalPx * Math.Tan(angle);
        var py = (y - CentreYPx) * Math.Sqrt((px * px) + (FocalPx * FocalPx)) / FocalPx;
        return double.IsFinite(px) && double.IsFinite(py) ? (px, py) : null;
    }

    /// <inheritdoc />
    public PitchPoint? ImageToPitch(double x, double y)
    {
        var angle = (x - CentreXPx) / FocalPx;
        if (!(Math.Abs(angle) < MaxAngle) || !double.IsFinite(y))
        {
            return null;
        }

        // the straightened picture: px = f tan(angle), py = (y - cy) / cos(angle) (as ToPlane, from the per-column table; outside the table the exact formula)
        double px, inverseCos;
        var column = (int)x;
        if (x >= 0 && column < _columnX.Length - 1)
        {
            var t = x - column;
            px = _columnX[column] + (t * (_columnX[column + 1] - _columnX[column]));
            inverseCos = _columnInvCos[column] + (t * (_columnInvCos[column + 1] - _columnInvCos[column]));
        }
        else
        {
            var (sin, cos) = Math.SinCos(angle);
            inverseCos = 1 / cos;
            px = FocalPx * sin * inverseCos;
        }

        var py = (y - CentreYPx) * inverseCos;
        var w = (_h6 * px) + (_h7 * py) + _h8;
        var terms = Math.Abs(_h6 * px) + Math.Abs(_h7 * py) + Math.Abs(_h8);
        if (!(w > 0) || w <= 1e-12 * terms)
        {
            return null;
        }

        var inverseW = 1 / w;
        var pitchX = ((_h0 * px) + (_h1 * py) + _h2) * inverseW;
        var pitchY = ((_h3 * px) + (_h4 * py) + _h5) * inverseW;
        return double.IsFinite(pitchX) && double.IsFinite(pitchY) ? new PitchPoint(pitchX, pitchY) : null;
    }

    /// <inheritdoc />
    public ImagePoint? PitchToImage(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !(_pitchToPlane.W(x, y) > 0) || _pitchToPlane.Apply(x, y) is not { } plane)
        {
            return null;
        }

        var u = CentreXPx + (FocalPx * Math.Atan(plane.X / FocalPx));
        var v = CentreYPx + (FocalPx * plane.Y / Math.Sqrt((plane.X * plane.X) + (FocalPx * FocalPx)));
        return double.IsFinite(u) && double.IsFinite(v) ? new ImagePoint(u, v) : null;
    }

    private static CylinderFit Failure(HomographyErrorCode code) => new(null, code, double.NaN);

    private static bool IsPlausible(double[] theta, IReadOnlyList<PointCorrespondence> pairs, double cx)
    {
        var focal = theta[8];
        if (!(focal >= MinFocalPx && focal <= MaxFocalPx) || !double.IsFinite(theta[9]) || Math.Abs(theta[9]) > 1e6)
        {
            return false;
        }

        foreach (var p in pairs)
        {
            if (Math.Abs((p.X - cx) / focal) >= MaxAngle)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Fills <paramref name="r"/> with the picture error (model minus clicked) of every pair, x then y; a point behind the camera, or a focal length out of range, gives a huge error.</summary>
    private static void Residuals(double[] t, IReadOnlyList<PointCorrespondence> pairs, double cx, double[] r)
    {
        var focal = t[8];
        var cy = t[9];
        for (var i = 0; i < pairs.Count; i++)
        {
            var p = pairs[i];
            var terms = Math.Abs(t[6] * p.U) + Math.Abs(t[7] * p.V) + 1;
            var w = (t[6] * p.U) + (t[7] * p.V) + 1;
            if (!(focal >= MinFocalPx) || !(focal <= MaxFocalPx) || !double.IsFinite(w) || !(w > 1e-9 * terms))
            {
                r[2 * i] = Penalty;
                r[(2 * i) + 1] = Penalty;
                continue;
            }

            var x = ((t[0] * p.U) + (t[1] * p.V) + t[2]) / w;
            var y = ((t[3] * p.U) + (t[4] * p.V) + t[5]) / w;
            var u = cx + (focal * Math.Atan(x / focal));
            var v = cy + (focal * y / Math.Sqrt((x * x) + (focal * focal)));
            r[2 * i] = double.IsFinite(u) ? u - p.X : Penalty;
            r[(2 * i) + 1] = double.IsFinite(v) ? v - p.Y : Penalty;
        }
    }

    private static double SumOfSquares(double[] r)
    {
        double sum = 0;
        foreach (var v in r)
        {
            sum += v * v;
        }

        return sum;
    }

    /// <summary>Levenberg–Marquardt on parameters scaled to about 1; numeric (central difference) Jacobian. <c>Settled</c> is false when the iteration cap was hit while the error was still falling.</summary>
    private static (double[] Theta, double Cost, bool Settled) LevenbergMarquardt(double[] start, IReadOnlyList<PointCorrespondence> pairs, double cx)
    {
        var n = ParameterTotal;
        var m = 2 * pairs.Count;
        var theta = (double[])start.Clone();
        var scale = theta.Select(v => Math.Max(Math.Abs(v), 1e-3)).ToArray();
        var r = new double[m];
        var rTrial = new double[m];
        var rPlus = new double[m];
        var rMinus = new double[m];
        var jacobian = new double[m, n];
        Residuals(theta, pairs, cx, r);
        var cost = SumOfSquares(r);
        var lambda = 1e-3;
        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            if (!double.IsFinite(cost))
            {
                return (theta, double.PositiveInfinity, false);
            }

            for (var j = 0; j < n; j++)
            {
                var step = 1e-6 * scale[j];
                var saved = theta[j];
                theta[j] = saved + step;
                Residuals(theta, pairs, cx, rPlus);
                theta[j] = saved - step;
                Residuals(theta, pairs, cx, rMinus);
                theta[j] = saved;
                for (var i = 0; i < m; i++)
                {
                    jacobian[i, j] = (rPlus[i] - rMinus[i]) / (2 * step) * scale[j]; // derivative with respect to the scaled parameter
                }
            }

            var a = new double[n, n];
            var g = new double[n];
            for (var i = 0; i < m; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    g[j] += jacobian[i, j] * r[i];
                    for (var k = j; k < n; k++)
                    {
                        a[j, k] += jacobian[i, j] * jacobian[i, k];
                    }
                }
            }

            for (var j = 0; j < n; j++)
            {
                for (var k = 0; k < j; k++)
                {
                    a[j, k] = a[k, j];
                }
            }

            var accepted = false;
            for (var attempt = 0; attempt < 25 && !accepted; attempt++)
            {
                var damped = (double[,])a.Clone();
                for (var j = 0; j < n; j++)
                {
                    damped[j, j] += lambda * Math.Max(a[j, j], 1e-12);
                }

                var delta = Solve(damped, g.Select(v => -v).ToArray());
                if (delta is null)
                {
                    lambda *= 10;
                    continue;
                }

                var trial = new double[n];
                for (var j = 0; j < n; j++)
                {
                    trial[j] = theta[j] + (delta[j] * scale[j]);
                }

                Residuals(trial, pairs, cx, rTrial);
                var trialCost = SumOfSquares(rTrial);
                if (double.IsFinite(trialCost) && trialCost < cost)
                {
                    var gain = cost - trialCost;
                    theta = trial;
                    (r, rTrial) = (rTrial, r);
                    cost = trialCost;
                    lambda = Math.Max(lambda / 3, 1e-12);
                    accepted = true;
                    if (gain <= 1e-13 * cost + 1e-18)
                    {
                        return (theta, cost, true);
                    }
                }
                else
                {
                    lambda *= 4;
                }
            }

            if (!accepted)
            {
                return (theta, cost, true); // no step lowers the error any more: a minimum, to the precision of the numbers
            }
        }

        return (theta, cost, false);
    }

    /// <summary>Solves A·x = b by Gaussian elimination with partial pivoting; null when A is singular.</summary>
    private static double[]? Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        var x = (double[])b.Clone();
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var row = col + 1; row < n; row++)
            {
                if (Math.Abs(a[row, col]) > Math.Abs(a[pivot, col]))
                {
                    pivot = row;
                }
            }

            if (!(Math.Abs(a[pivot, col]) > 1e-300) || !double.IsFinite(a[pivot, col]))
            {
                return null;
            }

            if (pivot != col)
            {
                for (var k = 0; k < n; k++)
                {
                    (a[col, k], a[pivot, k]) = (a[pivot, k], a[col, k]);
                }

                (x[col], x[pivot]) = (x[pivot], x[col]);
            }

            for (var row = col + 1; row < n; row++)
            {
                var factor = a[row, col] / a[col, col];
                for (var k = col; k < n; k++)
                {
                    a[row, k] -= factor * a[col, k];
                }

                x[row] -= factor * x[col];
            }
        }

        for (var row = n - 1; row >= 0; row--)
        {
            var sum = x[row];
            for (var k = row + 1; k < n; k++)
            {
                sum -= a[row, k] * x[k];
            }

            x[row] = sum / a[row, row];
            if (!double.IsFinite(x[row]))
            {
                return null;
            }
        }

        return x;
    }
}
