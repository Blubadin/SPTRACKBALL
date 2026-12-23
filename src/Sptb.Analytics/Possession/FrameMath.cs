namespace Sptb.Analytics.Possession;

/// <summary>Integer conversions from time to frames, always rounded up.</summary>
internal static class FrameMath
{
    internal static long FromMilliseconds(int milliseconds, int num, int den) => CeilingDivide((long)milliseconds * num, 1000L * den);

    internal static long FromSeconds(int seconds, int num, int den) => CeilingDivide((long)seconds * num, den);

    private static long CeilingDivide(long value, long by) => (value / by) + (value % by == 0 ? 0 : 1);
}
