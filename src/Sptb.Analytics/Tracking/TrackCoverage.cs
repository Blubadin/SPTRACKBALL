using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>What is known about a track in one frame (T39).</summary>
public enum TrackCoverageState
{
    /// <summary>Not in the track's life. Never counted, and never a gap.</summary>
    Outside = 0,

    /// <summary>A point the CV saw (<see cref="Source.Cv"/>).</summary>
    Seen = 1,

    /// <summary>A point the CV filled in across a gap (<see cref="Source.Interpolated"/>). Never counted as seen.</summary>
    Filled = 2,

    /// <summary>A point a person entered or confirmed (<see cref="Source.Human"/>).</summary>
    Edited = 3,

    /// <summary>Missing or unknown: a frame of the track's life with no point, with a point of another source, or with rows that disagree. Why is not known.</summary>
    Missing = 4,
}

/// <summary>Frames <paramref name="Start"/>..<paramref name="End"/> (both included) that share one state.</summary>
/// <param name="Start">First frame.</param>
/// <param name="End">Last frame.</param>
/// <param name="State">The state of every frame.</param>
public readonly record struct TrackCoverageSegment(long Start, long End, TrackCoverageState State)
{
    /// <summary>Gets the number of frames.</summary>
    public long Length => End - Start + 1;
}

/// <summary>The numbers of one track in one range of frames. Only frames of the track's life are counted.</summary>
/// <param name="LifeFrames">Frames of the range that are in the track's life; the four counts below add up to it.</param>
/// <param name="SeenFrames">Frames seen by the CV.</param>
/// <param name="FilledFrames">Frames filled in.</param>
/// <param name="EditedFrames">Frames a person entered or confirmed.</param>
/// <param name="MissingFrames">Frames missing or unknown.</param>
/// <param name="GapCount">Runs of missing frames.</param>
/// <param name="LongestGapFrames">Length of the longest run of missing frames inside the range (0 without a gap).</param>
/// <param name="LongestGapMayBeLonger">A run of missing frames touches an edge of the range and the track goes on beyond that edge: the longest gap is at least <paramref name="LongestGapFrames"/>.</param>
public sealed record TrackCoverageSummary(
    long LifeFrames,
    long SeenFrames,
    long FilledFrames,
    long EditedFrames,
    long MissingFrames,
    int GapCount,
    long LongestGapFrames,
    bool LongestGapMayBeLonger)
{
    /// <summary>Gets the share of the life frames that were seen; null when there is no life frame in the range (UNKNOWN, never 0%).</summary>
    public double? SeenFraction => Fraction(SeenFrames);

    /// <summary>Gets the share filled in; null when there is no life frame.</summary>
    public double? FilledFraction => Fraction(FilledFrames);

    /// <summary>Gets the share a person entered; null when there is no life frame.</summary>
    public double? EditedFraction => Fraction(EditedFrames);

    /// <summary>Gets the share missing or unknown; null when there is no life frame.</summary>
    public double? MissingFraction => Fraction(MissingFrames);

    /// <summary>The longest gap in seconds. A variable frame rate has no such number (NotApplicable), and without a frame rate it is MissingData (as in the track statistics).</summary>
    /// <param name="isConstantFrameRate">Whether the video has a constant frame rate.</param>
    /// <param name="frameRateNumerator">Frame rate numerator.</param>
    /// <param name="frameRateDenominator">Frame rate denominator.</param>
    /// <returns>Seconds, or UNKNOWN with the reason.</returns>
    public Known<double> LongestGapSeconds(bool isConstantFrameRate, long frameRateNumerator, long frameRateDenominator)
    {
        if (!isConstantFrameRate) return Known.Unknown<double>(UnknownReason.NotApplicable);
        if (frameRateNumerator <= 0 || frameRateDenominator <= 0) return Known.Unknown<double>(UnknownReason.MissingData);
        return Known.Of((double)LongestGapFrames * frameRateDenominator / frameRateNumerator);
    }

    private double? Fraction(long frames) => LifeFrames > 0 ? (double)frames / LifeFrames : null;
}

/// <summary>The coverage of one track over the frames <paramref name="RangeStart"/>..<paramref name="RangeEnd"/>.</summary>
/// <param name="RangeStart">First frame of the range.</param>
/// <param name="RangeEnd">Last frame of the range.</param>
/// <param name="Life">The track's whole life (it may reach beyond the range); null when the track has no point at all.</param>
/// <param name="Segments">Merged segments without holes that cover the range exactly.</param>
/// <param name="Summary">The numbers of the range.</param>
public sealed record TrackCoverage(
    long RangeStart,
    long RangeEnd,
    FrameSpan? Life,
    IReadOnlyList<TrackCoverageSegment> Segments,
    TrackCoverageSummary Summary);
