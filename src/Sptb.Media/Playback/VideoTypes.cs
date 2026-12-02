namespace Sptb.Media.Playback;

/// <summary>Facts about an opened video file. All values come from the file; nothing is guessed.</summary>
/// <param name="VideoId">Lower-case hex SHA-256 of the file bytes (MASTER §3 invariant 2).</param>
/// <param name="Width">Coded picture width in pixels.</param>
/// <param name="Height">Coded picture height in pixels.</param>
/// <param name="FrameCount">Number of entries in the frame index (decoded frames).</param>
/// <param name="FrameRateNumerator">Average frame rate numerator from the stream.</param>
/// <param name="FrameRateDenominator">Average frame rate denominator from the stream.</param>
/// <param name="IsConstantFrameRate">True when every PTS step in the index is identical.</param>
/// <param name="Duration">Duration of the primary video stream.</param>
public sealed record VideoInfo(
    string VideoId,
    int Width,
    int Height,
    long FrameCount,
    int FrameRateNumerator,
    int FrameRateDenominator,
    bool IsConstantFrameRate,
    TimeSpan Duration);

/// <summary>
/// One displayed frame as a top-down BGRA32 buffer. The buffer is owned by the player and is only
/// valid until the handler returns; copy it if it is needed later.
/// </summary>
public sealed class FrameShownEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public FrameShownEventArgs(long frameIndex, long pts, int width, int height, int stride, ReadOnlyMemory<byte> bgra)
    {
        FrameIndex = frameIndex;
        Pts = pts;
        Width = width;
        Height = height;
        Stride = stride;
        Bgra = bgra;
    }

    /// <summary>0-based frame index.</summary>
    public long FrameIndex { get; }

    /// <summary>Presentation timestamp in stream time-base units.</summary>
    public long Pts { get; }

    /// <summary>Frame width in pixels.</summary>
    public int Width { get; }

    /// <summary>Frame height in pixels.</summary>
    public int Height { get; }

    /// <summary>Bytes per row.</summary>
    public int Stride { get; }

    /// <summary>BGRA32 pixels, top-down.</summary>
    public ReadOnlyMemory<byte> Bgra { get; }
}

/// <summary>H.264 encoders usable with the LGPL FFmpeg build (no libx264). Order = fallback order.</summary>
public enum ClipEncoder
{
    /// <summary>Windows Media Foundation encoder, present on every Windows 10/11.</summary>
    MediaFoundation = 0,

    /// <summary>NVIDIA NVENC.</summary>
    Nvenc = 1,

    /// <summary>AMD AMF.</summary>
    Amf = 2,

    /// <summary>Intel Quick Sync.</summary>
    Qsv = 3,
}
