namespace Sptb.Desktop.Video;

/// <summary>
/// Draws the synthetic frames of <see cref="FakeVideoPlayer"/>: a pitch-green background, the frame-number barcode (machine-readable), the number in large seven-segment
/// digits (human-readable), two light marker boxes at fixed places (the overlay check draws its team-coloured frames around them) and a dot that moves with the frame number.
/// </summary>
public static class FakeFrameRenderer
{
    /// <summary>Gets the marker box of team A as fractions of the frame: (left, top, right, bottom).</summary>
    public static (double Left, double Top, double Right, double Bottom) MarkerA { get; } = (0.18, 0.42, 0.30, 0.78);

    /// <summary>Gets the marker box of team B as fractions of the frame: (left, top, right, bottom).</summary>
    public static (double Left, double Top, double Right, double Bottom) MarkerB { get; } = (0.70, 0.38, 0.82, 0.74);

    // Segments a..g of each digit, bit 0 = a (top), then b (top right), c (bottom right), d (bottom), e (bottom left), f (top left), g (middle).
    private static readonly int[] Segments = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];

    /// <summary>Gets the marker rectangle in source pixels for a frame of the given size.</summary>
    public static (int X, int Y, int Width, int Height) MarkerPixels((double Left, double Top, double Right, double Bottom) marker, int width, int height)
    {
        var x0 = (int)Math.Round(marker.Left * width);
        var y0 = (int)Math.Round(marker.Top * height);
        var x1 = (int)Math.Round(marker.Right * width);
        var y1 = (int)Math.Round(marker.Bottom * height);
        return (x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Renders frame <paramref name="frame"/> into a top-down BGRA32 picture.</summary>
    public static void Render(Span<byte> bgra, int width, int height, int stride, long frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        for (var y = 0; y < height; y++)
        {
            // Mown-grass stripes, so a player sees the picture move only by the digits and the dot.
            var stripe = (y * 8 / Math.Max(1, height)) % 2 == 0;
            FrameBarcode.Fill(bgra, stride, 0, y, width, 1, stripe ? (byte)40 : (byte)34, stripe ? (byte)92 : (byte)80, stripe ? (byte)38 : (byte)32);
        }

        foreach (var marker in new[] { MarkerA, MarkerB })
        {
            var (x, y, w, h) = MarkerPixels(marker, width, height);
            FrameBarcode.Fill(bgra, stride, x, y, w, h, 225, 225, 225);
        }

        DrawNumber(bgra, width, height, stride, frame);

        // A dot that runs along the bottom once every 250 frames (10 s at 25 fps).
        var dot = Math.Max(4, height / 40);
        var travel = Math.Max(1, width - dot - 8);
        var dx = 4 + (int)(frame % 250 * travel / 250);
        FrameBarcode.Fill(bgra, stride, dx, height - dot - 6, dot, dot, 60, 200, 250);

        FrameBarcode.Paint(bgra, width, height, stride, frame);
    }

    private static void DrawNumber(Span<byte> bgra, int width, int height, int stride, long frame)
    {
        var text = frame.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var digitHeight = Math.Max(10, height / 5);
        var digitWidth = digitHeight / 2;
        var thickness = Math.Max(2, digitHeight / 9);
        var gap = Math.Max(2, digitWidth / 3);
        var total = (text.Length * digitWidth) + ((text.Length - 1) * gap);
        var x = Math.Max(0, (width - total) / 2);
        var y = (height - digitHeight) / 2;
        foreach (var ch in text)
        {
            var bits = Segments[ch - '0'];
            var half = digitHeight / 2;
            ReadOnlySpan<(int X, int Y, int W, int H)> parts =
            [
                (x, y, digitWidth, thickness),
                (x + digitWidth - thickness, y, thickness, half),
                (x + digitWidth - thickness, y + half, thickness, digitHeight - half),
                (x, y + digitHeight - thickness, digitWidth, thickness),
                (x, y + half, thickness, digitHeight - half),
                (x, y, thickness, half),
                (x, y + half - (thickness / 2), digitWidth, thickness),
            ];
            for (var bit = 0; bit < parts.Length; bit++)
            {
                var p = parts[bit];
                if ((bits & (1 << bit)) != 0 && p.X + p.W <= width && p.Y + p.H <= height)
                {
                    FrameBarcode.Fill(bgra, stride, p.X, p.Y, p.W, p.H, 245, 245, 245);
                }
            }

            x += digitWidth + gap;
        }
    }
}
