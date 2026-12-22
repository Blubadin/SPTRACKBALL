using Sptb.Domain;

namespace Sptb.Storage;

/// <summary>Where a filled location came from.</summary>
public enum EventLocationMethod
{
    /// <summary>The ball position.</summary>
    Ball = 1,

    /// <summary>The foot position of the tagged player.</summary>
    Player = 2,
}

/// <summary>A location to write.</summary>
/// <param name="Method">Ball or player.</param>
/// <param name="Location">Pitch position.</param>
/// <param name="TrackAsRead">The track as it was when planning (compared only, never written).</param>
/// <param name="Frame">Frame the position came from.</param>
/// <param name="Confidence">Lower of the source confidences.</param>
public sealed record EventLocationFill(EventLocationMethod Method, PitchPoint Location, Track TrackAsRead, long Frame, double Confidence);

/// <summary>One event of <see cref="ApplyEventLocationsCommand"/>: either <see cref="Fill"/> or <see cref="UnknownReason"/>. Nothing here can carry a player to write.</summary>
public sealed record EventLocationItem
{
    /// <summary>The event as it was when planning. It is only COMPARED with the stored row; no value of it is ever written.</summary>
    public required Event EventAsRead { get; init; }

    /// <summary>A person asked for this event (needed for buttons with RequiresLocation).</summary>
    public bool RequestedByPerson { get; init; }

    /// <summary>The location to write.</summary>
    public EventLocationFill? Fill { get; init; }

    /// <summary>Or: the reason why the location is unknown.</summary>
    public UnknownReason? UnknownReason { get; init; }
}

/// <summary>
/// Writes planned locations of one video. Only Location, LocationSource, LocationTrackId, LocationFrame and LocationConfidence can change.
/// <see cref="ProjectStore.GetTrackDataRevision"/> is an in-memory counter: it does not move on EditTrackIdentity or UpdateBallPitchPositions and cannot be compared after the file is reopened,
/// which is why every item is re-checked against the rows. The caller (T19b) must itself check that the calibration and pitch projection are still current before it plans.
/// </summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="VideoId">The video.</param>
/// <param name="ExpectedTrackDataRevision">Revision read before planning.</param>
/// <param name="ExpectedPitchFingerprint">Fingerprint of the pitch projection read before planning.</param>
/// <param name="Recompute">Allow replacing an Inferred location.</param>
/// <param name="Items">One per event.</param>
public sealed record ApplyEventLocationsCommand(
    Guid CommandId,
    Guid UndoGroupId,
    string Actor,
    VideoId VideoId,
    long ExpectedTrackDataRevision,
    string ExpectedPitchFingerprint,
    bool Recompute,
    IReadOnlyList<EventLocationItem> Items) : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>What happened to the whole command.</summary>
public enum EventLocationApplyOutcome
{
    /// <summary>The items were checked; see each item.</summary>
    Applied = 1,

    /// <summary>A command with this id already changed events.</summary>
    Duplicate = 2,

    /// <summary>The data is older than the project; nothing was written.</summary>
    Stale = 3,
}

/// <summary>Why a command is stale.</summary>
public enum EventLocationStale
{
    /// <summary>Track data changed.</summary>
    TrackDataRevision = 1,

    /// <summary>The pitch positions were computed again from other inputs.</summary>
    PitchFingerprint = 2,

    /// <summary>The video has no complete pitch projection.</summary>
    NoPitchProjection = 3,
}

/// <summary>What happened to one item.</summary>
public enum EventLocationItemStatus
{
    /// <summary>The five location fields were written.</summary>
    Written = 1,

    /// <summary>Already as requested.</summary>
    NoChange = 2,

    /// <summary>Not written: see the reason.</summary>
    Skipped = 3,
}

/// <summary>Why an item was not written.</summary>
public enum EventLocationSkipReason
{
    /// <summary>No such event.</summary>
    EventNotFound = 1,

    /// <summary>The event is deleted.</summary>
    EventDeleted = 2,

    /// <summary>The event is on another video.</summary>
    OtherVideo = 3,

    /// <summary>The event changed since planning.</summary>
    EventChanged = 4,

    /// <summary>A person set the location.</summary>
    HumanLocation = 5,

    /// <summary>There is a location of unknown source.</summary>
    LocationOfUnknownSource = 6,

    /// <summary>Inferred already and recompute is off.</summary>
    AlreadyInferred = 7,

    /// <summary>No button definition.</summary>
    ButtonNotFound = 8,

    /// <summary>The button needs a tap and nobody asked.</summary>
    RequiresLocation = 9,

    /// <summary>No such track.</summary>
    TrackNotFound = 10,

    /// <summary>The track is deleted.</summary>
    TrackDeleted = 11,

    /// <summary>The track is of another video.</summary>
    TrackOtherVideo = 12,

    /// <summary>The track has no player confirmed by a person.</summary>
    TrackIdentityNotConfirmed = 13,

    /// <summary>Player, team or role of the track changed.</summary>
    TrackChanged = 14,

    /// <summary>The track has no point in the frame.</summary>
    NoTrackPoint = 15,

    /// <summary>The ball in the frame changed.</summary>
    BallChanged = 16,

    /// <summary>The track point position changed.</summary>
    TrackPointChanged = 17,

    /// <summary>The player of the event is not the player of the track.</summary>
    PlayerMismatch = 18,

    /// <summary>The confidence of the rows is not the planned one.</summary>
    ConfidenceChanged = 19,
}

/// <summary>Result of one item.</summary>
/// <param name="EventId">The event.</param>
/// <param name="Status">Written, no change or skipped.</param>
/// <param name="Skip">Reason of a skip.</param>
public sealed record EventLocationItemResult(Guid EventId, EventLocationItemStatus Status, EventLocationSkipReason? Skip = null);

/// <summary>Result of <see cref="ProjectStore.ApplyEventLocations"/>.</summary>
/// <param name="Outcome">Applied, duplicate or stale.</param>
/// <param name="Stale">Why, when stale.</param>
/// <param name="Items">Per item, when applied.</param>
public sealed record ApplyEventLocationsResult(EventLocationApplyOutcome Outcome, EventLocationStale? Stale, IReadOnlyList<EventLocationItemResult> Items)
{
    /// <summary>Events changed.</summary>
    public int Written => Items.Count(i => i.Status == EventLocationItemStatus.Written);
}

/// <summary>A person confirms the player of one event (F-11).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="EventId">The event.</param>
/// <param name="PlayerId">The player.</param>
/// <param name="ConfirmedTeamId">The team of the player, when the person confirms it too (needed for an event without a team).</param>
public sealed record ConfirmEventPlayerCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid EventId, Guid PlayerId, Guid? ConfirmedTeamId = null)
    : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>Locations filled from CV data and the confirmation of a player (T19a).</summary>
public sealed partial class ProjectStore
{
    /// <summary>Writes planned locations in one transaction.</summary>
    public ApplyEventLocationsResult ApplyEventLocations(ApplyEventLocationsCommand command) => throw new NotImplementedException();

    /// <summary>Sets the player of an event that has none.</summary>
    public CommandOutcome ConfirmEventPlayer(ConfirmEventPlayerCommand command) => throw new NotImplementedException();
}
