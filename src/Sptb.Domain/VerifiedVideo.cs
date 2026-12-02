namespace Sptb.Domain;

/// <summary>
/// Proof that a video was FULLY verified by the app (T06 capsule item 5): <see cref="Id"/> is the SHA-256 of every byte of the file (not the quick
/// fingerprint used when a project is reopened) and the other values come from the app's own frame index (T05m). Storage requires this type to bind a
/// video to a project and to import CV results; it compares the values with the stored video and with the CV manifest.
/// <para>The constructor is internal on purpose: only the verifier in <c>Sptb.Media</c> (<c>VerifyVideoIdAsync</c> plus the frame index, T05m) and tests can
/// build one (<c>InternalsVisibleTo</c> in Sptb.Domain.csproj). App code cannot turn an unverified id into a verified one.</para>
/// </summary>
public sealed record VerifiedVideo
{
    internal VerifiedVideo(
        VideoId id,
        int width,
        int height,
        long indexFrameCount,
        string ptsSha256,
        int timeBaseNum,
        int timeBaseDen,
        int frameRateNum,
        int frameRateDen,
        bool isConstantFrameRate,
        long durationTicks,
        Known<long> decodedFrameCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(indexFrameCount);
        if (!VideoId.IsSha256Hex(ptsSha256)) throw new ArgumentException("pts_sha256 must be 64 lower-case hex characters.", nameof(ptsSha256));
        if (timeBaseNum <= 0 || timeBaseDen <= 0) throw new ArgumentOutOfRangeException(nameof(timeBaseNum));
        if (frameRateNum <= 0 || frameRateDen <= 0) throw new ArgumentOutOfRangeException(nameof(frameRateNum));
        if (decodedFrameCount.IsKnown && decodedFrameCount.Value < 0) throw new ArgumentOutOfRangeException(nameof(decodedFrameCount));
        Id = id;
        Width = width;
        Height = height;
        IndexFrameCount = indexFrameCount;
        PtsSha256 = ptsSha256;
        TimeBaseNum = timeBaseNum;
        TimeBaseDen = timeBaseDen;
        FrameRateNum = frameRateNum;
        FrameRateDen = frameRateDen;
        IsConstantFrameRate = isConstantFrameRate;
        DurationTicks = durationTicks;
        DecodedFrameCount = decodedFrameCount;
    }

    /// <summary>Full-file SHA-256.</summary>
    public VideoId Id { get; }

    /// <summary>Display width.</summary>
    public int Width { get; }

    /// <summary>Display height.</summary>
    public int Height { get; }

    /// <summary>Frames in the app's frame index (cv-io-v1 <c>index_frame_count</c>).</summary>
    public long IndexFrameCount { get; }

    /// <summary>SHA-256 of the index PTS list (cv-io-v1 §3).</summary>
    public string PtsSha256 { get; }

    /// <summary>Time base numerator.</summary>
    public int TimeBaseNum { get; }

    /// <summary>Time base denominator.</summary>
    public int TimeBaseDen { get; }

    /// <summary>Frame rate numerator.</summary>
    public int FrameRateNum { get; }

    /// <summary>Frame rate denominator.</summary>
    public int FrameRateDen { get; }

    /// <summary>CFR flag.</summary>
    public bool IsConstantFrameRate { get; }

    /// <summary>Duration in 100 ns ticks (= <see cref="TimeSpan.Ticks"/> of <c>VideoInfo.Duration</c>).</summary>
    public long DurationTicks { get; }

    /// <summary>
    /// Frames the app really decoded end to end (<c>VerifyDecodedFrameCountAsync</c>), or UNKNOWN when the app has not decoded the whole file. When unknown,
    /// a CV import needs the manifest's <c>decoded_frame_count</c> instead.
    /// </summary>
    public Known<long> DecodedFrameCount { get; }
}
