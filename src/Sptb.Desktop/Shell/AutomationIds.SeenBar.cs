namespace Sptb.Desktop.Shell;

/// <summary>AutomationIds of the "seen" bars of the Review Tracks page (T39).</summary>
public static partial class AutomationIds
{
    /// <summary>Seen bar: the bar of the selected track.</summary>
    public const string ReviewSeenSelectedBar = "Review.Seen.Selected.Bar";

    /// <summary>Seen bar: the shown range of frames.</summary>
    public const string ReviewSeenRange = "Review.Seen.Range";

    /// <summary>Seen bar: text shown when the selected track is not in the range.</summary>
    public const string ReviewSeenOutside = "Review.Seen.Outside";

    /// <summary>Seen bar: share seen.</summary>
    public const string ReviewSeenShareSeen = "Review.Seen.Share.Seen";

    /// <summary>Seen bar: share filled in.</summary>
    public const string ReviewSeenShareFilled = "Review.Seen.Share.Filled";

    /// <summary>Seen bar: share edited by a person.</summary>
    public const string ReviewSeenShareEdited = "Review.Seen.Share.Edited";

    /// <summary>Seen bar: share missing or unknown.</summary>
    public const string ReviewSeenShareMissing = "Review.Seen.Share.Missing";

    /// <summary>Seen bar: number of gaps.</summary>
    public const string ReviewSeenGaps = "Review.Seen.Gaps";

    /// <summary>Seen bar: longest gap.</summary>
    public const string ReviewSeenLongest = "Review.Seen.Longest";

    /// <summary>Seen bar: previous gap button.</summary>
    public const string ReviewSeenPrevious = "Review.Seen.Previous";

    /// <summary>Seen bar: next gap button.</summary>
    public const string ReviewSeenNext = "Review.Seen.Next";

    /// <summary>Seen bar: status (reading, searching, no gap, could not read).</summary>
    public const string ReviewSeenStatus = "Review.Seen.Status";

    /// <summary>Seen bar: legend swatch "seen".</summary>
    public const string ReviewSeenLegendSeen = "Review.Seen.Legend.Seen";

    /// <summary>Seen bar: legend swatch "filled in".</summary>
    public const string ReviewSeenLegendFilled = "Review.Seen.Legend.Filled";

    /// <summary>Seen bar: legend swatch "missing or unknown".</summary>
    public const string ReviewSeenLegendMissing = "Review.Seen.Legend.Missing";

    /// <summary>Seen bar: legend swatch "edited by a person".</summary>
    public const string ReviewSeenLegendEdited = "Review.Seen.Legend.Edited";

    /// <summary>Seen bar: legend swatch "outside the track".</summary>
    public const string ReviewSeenLegendOutside = "Review.Seen.Legend.Outside";

    /// <summary>Seen bar: the list of all tracks in the range.</summary>
    public const string ReviewSeenList = "Review.Seen.List";

    /// <summary>Seen bar: status of the list (empty, reading, could not read).</summary>
    public const string ReviewSeenListStatus = "Review.Seen.ListStatus";

    /// <summary>Part of a list row: the track's name.</summary>
    public static readonly string ReviewSeenRowPartLabel = "Label";

    /// <summary>Part of a list row: the bar.</summary>
    public static readonly string ReviewSeenRowPartBar = "Bar";

    /// <summary>Part of a list row: the share seen.</summary>
    public static readonly string ReviewSeenRowPartSeen = "Seen";

    /// <summary>Id of a part of a list row: <c>Review.Seen.Row&lt;index&gt;.&lt;part&gt;</c>.</summary>
    public static string ReviewSeenRow(int index, string part) => $"Review.Seen.Row{index}.{part}";
}
