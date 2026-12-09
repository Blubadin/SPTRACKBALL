namespace Sptb.Analytics.Calibration;

/// <summary>The few matrix routines the homography needs, in plain .NET (no library): a cyclic Jacobi eigen solver for symmetric matrices and 3×3 helpers.</summary>
internal static class LinearAlgebra
{
    private const int MaxSweeps = 100;

    /// <summary>
    /// Eigenvalues and eigenvectors of the symmetric <paramref name="n"/> × <paramref name="n"/> matrix <paramref name="matrix"/> (cyclic Jacobi). The result is sorted by eigenvalue,
    /// smallest first; <c>Vectors[k]</c> is the unit eigenvector of <c>Values[k]</c>. <c>Converged</c> is false when the sweep cap was hit first (or the input holds NaN): the answer must not be trusted then.
    /// </summary>
    public static (double[] Values, double[][] Vectors, bool Converged) SymmetricEigen(double[,] matrix, int n)
    {
        var a = (double[,])matrix.Clone();
        var v = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            v[i, i] = 1;
        }

        var converged = false;
        for (var sweep = 0; sweep <= MaxSweeps; sweep++)
        {
            double off = 0;
            double diagonal = 0;
            for (var p = 0; p < n; p++)
            {
                diagonal += a[p, p] * a[p, p];
                for (var q = p + 1; q < n; q++)
                {
                    off += a[p, q] * a[p, q];
                }
            }

            if (off <= 1e-30 * (diagonal + off) || off == 0)
            {
                converged = true;
                break;
            }

            if (sweep == MaxSweeps)
            {
                break; // the last sweep was checked above and has not settled
            }

            for (var p = 0; p < n - 1; p++)
            {
                for (var q = p + 1; q < n; q++)
                {
                    var apq = a[p, q];
                    if (apq == 0)
                    {
                        continue;
                    }

                    var theta = (a[q, q] - a[p, p]) / (2 * apq);
                    var t = (theta >= 0 ? 1.0 : -1.0) / (Math.Abs(theta) + Math.Sqrt((theta * theta) + 1));
                    var c = 1 / Math.Sqrt((t * t) + 1);
                    var s = t * c;
                    a[p, p] -= t * apq;
                    a[q, q] += t * apq;
                    a[p, q] = 0;
                    a[q, p] = 0;
                    for (var r = 0; r < n; r++)
                    {
                        if (r != p && r != q)
                        {
                            var arp = a[r, p];
                            var arq = a[r, q];
                            a[r, p] = (c * arp) - (s * arq);
                            a[p, r] = a[r, p];
                            a[r, q] = (s * arp) + (c * arq);
                            a[q, r] = a[r, q];
                        }

                        var vrp = v[r, p];
                        var vrq = v[r, q];
                        v[r, p] = (c * vrp) - (s * vrq);
                        v[r, q] = (s * vrp) + (c * vrq);
                    }
                }
            }
        }

        var order = Enumerable.Range(0, n).OrderBy(i => a[i, i]).ToArray();
        var values = order.Select(i => a[i, i]).ToArray();
        var vectors = order.Select(i => Enumerable.Range(0, n).Select(r => v[r, i]).ToArray()).ToArray();
        return (values, vectors, converged);
    }

    /// <summary>Row-major 3×3 product <paramref name="a"/> · <paramref name="b"/>.</summary>
    public static double[] Multiply3(double[] a, double[] b)
    {
        var r = new double[9];
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                double sum = 0;
                for (var k = 0; k < 3; k++)
                {
                    sum += a[(row * 3) + k] * b[(k * 3) + col];
                }

                r[(row * 3) + col] = sum;
            }
        }

        return r;
    }

    /// <summary>Determinant of a row-major 3×3 matrix.</summary>
    public static double Determinant3(double[] m) =>
        (m[0] * ((m[4] * m[8]) - (m[5] * m[7]))) - (m[1] * ((m[3] * m[8]) - (m[5] * m[6]))) + (m[2] * ((m[3] * m[7]) - (m[4] * m[6])));

    /// <summary>Inverse of a row-major 3×3 matrix (adjugate over determinant); null when the determinant is zero or the result is not finite.</summary>
    public static double[]? Invert3(double[] m)
    {
        var det = Determinant3(m);
        if (det == 0 || !double.IsFinite(det))
        {
            return null;
        }

        var inverse = new[]
        {
            (m[4] * m[8]) - (m[5] * m[7]), (m[2] * m[7]) - (m[1] * m[8]), (m[1] * m[5]) - (m[2] * m[4]),
            (m[5] * m[6]) - (m[3] * m[8]), (m[0] * m[8]) - (m[2] * m[6]), (m[2] * m[3]) - (m[0] * m[5]),
            (m[3] * m[7]) - (m[4] * m[6]), (m[1] * m[6]) - (m[0] * m[7]), (m[0] * m[4]) - (m[1] * m[3]),
        };
        for (var i = 0; i < 9; i++)
        {
            inverse[i] /= det;
            if (!double.IsFinite(inverse[i]))
            {
                return null;
            }
        }

        return inverse;
    }

    /// <summary>Square root of the ratio of the largest to the smallest eigenvalue of MᵀM, i.e. the condition number of the 3×3 matrix (infinite when it is singular).</summary>
    public static double Condition3(double[] m)
    {
        var gram = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                double sum = 0;
                for (var k = 0; k < 3; k++)
                {
                    sum += m[(k * 3) + i] * m[(k * 3) + j];
                }

                gram[i, j] = sum;
            }
        }

        var (values, _, _) = SymmetricEigen(gram, 3);
        var smallest = values[0];
        var largest = values[2];
        if (!(smallest > 0) || !double.IsFinite(largest) || largest <= 0)
        {
            return double.PositiveInfinity;
        }

        return Math.Sqrt(largest / smallest);
    }

    /// <summary>Frobenius norm of a matrix given as a flat array.</summary>
    public static double FrobeniusNorm(IReadOnlyList<double> m)
    {
        double sum = 0;
        for (var i = 0; i < m.Count; i++)
        {
            sum += m[i] * m[i];
        }

        return Math.Sqrt(sum);
    }
}
