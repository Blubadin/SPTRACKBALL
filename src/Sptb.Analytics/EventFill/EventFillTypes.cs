using Sptb.Domain;

namespace Sptb.Analytics.EventFill;

/// <summary>Key of a button definition. <see cref="CodeButton"/> carries no version, so the key does: two versions of one Code may differ in <see cref="CodeButton.RequiresLocation"/>.</summary>
/// <param name="TemplateId">Template.</param>
/// <param name="TemplateVersion">Template version.</param>
/// <param name="Code">Button code.</param>
public readonly record struct EventButtonKey(Guid TemplateId, int TemplateVersion, string Code);

/// <summary>Settings of the planner. Every number is PROPOSED (capsule T19a): none has been measured on real video.</summary>
public sealed record EventFillOptions
{
    /// <summary>Milliseconds before the press that are searched.</summary>
    public int BeforeMs { get; init; } = 2000;

    /// <summary>Milliseconds after the press that are searched.</summary>
    public int AfterMs { get; init; } = 500;

    /// <summary>Lowest ball confidence that is used (a ball point set by a person counts as 1.0).</summary>
    public double MinBallConfidence { get; init; } = 0.35;

    /// <summary>The farthest a person can be from the ball and still own the frame.</summary>
    public double OwnRadiusMetres { get; init; } = 2.0;

    /// <summary>How much nearer than the second person the owner must be.</summary>
    public double MarginMetres { get; init; } = 0.5;

    /// <summary>Consecutive frames one person needs to count.</summary>
    public int MinFrames { get; init; } = 3;

    /// <summary>Radius of player suggestions.</summary>
    public double SuggestRadiusMetres { get; init; } = 3.0;

    /// <summary>Most suggested players per event.</summary>
    public int MaxSuggestions { get; init; } = 3;

    /// <summary>Fallback only: how far the player's own points in the window may be from the chosen one.</summary>
    public double FallbackSpreadMetres { get; init; } = 3.0;

    /// <summary>
    /// Use the foot position of the tagged player when no usable ball is seen. OFF by default: F-08 asks for the position of the BALL, and Blue has not decided about this fallback.
    /// </summary>
    public bool AllowPlayerFallback { get; init; }
}

/// <summary>
/// Everything the planner reads. The caller loads it; the planner reads no database. A track point without a pitch position cannot be placed, and because that person could be the
/// one with the ball the whole frame then has no owner (T19b, F-55).
/// </summary>
public sealed record EventFillInput
{
    /// <summary>The video.</summary>
    public required Video Video { get; init; }

    /// <summary>Events to plan.</summary>
    public required IReadOnlyList<Event> Events { get; init; }

    /// <summary>Button definitions, filled by the caller from <c>ProjectStore.GetButton</c>.</summary>
    public required IReadOnlyDictionary<EventButtonKey, CodeButton> Buttons { get; init; }

    /// <summary>Ball points.</summary>
    public required IReadOnlyList<BallPoint> Ball { get; init; }

    /// <summary>Tracks.</summary>
    public required IReadOnlyList<Track> Tracks { get; init; }

    /// <summary>Track points of the windows; a point may appear twice because windows overlap.</summary>
    public required IReadOnlyList<TrackPoint> TrackPoints { get; init; }

    /// <summary>Players of the match.</summary>
    public required IReadOnlyList<Player> Players { get; init; }

    /// <summary>Settings.</summary>
    public EventFillOptions Options { get; init; } = new();

    /// <summary>Events a person asked to fill (needed for buttons with <see cref="CodeButton.RequiresLocation"/>).</summary>
    public IReadOnlySet<Guid> PersonRequested { get; init; } = new HashSet<Guid>();

    /// <summary>Also work out events whose location is already Inferred.</summary>
    public bool Recompute { get; init; }
}

/// <summary>What the planner decided for an event.</summary>
public enum EventFillOutcome
{
    /// <summary>A location was found.</summary>
    Filled = 1,

