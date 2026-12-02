namespace Sptb.Media.Playback;

/// <summary>Settings of <see cref="FfmpegVideoPlayer"/>.</summary>
public sealed class FfmpegPlayerOptions
{
    /// <summary>Absolute folder for cached frame indexes; null = %SPTB_DATA_DIR%\cache\index.</summary>
    public string? IndexCacheDirectory { get; init; }

    /// <summary>Upper bound of decoded BGRA frames kept for stepping backwards, in bytes.</summary>
    public long FrameCacheBytes { get; init; } = 512L * 1024 * 1024;

    /// <summary>How many frames before the target are kept when a backward step has to re-decode a GOP.</summary>
    public int BackwardCacheFrames { get; init; } = 48;

    /// <summary>
    /// When true, a file whose full path, size and last write time match an earlier open reuses the SHA-256 recorded
    /// then instead of hashing the whole file again (fast second open). When false every open hashes the file.
    /// </summary>
    public bool ReuseVideoIdForUnchangedFile { get; init; } = true;

    /// <summary>Decoder threads; 0 = min(8, processor count).</summary>
    public int DecoderThreads { get; init; }

    /// <summary>Test hook: replaces the FFmpeg encoder names used by clip export.</summary>
    internal Func<ClipEncoder, string>? EncoderNameOverride { get; init; }

    internal int EffectiveDecoderThreads => DecoderThreads > 0 ? DecoderThreads : Math.Min(8, Environment.ProcessorCount);
}

/// <summary>How the last <see cref="FfmpegVideoPlayer.OpenAsync"/> went, with measured times.</summary>
/// <param name="IndexFromCache">The frame index was read from the cache instead of scanning packets.</param>
/// <param name="VideoIdFromFingerprint">The video id was taken from the path/size/time map instead of hashing the file.</param>
/// <param name="TotalMilliseconds">Whole open, measured.</param>
/// <param name="HashMilliseconds">SHA-256 of the file; 0 when not hashed.</param>
/// <param name="ScanMilliseconds">Packet scan; 0 when the index came from the cache.</param>
/// <param name="EdgeCheckMilliseconds">Decode check of the first frame and the last GOP; 0 when the index came from the cache.</param>
public sealed record OpenReport(
    bool IndexFromCache,
    bool VideoIdFromFingerprint,
    double TotalMilliseconds,
    double HashMilliseconds,
    double ScanMilliseconds,
    double EdgeCheckMilliseconds);

