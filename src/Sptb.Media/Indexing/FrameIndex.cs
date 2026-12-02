using System.Globalization;

namespace Sptb.Media.Indexing;

/// <summary>One demuxed packet of the video stream, in decode order.</summary>
/// <param name="Pts">Presentation timestamp in stream time base; null when the container gives none.</param>
/// <param name="Dts">Decode timestamp; null when the container gives none.</param>
/// <param name="IsKey">AV_PKT_FLAG_KEY: a random access point.</param>
/// <param name="IsDiscard">AV_PKT_FLAG_DISCARD: outside the edit list, decoded for reference but never shown.</param>
/// <param name="Duration">Packet duration in stream time base; 0 when unknown.</param>
internal readonly record struct PacketEntry(long? Pts, long? Dts, bool IsKey, bool IsDiscard, long Duration);

/// <summary>A keyframe packet (shown or not) usable as a decode start.</summary>
internal readonly record struct KeyframeEntry(long Pts, long Dts);

/// <summary>
/// The frames of the primary video stream in presentation order: frame i is the i-th shown frame and its
/// time is FramePts[i] x time base. Built from packet PTS without decoding; packets flagged discard (outside the
/// MP4 edit list) are not frames. PTS lookups are exact: there is no nearest-frame rounding anywhere.
/// </summary>
/// <remarks>
/// Logic copied and adapted from SportScout v2 (read-only) src/SportScout.Media/VideoFrameIndex.cs and
/// FrameIndexBuilder.cs (packet PTS sorted into presentation order, discarded packets left out, duplicate PTS refused).
/// Changes for SPTRACKBALL: packets come from FFmpeg.AutoGen in-process (T05m), a missing PTS is refused instead
/// of becoming UNKNOWN, and keyframes of discarded packets are kept as seek points.
/// </remarks>
internal sealed class FrameIndex
{
    private readonly long[] _framePts;
    private readonly KeyframeEntry[] _keyframes;
    private readonly long[] _discardedPts;

    internal FrameIndex(long[] framePts, KeyframeEntry[] keyframes, long[] discardedPts, long lastFrameDuration)
    {
        ArgumentNullException.ThrowIfNull(framePts);
        ArgumentNullException.ThrowIfNull(keyframes);
        ArgumentNullException.ThrowIfNull(discardedPts);
        if (framePts.Length == 0)
        {
            throw new FrameIndexMismatchException("The video stream has no shown frames.");
        }

        for (var i = 1; i < framePts.Length; i++)
        {
            if (framePts[i] <= framePts[i - 1])
            {
                throw new FrameIndexMismatchException(
                    string.Create(CultureInfo.InvariantCulture, $"Frame PTS must strictly increase (frame {i}: {framePts[i]} after {framePts[i - 1]})."));
            }
        }

        _framePts = framePts;
        _keyframes = keyframes;
        _discardedPts = discardedPts;
        LastFrameDuration = lastFrameDuration;
    }

    /// <summary>Number of shown frames.</summary>
    public int FrameCount => _framePts.Length;

    /// <summary>PTS of every shown frame, strictly increasing.</summary>
    public ReadOnlySpan<long> FramePts => _framePts;

    /// <summary>All keyframe packets (including discarded ones), sorted by PTS.</summary>
    public IReadOnlyList<KeyframeEntry> Keyframes => _keyframes;

    /// <summary>PTS of packets flagged discard, sorted.</summary>
    public ReadOnlySpan<long> DiscardedPts => _discardedPts;

    /// <summary>Duration of the packet of the last shown frame (stream time base); 0 when unknown.</summary>
    public long LastFrameDuration { get; }

    /// <summary>Copy of the frame PTS list.</summary>
    public long[] CopyFramePts() => (long[])_framePts.Clone();

    /// <summary>Builds the index from the packets of one stream in decode order.</summary>
    /// <exception cref="FrameIndexMismatchException">A shown packet has no PTS, two share one PTS, or nothing is shown.</exception>
    public static FrameIndex FromPackets(IEnumerable<PacketEntry> packets)
    {
        ArgumentNullException.ThrowIfNull(packets);
        var shown = new List<(long Pts, long Duration)>();
        var keyframes = new List<KeyframeEntry>();
        var discarded = new List<long>();
        var ordinal = 0;
        foreach (var p in packets)
        {
            if (p.Pts is not { } pts)
            {
                if (p.IsDiscard)
                {
                    ordinal++;
                    continue;
                }

                throw new FrameIndexMismatchException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Packet {ordinal} of the video stream has no PTS; frame times would be guesses. Remux the file to MP4."));
            }

            if (p.IsKey)
            {
                keyframes.Add(new KeyframeEntry(pts, p.Dts ?? pts));
            }

            if (p.IsDiscard)
            {
                discarded.Add(pts);
            }
            else
            {
                shown.Add((pts, p.Duration));
            }

            ordinal++;
        }

        shown.Sort((a, b) => a.Pts.CompareTo(b.Pts));
        for (var i = 1; i < shown.Count; i++)
        {
            if (shown[i].Pts == shown[i - 1].Pts)
            {
                throw new FrameIndexMismatchException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Two shown packets share PTS {shown[i].Pts}; the frame order is ambiguous."));
            }
        }

        keyframes.Sort((a, b) => a.Pts.CompareTo(b.Pts));
        discarded.Sort();
        var lastDuration = shown.Count > 0 ? shown[^1].Duration : 0;
        return new FrameIndex([.. shown.Select(s => s.Pts)], [.. keyframes], [.. discarded], Math.Max(0, lastDuration));
    }

    /// <summary>True when <paramref name="pts"/> belongs to a packet outside the edit list.</summary>
    public bool IsDiscardedPts(long pts) => Array.BinarySearch(_discardedPts, pts) >= 0;

    /// <summary>Frame with exactly this PTS, or -1. Never the nearest frame.</summary>
    public int IndexOfPts(long pts)
    {
        var at = Array.BinarySearch(_framePts, pts);
        return at >= 0 ? at : -1;
    }

    /// <summary>First frame whose PTS is at or after <paramref name="pts"/>; FrameCount when none.</summary>
    public int FirstFrameAtOrAfter(long pts)
    {
        var at = Array.BinarySearch(_framePts, pts);
        return at >= 0 ? at : ~at;
    }

    /// <summary>The keyframe presented last at or before <paramref name="frame"/>: decoding from it reaches the frame.</summary>
    /// <exception cref="FrameIndexMismatchException">No keyframe is presented at or before the frame.</exception>
    public KeyframeEntry KeyframeFor(int frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frame, FrameCount);
        var target = _framePts[frame];
        int lo = 0, hi = _keyframes.Length - 1, found = -1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (_keyframes[mid].Pts <= target)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (found < 0)
        {
            throw new FrameIndexMismatchException(string.Create(
                CultureInfo.InvariantCulture,
                $"Frame {frame} (PTS {target}) has no keyframe at or before it, so it cannot be decoded exactly."));
        }

        return _keyframes[found];
    }

    /// <summary>Position of <paramref name="keyframe"/> in <see cref="Keyframes"/>, or -1.</summary>
    public int KeyframePosition(KeyframeEntry keyframe) => Array.IndexOf(_keyframes, keyframe);

    /// <summary>VideoInfo.PtsSha256 of this index (<see cref="FrameIndexHash"/>, cv-io-v1 §3).</summary>
    public string PtsSha256() => FrameIndexHash.Compute(_framePts);
}
