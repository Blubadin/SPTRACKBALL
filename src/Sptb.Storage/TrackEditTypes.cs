using Sptb.Domain;

namespace Sptb.Storage;

/// <summary>Common fields of every track-edit command (T18b, domain-v1.7). The track-edit history (undo/redo) is kept apart from the history of tagging.</summary>
/// <param name="CommandId">Unique id; a resend with the same id is a no-op.</param>
/// <param name="UndoGroupId">Commands with the same group are undone/redone together.</param>
/// <param name="Actor">Who.</param>
public abstract record TrackEditCommand(Guid CommandId, Guid UndoGroupId, string Actor);

/// <summary>Moves the points of <see cref="AbsorbTrackId"/> into <see cref="KeepTrackId"/> and deletes (soft) the absorbed track. Refused when the two tracks share a frame or a person's identities on them disagree.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="KeepTrackId">The track that stays.</param>
/// <param name="AbsorbTrackId">The track whose points move.</param>
public sealed record MergeTracksCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid KeepTrackId, Guid AbsorbTrackId) : TrackEditCommand(CommandId, UndoGroupId, Actor);

/// <summary>Moves the points of a track from <see cref="AtFrame"/> on into a new track (<c>Source=Human</c>, identity UNKNOWN).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="TrackId">The track to split.</param>
/// <param name="AtFrame">First frame of the new track.</param>
/// <param name="NewTrackId">Id of the new track (chosen by the caller so that a resend of the command makes the same track).</param>
public sealed record SplitTrackCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid TrackId, long AtFrame, Guid NewTrackId) : TrackEditCommand(CommandId, UndoGroupId, Actor);

/// <summary>Soft-deletes a track and pins it, so that a later CV import does not bring it back silently.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="TrackId">The track.</param>
public sealed record DeleteTrackCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid TrackId) : TrackEditCommand(CommandId, UndoGroupId, Actor);

/// <summary>A person sets role / team / player of a track (identity becomes <c>Source=Human</c>, the track is pinned).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="TrackId">The track.</param>
/// <param name="Role">Role, or UNKNOWN.</param>
/// <param name="TeamId">Team, or UNKNOWN.</param>
/// <param name="PlayerId">Player, or UNKNOWN. A known player must belong to the known team.</param>
public sealed record EditTrackIdentityCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid TrackId, Known<TrackRole> Role, Known<Guid> TeamId, Known<Guid> PlayerId)
    : TrackEditCommand(CommandId, UndoGroupId, Actor);

/// <summary>A person accepts or rejects the proposal to move the identity of a pinned track to a track of a newer CV run (domain-v1 §6.3).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="PinnedTrackId">The pinned track.</param>
/// <param name="NewTrackId">The track of the new run.</param>
/// <param name="Accept">True = move the identity and the pin to the new track and hide the old one; false = close the proposal and change no track.</param>
public sealed record ResolveIdentityProposalCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PinnedTrackId, Guid NewTrackId, bool Accept) : TrackEditCommand(CommandId, UndoGroupId, Actor);

/// <summary>A person has looked at a track flagged "needs review" and decided: the flag is cleared.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="TrackId">The track.</param>
public sealed record DismissTrackReviewCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid TrackId) : TrackEditCommand(CommandId, UndoGroupId, Actor);

/// <summary>Says which team the CV colour groups a and b of a run stand for, and updates the team of the tracks of that run whose identity is still <c>Source=Cv</c>.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="CvRunId">The run.</param>
/// <param name="TeamA">Team of group a, or UNKNOWN.</param>
/// <param name="TeamB">Team of group b, or UNKNOWN.</param>
public sealed record SetCvRunTeamMappingCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid CvRunId, Known<Guid> TeamA, Known<Guid> TeamB) : TrackEditCommand(CommandId, UndoGroupId, Actor);

/// <summary>What a track-edit command (or its undo/redo) did.</summary>
/// <param name="Outcome">Applied, or Duplicate when this command id was already applied (nothing changed).</param>
/// <param name="UndoGroupId">The undo group of the command.</param>
/// <param name="TrackIds">Tracks whose rows changed.</param>
/// <param name="PointsMoved">Track points that moved from one track to another.</param>
public sealed record TrackEditResult(CommandOutcome Outcome, Guid UndoGroupId, IReadOnlyList<Guid> TrackIds, long PointsMoved);

/// <summary>First frame, last frame and number of points of a track.</summary>
/// <param name="Start">First frame with a point.</param>
/// <param name="End">Last frame with a point.</param>
/// <param name="Count">Number of points (frames may have gaps).</param>
public sealed record TrackSpanInfo(long Start, long End, long Count);

/// <summary>What <see cref="ProjectStore.ResolveShirtNumber"/> found.</summary>
public enum ShirtNumberLookupStatus
{
    /// <summary>Exactly one player of the track's team has that number.</summary>
    Found = 1,

    /// <summary>The track's team is UNKNOWN, so there is no roster to look in.</summary>
    TeamUnknown = 2,

    /// <summary>No player of the team has that number (a player is never created from a number).</summary>
    NotFound = 3,

    /// <summary>More than one player of the team has that number; none is chosen.</summary>
    Ambiguous = 4,
}

/// <summary>The answer of <see cref="ProjectStore.ResolveShirtNumber"/>.</summary>
/// <param name="Status">What was found.</param>
/// <param name="PlayerId">The player when <see cref="Status"/> is <see cref="ShirtNumberLookupStatus.Found"/>.</param>
/// <param name="TeamId">The team that was searched, when known.</param>
public sealed record ShirtNumberLookup(ShirtNumberLookupStatus Status, Guid? PlayerId, Guid? TeamId);
