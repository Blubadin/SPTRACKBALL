using Sptb.Analytics.Tracking;
using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>What one frame is in the result.</summary>
public enum PossessionState
{
    /// <summary>A team holds the ball.</summary>
    Held = 1,

    /// <summary>Nobody holds it.</summary>
    Loose = 2,

    /// <summary>Both teams are at it.</summary>
    Contested = 3,

    /// <summary>The ball is not in play.</summary>
    OutOfPlay = 4,

    /// <summary>Not known.</summary>
    Unknown = 5,
}

/// <summary>Why a frame is UNKNOWN, finer than <see cref="UnknownReason"/> (diagnostic only).</summary>
public enum PossessionUnknownCause
{
    /// <summary>The video has no usable frame rate.</summary>
    VideoUnusable = 1,

    /// <summary>The pitch size of the match is not known.</summary>
    PitchSizeUnknown = 2,

    /// <summary>No ball row for the frame.</summary>
    BallNoRow = 3,

    /// <summary>More than one ball row for the frame.</summary>
    BallDuplicate = 4,

    /// <summary>An interpolated ball point while interpolated ball is switched off.</summary>
    BallInterpolatedNotUsed = 5,

    /// <summary>The ball state is unknown (the detector found nothing).</summary>
    BallNotDetected = 6,

    /// <summary>The ball is not visible.</summary>
    BallNotVisible = 7,

    /// <summary>The ball has no pitch position.</summary>
    BallNoPitch = 8,

    /// <summary>The ball position is not a finite number.</summary>
    BallNotFinite = 9,

    /// <summary>A person who could be the nearest has no usable position.</summary>
    PersonPositionUnusable = 10,

    /// <summary>A person has two points in the frame.</summary>
    PersonDuplicatePoint = 11,

    /// <summary>A person's point is interpolated while interpolated players are switched off.</summary>
    PersonInterpolatedNotUsed = 12,

    /// <summary>A person of unknown team or role is near the ball.</summary>
    UnidentifiedPersonNearBall = 13,

    /// <summary>No player of a known team has a position.</summary>
    NoPersonPosition = 14,

    /// <summary>The holder was forgotten after a long unknown stretch and no team is confirmed yet.</summary>
    NoHolderAfterUnknown = 15,
}

/// <summary>A run of frames of one half part with the same state, team and reason.</summary>
public sealed record PossessionInterval
{
    /// <summary>Video.</summary>
    public required VideoId Video { get; init; }

    /// <summary>Half (period index).</summary>
    public required int Period { get; init; }

    /// <summary>
    /// Number of the in-play segment (decided separately from all others); -1 when the ball is out of play.
    /// </summary>
    public required int Segment { get; init; }

    /// <summary>Frames, both ends included.</summary>
    public required FrameSpan Span { get; init; }

    /// <summary>State.</summary>
    public required PossessionState State { get; init; }

    /// <summary>The holder when <see cref="State"/> is Held, otherwise UNKNOWN.</summary>
    public required Known<Guid> Team { get; init; }

    /// <summary>The reason when <see cref="State"/> is Unknown; otherwise UNKNOWN(NotApplicable).</summary>
    public required Known<UnknownReason> Reason { get; init; }

    /// <summary>Frames with direct evidence for the holder.</summary>
    public required long DirectFrames { get; init; }

    /// <summary>Frames given to the holder without evidence (passes, short contests, short touches).</summary>
    public required long CarriedFrames { get; init; }

    /// <summary>Direct evidence frames that rest on an interpolated ball or person point.</summary>
    public required long InterpolatedFrames { get; init; }

    /// <summary>The track of the first direct evidence frame.</summary>
    public required Known<Guid> FirstEvidenceTrack { get; init; }

    /// <summary>Always UNKNOWN(NotApplicable): nothing has been measured, so no confidence number is given.</summary>
    public required Known<double> Confidence { get; init; }

    /// <summary>Direct evidence frames divided by all frames of the interval.</summary>
    public required double EvidenceFraction { get; init; }
}

/// <summary>The holder changed from one team to the other.</summary>
public sealed record PossessionChange
{
    /// <summary>Half.</summary>
    public required int Period { get; init; }

    /// <summary>In-play segment.</summary>
    public required int Segment { get; init; }

    /// <summary>Video.</summary>
    public required VideoId Video { get; init; }

    /// <summary>The team that held before.</summary>
    public required Guid From { get; init; }

    /// <summary>The team that holds now.</summary>
    public required Guid To { get; init; }

    /// <summary>Last frame with evidence for <see cref="From"/>.</summary>
    public required long LastEvidenceFrame { get; init; }

    /// <summary>First frame of the new team's confirmed run; the frame used to put the change into a half, bin or window.</summary>
    public required long NewTeamFrame { get; init; }

    /// <summary>Same as <see cref="NewTeamFrame"/>, or UNKNOWN(NotObserved) when the frame before it is UNKNOWN.</summary>
    public required Known<long> ChangeFrame { get; init; }
}

