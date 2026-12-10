using Sptb.Domain;

namespace Sptb.Analytics.Tagging;

/// <summary>How the program classified an event.</summary>
public enum EventClassification
{
    /// <summary>The button has a SPADL type that is in <see cref="SpadlTypeMap"/>, or is a built-in CORNER / FREE_KICK button counted as an unspecified set piece.</summary>
    Mapped = 1,

    /// <summary>The button has no SPADL type; the event is a general event counted by Code.</summary>
    General = 2,

    /// <summary>The button has a SPADL type that is not in the map.</summary>
    UnmappedSpadl = 3,

    /// <summary>The button of (TemplateId, TemplateVersion, Code) was not found.</summary>
    ButtonMissing = 4,
}

/// <summary>One row of the event table.</summary>
public sealed record EventRow
{
    /// <summary>Event id.</summary>
    public required Guid EventId { get; init; }

    /// <summary>Video of the event.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>First frame of the event (time is frames).</summary>
    public required long Frame { get; init; }

    /// <summary>Last frame of the event.</summary>
    public required long EndFrame { get; init; }

    /// <summary>Seconds from the start of the video (frame x Den / Num of the video); UNKNOWN when the video or its frame rate is unknown.</summary>
    public required Known<double> VideoSeconds { get; init; }

    /// <summary>The half, or UNKNOWN.</summary>
    public required Known<int> PeriodIndex { get; init; }

    /// <summary>mm:ss from the start of the half, or UNKNOWN when the half or the frame rate is unknown.</summary>
    public required Known<string> PeriodClock { get; init; }

    /// <summary>The team, or UNKNOWN.</summary>
    public required Known<Guid> TeamId { get; init; }

    /// <summary>Name of the team, UNKNOWN(NotTagged) when no team, UNKNOWN(MissingData) when the team is not in the input.</summary>
    public required Known<string> TeamName { get; init; }

    /// <summary>The player, or UNKNOWN.</summary>
    public required Known<Guid> PlayerId { get; init; }

    /// <summary>Display name of the player (same rules as <see cref="TeamName"/>).</summary>
    public required Known<string> PlayerName { get; init; }

    /// <summary>The Code of the button.</summary>
    public required string Code { get; init; }

    /// <summary>Thai label, UNKNOWN(MissingData) when the button was not found.</summary>
    public required Known<string> LabelTh { get; init; }

    /// <summary>English label, UNKNOWN(MissingData) when the button was not found.</summary>
    public required Known<string> LabelEn { get; init; }

    /// <summary>SPADL type of the button as stored (UNKNOWN with its own reason when it has none, UNKNOWN(MissingData) when the button was not found).</summary>
    public required Known<string> SpadlType { get; init; }

    /// <summary>How the event was classified.</summary>
    public required EventClassification Classification { get; init; }

    /// <summary>Exclusive category when <see cref="Classification"/> is Mapped, else null.</summary>
    public required ActionCategory? Category { get; init; }

    /// <summary>The kind the event was counted as: the SPADL type, or corner_unspecified / freekick_unspecified; UNKNOWN for general events, unmapped types and missing buttons.</summary>
    public required Known<string> ActionKind { get; init; }

    /// <summary>The outcome, or UNKNOWN.</summary>
    public required Known<string> Outcome { get; init; }

    /// <summary>Where it happened (raw and turned to attack left to right).</summary>
    public required PitchPointPair Location { get; init; }

    /// <summary>Where it ended (raw and turned).</summary>
    public required PitchPointPair EndLocation { get; init; }

    /// <summary>Human, Cv, Inferred ...</summary>
    public required Source Source { get; init; }

    /// <summary>Time quality, or UNKNOWN.</summary>
    public required Known<TimeQuality> TimeQuality { get; init; }
}

/// <summary>One shot for the shot map.</summary>
public sealed record ShotMapEntry
{
    /// <summary>Event id.</summary>
    public required Guid EventId { get; init; }

    /// <summary>Video of the event.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frame of the shot.</summary>
    public required long Frame { get; init; }

    /// <summary>Seconds from the start of the video, or UNKNOWN.</summary>
    public required Known<double> VideoSeconds { get; init; }

    /// <summary>The half, or UNKNOWN.</summary>
    public required Known<int> PeriodIndex { get; init; }

    /// <summary>The team, or UNKNOWN.</summary>
    public required Known<Guid> TeamId { get; init; }

    /// <summary>The player, or UNKNOWN.</summary>
    public required Known<Guid> PlayerId { get; init; }

    /// <summary>The SPADL type: shot, shot_penalty or shot_freekick.</summary>
    public required string SpadlType { get; init; }

    /// <summary>The outcome text, or UNKNOWN.</summary>
    public required Known<string> Outcome { get; init; }

    /// <summary>Where the outcome falls.</summary>
    public required ShotOutcomeClass OutcomeClass { get; init; }

