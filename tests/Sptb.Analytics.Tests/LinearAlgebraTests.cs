using Sptb.Analytics.Calibration;
using Xunit;

namespace Sptb.Analytics.Tests;

/// <summary>The small Jacobi solver says when it did not converge, and the homography then refuses instead of trusting a half-solved answer.</summary>
public sealed class LinearAlgebraTests
{
    [Fact]
    public void A_symmetric_matrix_converges_and_the_eigenvectors_are_sorted()
    {
        var m = new double[3, 3] { { 2, 1, 0 }, { 1, 2, 0 }, { 0, 0, 5 } };
        var (values, vectors, converged) = LinearAlgebra.SymmetricEigen(m, 3);
        Assert.True(converged);
        Assert.Equal([1.0, 3.0, 5.0], values.Select(v => Math.Round(v, 9)).ToArray());
        Assert.Equal(3, vectors.Length);
    }

    [Fact]
    public void A_matrix_the_sweeps_cannot_settle_is_reported_as_not_converged()
    {
        var m = new double[3, 3] { { 1, double.NaN, 0 }, { double.NaN, 2, 0 }, { 0, 0, 3 } };
        var (_, _, converged) = LinearAlgebra.SymmetricEigen(m, 3);
        Assert.False(converged);
    }
}
