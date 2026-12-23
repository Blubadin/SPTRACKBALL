using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>A labelled span: who had the ball, and who said so. A label made by an AI is not a human label (F-41); <see cref="CreatedBy"/> keeps the difference visible.</summary>
/// <param name="VideoId">Video.</param>
/// <param name="Span">Frames, both ends included.</param>
/// <param name="TeamId">Team that had the ball.</param>
/// <param name="CreatedBy">Who made the label.</param>
public sealed record PossessionReference(VideoId VideoId, FrameSpan Span, Guid TeamId, string CreatedBy);

/// <summary>Options of the comparison.</summary>
public sealed record PossessionCompareOptions
{
    /// <summary>Largest distance in time between a reference change and a machine change to pair them. PROPOSED, not measured on a real match.</summary>
    public int MatchWindowMs { get; init; } = 2000;
}

/// <summary>Events turned into references, with everything that was skipped (each event counted once, in the order of the properties).</summary>
public sealed record PossessionReferenceSet
{
    /// <summary>The references.</summary>
    public required IReadOnlyList<PossessionReference> References { get; init; }

    /// <summary>Events whose code was not asked for.</summary>
    public required int SkippedOtherCode { get; init; }

    /// <summary>Events of another match.</summary>
    public required int SkippedOtherMatch { get; init; }

    /// <summary>Deleted events.</summary>
    public required int SkippedDeleted { get; init; }

    /// <summary>Events not made by a person.</summary>
    public required int SkippedNotHuman { get; init; }

    /// <summary>Events with an unknown team.</summary>
    public required int SkippedUnknownTeam { get; init; }
}

/// <summary>Reference frames of one team against what the machine said.</summary>
public sealed record PossessionComparisonRow
{
    /// <summary>Team of the reference.</summary>
    public required Guid ReferenceTeam { get; init; }

    /// <summary>Machine said the home team holds.</summary>
    public required long HeldHome { get; init; }

    /// <summary>Machine said the away team holds.</summary>
    public required long HeldAway { get; init; }

    /// <summary>Machine said loose.</summary>
    public required long Loose { get; init; }

    /// <summary>Machine said contested.</summary>
    public required long Contested { get; init; }

    /// <summary>Machine said unknown.</summary>
    public required long Unknown { get; init; }

    /// <summary>Machine said out of play.</summary>
    public required long OutOfPlay { get; init; }
}

/// <summary>How the machine's changes of holder compare with the reference's. Error = machine frame - reference frame (positive: the machine is late).</summary>
public sealed record PossessionChangeComparison
{
    /// <summary>Reference changes that can be paired.</summary>
    public required int ReferenceChanges { get; init; }

    /// <summary>Reference changes left out because the frame before them was conflicting.</summary>
    public required int UncertainReferenceChanges { get; init; }

    /// <summary>Machine changes in the result.</summary>
    public required int MachineChanges { get; init; }

    /// <summary>Machine changes whose time is unknown.</summary>
    public required int MachineChangesUnknownTime { get; init; }

    /// <summary>Pairs.</summary>
    public required int Matched { get; init; }

    /// <summary>Reference changes without a pair.</summary>
    public required int Missed { get; init; }

    /// <summary>Unpaired machine changes whose frame and previous frame are both labelled in play, away from uncertain reference changes.</summary>
    public required int Extra { get; init; }

    /// <summary>
    /// The other unpaired machine changes: the frame or the one before it is not labelled in play, or an uncertain reference change of the same segment and
    /// direction lies within the match window.
    /// </summary>
    public required int UnmatchedOutsideReference { get; init; }

    /// <summary>Median of the signed errors, in frames.</summary>
    public required Known<double> MedianSignedFrames { get; init; }

    /// <summary>Median of the absolute errors, in frames.</summary>
    public required Known<double> MedianAbsoluteFrames { get; init; }

    /// <summary>Median of the signed errors, in seconds.</summary>
    public required Known<double> MedianSignedSeconds { get; init; }

    /// <summary>Median of the absolute errors, in seconds.</summary>
    public required Known<double> MedianAbsoluteSeconds { get; init; }
}

/// <summary>Comparison of a result with labels. It says how close the two are, not how accurate either is.</summary>
public sealed record PossessionComparison
{
    /// <summary>Agreeing frames / labelled in-play frames (unknown, loose and contested count as not agreeing).</summary>
    public required Known<double> AgreementOverReference { get; init; }

    /// <summary>Agreeing frames / labelled in-play frames where the machine named a team.</summary>
    public required Known<double> AgreementWhereKnown { get; init; }

    /// <summary>Share of labelled in-play frames where the machine named a team.</summary>
    public required Known<double> AnsweredFraction { get; init; }

    /// <summary>Home row, then away row, over all used reference frames.</summary>
    public required IReadOnlyList<PossessionComparisonRow> Table { get; init; }

    /// <summary>Changes of holder.</summary>
    public required PossessionChangeComparison Changes { get; init; }

    /// <summary>Labelled frames used.</summary>
    public required long UsedReferenceFrames { get; init; }

    /// <summary>Of those, frames in play.</summary>
    public required long InPlayReferenceFrames { get; init; }

    /// <summary>Frames labelled for both teams (not used).</summary>
    public required long ConflictingFrames { get; init; }

    /// <summary>Labelled frames that the result does not cover (not used).</summary>
    public required long FramesOutsideTimeline { get; init; }

    /// <summary>References of a team that is neither home nor away.</summary>
    public required int ReferencesOfOtherTeam { get; init; }

    /// <summary>Who made the labels (distinct, ordinal order).</summary>
    public required IReadOnlyList<string> CreatedBy { get; init; }
}
