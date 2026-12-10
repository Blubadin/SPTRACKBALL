using Sptb.Analytics.Tagging;
using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>A track with its points (the caller reads them from Storage; this library never does).</summary>
/// <param name="Track">The track.</param>
/// <param name="Points">Its points, in any order. Points whose <c>TrackId</c> is another track are ignored and counted.</param>
public sealed record TrackWithPoints(Track Track, IReadOnlyList<TrackPoint> Points);

/// <summary>A range of frames of one video.</summary>
/// <param name="VideoId">The video.</param>
/// <param name="Span">The frames, both ends included.</param>
public sealed record TrackTimeWindow(VideoId VideoId, FrameSpan Span);

/// <summary>
/// What to look at. Role: default is players and goalkeepers (referees and others are never counted unless asked); a track whose role is unknown is left out unless
/// <see cref="IncludeUnknownRole"/>. The time window and the period apply to everything. The team applies to everything; the player applies to the per-player and team
/// statistics but not to the team shape (a team shape of one player would always be UNKNOWN).
/// </summary>
public sealed record TrackStatsFilter
{
    /// <summary>Everything the defaults allow.</summary>
    public static TrackStatsFilter All { get; } = new();

    /// <summary>Half (period index); UnknownOnly = frames outside every known half.</summary>
    public Selector<int> Period { get; init; }

    /// <summary>Team id; UnknownOnly = subjects whose team is unknown.</summary>
    public Selector<Guid> Team { get; init; }

    /// <summary>Player id; UnknownOnly = tracks with no confirmed player.</summary>
    public Selector<Guid> Player { get; init; }

    /// <summary>Only these frames of one video; null = everything.</summary>
    public TrackTimeWindow? Window { get; init; }

    /// <summary>Roles that count; null = <see cref="TrackRole.Player"/> and <see cref="TrackRole.Goalkeeper"/>.</summary>
    public IReadOnlyCollection<TrackRole>? Roles { get; init; }

    /// <summary>Count tracks whose role is unknown.</summary>
    public bool IncludeUnknownRole { get; init; }
}

/// <summary>Everything the track statistics need, assembled by the caller. Deleted tracks (domain-v1.7) are ignored and counted.</summary>
public sealed record TrackStatsInput
{
    /// <summary>The match (the pitch size is here and is Known only after a person confirmed it).</summary>
    public required Match Match { get; init; }

    /// <summary>Teams of the match (also gives the order of the teams in the result).</summary>
    public required IReadOnlyList<Team> Teams { get; init; }

    /// <summary>Players of the match (a track with a confirmed player takes that player's team).</summary>
    public required IReadOnlyList<Player> Players { get; init; }

    /// <summary>Periods (halves); only those whose both ends are known can be used.</summary>
    public required IReadOnlyList<Period> Periods { get; init; }

    /// <summary>Attacking direction per team and period.</summary>
    public required IReadOnlyList<AttackingDirection> AttackingDirections { get; init; }

    /// <summary>Videos (frame rate and the constant-frame-rate flag give the clock).</summary>
    public required IReadOnlyList<Video> Videos { get; init; }

    /// <summary>The tracks with their points.</summary>
    public required IReadOnlyList<TrackWithPoints> Tracks { get; init; }

    /// <summary>What to look at.</summary>
    public TrackStatsFilter Filter { get; init; } = TrackStatsFilter.All;
}
