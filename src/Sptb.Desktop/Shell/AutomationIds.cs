// Policy adapted from SportScout v2 docs/testing/automation-ids.md + src/SportScout.Presentation/Navigation/AutomationIds.cs (read-only reference, C:\dev\SportScout).
using System.Text.RegularExpressions;

namespace Sptb.Desktop.Shell;

/// <summary>
/// Every AutomationId of the desktop app (AGENTS.md rule 10). Policy, enforced by <c>tests/Sptb.Desktop.Tests/AutomationIdPolicyTests.cs</c>:
/// <list type="number">
/// <item><b>Shape:</b> <c>Area.Part[.Part…]</c>, at least two parts, each PascalCase ASCII (<c>[A-Z][A-Za-z0-9]*</c>); never UI text, never Thai.</item>
/// <item><b>Area:</b> the first part is one of <see cref="Areas"/>.</item>
/// <item><b>One place:</b> every literal id in XAML is a constant here and every constant is used; tests name ids from here, never by hand.</item>
/// <item><b>Who needs one:</b> every window, every control a person can operate (button, text box, combo box, radio/toggle button…), every control of our own
/// (custom element in XAML), and every status text a test reads.</item>
/// <item><b>Binding-built ids</b> come only from the builders below and are listed (with the reason) in the policy test.</item>
/// <item><b>Name is not the id:</b> <c>AutomationProperties.Name</c> is the translated text; tests never find a control by it, so they run in Thai and English.</item>
/// </list>
/// </summary>
public static partial class AutomationIds
{
    /// <summary>Main window.</summary>
    public const string ShellWindow = "Shell.Window";

    /// <summary>Title of the current page in the header.</summary>
    public const string ShellPageTitle = "Shell.PageTitle";

    /// <summary>Dark/light theme switch.</summary>
    public const string ShellThemeToggle = "Shell.ThemeToggle";

    /// <summary>Thai/English switch.</summary>
    public const string ShellLanguageToggle = "Shell.LanguageToggle";

    /// <summary>Host of the current page.</summary>
    public const string ShellContent = "Shell.Content";

    /// <summary>Bottom page bar (its items are <see cref="NavPage"/>).</summary>
    public const string NavBar = "Nav.Bar";

    /// <summary>Status bar: project name.</summary>
    public const string StatusProject = "Status.Project";

    /// <summary>Status bar: presented frame.</summary>
    public const string StatusFrame = "Status.Frame";

    /// <summary>Status bar: time of the presented frame.</summary>
    public const string StatusTimecode = "Status.Timecode";

    /// <summary>Status bar: GPU in use (placeholder until T15).</summary>
    public const string StatusGpu = "Status.Gpu";

    /// <summary>Status bar: which player is in use.</summary>
    public const string StatusPlayer = "Status.Player";

    /// <summary>Import page host.</summary>
    public const string PageImport = "Page.Import";

    /// <summary>Scroll area of the import page.</summary>
    public const string PageImportScroll = "Page.Import.Scroll";

    /// <summary>Placeholder page title.</summary>
    public const string PagePlaceholderTitle = "Page.Placeholder.Title";

    /// <summary>Placeholder page text (which task fills the page).</summary>
    public const string PagePlaceholderBody = "Page.Placeholder.Body";

    /// <summary>Note on a video page (which tasks complete it).</summary>
    public const string PageVideoNote = "Page.Video.Note";

    /// <summary>Import: choose file.</summary>
    public const string ImportChooseFile = "Import.ChooseFile";

    /// <summary>Import: cancel reading.</summary>
    public const string ImportCancel = "Import.Cancel";

    /// <summary>Import: progress while reading.</summary>
    public const string ImportProgress = "Import.Progress";

    /// <summary>Import: status line.</summary>
    public const string ImportStatus = "Import.Status";

    /// <summary>Import: technical detail of a failure (second line, not translated).</summary>
    public const string ImportErrorDetail = "Import.ErrorDetail";

    /// <summary>Import: note that the player is simulated.</summary>
    public const string ImportSimulatedNote = "Import.SimulatedNote";

