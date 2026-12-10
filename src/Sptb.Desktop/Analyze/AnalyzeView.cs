using Sptb.Analytics.Tagging;
using Sptb.Domain;

namespace Sptb.Desktop.Analyze;

/// <summary>Which column the event table is sorted by (<see cref="Time"/> is the order of <c>TagStatsResult.Rows</c>: video, frame, end frame, id).</summary>
public enum EventSortKey
{
    /// <summary>Video then frame (the order the calculator gives).</summary>
    Time = 0,

    /// <summary>Half.</summary>
    Half = 1,

    /// <summary>Minutes and seconds from the start of the half.</summary>
    Clock = 2,

    /// <summary>First frame.</summary>
    Frame = 3,

    /// <summary>Team name.</summary>
    Team = 4,

    /// <summary>Player name.</summary>
    Player = 5,

    /// <summary>Button label.</summary>
    Label = 6,

    /// <summary>Kind the event was counted as.</summary>
    Kind = 7,

    /// <summary>Outcome.</summary>
    Outcome = 8,
}

/// <summary>One option of a filter list. <see cref="Key"/> is stable across rebuilds (the label carries counts and the language), so a selection survives a refresh.</summary>
/// <typeparam name="T">Key type of the selector (half index or id).</typeparam>
/// <param name="Key">Stable key.</param>
/// <param name="Label">Text with the number of events.</param>
/// <param name="Selector">What the option selects.</param>
public sealed record FilterOption<T>(string Key, string Label, Selector<T> Selector)
    where T : struct
{
    /// <summary>Gets the text a combo box shows.</summary>
    public string DisplayName => Label;

    /// <inheritdoc/>
    public override string ToString() => Label;
}

/// <summary>One line of a team card.</summary>
/// <param name="Key">Machine key (for tests and AutomationIds), for example <c>ShotsTotal</c>.</param>
/// <param name="Label">Translated name of the number.</param>
/// <param name="Value">The number as text (UNKNOWN text when it is unknown).</param>
/// <param name="IsUnknownLine">True for the lines that count what is UNKNOWN or not usable (always shown, also at 0).</param>
/// <param name="ValueId">AutomationId of the value text.</param>
public sealed record CardLine(string Key, string Label, string Value, bool IsUnknownLine, string ValueId)
{
    /// <summary>Gets the text read out by a screen reader: label and value.</summary>
    public string AccessibleText => Label + ": " + Value;
}

/// <summary>The overview card of one team (or of the group of events whose team is UNKNOWN).</summary>
/// <param name="Index">Position among the shown cards.</param>
/// <param name="TeamId">The team, UNKNOWN(NotTagged) for the unknown-team card.</param>
/// <param name="Title">Team name, or the "unknown team" text.</param>
/// <param name="Stats">The counts of <c>TagStatsResult.Summarize</c> for this team with the page filter (the lines are made from these).</param>
/// <param name="Lines">The lines shown.</param>
/// <param name="TitleId">AutomationId of the title.</param>
/// <param name="LinesId">AutomationId of the list of lines.</param>
public sealed record TeamCard(int Index, Known<Guid> TeamId, string Title, StatsBlock Stats, IReadOnlyList<CardLine> Lines, string TitleId, string LinesId)
{
    /// <summary>Gets the value text of a line by key, or null when the card has no such line.</summary>
    /// <param name="key">The line key.</param>
    /// <returns>The value text.</returns>
    public string? ValueOf(string key) => Lines.FirstOrDefault(l => string.Equals(l.Key, key, StringComparison.Ordinal))?.Value;
}

/// <summary>How many of the events that pass the filter lack something. Never dropped from the page.</summary>
/// <param name="Total">Events that pass the filter.</param>
/// <param name="NoTeam">Team UNKNOWN.</param>
/// <param name="NoPlayer">Player UNKNOWN.</param>
/// <param name="NoOutcome">Outcome UNKNOWN.</param>
/// <param name="NoLocation">Location UNKNOWN (never tagged or measured).</param>
/// <param name="NoHalf">Half UNKNOWN.</param>
public sealed record Completeness(int Total, int NoTeam, int NoPlayer, int NoOutcome, int NoLocation, int NoHalf);

/// <summary>A shot that is drawn on the shot map. X and Y are pitch metres of the point turned so that the team attacks left to right.</summary>
/// <param name="EventId">The event.</param>
/// <param name="VideoId">Its video.</param>
/// <param name="Frame">Its first frame.</param>
/// <param name="X">Metres along the pitch, toward the attacked goal.</param>
/// <param name="Y">Metres across the pitch.</param>
/// <param name="Class">Outcome class (decides shape and colour).</param>
/// <param name="Tooltip">What the point is.</param>
public sealed record ShotDot(Guid EventId, VideoId VideoId, long Frame, double X, double Y, ShotOutcomeClass Class, string Tooltip);

