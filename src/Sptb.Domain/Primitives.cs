using System.Globalization;

namespace Sptb.Domain;

/// <summary>SHA-256 of the whole video file, 64 lower-case hex characters (domain-v1 §2, MASTER §3 invariant 2).</summary>
public readonly record struct VideoId
{
    private readonly string? _hex;

    private VideoId(string hex) => _hex = hex;

    /// <summary>The 64 lower-case hex characters.</summary>
    public string Hex => _hex ?? throw new InvalidOperationException("Default VideoId has no value.");

    /// <summary>Parses 64 lower-case hex characters; anything else (upper case, other length) is refused.</summary>
    public static VideoId Parse(string hex)
    {
        if (!TryParse(hex, out var id)) throw new FormatException("A VideoId is 64 lower-case hex characters (SHA-256 of the file).");
        return id;
    }

    /// <summary>Tries to parse 64 lower-case hex characters.</summary>
    public static bool TryParse(string? hex, out VideoId id)
    {
        id = default;
        if (!IsSha256Hex(hex)) return false;
        id = new VideoId(hex!);
        return true;
    }

    /// <summary>True for exactly 64 characters in [0-9a-f].</summary>
    public static bool IsSha256Hex(string? hex)
    {
        if (hex is null || hex.Length != 64) return false;
        foreach (var c in hex)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))) return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _hex ?? string.Empty;
}

/// <summary>Inclusive frame span (domain-v1 §2). An instant has <see cref="Start"/> = <see cref="End"/>.</summary>
public readonly record struct FrameSpan
{
    /// <summary>Creates a span; <paramref name="end"/> must not be before <paramref name="start"/> and frames are never negative.</summary>
    public FrameSpan(long start, long end)
    {
        if (start < 0) throw new ArgumentOutOfRangeException(nameof(start), "Frame indexes start at 0.");
        if (end < start) throw new ArgumentOutOfRangeException(nameof(end), "The end frame must not be before the start frame.");
        Start = start;
        End = end;
    }

    /// <summary>First frame (inclusive).</summary>
    public long Start { get; }

    /// <summary>Last frame (inclusive).</summary>
    public long End { get; }

    /// <summary>True when <paramref name="frame"/> is inside the span.</summary>
    public bool Contains(long frame) => frame >= Start && frame <= End;

    /// <summary>A one-frame span.</summary>
    public static FrameSpan Instant(long frame) => new(frame, frame);

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"[{Start}..{End}]");
}

/// <summary>A span whose ends may each be unknown (domain-v1 Period.Span).</summary>
/// <param name="Start">First frame.</param>
/// <param name="End">Last frame.</param>
public readonly record struct KnownFrameSpan(Known<long> Start, Known<long> End);

/// <summary>Metres on the pitch model (domain-v1 §3). Values outside 0..L / 0..W are real data and are kept.</summary>
/// <param name="X">From the G1 goal line (0) to the G2 goal line (L).</param>
/// <param name="Y">From touchline T1 (0) to the other touchline (W).</param>
public readonly record struct PitchPoint(double X, double Y);

/// <summary>Pixels of the original (display, un-rotated) picture; origin top-left.</summary>
/// <param name="X">Pixels from the left edge.</param>
/// <param name="Y">Pixels from the top edge.</param>
public readonly record struct ImagePoint(double X, double Y);

/// <summary>An axis-aligned box in image pixels.</summary>
/// <param name="X1">Left.</param>
/// <param name="Y1">Top.</param>
/// <param name="X2">Right.</param>
/// <param name="Y2">Bottom.</param>
public readonly record struct ImageBox(double X1, double Y1, double X2, double Y2)
{
    /// <summary>Area in square pixels (0 for a degenerate box).</summary>
    public double Area => Math.Max(0, X2 - X1) * Math.Max(0, Y2 - Y1);

    /// <summary>Intersection over union with <paramref name="other"/> (0 when both are empty).</summary>
    public double IoU(ImageBox other)
    {
        var w = Math.Min(X2, other.X2) - Math.Max(X1, other.X1);
        var h = Math.Min(Y2, other.Y2) - Math.Max(Y1, other.Y1);
        if (w <= 0 || h <= 0) return 0;
        var inter = w * h;
        var union = Area + other.Area - inter;
        return union <= 0 ? 0 : inter / union;
    }
}

/// <summary>8-bit RGB colour.</summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Packed as 0xRRGGBB.</summary>
    public int ToPacked() => (R << 16) | (G << 8) | B;

    /// <summary>From 0xRRGGBB.</summary>
    public static Rgb FromPacked(int packed) => new((byte)((packed >> 16) & 0xFF), (byte)((packed >> 8) & 0xFF), (byte)(packed & 0xFF));
}

/// <summary>CIELAB colour.</summary>
/// <param name="L">Lightness.</param>
/// <param name="A">a*.</param>
/// <param name="B">b*.</param>
public readonly record struct LabColour(double L, double A, double B);