/// <summary>What one team got in a summary.</summary>
public sealed record PossessionTeamSummary
{
    /// <summary>Team.</summary>
    public required Guid TeamId { get; init; }

    /// <summary>Frames held (direct plus carried).</summary>
    public required long HeldFrames { get; init; }

    /// <summary>Frames with direct evidence.</summary>
    public required long DirectFrames { get; init; }

    /// <summary>Frames carried without evidence.</summary>
    public required long CarriedFrames { get; init; }

    /// <summary>Direct frames that rest on an interpolated point.</summary>
    public required long InterpolatedFrames { get; init; }

    /// <summary>Held time.</summary>
    public required Known<double> Seconds { get; init; }

    /// <summary>Held / held of both teams, only when the summary allows a percentage.</summary>
    public required Known<double> Share { get; init; }
}

/// <summary>Number of UNKNOWN frames with one reason.</summary>
/// <param name="Reason">The reason.</param>
/// <param name="Frames">Frames.</param>
public sealed record PossessionReasonCount(UnknownReason Reason, long Frames);

/// <summary>Number of UNKNOWN frames with one diagnostic cause.</summary>
/// <param name="Cause">The cause.</param>
/// <param name="Frames">Frames.</param>
public sealed record PossessionCauseCount(PossessionUnknownCause Cause, long Frames);

/// <summary>How much of the time was known.</summary>
public sealed record PossessionCoverage
{
    /// <summary>In-play frames with a usable ball row (whatever happened with the players); none where the pitch size is unknown or the video unusable.</summary>
    public required long BallUsableFrames { get; init; }

    /// <summary>Of those, interpolated ball points.</summary>
    public required long BallInterpolatedFrames { get; init; }

    /// <summary>UNKNOWN frames by reason, ascending.</summary>
    public required IReadOnlyList<PossessionReasonCount> UnknownByReason { get; init; }

    /// <summary>UNKNOWN frames by cause, ascending.</summary>
    public required IReadOnlyList<PossessionCauseCount> UnknownByCause { get; init; }

    /// <summary>(in play - unknown) / in play.</summary>
    public required Known<double> KnownFraction { get; init; }
}

/// <summary>Sums over a half, a bin, or everything the filter allows.</summary>
public sealed record PossessionSummary
{
    /// <summary>All frames.</summary>
    public required long TotalFrames { get; init; }

    /// <summary>Frames that are not out of play (all frames of a half part that has no ball-in-play spans).</summary>
    public required long InPlayFrames { get; init; }

    /// <summary>Out-of-play frames.</summary>
    public required long OutOfPlayFrames { get; init; }

    /// <summary>Loose frames.</summary>
    public required long LooseFrames { get; init; }

    /// <summary>Contested frames.</summary>
    public required long ContestedFrames { get; init; }

    /// <summary>UNKNOWN frames.</summary>
    public required long UnknownFrames { get; init; }

    /// <summary>All time; UNKNOWN when a part of it is on an unusable video.</summary>
    public required Known<double> TotalSeconds { get; init; }

    /// <summary>In-play time.</summary>
    public required Known<double> InPlaySeconds { get; init; }

    /// <summary>Out-of-play time.</summary>
    public required Known<double> OutOfPlaySeconds { get; init; }

    /// <summary>Loose time.</summary>
    public required Known<double> LooseSeconds { get; init; }

    /// <summary>Contested time.</summary>
    public required Known<double> ContestedSeconds { get; init; }

    /// <summary>UNKNOWN time.</summary>
    public required Known<double> UnknownSeconds { get; init; }

    /// <summary>Home, then away.</summary>
    public required IReadOnlyList<PossessionTeamSummary> Teams { get; init; }

    /// <summary>Changes of holder.</summary>
    public required int Changes { get; init; }

    /// <summary>Of those, changes whose time is unknown.</summary>
    public required int ChangesWithUnknownTime { get; init; }

    /// <summary>Coverage.</summary>
    public required PossessionCoverage Coverage { get; init; }

    /// <summary>True when every half behind these frames has ball-in-play spans on every part.</summary>
    public required bool BallInPlayKnown { get; init; }
}

/// <summary>Summary of one half.</summary>
/// <param name="Period">Period index.</param>
/// <param name="Summary">Sums.</param>
public sealed record PossessionHalf(int Period, PossessionSummary Summary);

/// <summary>Summary of one time bin, counted from the start of its part.</summary>
/// <param name="Period">Period index.</param>
/// <param name="Video">Video.</param>
/// <param name="Index">Bin number from the start of the part (0 first).</param>
/// <param name="Span">The frames of the bin that are counted.</param>
/// <param name="Summary">Sums.</param>
public sealed record PossessionBin(int Period, VideoId Video, int Index, FrameSpan Span, PossessionSummary Summary);