/// <summary>The result class of a pass for drawing.</summary>
public enum PassDrawClass
{
    /// <summary>Success.</summary>
    Success = 1,

    /// <summary>Failed (a fail or offside).</summary>
    Failed = 2,

    /// <summary>An outcome that is neither (another tagged text).</summary>
    Other = 3,

    /// <summary>Outcome not tagged.</summary>
    Unknown = 4,
}

/// <summary>A pass that is drawn on the pass map. The end is null when the end location is UNKNOWN (only the start is drawn).</summary>
/// <param name="EventId">The event.</param>
/// <param name="VideoId">Its video.</param>
/// <param name="Frame">Its first frame.</param>
/// <param name="StartX">Start along the pitch (attack left to right).</param>
/// <param name="StartY">Start across the pitch.</param>
/// <param name="EndX">End along the pitch, or null.</param>
/// <param name="EndY">End across the pitch, or null.</param>
/// <param name="Class">Result class.</param>
/// <param name="Tooltip">What the pass is.</param>
public sealed record PassArrow(Guid EventId, VideoId VideoId, long Frame, double StartX, double StartY, double? EndX, double? EndY, PassDrawClass Class, string Tooltip);

/// <summary>The data of the shot map.</summary>
/// <param name="PitchLength">Pitch length in metres used for drawing.</param>
/// <param name="PitchWidth">Pitch width in metres used for drawing.</param>
/// <param name="PitchAssumed">True when the match has no usable pitch size and 105 x 68 is used for the drawing only.</param>
/// <param name="Dots">The shots that have a position in the "attack left to right" frame.</param>
/// <param name="ShotCount">All shots that pass the filter (drawn or not).</param>
/// <param name="NoLocation">Shots with no location at all (not drawn, counted here).</param>
/// <param name="NoDirection">Shots with a location but an UNKNOWN attacking direction (not drawn, counted here).</param>
/// <param name="NoPitchSize">Shots with a location and a known direction that need the pitch size to be turned (the team attacks toward G1) when the match has none (not drawn, counted here).</param>
public sealed record ShotMapData(double PitchLength, double PitchWidth, bool PitchAssumed, IReadOnlyList<ShotDot> Dots, int ShotCount, int NoLocation, int NoDirection, int NoPitchSize);

/// <summary>The data of the pass map.</summary>
/// <param name="PitchLength">Pitch length in metres used for drawing.</param>
/// <param name="PitchWidth">Pitch width in metres used for drawing.</param>
/// <param name="PitchAssumed">True when 105 x 68 is used for the drawing only.</param>
/// <param name="Arrows">The passes that have a start position.</param>
/// <param name="PassCount">All passes that pass the filter.</param>
/// <param name="NoStart">Passes with no usable start (location or direction UNKNOWN): not drawn, counted here.</param>
/// <param name="NoEnd">Drawn passes whose end is UNKNOWN (shown as a dot).</param>
/// <param name="NetworkKnown">True when the pass network has edges (receivers tagged); false until then.</param>
public sealed record PassMapData(double PitchLength, double PitchWidth, bool PitchAssumed, IReadOnlyList<PassArrow> Arrows, int PassCount, int NoStart, int NoEnd, bool NetworkKnown);

/// <summary>One line of the set-piece table: a kind and its count per shown team card, then the total.</summary>
/// <param name="Index">Row number.</param>
/// <param name="Kind">SPADL kind (or corner_unspecified / freekick_unspecified).</param>
/// <param name="KindLabel">Translated kind.</param>
/// <param name="Cells">Counts, one per card, then the total.</param>
/// <param name="CellsId">AutomationId of the cells.</param>
public sealed record SetPieceRow(int Index, string Kind, string KindLabel, IReadOnlyList<string> Cells, string CellsId);

