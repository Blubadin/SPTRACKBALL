using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SpTrackBall.Spikes.T04.Common;

/// <summary>
/// Decodes the 16-bit binary frame barcode drawn at top-left (704x80 in 1920x1080 space).
/// Layout:
/// - Solid black strip at (0,0,704,80)
/// - Left white anchor at (8,16,16,48) -> center (16,40)
/// - Right white anchor at (676,16,16,48) -> center (684,40)
/// - 16 bits b=0..15 (LSB at left, MSB at right) at x=32+b*40, y=16, w=32, h=48 -> center (48+b*40, 40)
/// </summary>
public static class BarcodeDecoder
{
    public const int ReferenceWidth = 1920;
    public const int ReferenceHeight = 1080;

    public static bool TryDecodeFromBitmapSource(BitmapSource source, out int decodedFrame)
    {
        decodedFrame = -1;
        if (source.PixelWidth <= 0 || source.PixelHeight <= 0)
        {
            return false;
        }

        BitmapSource bgraSource = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        int w = bgraSource.PixelWidth;
        int h = bgraSource.PixelHeight;
        int stride = w * 4;
        byte[] buffer = new byte[stride * h];
        bgraSource.CopyPixels(buffer, stride, 0);
        return TryDecodeFromBgra(buffer, stride, w, h, out decodedFrame);
    }

    public static (bool ok, int decoded, double leftAnchor, double rightAnchor, double blackTop) DebugDecodeBgra(
        ReadOnlySpan<byte> bgra, int stride, int width, int height)
    {
        if (width < 320 || height < 180 || bgra.Length < stride * height)
        {
            return (false, -1, -1, -1, -1);
        }
        double scale = Math.Min(width / (double)ReferenceWidth, height / (double)ReferenceHeight);
        double offX = (width - ReferenceWidth * scale) / 2.0;
        double offY = (height - ReferenceHeight * scale) / 2.0;

        double leftAnchor = SampleLumaBlock(bgra, stride, width, height, offX + 16 * scale, offY + 40 * scale);
        double rightAnchor = SampleLumaBlock(bgra, stride, width, height, offX + 684 * scale, offY + 40 * scale);
        double blackTop = SampleLumaBlock(bgra, stride, width, height, offX + 320 * scale, offY + 6 * scale);
        bool ok = TryDecodeFromBgra(bgra, stride, width, height, out int val);
        return (ok, val, leftAnchor, rightAnchor, blackTop);
    }

    public static bool TryDecodeFromBgra(ReadOnlySpan<byte> bgra, int stride, int width, int height, out int decodedFrame)
    {
        decodedFrame = -1;
        if (width < 320 || height < 180 || bgra.Length < stride * height)
        {
            return false;
        }

        double scale = Math.Min(width / (double)ReferenceWidth, height / (double)ReferenceHeight);
        double offX = (width - ReferenceWidth * scale) / 2.0;
        double offY = (height - ReferenceHeight * scale) / 2.0;

        double leftAnchor = SampleLumaBlock(bgra, stride, width, height, offX + 16 * scale, offY + 40 * scale);
        double rightAnchor = SampleLumaBlock(bgra, stride, width, height, offX + 684 * scale, offY + 40 * scale);
        double blackTop = SampleLumaBlock(bgra, stride, width, height, offX + 320 * scale, offY + 6 * scale);

        if (leftAnchor < 140.0 || rightAnchor < 140.0 || blackTop > 90.0)
        {
            return false;
        }

        int value = 0;
        for (int b = 0; b < 16; b++)
        {
            double cx = offX + (32 + b * 40 + 16) * scale;
            double cy = offY + 40 * scale;
            double luma = SampleLumaBlock(bgra, stride, width, height, cx, cy);
            if (luma > 128.0)
            {
                value |= 1 << b;
            }
        }

        decodedFrame = value;
        return true;
    }

    private static double SampleLumaBlock(ReadOnlySpan<byte> bgra, int stride, int width, int height, double cx, double cy)
    {
        int x0 = Math.Clamp((int)Math.Round(cx) - 1, 0, width - 1);
        int x1 = Math.Clamp((int)Math.Round(cx) + 1, 0, width - 1);
        int y0 = Math.Clamp((int)Math.Round(cy) - 1, 0, height - 1);
        int y1 = Math.Clamp((int)Math.Round(cy) + 1, 0, height - 1);

        double sum = 0;
        int count = 0;
        for (int y = y0; y <= y1; y++)
        {
            int row = y * stride;
            for (int x = x0; x <= x1; x++)
            {
                int off = row + x * 4;
                byte b = bgra[off];
                byte g = bgra[off + 1];
                byte r = bgra[off + 2];
                sum += 0.299 * r + 0.587 * g + 0.114 * b;
                count++;
            }
        }

        return count == 0 ? 0.0 : sum / count;
    }
}