    /// <summary>Raw and turned position.</summary>
    public required PitchPointPair Location { get; init; }

    /// <summary>Distance from the turned position to the middle of the attacked goal line (metres), or UNKNOWN.</summary>
    public required Known<double> DistanceMetres { get; init; }

    /// <summary>Angle between the lines to the two posts (radians), or UNKNOWN.</summary>
    public required Known<double> AngleRadians { get; init; }

    /// <summary>foot, head or other when the event carries that descriptor, else UNKNOWN.</summary>
    public required Known<string> BodyPart { get; init; }

    /// <summary>Expected goals from the model given to the calculator (<c>Unknown(NotApplicable)</c> with <see cref="NoXgModel"/>).</summary>
    public required Known<double> Xg { get; init; }
}

/// <summary>One pass for the pass map.</summary>
public sealed record PassMapEntry
{
    /// <summary>Event id.</summary>
    public required Guid EventId { get; init; }

    /// <summary>Video of the event.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frame of the pass.</summary>
    public required long Frame { get; init; }

    /// <summary>The half, or UNKNOWN.</summary>
    public required Known<int> PeriodIndex { get; init; }

    /// <summary>The team, or UNKNOWN.</summary>
    public required Known<Guid> TeamId { get; init; }

    /// <summary>The passer, or UNKNOWN.</summary>
    public required Known<Guid> PasserId { get; init; }

    /// <summary>The SPADL type.</summary>
    public required string SpadlType { get; init; }

    /// <summary>Raw and turned start.</summary>
    public required PitchPointPair Start { get; init; }

    /// <summary>Raw and turned end.</summary>
    public required PitchPointPair End { get; init; }

    /// <summary>True when the outcome is success, false for any other tagged outcome, UNKNOWN when none.</summary>
    public required Known<bool> Success { get; init; }
}

/// <summary>A pair of players that passed to each other.</summary>
/// <param name="From">The passer.</param>
/// <param name="To">The receiver.</param>
/// <param name="Count">Number of passes.</param>
/// <param name="Successful">How many of them were successful.</param>
public sealed record PassEdge(Guid From, Guid To, int Count, int Successful);

/// <summary>
/// The pass network. Events have no receiver field yet, so <see cref="Edges"/> is <c>Unknown(NotTagged)</c> and the receiver is never guessed from the next event.
/// When a <c>receiver</c> descriptor exists the edges can be filled without changing this shape.
/// </summary>
/// <param name="PassCount">Number of passes counted.</param>
/// <param name="Edges">The edges, or UNKNOWN(NotTagged).</param>
public sealed record PassNetwork(int PassCount, Known<IReadOnlyList<PassEdge>> Edges);

/// <summary>Things the calculator noticed about the input; none of them change a count.</summary>
public sealed record TagStatsDiagnostics
{
    /// <summary>Events given.</summary>
    public required int EventsGiven { get; init; }

    /// <summary>Soft-deleted events left out.</summary>
    public required int ExcludedDeleted { get; init; }

    /// <summary>Events of another match left out.</summary>
    public required int ExcludedOtherMatch { get; init; }

    /// <summary>Events counted (equals the total of every breakdown).</summary>
    public required int EventsCounted { get; init; }

    /// <summary>Counted events whose player id is not in the roster of the input.</summary>
    public required int PlayerNotInRoster { get; init; }

    /// <summary>Counted events whose player belongs to another team than the event's team.</summary>
    public required int PlayerTeamMismatch { get; init; }
}

/// <summary>Counts of one player (or the "no player named" group of a team).</summary>
/// <param name="PlayerId">The player, UNKNOWN(NotTagged) for the group of events without a player.</param>
/// <param name="DisplayName">Name when the player is in the roster.</param>
/// <param name="Stats">The counts.</param>
public sealed record PlayerStatsGroup(Known<Guid> PlayerId, Known<string> DisplayName, StatsBlock Stats);

/// <summary>Counts of one team, or of the "unknown team" group.</summary>
/// <param name="TeamId">The team, UNKNOWN(NotTagged) for the unknown-team group.</param>
/// <param name="Name">Name when the team is in the input.</param>
/// <param name="Stats">The counts of the whole group (all its players together).</param>
/// <param name="Players">The players of the group, with a last "no player named" group.</param>
public sealed record TeamStatsGroup(Known<Guid> TeamId, Known<string> Name, StatsBlock Stats, IReadOnlyList<PlayerStatsGroup> Players);

/// <summary>Counts of one half, or of the "unknown half" group.</summary>
/// <param name="PeriodIndex">The half, UNKNOWN(NotTagged) for events that fall in no single half.</param>
/// <param name="Stats">The counts.</param>
public sealed record PeriodStatsGroup(Known<int> PeriodIndex, StatsBlock Stats);