/// <summary>The frame numbers used for one video (milliseconds rounded up to frames).</summary>
public sealed record PossessionVideoClock
{
    /// <summary>Video.</summary>
    public required VideoId Video { get; init; }

    /// <summary>Frame rate numerator.</summary>
    public required int FrameRateNum { get; init; }

    /// <summary>Frame rate denominator.</summary>
    public required int FrameRateDen { get; init; }

    /// <summary>Frames of evidence needed (MinHoldMs).</summary>
    public required long MinHoldFrames { get; init; }

    /// <summary>Longest gap inside a run (MaxRunGapMs).</summary>
    public required long MaxRunGapFrames { get; init; }

    /// <summary>Longest carried gap (MaxLooseCarryMs).</summary>
    public required long MaxLooseCarryFrames { get; init; }

    /// <summary>Longest unknown stretch that keeps the holder (ResetAfterUnknownMs).</summary>
    public required long ResetAfterUnknownFrames { get; init; }

    /// <summary>Frames of one bin.</summary>
    public required long BinFrames { get; init; }
}

/// <summary>What the calculator noticed about the input.</summary>
public sealed record PossessionDiagnostics
{
    /// <summary>Tracks given.</summary>
    public int TracksGiven { get; init; }

    /// <summary>Tracks a person deleted.</summary>
    public int TracksDeleted { get; init; }

    /// <summary>Referee and other tracks.</summary>
    public int TracksExcludedRole { get; init; }

    /// <summary>Tracks of a person whose role or team is unknown (they can block a frame but never hold the ball).</summary>
    public int TracksUnidentified { get; init; }

    /// <summary>Tracks used (counted and unidentified).</summary>
    public int TracksUsed { get; init; }

    /// <summary>Points that belong to another track id than the one they came with.</summary>
    public int PointsOfOtherTrack { get; init; }

    /// <summary>Tracks whose confirmed player is not in the player list.</summary>
    public int PlayerNotInRoster { get; init; }

    /// <summary>Tracks whose team differs from the confirmed player's team.</summary>
    public int PlayerTeamMismatch { get; init; }

    /// <summary>Periods with an unusable span (an end unknown or before the start).</summary>
    public int PeriodsIgnored { get; init; }

    /// <summary>Periods that overlapped an earlier one in the same video and were clipped, or dropped when fully covered.</summary>
    public int PeriodsOverlapping { get; init; }

    /// <summary>Ball-in-play spans that touch no half part (spans of another match included).</summary>
    public int BallInPlaySpansIgnored { get; init; }

    /// <summary>Ball rows outside every half part.</summary>
    public int BallRowsIgnored { get; init; }

    /// <summary>Tracks (not deleted, not referee or other) on a video that has no usable half; they are skipped.</summary>
    public int TracksOnVideoWithoutHalf { get; init; }

    /// <summary>Points of such tracks and of used tracks that lie outside every half; they are skipped.</summary>
    public int PointsOutsideHalves { get; init; }
}

/// <summary>Possession, always an estimate inferred from positions.</summary>
public sealed record PossessionResult
{
    /// <summary>Always true.</summary>
    public bool IsEstimate { get; } = true;

    /// <summary>Always <see cref="Source.Inferred"/>.</summary>
    public Source Source { get; } = Source.Inferred;

    /// <summary>Parameters used.</summary>
    public required PossessionOptions Options { get; init; }

    /// <summary>Home team.</summary>
    public required Guid HomeTeamId { get; init; }

    /// <summary>Away team.</summary>
    public required Guid AwayTeamId { get; init; }

    /// <summary>Frame numbers per usable video.</summary>
    public required IReadOnlyList<PossessionVideoClock> Videos { get; init; }

    /// <summary>Videos of a half that could not be used.</summary>
    public required IReadOnlyList<UnusableVideo> UnusableVideos { get; init; }

    /// <summary>Counts of skipped input.</summary>
    public required PossessionDiagnostics Diagnostics { get; init; }

    /// <summary>By half, then part start and video, then frame. No overlap and no hole inside a part (within the filter).</summary>
    public required IReadOnlyList<PossessionInterval> Timeline { get; init; }

    /// <summary>Changes, in timeline order.</summary>
    public required IReadOnlyList<PossessionChange> Changes { get; init; }

    /// <summary>Per half.</summary>
    public required IReadOnlyList<PossessionHalf> Periods { get; init; }

    /// <summary>Everything in the filter.</summary>
    public required PossessionSummary Total { get; init; }

    /// <summary>Time bins.</summary>
    public required IReadOnlyList<PossessionBin> Bins { get; init; }

    /// <summary>The interval that holds a frame, or null when the frame is not in the result.</summary>
    /// <param name="video">Video.</param>
    /// <param name="frame">Frame.</param>
    /// <returns>The interval or null.</returns>
    public PossessionInterval? StateAt(VideoId video, long frame)
    {
        foreach (var i in Timeline)
        {
            if (i.Video == video && i.Span.Contains(frame)) return i;
        }

        return null;
    }
}
