namespace Sptb.Desktop.Video;

/// <summary>
/// A 40-bit frame-number barcode at the top of each test frame: <see cref="Bits"/> cells in one row (most significant bit first), white = 1, black = 0, framed by a start and
/// an end cell of mid grey so a blank picture never decodes. Used by <see cref="FakeVideoPlayer"/> and by tests that check which frame is really on screen.
/// </summary>
public static class FrameBarcode
{
    /// <summary>Number of data bits.</summary>
    public const int Bits = 40;

    private const byte Grey = 128;

    /// <summary>Paints the barcode of <paramref name="frame"/> into a top-down BGRA32 picture.</summary>
    public static void Paint(Span<byte> bgra, int width, int height, int stride, long frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        var layout = Layout(width, height);
        for (var cell = 0; cell < Bits + 2; cell++)
        {
            byte value = cell == 0 || cell == Bits + 1
                ? Grey
                : ((frame >> (Bits - cell)) & 1) == 1 ? (byte)255 : (byte)0;
            var x0 = layout.Left + (cell * layout.CellWidth);
            Fill(bgra, stride, x0, layout.Top, layout.CellWidth, layout.CellHeight, value, value, value);
        }
    }

    /// <summary>Reads the frame number back, or null when the picture has no barcode.</summary>
    public static long? Decode(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        var layout = Layout(width, height);
        var y = layout.Top + (layout.CellHeight / 2);
        long frame = 0;
        for (var cell = 0; cell < Bits + 2; cell++)
        {
            var x = layout.Left + (cell * layout.CellWidth) + (layout.CellWidth / 2);
            var offset = (y * stride) + (x * 4);
            if (offset + 2 >= bgra.Length)
            {
                return null;
            }

            int level = (bgra[offset] + bgra[offset + 1] + bgra[offset + 2]) / 3;
            if (cell == 0 || cell == Bits + 1)
            {
                if (level is < 96 or > 160)
                {
                    return null;
                }

                continue;
            }

            if (level is >= 64 and <= 192)
            {
                return null;
            }

            frame = (frame << 1) | (level > 192 ? 1L : 0L);
        }

        return frame;
    }

    /// <summary>Gets the rectangle (in pixels) the barcode occupies, for renderers that must keep clear of it.</summary>
    public static (int Left, int Top, int Width, int Height) Bounds(int width, int height)
    {
        var layout = Layout(width, height);
        return (layout.Left, layout.Top, layout.CellWidth * (Bits + 2), layout.CellHeight);
    }

    internal static void Fill(Span<byte> bgra, int stride, int x0, int y0, int w, int h, byte b, byte g, byte r)
    {
        for (var y = y0; y < y0 + h; y++)
        {
            var row = bgra.Slice(y * stride, stride);
            for (var x = x0; x < x0 + w; x++)
            {
                var i = x * 4;
                row[i] = b;
                row[i + 1] = g;
                row[i + 2] = r;
                row[i + 3] = 255;
            }
        }
    }

    private static (int Left, int Top, int CellWidth, int CellHeight) Layout(int width, int height)
    {
        var margin = Math.Max(2, width / 64);
        var cellWidth = Math.Max(1, (width - (2 * margin)) / (Bits + 2));
        var cellHeight = Math.Max(4, height / 24);
        return (margin, margin, cellWidth, cellHeight);
    }
}
