using System.Globalization;
using System.Numerics;

namespace Sptb.Media.Indexing;

/// <summary>Frame timing measured from PTS alone.</summary>
/// <param name="IsConstant">Every PTS step equals <paramref name="MedianStep"/> within one tick (IVideoPlayer v1.1, cv-io-v1 §3).</param>
/// <param name="MedianStep">Lower median of the PTS steps in ticks; 0 with fewer than two frames.</param>
/// <param name="MinStep">Smallest step; 0 with fewer than two frames.</param>
/// <param name="MaxStep">Largest step; 0 with fewer than two frames.</param>
/// <param name="RateNumerator">Frame rate from the median step (reduced); 0 when unknown.</param>
/// <param name="RateDenominator">Frame rate denominator; 1 when unknown.</param>
/// <param name="Detail">How the result was reached.</param>
internal readonly record struct FrameTimingFacts(bool IsConstant, long MedianStep, long MinStep, long MaxStep, int RateNumerator, int RateDenominator, string Detail);

/// <summary>
/// Decides constant or variable frame timing from the presentation timestamps alone; the declared container rate
/// is not an input. Pure and exact (BigInteger). Adapted from SportScout v2 (read-only)
/// src/SportScout.Media/FrameTimingClassifier.cs; the rule here is the SPTRACKBALL contract rule
/// (every step within one tick of the median step) instead of the v2 equal-steps / rounded-line rules.
/// </summary>
internal static class FrameTiming
{
    public static FrameTimingFacts Classify(ReadOnlySpan<long> pts, int timeBaseNum, int timeBaseDen)
    {
        if (timeBaseNum <= 0 || timeBaseDen <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeBaseNum), "The time base must be positive.");
        }

        if (pts.Length < 2)
        {
            return new FrameTimingFacts(false, 0, 0, 0, 0, 1, "fewer than two frames: no frame interval to measure");
        }

        var steps = new BigInteger[pts.Length - 1];
        for (var i = 1; i < pts.Length; i++)
        {
            steps[i - 1] = (BigInteger)pts[i] - pts[i - 1];
            if (steps[i - 1] <= 0)
            {
                throw new ArgumentException("PTS must strictly increase.", nameof(pts));
            }
        }

        Array.Sort(steps);
        var median = steps[(steps.Length - 1) / 2];
        var min = steps[0];
        var max = steps[^1];
        var constant = max - median <= 1 && median - min <= 1;

        // fps = 1 / (median x num / den) = den / (median x num)
        BigInteger rateNum = timeBaseDen;
        var rateDen = median * timeBaseNum;
        var gcd = BigInteger.GreatestCommonDivisor(rateNum, rateDen);
        rateNum /= gcd;
        rateDen /= gcd;
        int outNum = 0, outDen = 1;
        if (rateNum <= int.MaxValue && rateDen <= int.MaxValue)
        {
            outNum = (int)rateNum;
            outDen = (int)rateDen;
        }

        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"{(constant ? "constant" : "variable")}: PTS steps {min}-{max} ticks, median {median} ticks");
        return new FrameTimingFacts(constant, checked((long)median), checked((long)min), checked((long)max), outNum, outDen, detail);
    }
}