/// <summary>One row of the event table: the shown texts and the values the row jumps with.</summary>
/// <param name="Source">The row of the calculator.</param>
/// <param name="Half">Half or UNKNOWN text.</param>
/// <param name="Clock">mm:ss from the start of the half, or UNKNOWN text.</param>
/// <param name="FrameText">First frame.</param>
/// <param name="Team">Team name or UNKNOWN text.</param>
/// <param name="Player">Player name or UNKNOWN text.</param>
/// <param name="Label">Button label in the language shown (the code when the button is unknown).</param>
/// <param name="Kind">The kind the event was counted as, or UNKNOWN text.</param>
/// <param name="Outcome">Outcome or UNKNOWN text.</param>
/// <param name="Location">Where it happened (attack left to right) or UNKNOWN text.</param>
/// <param name="EndLocation">Where it ended or UNKNOWN text.</param>
/// <param name="SourceText">Human / Cv / ...</param>
/// <param name="TimeQuality">Time quality or UNKNOWN text.</param>
public sealed record EventRowItem(
    EventRow Source,
    string Half,
    string Clock,
    string FrameText,
    string Team,
    string Player,
    string Label,
    string Kind,
    string Outcome,
    string Location,
    string EndLocation,
    string SourceText,
    string TimeQuality)
{
    /// <summary>Gets the event id.</summary>
    public Guid EventId => Source.EventId;

    /// <summary>Gets the video of the event.</summary>
    public VideoId VideoId => Source.VideoId;

    /// <summary>Gets the first frame of the event.</summary>
    public long Frame => Source.Frame;

    /// <summary>Rows are identified by reference: WPF compares and hashes the items of a list a lot, and a deep comparison of every field of 3,000 rows is slow.</summary>
    /// <param name="other">The other row.</param>
    /// <returns>True for the same row.</returns>
    public bool Equals(EventRowItem? other) => ReferenceEquals(this, other);

    /// <inheritdoc/>
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    /// <summary>Tells whether another row shows exactly the same texts and jumps to the same place (so the table does not have to build that row again).</summary>
    /// <param name="other">The other row.</param>
    /// <returns>True when nothing on screen would change.</returns>
    public bool SameContent(EventRowItem other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Source.EventId == other.Source.EventId && Source.VideoId == other.Source.VideoId && Source.Frame == other.Source.Frame
            && string.Equals(Half, other.Half, StringComparison.Ordinal) && string.Equals(Clock, other.Clock, StringComparison.Ordinal)
            && string.Equals(FrameText, other.FrameText, StringComparison.Ordinal) && string.Equals(Team, other.Team, StringComparison.Ordinal)
            && string.Equals(Player, other.Player, StringComparison.Ordinal) && string.Equals(Label, other.Label, StringComparison.Ordinal)
            && string.Equals(Kind, other.Kind, StringComparison.Ordinal) && string.Equals(Outcome, other.Outcome, StringComparison.Ordinal)
            && string.Equals(Location, other.Location, StringComparison.Ordinal) && string.Equals(EndLocation, other.EndLocation, StringComparison.Ordinal)
            && string.Equals(SourceText, other.SourceText, StringComparison.Ordinal) && string.Equals(TimeQuality, other.TimeQuality, StringComparison.Ordinal);
    }
}

/// <summary>Everything the Analyze page shows for one filter, built off the UI thread and replaced as a whole.</summary>
public sealed class AnalyzeView
{
    /// <summary>Gets the view of "nothing to show".</summary>
    public static AnalyzeView Empty { get; } = new();

    /// <summary>Gets a value indicating whether the project has an active match.</summary>
    public bool HasMatch { get; init; }

    /// <summary>Gets the names of the two teams, for the status line.</summary>
    public string MatchText { get; init; } = string.Empty;

    /// <summary>Gets the pitch size line ("assumed" when the match has none).</summary>
    public string PitchText { get; init; } = string.Empty;

    /// <summary>Gets the diagnostics of the calculation (counted, deleted, ...).</summary>
    public TagStatsDiagnostics? Diagnostics { get; init; }

    /// <summary>Gets the team cards (the filter decides which are shown).</summary>
    public IReadOnlyList<TeamCard> Cards { get; init; } = [];

    /// <summary>Gets what the filtered events lack.</summary>
    public Completeness Completeness { get; init; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>Gets the shot map.</summary>
    public ShotMapData ShotMap { get; init; } = new(105, 68, true, [], 0, 0, 0, 0);

    /// <summary>Gets the pass map.</summary>
    public PassMapData PassMap { get; init; } = new(105, 68, true, [], 0, 0, 0, false);

    /// <summary>Gets the names of the columns of the set-piece table (one per card, then the total).</summary>
    public IReadOnlyList<string> SetPieceHeader { get; init; } = [];

    /// <summary>Gets the set-piece rows (all ten kinds, zeros included).</summary>
    public IReadOnlyList<SetPieceRow> SetPieces { get; init; } = [];

    /// <summary>Gets the event table in the chosen order.</summary>
    public IReadOnlyList<EventRowItem> Rows { get; init; } = [];

    /// <summary>Gets the half options (counts are of the whole match).</summary>
    public IReadOnlyList<FilterOption<int>> PeriodOptions { get; init; } = [];

    /// <summary>Gets the team options.</summary>
    public IReadOnlyList<FilterOption<Guid>> TeamOptions { get; init; } = [];

    /// <summary>Gets the player options (of the chosen team and half).</summary>
    public IReadOnlyList<FilterOption<Guid>> PlayerOptions { get; init; } = [];
}