    /// <summary>Import: file path.</summary>
    public const string ImportInfoFile = "Import.Info.File";

    /// <summary>Import: picture size.</summary>
    public const string ImportInfoSize = "Import.Info.Size";

    /// <summary>Import: frame rate.</summary>
    public const string ImportInfoFrameRate = "Import.Info.FrameRate";

    /// <summary>Import: frame count.</summary>
    public const string ImportInfoFrameCount = "Import.Info.FrameCount";

    /// <summary>Import: duration.</summary>
    public const string ImportInfoDuration = "Import.Info.Duration";

    /// <summary>Import: stream time base.</summary>
    public const string ImportInfoTimeBase = "Import.Info.TimeBase";

    /// <summary>Import: shortened PTS SHA-256 (full value in the tooltip).</summary>
    public const string ImportInfoPtsHash = "Import.Info.PtsHash";

    /// <summary>Import: whether the video ID is a full hash of the file.</summary>
    public const string ImportInfoVideoIdCheck = "Import.Info.VideoIdCheck";

    /// <summary>Import: frame-index progress in percent.</summary>
    public const string ImportProgressText = "Import.ProgressText";

    /// <summary>Import: CFR/VFR.</summary>
    public const string ImportInfoRateMode = "Import.Info.RateMode";

    /// <summary>Import: video ID.</summary>
    public const string ImportInfoVideoId = "Import.Info.VideoId";

    /// <summary>Video: the picture.</summary>
    public const string VideoImage = "Video.Image";

    /// <summary>Video: message when there is no picture.</summary>
    public const string VideoMessage = "Video.Message";

    /// <summary>Video: play/pause.</summary>
    public const string VideoPlayPause = "Video.PlayPause";

    /// <summary>Video: one frame back.</summary>
    public const string VideoStepBack = "Video.StepBack";

    /// <summary>Video: one frame forward.</summary>
    public const string VideoStepForward = "Video.StepForward";

    /// <summary>Video: ten frames back.</summary>
    public const string VideoStepBack10 = "Video.StepBack10";

    /// <summary>Video: ten frames forward.</summary>
    public const string VideoStepForward10 = "Video.StepForward10";

    /// <summary>Video: speed choice.</summary>
    public const string VideoSpeed = "Video.Speed";

    /// <summary>Video: typed frame number.</summary>
    public const string VideoFrameInput = "Video.FrameInput";

    /// <summary>Video: go to the typed frame.</summary>
    public const string VideoGo = "Video.Go";

    /// <summary>Video: "Frame n / count" of the presented frame.</summary>
    public const string VideoFrameText = "Video.FrameText";

    /// <summary>Video: message for a typed frame that cannot be shown.</summary>
    public const string VideoInputError = "Video.InputError";

    /// <summary>Video: translated message of a player failure.</summary>
    public const string VideoError = "Video.Error";

    /// <summary>Video: technical detail of a player failure.</summary>
    public const string VideoErrorDetail = "Video.ErrorDetail";

    /// <summary>Gets the registered areas (first part of every id).</summary>
    public static IReadOnlyList<string> Areas { get; } = ["Shell", "Nav", "Status", "Page", "Import", "Video"];

    /// <summary>Id of a page-bar item: <c>Nav.Page.&lt;WorkspaceId&gt;</c>.</summary>
    public static string NavPage(WorkspaceId id) => $"Nav.Page.{id}";

    /// <summary>Id of a page host: <c>Page.&lt;WorkspaceId&gt;</c>.</summary>
    public static string Page(WorkspaceId id) => $"Page.{id}";

    /// <summary>Id of the video surface on a page: <c>Page.&lt;WorkspaceId&gt;.Video</c>.</summary>
    public static string PageVideo(WorkspaceId id) => $"Page.{id}.Video";

    /// <summary>True when <paramref name="id"/> follows the policy.</summary>
    public static bool IsWellFormed(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return false;
        }

        var parts = id.Split('.');
        return parts.Length >= 2 && Areas.Contains(parts[0], StringComparer.Ordinal) && parts.All(p => Part().IsMatch(p));
    }

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$")]
    private static partial Regex Part();
}
