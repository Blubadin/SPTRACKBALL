using Sptb.Domain;

namespace Sptb.Desktop.MatchSetup;

/// <summary>
/// Pure helper for sampling a 5×5 average RGB colour from a top-down BGRA32 video frame buffer (T07).
/// Pixels outside the frame return null; near edges the 5×5 window is clamped to the valid frame bounds.
/// </summary>
public static class FrameEyedropper
{
    private const int Radius = 2; // 5x5 window: [x - 2 .. x + 2]

    /// <summary>Samples the 5×5 average RGB around source pixel (<paramref name="sourceX"/>, <paramref name="sourceY"/>).</summary>
    public static Rgb? SampleAverage5x5(ReadOnlySpan<byte> bgraPixels, int width, int height, int stride, double sourceX, double sourceY)
    {
        if (!double.IsFinite(sourceX) || !double.IsFinite(sourceY) || sourceX < 0 || sourceY < 0)
        {
            return null;
        }

        return SampleAverage5x5(bgraPixels, width, height, stride, (int)Math.Floor(sourceX), (int)Math.Floor(sourceY));
    }

    /// <summary>Samples the 5×5 average RGB around integer pixel (<paramref name="centerX"/>, <paramref name="centerY"/>).</summary>
    public static Rgb? SampleAverage5x5(ReadOnlySpan<byte> bgraPixels, int width, int height, int stride, int centerX, int centerY)
    {
        if (width <= 0 || height <= 0 || stride < width * 4)
        {
            return null;
        }

        if (centerX < 0 || centerX >= width || centerY < 0 || centerY >= height)
        {
            return null;
        }

        var minX = Math.Max(0, centerX - Radius);
        var maxX = Math.Min(width - 1, centerX + Radius);
        var minY = Math.Max(0, centerY - Radius);
        var maxY = Math.Min(height - 1, centerY + Radius);

        var requiredBytes = (maxY * stride) + ((maxX + 1) * 4);
        if (bgraPixels.Length < requiredBytes)
        {
            return null;
        }

        long sumR = 0;
        long sumG = 0;
        long sumB = 0;
        var count = 0;

        for (var y = minY; y <= maxY; y++)
        {
            var rowOffset = y * stride;
            for (var x = minX; x <= maxX; x++)
            {
                var i = rowOffset + (x * 4);
                sumB += bgraPixels[i];
                sumG += bgraPixels[i + 1];
                sumR += bgraPixels[i + 2];
                count++;
            }
        }

        if (count == 0)
        {
            return null;
        }

        return new Rgb(
            (byte)Math.Round((double)sumR / count),
            (byte)Math.Round((double)sumG / count),
            (byte)Math.Round((double)sumB / count));
    }
}
