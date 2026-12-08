using System.Globalization;
using Sptb.Domain;

namespace Sptb.Desktop.MatchSetup;

/// <summary>
/// Colour space conversions, hex parsing/formatting, and BGRA32 surface rendering for the custom WPF colour picker (T07, no external packages).
/// </summary>
public static class ColorMath
{
    /// <summary>Converts 8-bit RGB to HSV (<c>H</c> in [0, 360), <c>S</c> in [0, 1], <c>V</c> in [0, 1]).</summary>
    public static (double H, double S, double V) RgbToHsv(Rgb rgb)
    {
        var r = rgb.R / 255.0;
        var g = rgb.G / 255.0;
        var b = rgb.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double h = 0;
        if (delta > 1e-9)
        {
            if (max == r)
            {
                h = 60.0 * (((g - b) / delta) % 6.0);
            }
            else if (max == g)
            {
                h = 60.0 * (((b - r) / delta) + 2.0);
            }
            else
            {
                h = 60.0 * (((r - g) / delta) + 4.0);
            }

            if (h < 0)
            {
                h += 360.0;
            }
        }

        var s = max <= 1e-9 ? 0.0 : delta / max;
        return (h, s, max);
    }

    /// <summary>Converts HSV (<c>H</c> degrees, <c>S</c> in [0, 1], <c>V</c> in [0, 1]) to 8-bit RGB.</summary>
    public static Rgb HsvToRgb(double h, double s, double v)
    {
        var hue = ((h % 360.0) + 360.0) % 360.0;
        var sat = Math.Clamp(s, 0.0, 1.0);
        var val = Math.Clamp(v, 0.0, 1.0);

        var c = val * sat;
        var x = c * (1.0 - Math.Abs(((hue / 60.0) % 2.0) - 1.0));
        var m = val - c;

        var (r1, g1, b1) = hue switch
        {
            < 60.0 => (c, x, 0.0),
            < 120.0 => (x, c, 0.0),
            < 180.0 => (0.0, c, x),
            < 240.0 => (0.0, x, c),
            < 300.0 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        return new Rgb(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }

    /// <summary>Formats <paramref name="rgb"/> as <c>#RRGGBB</c> uppercase.</summary>
    public static string FormatHex(Rgb rgb) =>
        string.Create(CultureInfo.InvariantCulture, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}");

    /// <summary>Parses <c>#RRGGBB</c> or <c>RRGGBB</c> (case-insensitive).</summary>
    public static bool TryParseHex(string? text, out Rgb rgb)
    {
        rgb = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith('#'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length != 6 || !int.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed))
        {
            return false;
        }

        rgb = Rgb.FromPacked(packed);
        return true;
    }

    /// <summary>Renders a top-down BGRA32 vertical hue spectrum (0° at top to 360° at bottom).</summary>
    public static byte[] RenderHueBarBgra(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        var stride = width * 4;
        var buffer = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var hue = height == 1 ? 0.0 : 360.0 * y / (height - 1);
            var rgb = HsvToRgb(hue, 1.0, 1.0);
            for (var x = 0; x < width; x++)
            {
                var i = (y * stride) + (x * 4);
                buffer[i] = rgb.B;
                buffer[i + 1] = rgb.G;
                buffer[i + 2] = rgb.R;
                buffer[i + 3] = 255;
            }
        }

        return buffer;
    }

    /// <summary>Renders a top-down BGRA32 saturation-value plane for <paramref name="hue"/> (left→right S=0..1, top→bottom V=1..0).</summary>
    public static byte[] RenderSvSquareBgra(double hue, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        var stride = width * 4;
        var buffer = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var val = height == 1 ? 1.0 : 1.0 - ((double)y / (height - 1));
            for (var x = 0; x < width; x++)
            {
                var sat = width == 1 ? 0.0 : (double)x / (width - 1);
                var rgb = HsvToRgb(hue, sat, val);
                var i = (y * stride) + (x * 4);
                buffer[i] = rgb.B;
                buffer[i + 1] = rgb.G;
                buffer[i + 2] = rgb.R;
                buffer[i + 3] = 255;
            }
        }

        return buffer;
    }
}
