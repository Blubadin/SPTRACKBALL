namespace Sptb.Desktop.Shell;

/// <summary>AutomationIds of the Analyze page (T20b), kept in one block so that it merges cleanly.</summary>
public static partial class AutomationIds
{
    /// <summary>Analyze: scroll area of the page.</summary>
    public const string AnalyzeScroll = "Analyze.Scroll";

    /// <summary>Analyze: status line (match, events counted).</summary>
    public const string AnalyzeStatus = "Analyze.Status";

    /// <summary>Analyze: second status line (what was left out, roster warnings).</summary>
    public const string AnalyzeDetail = "Analyze.Detail";

    /// <summary>Analyze: message when there is nothing to show (no project, no match, no events).</summary>
    public const string AnalyzeEmpty = "Analyze.Empty";

    /// <summary>Analyze: translated message of a failure.</summary>
    public const string AnalyzeError = "Analyze.Error";

    /// <summary>Analyze: progress while the numbers are calculated.</summary>
    public const string AnalyzeBusy = "Analyze.Busy";

    /// <summary>Analyze: half filter.</summary>
    public const string AnalyzeFilterPeriod = "Analyze.Filter.Period";

    /// <summary>Analyze: team filter.</summary>
    public const string AnalyzeFilterTeam = "Analyze.Filter.Team";

    /// <summary>Analyze: player filter.</summary>
    public const string AnalyzeFilterPlayer = "Analyze.Filter.Player";

    /// <summary>Analyze: calculate again.</summary>
    public const string AnalyzeRefresh = "Analyze.Refresh";

    /// <summary>Analyze: clear the three filters.</summary>
    public const string AnalyzeClearFilters = "Analyze.ClearFilters";

    /// <summary>Analyze: list of team cards.</summary>
    public const string AnalyzeCards = "Analyze.Cards";

    /// <summary>Analyze: what the shown events still lack (UNKNOWN counts).</summary>
    public const string AnalyzeCompleteness = "Analyze.Completeness";

    /// <summary>Analyze: shot map (our own control).</summary>
    public const string AnalyzeShotMap = "Analyze.ShotMap";

    /// <summary>Analyze: shot counts and not-drawn counts.</summary>
    public const string AnalyzeShotMapStatus = "Analyze.ShotMap.Status";

    /// <summary>Analyze: shot map: what the shapes and colours mean.</summary>
    public const string AnalyzeShotMapLegend = "Analyze.ShotMap.Legend";

    /// <summary>Analyze: shot map: xG is not available (and why).</summary>
    public const string AnalyzeShotMapXg = "Analyze.ShotMap.Xg";

    /// <summary>Analyze: pitch size note (when assumed).</summary>
    public const string AnalyzePitchNote = "Analyze.PitchNote";

    /// <summary>Analyze: pass map (our own control).</summary>
    public const string AnalyzePassMap = "Analyze.PassMap";

    /// <summary>Analyze: the line that counts the shots that are not drawn and why.</summary>
    public const string AnalyzeShotMapNotDrawn = "Analyze.ShotMap.NotDrawn";

    /// <summary>Analyze: the line that counts the passes that are not drawn.</summary>
    public const string AnalyzePassMapNotDrawn = "Analyze.PassMap.NotDrawn";

    /// <summary>Analyze: pass counts and not-drawn counts.</summary>
    public const string AnalyzePassMapStatus = "Analyze.PassMap.Status";

    /// <summary>Analyze: pass map: what the arrows mean.</summary>
    public const string AnalyzePassMapLegend = "Analyze.PassMap.Legend";

    /// <summary>Analyze: pass network (no receiver data yet).</summary>
    public const string AnalyzePassNetwork = "Analyze.PassNetwork";

    /// <summary>Analyze: set-piece table header.</summary>
    public const string AnalyzeSetPiecesHeader = "Analyze.SetPieces.Header";

    /// <summary>Analyze: set-piece table rows.</summary>
    public const string AnalyzeSetPieces = "Analyze.SetPieces";

    /// <summary>Analyze: number of events in the table.</summary>
    public const string AnalyzeEventsCount = "Analyze.Events.Count";

    /// <summary>Analyze: the event table.</summary>
    public const string AnalyzeEvents = "Analyze.Events";

    /// <summary>Analyze: open the selected event in the video.</summary>
    public const string AnalyzeEventsOpen = "Analyze.Events.Open";

    /// <summary>Analyze: technical detail of a failure (not translated).</summary>
    public const string AnalyzeErrorDetail = "Analyze.ErrorDetail";

    /// <summary>Analyze: message when a jump to the video failed.</summary>
    public const string AnalyzeJumpMessage = "Analyze.JumpMessage";

    /// <summary>Analyze: header row of the event table (it holds the sort buttons).</summary>
    public const string AnalyzeEventsHeader = "Analyze.Events.Header";

    /// <summary>Analyze: sort the event table by half.</summary>
    public const string AnalyzeSortHalf = "Analyze.Events.Sort.Half";

    /// <summary>Analyze: sort the event table by clock.</summary>
    public const string AnalyzeSortClock = "Analyze.Events.Sort.Clock";

    /// <summary>Analyze: sort the event table by frame.</summary>
    public const string AnalyzeSortFrame = "Analyze.Events.Sort.Frame";

    /// <summary>Analyze: sort the event table by team.</summary>
    public const string AnalyzeSortTeam = "Analyze.Events.Sort.Team";

    /// <summary>Analyze: sort the event table by player.</summary>
    public const string AnalyzeSortPlayer = "Analyze.Events.Sort.Player";

    /// <summary>Analyze: sort the event table by label.</summary>
    public const string AnalyzeSortLabel = "Analyze.Events.Sort.Label";

    /// <summary>Analyze: sort the event table by kind.</summary>
    public const string AnalyzeSortKind = "Analyze.Events.Sort.Kind";

    /// <summary>Analyze: sort the event table by outcome.</summary>
    public const string AnalyzeSortOutcome = "Analyze.Events.Sort.Outcome";

    /// <summary>Team card part id: Analyze.Card.Row&lt;index&gt;.&lt;part&gt; (Title, Lines).</summary>
    public static string AnalyzeCard(int index, string part) => $"Analyze.Card.Row{index}.{part}";

    /// <summary>Team card line value id: Analyze.Card.Row&lt;index&gt;.Line.&lt;key&gt;.</summary>
    public static string AnalyzeCardLine(int index, string key) => $"Analyze.Card.Row{index}.Line.{key}";

    /// <summary>Set-piece row id: Analyze.SetPieces.Row&lt;index&gt;.&lt;part&gt;.</summary>
    public static string AnalyzeSetPiece(int index, string part) => $"Analyze.SetPieces.Row{index}.{part}";

}
