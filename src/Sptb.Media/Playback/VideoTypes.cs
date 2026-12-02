namespace Sptb.Media.Playback;

/// <summary>Facts about an opened video file. All values come from the file; nothing is guessed.</summary>
/// <param name="VideoId">Lower-case hex SHA-256 of the file bytes (MASTER §3 invariant 2).</param>
/// <param name="Width">Display (cropped) picture width in pixels, no rotation applied. Same value the CV side reads (cv-io-v1 §3).</param>
/// <param name="Height">Display (cropped) picture height in pixels, no rotation applied.</param>
/// <param name="FrameCount">Number of entries in the frame index (decoded frames).</param>
/// <param name="TimeBaseNumerator">Stream time base numerator; PTS × time base = seconds.</param>
/// <param name="TimeBaseDenominator">Stream time base denominator.</param>
/// <param name="FrameRateNumerator">Frame rate numerator derived from the median PTS step (not the container's average rate).</param>
/// <param name="FrameRateDenominator">Frame rate denominator derived from the median PTS step.</param>
/// <param name="IsConstantFrameRate">True when every PTS step equals the median step within ±1 time-base tick (same rule as cv-io-v1 §3).</param>
/// <param name="Duration">Duration of the primary video stream.</param>
/// <param name="PtsSha256">Lower-case hex SHA-256 of the index PTS values in frame order, written as decimal integers each followed by a line feed (cv-io-v1 §3).</param>
public sealed record VideoInfo(
    string VideoId,
    int Width,
    int Height,
    long FrameCount,
    int TimeBaseNumerator,
    int TimeBaseDenominator,
    int FrameRateNumerator,
    int FrameRateDenominator,
    bool IsConstantFrameRate,
    TimeSpan Duration,
    string PtsSha256);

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

    /// <summary>Presentation timestamp in stream time-base units (see <see cref="VideoInfo.TimeBaseNumerator"/>).</summary>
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

/// <summary>Playback state change.</summary>
public sealed class PlaybackStateChangedEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public PlaybackStateChangedEventArgs(bool isPlaying, bool reachedEnd)
    {
        IsPlaying = isPlaying;
        ReachedEnd = reachedEnd;
    }

    /// <summary>True when playback is running after this change.</summary>
    public bool IsPlaying { get; }

    /// <summary>True when playback stopped because the last frame was shown.</summary>
    public bool ReachedEnd { get; }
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

/// <summary>Thrown when no encoder could export a clip.</summary>
public sealed class ClipExportException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ClipExportException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public ClipExportException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public ClipExportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception with the per-encoder failures.</summary>
    public ClipExportException(string message, IReadOnlyList<(ClipEncoder Encoder, string Error)> attempts)
        : base(message)
    {
        Attempts = attempts;
    }

    /// <summary>Each encoder tried, in order, with its error text.</summary>
    public IReadOnlyList<(ClipEncoder Encoder, string Error)> Attempts { get; } = [];
}
