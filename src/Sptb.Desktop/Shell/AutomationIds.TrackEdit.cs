namespace Sptb.Desktop.Shell;

/// <summary>AutomationIds of the track editing panels of the Review Tracks page (T18b). One block, kept apart from the rest of <see cref="AutomationIds"/>.</summary>
public static partial class AutomationIds
{
    /// <summary>Review edit: text shown when no track is selected.</summary>
    public const string ReviewEditNone = "Review.Edit.None";

    /// <summary>Review edit: selected track, its id.</summary>
    public const string ReviewEditInfoId = "Review.Edit.Info.Id";

    /// <summary>Review edit: selected track, its frame span.</summary>
    public const string ReviewEditInfoSpan = "Review.Edit.Info.Span";

    /// <summary>Review edit: selected track, its role.</summary>
    public const string ReviewEditInfoRole = "Review.Edit.Info.Role";

    /// <summary>Review edit: selected track, its team.</summary>
    public const string ReviewEditInfoTeam = "Review.Edit.Info.Team";

    /// <summary>Review edit: selected track, its player.</summary>
    public const string ReviewEditInfoPlayer = "Review.Edit.Info.Player";

    /// <summary>Review edit: selected track, who set its identity.</summary>
    public const string ReviewEditInfoSource = "Review.Edit.Info.Source";

    /// <summary>Review edit: selected track, whether it needs review.</summary>
    public const string ReviewEditInfoReview = "Review.Edit.Info.Review";

    /// <summary>Review edit: line about the second track of a merge.</summary>
    public const string ReviewEditSecond = "Review.Edit.Second";

    /// <summary>Review edit: use the selected track as the second track button.</summary>
    public const string ReviewEditPickSecond = "Review.Edit.PickSecond";

    /// <summary>Review edit: clear the second track button.</summary>
    public const string ReviewEditClearSecond = "Review.Edit.ClearSecond";

    /// <summary>Review edit: merge button.</summary>
    public const string ReviewEditMerge = "Review.Edit.Merge";

    /// <summary>Review edit: split at the presented frame button.</summary>
    public const string ReviewEditSplit = "Review.Edit.Split";

    /// <summary>Review edit: delete track button.</summary>
    public const string ReviewEditDelete = "Review.Edit.Delete";

    /// <summary>Review edit: undo button.</summary>
    public const string ReviewEditUndo = "Review.Edit.Undo";

    /// <summary>Review edit: redo button.</summary>
    public const string ReviewEditRedo = "Review.Edit.Redo";

    /// <summary>Review edit: role combo box.</summary>
    public const string ReviewEditRole = "Review.Edit.Role";

    /// <summary>Review edit: team combo box.</summary>
    public const string ReviewEditTeam = "Review.Edit.Team";

    /// <summary>Review edit: shirt number box.</summary>
    public const string ReviewEditShirt = "Review.Edit.Shirt";

    /// <summary>Review edit: find player by shirt number button.</summary>
    public const string ReviewEditShirtApply = "Review.Edit.ShirtApply";

    /// <summary>Review edit: notice (what was done, or what was not found).</summary>
    public const string ReviewEditNotice = "Review.Edit.Notice";

    /// <summary>Review edit: error text.</summary>
    public const string ReviewEditError = "Review.Edit.Error";

    /// <summary>Review edit: error detail text.</summary>
    public const string ReviewEditErrorDetail = "Review.Edit.ErrorDetail";

    /// <summary>Review edit: how many entries wait for a look.</summary>
    public const string ReviewEditReviewCount = "Review.Edit.Review.Count";

    /// <summary>Review edit: the list of entries that need review.</summary>
    public const string ReviewEditReviewList = "Review.Edit.Review.List";

    /// <summary>Review edit: text shown when nothing needs review.</summary>
    public const string ReviewEditReviewEmpty = "Review.Edit.Review.Empty";

    /// <summary>Review edit: text about the CV colour groups (no run, or groups unknown).</summary>
    public const string ReviewGroupsStatus = "Review.Groups.Status";

    /// <summary>Review edit: colour swatch of group A.</summary>
    public const string ReviewGroupsSwatchA = "Review.Groups.SwatchA";

    /// <summary>Review edit: colour swatch of group B.</summary>
    public const string ReviewGroupsSwatchB = "Review.Groups.SwatchB";

    /// <summary>Review edit: text about group A (tracks, colour).</summary>
    public const string ReviewGroupsTextA = "Review.Groups.TextA";

    /// <summary>Review edit: text about group B (tracks, colour).</summary>
    public const string ReviewGroupsTextB = "Review.Groups.TextB";

    /// <summary>Review edit: team of group A combo box.</summary>
    public const string ReviewGroupsTeamA = "Review.Groups.TeamA";

    /// <summary>Review edit: team of group B combo box.</summary>
    public const string ReviewGroupsTeamB = "Review.Groups.TeamB";

    /// <summary>Review edit: save the colour group mapping button.</summary>
    public const string ReviewGroupsApply = "Review.Groups.Apply";

    /// <summary>Review edit: swap groups A and B button.</summary>
    public const string ReviewGroupsSwap = "Review.Groups.Swap";

    /// <summary>Review edit: note that a person's own team choice is never changed.</summary>
    public const string ReviewGroupsHint = "Review.Groups.Hint";

    /// <summary>Part of a review list row: its text.</summary>
    public static readonly string ReviewRowPartText = "Text";

    /// <summary>Part of a review list row: go to the frame.</summary>
    public static readonly string ReviewRowPartJump = "Jump";

    /// <summary>Part of a review list row: mark as checked.</summary>
    public static readonly string ReviewRowPartDismiss = "Dismiss";

    /// <summary>Part of a review list row: accept the proposal.</summary>
    public static readonly string ReviewRowPartAccept = "Accept";

    /// <summary>Part of a review list row: reject the proposal.</summary>
    public static readonly string ReviewRowPartReject = "Reject";

    /// <summary>Id of a part of a review list row: <c>Review.Edit.Row&lt;index&gt;.&lt;part&gt;</c> (the parts are the <c>ReviewRowPart...</c> values).</summary>
    public static string ReviewEditRow(int index, string part) => $"Review.Edit.Row{index}.{part}";
}