    /// <summary>No location: see the reason.</summary>
    Unknown = 2,

    /// <summary>The event is left alone.</summary>
    Skipped = 3,
}

/// <summary>Where a filled location came from.</summary>
public enum EventFillMethod
{
    /// <summary>The ball position.</summary>
    Ball = 1,

    /// <summary>The foot position of the tagged player (fallback, off by default).</summary>
    Player = 2,
}

/// <summary>Why an event is left alone.</summary>
public enum EventSkipReason
{
    /// <summary>The event is on another video.</summary>
    OtherVideo = 1,

    /// <summary>The event is deleted.</summary>
    Deleted = 2,

    /// <summary>A person set the location (or said it is unknown).</summary>
    HumanLocation = 3,

    /// <summary>There is a location and nobody knows where it came from.</summary>
    LocationOfUnknownSource = 4,

    /// <summary>Already Inferred and recompute is off.</summary>
    AlreadyInferred = 5,

    /// <summary>The button definition was not supplied.</summary>
    ButtonNotFound = 6,

    /// <summary>The button needs a tap by a person and nobody asked for a fill.</summary>
    RequiresLocation = 7,
}

/// <summary>Finer cause of an UNKNOWN, so that a user interface can tell cases with the same <see cref="UnknownReason"/> apart.</summary>
public enum EventFillDiagnostic
{
    /// <summary>The video has no constant frame rate.</summary>
    NotConstantFrameRate = 1,

    /// <summary>The video has no frame rate.</summary>
    NoFrameRate = 2,

    /// <summary>The press frame is not inside the video.</summary>
    PressOutsideVideo = 3,

    /// <summary>No visible ball in the window.</summary>
    BallNotSeen = 4,

    /// <summary>A position on the pitch is missing (calibration).</summary>
    NoPitchPosition = 5,

    /// <summary>The ball confidence is too low.</summary>
    LowBallConfidence = 6,

    /// <summary>The ball confidence is not known.</summary>
    NoBallConfidence = 7,

    /// <summary>Two different rows for one ball frame.</summary>
    ConflictingBallRows = 8,

    /// <summary>No track point at the ball frames.</summary>
    NoTrackData = 9,

    /// <summary>Two different rows for one track and frame.</summary>
    ConflictingTrackRows = 10,

    /// <summary>Nobody within the radius.</summary>
    NobodyNearBall = 11,

    /// <summary>Two persons too close to tell.</summary>
    Contested = 12,

    /// <summary>Somebody had the ball, but for too few frames.</summary>
    PossessionTooShort = 13,

    /// <summary>More than one person had the ball.</summary>
    SeveralPlayers = 14,

    /// <summary>The person with the ball is not confirmed.</summary>
    PlayerNotConfirmed = 15,

    /// <summary>Only persons of the other team had the ball.</summary>
    OnlyOtherTeam = 16,

    /// <summary>Another player than the one tagged on the event had the ball.</summary>
    NotTheTaggedPlayer = 17,

    /// <summary>The confidence of the track point is not known.</summary>
    NoTrackConfidence = 18,

    /// <summary>Fallback: the player moved too much inside the window.</summary>
    FallbackSpread = 19,

    /// <summary>Fallback: the tagged player is certainly in another team than the event.</summary>
    FallbackOtherTeam = 20,
}

/// <summary>A player near the ball. Only a suggestion: a person confirms it (F-11).</summary>
/// <param name="PlayerId">The player.</param>
/// <param name="TeamId">Team, when certain.</param>
/// <param name="TrackId">Track at the nearest frame.</param>
/// <param name="Frame">Frame of the smallest distance.</param>
/// <param name="DistanceMetres">Smallest distance to the ball.</param>
/// <param name="FramesWithBall">Frames in which the player owns the ball.</param>
/// <param name="Confidence">Lower of ball and track point confidence at <paramref name="Frame"/>; not a calibrated probability.</param>
public sealed record PlayerSuggestion(Guid PlayerId, Known<Guid> TeamId, Guid TrackId, long Frame, double DistanceMetres, int FramesWithBall, Known<double> Confidence);

