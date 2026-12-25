namespace Sptb.Desktop.Shell;

public static partial class AutomationIds
{
    /// <summary>Tag: opens the fill-from-CV panel.</summary>
    public const string TagEventFillOpen = "Tag.EventFill.Open";

    /// <summary>Tag: the fill-from-CV panel.</summary>
    public const string TagEventFillPanel = "Tag.EventFill";

    /// <summary>Tag: fill panel close button.</summary>
    public const string TagEventFillClose = "Tag.EventFill.Close";

    /// <summary>Tag: fill panel check-again button.</summary>
    public const string TagEventFillRefresh = "Tag.EventFill.Refresh";

    /// <summary>Tag: fill panel save button.</summary>
    public const string TagEventFillSave = "Tag.EventFill.Save";

    /// <summary>Tag: fill panel recompute check box.</summary>
    public const string TagEventFillRecompute = "Tag.EventFill.Recompute";

    /// <summary>Tag: fill panel state or result line.</summary>
    public const string TagEventFillMessage = "Tag.EventFill.Message";

    /// <summary>Tag: fill panel counts.</summary>
    public const string TagEventFillSummary = "Tag.EventFill.Summary";

    /// <summary>Tag: fill panel scrolling counts.</summary>
    public const string TagEventFillSummaryScroll = "Tag.EventFill.SummaryScroll";

    /// <summary>Tag: fill panel list of events.</summary>
    public const string TagEventFillList = "Tag.EventFill.List";

    /// <summary>Tag: mini-pitch note that CV filled the location.</summary>
    public const string TagMiniPitchCvFilled = "Tag.MiniPitch.CvFilled";

    /// <summary>Id of row <paramref name="index"/> of the fill list.</summary>
    public static string TagEventFillRow(int index) => $"Tag.EventFill.Row{index}";

    /// <summary>Id of the ask-CV button of a row.</summary>
    public static string TagEventFillAsk(int index) => $"Tag.EventFill.Row{index}.Ask";

    /// <summary>Id of a player button of a row.</summary>
    public static string TagEventFillSuggestion(int index, int suggestion) => $"Tag.EventFill.Row{index}.Player{suggestion}";

    /// <summary>Id of the list of player buttons of a row.</summary>
    public static string TagEventFillSuggestions(int index) => $"Tag.EventFill.Row{index}.Players";
}
