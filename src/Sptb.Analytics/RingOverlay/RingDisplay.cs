using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>What a ring stands for. The colour of each kind is the screen's choice.</summary>
public enum RingDisplayKind
{
    /// <summary>A person of a known team.</summary>
    Team = 1,

    /// <summary>A referee.</summary>
    Referee = 2,

    /// <summary>The team is not known, or the person is neither a player nor a referee: a neutral ring.</summary>
    Unknown = 3,
}

/// <summary>How the ring of one track is shown (T40a).</summary>
/// <param name="Kind">What it stands for.</param>
/// <param name="TeamId">The team when <paramref name="Kind"/> is <see cref="RingDisplayKind.Team"/>; otherwise UNKNOWN (the track's own reason when its team is unknown, else not applicable).</param>
/// <param name="IsSelected">The user selected this track; a flag beside the kind so that the team is not lost.</param>
public readonly record struct RingDisplay(RingDisplayKind Kind, Known<Guid> TeamId, bool IsSelected)
{
    /// <summary>
    /// A known referee role wins over a team; a known "other" role is unknown; otherwise a known team is shown. Nothing is guessed: the CV colour group
    /// (<see cref="Track.CvTeamLabel"/>) is never turned into a team or a referee.
    /// </summary>
    /// <param name="track">The track.</param>
    /// <param name="isSelected">Whether the user selected it.</param>
    /// <returns>The display choice.</returns>
    public static RingDisplay Choose(Track track, bool isSelected)
    {
        ArgumentNullException.ThrowIfNull(track);
        var isRole = track.Role.TryGetValue(out var role);
        var kind = isRole && role == TrackRole.Referee ? RingDisplayKind.Referee
            : isRole && role == TrackRole.Other ? RingDisplayKind.Unknown
            : track.TeamId.IsKnown ? RingDisplayKind.Team
            : RingDisplayKind.Unknown;
        var team = kind == RingDisplayKind.Team || !track.TeamId.IsKnown ? track.TeamId : Known.Unknown<Guid>(UnknownReason.NotApplicable);
        return new RingDisplay(kind, team, isSelected);
    }
}
