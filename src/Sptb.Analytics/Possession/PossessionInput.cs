using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tracking;
using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>
/// What to count. Possession is always decided on whole halves; the filter only clips what is reported, so the answer for a frame never depends on the filter.
/// </summary>
public sealed record PossessionFilter
{
    /// <summary>Everything.</summary>
    public static PossessionFilter All { get; } = new();

    /// <summary>Half (period index). UnknownOnly matches nothing: every frame of the result belongs to a half.</summary>
    public Selector<int> Period { get; init; }

    /// <summary>Only these frames of one video; null = everything.</summary>
    public TrackTimeWindow? Window { get; init; }
}

/// <summary>Everything the possession calculator needs, assembled by the caller (this library reads nothing itself). No list is changed.</summary>
public sealed record PossessionInput
{
    /// <summary>The match (home and away ids and the pitch size).</summary>
    public required Match Match { get; init; }

    /// <summary>Teams of the match.</summary>
    public required IReadOnlyList<Team> Teams { get; init; }

    /// <summary>Players (a track with a confirmed player takes that player's team).</summary>
    public required IReadOnlyList<Player> Players { get; init; }

    /// <summary>Periods (halves); only those with both ends known can be used. One half may have several parts (several videos).</summary>
    public required IReadOnlyList<Period> Periods { get; init; }

    /// <summary>Videos (frame rate and the constant-frame-rate flag give the clock).</summary>
    public required IReadOnlyList<Video> Videos { get; init; }

    /// <summary>The tracks with their points.</summary>
    public required IReadOnlyList<TrackWithPoints> Tracks { get; init; }

    /// <summary>Ball rows. A frame without a row is UNKNOWN.</summary>
    public required IReadOnlyList<BallPoint> BallPoints { get; init; }

    /// <summary>Spans where the ball is in play. A half without them never gets a percentage.</summary>
    public required IReadOnlyList<BallInPlay> BallInPlay { get; init; }

    /// <summary>What to count.</summary>
    public PossessionFilter Filter { get; init; } = PossessionFilter.All;
}