/// <summary>A track near the ball that nobody has identified. It deliberately has no player field.</summary>
/// <param name="TrackId">The track.</param>
/// <param name="TeamId">Team of the track (may come from CV colours).</param>
/// <param name="Frame">Frame of the smallest distance.</param>
/// <param name="DistanceMetres">Smallest distance to the ball.</param>
/// <param name="FramesWithBall">Frames in which the track owns the ball.</param>
/// <param name="Confidence">Lower of ball and track point confidence at <paramref name="Frame"/>.</param>
public sealed record TrackNeedingIdentity(Guid TrackId, Known<Guid> TeamId, long Frame, double DistanceMetres, int FramesWithBall, Known<double> Confidence);

/// <summary>The plan for one event.</summary>
public sealed record EventFillResult
{
    /// <summary>The event as it was read (same instance).</summary>
    public required Event Event { get; init; }

    /// <summary>Filled, unknown or skipped.</summary>
    public required EventFillOutcome Outcome { get; init; }

    /// <summary>Method of a filled location.</summary>
    public EventFillMethod? Method { get; init; }

    /// <summary>Location when filled.</summary>
    public PitchPoint? Location { get; init; }

    /// <summary>The track as it was read, when filled.</summary>
    public Track? Track { get; init; }

    /// <summary>Pitch position of the track point at <see cref="Frame"/> as it was read, when filled: the writer compares it with the row, because it decided who had the ball.</summary>
    public PitchPoint? TrackPosition { get; init; }

    /// <summary>For an event whose location is already Inferred: the track it points at, as it was read; null when that track was not among the input tracks. The writer compares it before clearing the location.</summary>
    public Track? PreviousTrack { get; init; }

    /// <summary>Frame the location came from.</summary>
    public long? Frame { get; init; }

    /// <summary>
    /// The lower of the ball confidence and the track point confidence (a row set by a person counts as 1.0). It is NOT a calibrated probability that the location is right.
    /// </summary>
    public double? Confidence { get; init; }

    /// <summary>Source of the ball point used (method Ball).</summary>
    public Source? BallSource { get; init; }

    /// <summary>Reason of an UNKNOWN.</summary>
    public UnknownReason? Reason { get; init; }

    /// <summary>Finer cause of an UNKNOWN.</summary>
    public EventFillDiagnostic? Diagnostic { get; init; }

    /// <summary>Why the event is skipped.</summary>
    public EventSkipReason? Skip { get; init; }

    /// <summary>Suggested players (never written).</summary>
    public IReadOnlyList<PlayerSuggestion> Suggestions { get; init; } = [];

    /// <summary>Tracks near the ball that need identification first.</summary>
    public IReadOnlyList<TrackNeedingIdentity> TracksNeedingIdentity { get; init; } = [];
}

/// <summary>Counts of a plan.</summary>
/// <param name="Filled">Filled events per method.</param>
/// <param name="Unknown">UNKNOWN events per reason.</param>
/// <param name="UnknownByDiagnostic">UNKNOWN events per diagnostic.</param>
/// <param name="Skipped">Skipped events per reason.</param>
public sealed record EventFillSummary(
    IReadOnlyDictionary<EventFillMethod, int> Filled,
    IReadOnlyDictionary<UnknownReason, int> Unknown,
    IReadOnlyDictionary<EventFillDiagnostic, int> UnknownByDiagnostic,
    IReadOnlyDictionary<EventSkipReason, int> Skipped);

/// <summary>Result of the planner.</summary>
/// <param name="Events">One entry per input event, ordered by (Span.Start, Id).</param>
/// <param name="Summary">Counts.</param>
public sealed record EventFillPlan(IReadOnlyList<EventFillResult> Events, EventFillSummary Summary);
