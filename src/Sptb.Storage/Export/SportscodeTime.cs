using System.Globalization;

namespace Sptb.Storage.Export;

/// <summary>Time text of the Sportscode file.</summary>
internal static class SportscodeTime
{
    /// <summary>Seconds of a frame boundary as exact decimal text with 6 digits, worked out with whole numbers (the rate is a fraction, never a rounded double). Rounds to the nearest micro-second, half up.</summary>
    /// <param name="frame">The frame boundary (0 = start of the video).</param>
    /// <param name="rateNum">Frame rate numerator.</param>
    /// <param name="rateDen">Frame rate denominator.</param>
    /// <returns>For example <c>7.040000</c>.</returns>
    public static string SecondsText(long frame, int rateNum, int rateDen)
    {
        Int128 numerator = (Int128)frame * rateDen * 1_000_000;
        var micro = ((numerator * 2) + rateNum) / ((Int128)rateNum * 2);
        var whole = (long)(micro / 1_000_000);
        var fraction = (long)(micro % 1_000_000);
        return whole.ToString(CultureInfo.InvariantCulture) + "." + fraction.ToString("D6", CultureInfo.InvariantCulture);
    }
}
