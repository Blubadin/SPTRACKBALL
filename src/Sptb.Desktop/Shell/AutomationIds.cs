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

    /// <summary>Import: add the shown video to the open project.</summary>
    public const string ImportAddToProject = "Import.AddToProject";

    /// <summary>Import: why the video cannot be added yet.</summary>
    public const string ImportAddHint = "Import.AddHint";

    /// <summary>Project section of the Import page (our own control).</summary>
    public const string ProjectPanel = "Project.Panel";

    /// <summary>Project: new project.</summary>
    public const string ProjectNew = "Project.New";

    /// <summary>Project: open project.</summary>
    public const string ProjectOpen = "Project.Open";

    /// <summary>Project: close project.</summary>
    public const string ProjectClose = "Project.Close";

    /// <summary>Project: cancel the video check.</summary>
    public const string ProjectCancel = "Project.Cancel";

    /// <summary>Project: name of the open project.</summary>
    public const string ProjectName = "Project.Name";

    /// <summary>Project: path of the open project file.</summary>
    public const string ProjectPath = "Project.Path";

    /// <summary>Project: status line.</summary>
    public const string ProjectStatus = "Project.Status";

    /// <summary>Project: translated message of a failure.</summary>
    public const string ProjectError = "Project.Error";

    /// <summary>Project: technical detail of a failure.</summary>
    public const string ProjectErrorDetail = "Project.ErrorDetail";

    /// <summary>Project: warning that the folder could not be judged.</summary>
    public const string ProjectLocationWarning = "Project.LocationWarning";

    /// <summary>Project: the offered folder outside OneDrive.</summary>
    public const string ProjectSuggestion = "Project.Suggestion";

    /// <summary>Project: create the refused project in the offered folder.</summary>
    public const string ProjectUseSuggested = "Project.UseSuggested";

    /// <summary>Project: progress of the video check.</summary>
    public const string ProjectProgress = "Project.Progress";

    /// <summary>Project: progress text of the video check.</summary>
    public const string ProjectProgressText = "Project.ProgressText";

    /// <summary>Project: the recent-project list.</summary>
    public const string ProjectRecentList = "Project.Recent";

    /// <summary>Project: text when there are no recent projects.</summary>
    public const string ProjectRecentNone = "Project.RecentNone";

    /// <summary>Project: the list of videos bound to the open project.</summary>
    public const string ProjectVideos = "Project.Videos";

    /// <summary>Project: text when the project has no video yet.</summary>
    public const string ProjectNoVideos = "Project.NoVideos";

    /// <summary>Project: warning that the video just added has a variable frame rate.</summary>
    public const string ProjectVfrNotice = "Project.VfrNotice";

    /// <summary>Last part of a video row id: the open button.</summary>
    public static readonly string ProjectVideoPartOpen = "Open";

    /// <summary>Last part of a video row id: the locate button.</summary>
    public static readonly string ProjectVideoPartLocate = "Locate";

    /// <summary>Last part of a video row id: the file status text.</summary>
    public static readonly string ProjectVideoPartStatus = "Status";

    /// <summary>Last part of a video row id: the video id box.</summary>
    public static readonly string ProjectVideoPartVideoId = "VideoId";

    /// <summary>Last part of a video row id: the file path text.</summary>
    public static readonly string ProjectVideoPartPath = "Path";

    /// <summary>Last part of a video row id: the summary text.</summary>
    public static readonly string ProjectVideoPartSummary = "Summary";

    /// <summary>Last part of a video row id: the variable-frame-rate warning.</summary>
    public static readonly string ProjectVideoPartVfr = "Vfr";

    /// <summary>Import: workspace tab control.</summary>
    public const string ImportTabs = "Import.Tabs";

    /// <summary>Import: video and project tab.</summary>
    public const string ImportTabVideo = "Import.Tab.Video";

    /// <summary>Import: match setup tab.</summary>
    public const string ImportTabMatchSetup = "Import.Tab.MatchSetup";

    /// <summary>Import: match setup control.</summary>
    public const string ImportMatchSetup = "Import.MatchSetup";

    /// <summary>Match setup: scroll viewer.</summary>
    public const string MatchScroll = "Match.Scroll";

    /// <summary>Match setup: match title input.</summary>
    public const string MatchTitle = "Match.Title";

    /// <summary>Match setup: match date input.</summary>
    public const string MatchDate = "Match.Date";

    /// <summary>Match setup: competition input.</summary>
    public const string MatchCompetition = "Match.Competition";

    /// <summary>Match setup: venue input.</summary>
    public const string MatchVenue = "Match.Venue";

    /// <summary>Match setup: pitch length input.</summary>
    public const string MatchPitchLength = "Match.PitchLength";

    /// <summary>Match setup: pitch width input.</summary>
    public const string MatchPitchWidth = "Match.PitchWidth";

    /// <summary>Match setup: confirm standard 105x68 pitch button.</summary>
    public const string MatchPitchStandard = "Match.PitchStandard";

    /// <summary>Match setup: pitch assumed/confirmed status text.</summary>
    public const string MatchPitchStatus = "Match.PitchStatus";

    /// <summary>Match setup: save match setup button.</summary>
    public const string MatchSave = "Match.Save";

    /// <summary>Match setup: status text.</summary>
    public const string MatchStatus = "Match.Status";

    /// <summary>Match setup: error text.</summary>
    public const string MatchError = "Match.Error";

    /// <summary>Match setup: error detail text.</summary>
    public const string MatchErrorDetail = "Match.ErrorDetail";

    /// <summary>Match setup: saved teams library combo box.</summary>
    public const string MatchSavedTeamsList = "Match.SavedTeams.List";

    /// <summary>Match setup: load saved team into home button.</summary>
    public const string MatchSavedTeamsLoadHome = "Match.SavedTeams.LoadHome";

    /// <summary>Match setup: load saved team into away button.</summary>
    public const string MatchSavedTeamsLoadAway = "Match.SavedTeams.LoadAway";

    /// <summary>Match setup: remove saved team button.</summary>
    public const string MatchSavedTeamsDelete = "Match.SavedTeams.Delete";

    /// <summary>Match setup: home team editor control.</summary>
    public const string MatchHomeTeam = "Match.Home";

    /// <summary>Match setup: away team editor control.</summary>
    public const string MatchAwayTeam = "Match.Away";

    /// <summary>Match setup: custom colour picker control.</summary>
    public const string MatchColorPicker = "Match.ColorPicker";

    /// <summary>Match setup: close colour picker button.</summary>
    public const string MatchColorPickerClose = "Match.ColorPicker.Close";

    /// <summary>Match setup: cancel eyedropper button.</summary>
    public const string MatchEyedropperCancel = "Match.Eyedropper.Cancel";

    /// <summary>Match setup: embedded video surface for frame eyedropper and period checking.</summary>
    public const string MatchVideoSurface = "Match.Video.Surface";

    /// <summary>Match setup: periods list.</summary>
    public const string MatchPeriodsList = "Match.Periods.List";

    /// <summary>Match setup: add period button.</summary>
    public const string MatchPeriodAdd = "Match.Period.Add";

    /// <summary>Colour picker: saturation-value square image.</summary>
    public const string ColorSvImage = "Color.SvImage";

    /// <summary>Colour picker: hue bar image.</summary>
    public const string ColorHueImage = "Color.HueImage";

    /// <summary>Colour picker: hex input box.</summary>
    public const string ColorHexInput = "Color.HexInput";

    /// <summary>Colour picker: red channel input box.</summary>
    public const string ColorRedInput = "Color.RedInput";

    /// <summary>Colour picker: green channel input box.</summary>
    public const string ColorGreenInput = "Color.GreenInput";

    /// <summary>Colour picker: blue channel input box.</summary>
    public const string ColorBlueInput = "Color.BlueInput";

    /// <summary>Tag: template selector combo.</summary>
    public const string TagTemplateSelect = "Tag.TemplateSelect";
    /// <summary>Tag: F2 page toggle button.</summary>
    public const string TagPageNext = "Tag.PageNext";
    /// <summary>Tag: current button page text.</summary>
    public const string TagPageIndicator = "Tag.PageIndicator";
    /// <summary>Tag: edit template button.</summary>
    public const string TagEditTemplate = "Tag.EditTemplate";
    /// <summary>Tag: key bindings dialog button.</summary>
    public const string TagKeyBindings = "Tag.KeyBindings";
    /// <summary>Tag: key map overlay toggle button.</summary>
    public const string TagKeyMapToggle = "Tag.KeyMapToggle";
    /// <summary>Tag: undo button.</summary>
    public const string TagUndo = "Tag.Undo";
    /// <summary>Tag: redo button.</summary>
    public const string TagRedo = "Tag.Redo";
    /// <summary>Tag: match status text.</summary>
    public const string TagMatchStatus = "Tag.MatchStatus";
    /// <summary>Tag: draft team selector.</summary>
    public const string TagTeamSelect = "Tag.TeamSelect";
    /// <summary>Tag: draft player selector.</summary>
    public const string TagPlayerSelect = "Tag.PlayerSelect";
    /// <summary>Tag: status/warning text.</summary>
    public const string TagStatus = "Tag.Status";
    /// <summary>Tag: code button grid items control.</summary>
    public const string TagButtonGrid = "Tag.ButtonGrid";
    /// <summary>Tag: outcome picker panel.</summary>
    public const string TagOutcomePicker = "Tag.OutcomePicker";
    /// <summary>Tag: outcome picker items list.</summary>
    public const string TagOutcomeList = "Tag.OutcomeList";
    /// <summary>Tag: outcome picker confirm button.</summary>
    public const string TagOutcomeConfirm = "Tag.OutcomeConfirm";
    /// <summary>Tag: outcome picker unknown button.</summary>
    public const string TagOutcomeUnknown = "Tag.OutcomeUnknown";
    /// <summary>Tag: missing events list.</summary>
    public const string TagMissingList = "Tag.MissingList";
    /// <summary>Tag: recent events toggle button.</summary>
    public const string TagRecentToggle = "Tag.RecentToggle";
    /// <summary>Tag: recent events list.</summary>
    public const string TagRecentList = "Tag.RecentList";
    /// <summary>Tag: key map overlay close button.</summary>
    public const string TagKeyMapClose = "Tag.KeyMapClose";
    /// <summary>Tag: key map list.</summary>
    public const string TagKeyMapList = "Tag.KeyMapList";
    /// <summary>Tag: warning bar shown when the gamepad is lost.</summary>
    public const string TagPadBanner = "Tag.PadBanner";
    /// <summary>Tag: on-screen gamepad map (group headings and face buttons).</summary>
    public const string TagPadMapList = "Tag.PadMapList";
    /// <summary>Tag: opens the gamepad settings.</summary>
    public const string TagPadSettings = "Tag.PadSettings";
    /// <summary>Tag: gamepad settings command list.</summary>
    public const string TagPadSettingsList = "Tag.PadSettingsList";
    /// <summary>Tag: gamepad settings Change button.</summary>
    public const string TagPadSettingsChange = "Tag.PadSettingsChange";
    /// <summary>Tag: gamepad settings button that stops waiting for a gamepad button.</summary>
    public const string TagPadSettingsCancelCapture = "Tag.PadSettingsCancelCapture";
    /// <summary>Tag: gamepad settings button that swaps the teams of the two gamepads.</summary>
    public const string TagPadSettingsSwapTeams = "Tag.PadSettingsSwapTeams";
    /// <summary>Tag: gamepad settings Reset defaults button.</summary>
    public const string TagPadSettingsReset = "Tag.PadSettingsReset";
    /// <summary>Tag: gamepad settings Close button.</summary>
    public const string TagPadSettingsClose = "Tag.PadSettingsClose";
    /// <summary>Tag: gamepad settings message about the last change.</summary>
    public const string TagPadSettingsFeedback = "Tag.PadSettingsFeedback";
    /// <summary>Tag: gamepad settings text saying which gamepad tags which team.</summary>
    public const string TagPadSettingsTeams = "Tag.PadSettingsTeams";
    /// <summary>Tag: panel naming the team and draft player of each gamepad (shown while two are connected).</summary>
    public const string TagPadLanes = "Tag.PadLanes";
    /// <summary>Tag: key rebind dialog command list.</summary>
    public const string TagRebindList = "Tag.RebindList";
    /// <summary>Tag: key rebind dialog change key button.</summary>
    public const string TagRebindChange = "Tag.RebindChange";
    /// <summary>Tag: key rebind dialog feedback text.</summary>
    public const string TagRebindFeedback = "Tag.RebindFeedback";
    /// <summary>Tag: key rebind conflict text.</summary>
    public const string TagRebindConflictText = "Tag.RebindConflictText";
    /// <summary>Tag: key rebind Swap button.</summary>
    public const string TagRebindSwap = "Tag.RebindSwap";
    /// <summary>Tag: key rebind Replace button.</summary>
    public const string TagRebindReplace = "Tag.RebindReplace";
    /// <summary>Tag: key rebind Cancel button.</summary>
    public const string TagRebindCancel = "Tag.RebindCancel";
    /// <summary>Tag: key rebind Reset defaults button.</summary>
    public const string TagRebindReset = "Tag.RebindReset";
    /// <summary>Tag: key rebind Close button.</summary>
    public const string TagRebindClose = "Tag.RebindClose";
    /// <summary>Tag: template editor custom name text box.</summary>
    public const string TagEditorName = "Tag.EditorName";
    /// <summary>Tag: template editor button list.</summary>
    public const string TagEditorList = "Tag.EditorList";
    /// <summary>Tag: template editor scroll viewer.</summary>
    public const string TagEditorScroll = "Tag.EditorScroll";
    /// <summary>Tag: template editor add button.</summary>
    public const string TagEditorAdd = "Tag.EditorAdd";
    /// <summary>Tag: template editor error text.</summary>
    public const string TagEditorError = "Tag.EditorError";
    /// <summary>Tag: template editor save button.</summary>
    public const string TagEditorSave = "Tag.EditorSave";
    /// <summary>Tag: template editor cancel button.</summary>
    public const string TagEditorCancel = "Tag.EditorCancel";

    /// <summary>Tag: mini-pitch location picker control.</summary>
    public const string TagMiniPitch = "Tag.MiniPitch";
    /// <summary>Tag: mini-pitch header title.</summary>
    public const string TagMiniPitchTitle = "Tag.MiniPitch.Title";
    /// <summary>Tag: mini-pitch assumed 105x68 badge.</summary>
    public const string TagMiniPitchAssumedBadge = "Tag.MiniPitch.AssumedBadge";
    /// <summary>Tag: mini-pitch confirmed dimensions text.</summary>
    public const string TagMiniPitchDimensions = "Tag.MiniPitch.Dimensions";
    /// <summary>Tag: mini-pitch team attacking direction text.</summary>
    public const string TagMiniPitchDirection = "Tag.MiniPitch.DirectionText";
    /// <summary>Tag: mini-pitch interactive canvas.</summary>
    public const string TagMiniPitchCanvas = "Tag.MiniPitch.Canvas";
    /// <summary>Tag: mini-pitch cursor coordinate readout.</summary>
    public const string TagMiniPitchCursor = "Tag.MiniPitch.CursorText";
    /// <summary>Tag: mini-pitch confirm button.</summary>
    public const string TagMiniPitchConfirm = "Tag.MiniPitch.Confirm";
    /// <summary>Tag: mini-pitch skip button.</summary>
    public const string TagMiniPitchSkip = "Tag.MiniPitch.Skip";

    /// <summary>Tag: splitter between video surface and timeline.</summary>
    public const string TagTimelineSplitter = "Tag.TimelineSplitter";
    /// <summary>Tag: timeline user control.</summary>
    public const string TagTimeline = "Tag.Timeline";
    /// <summary>Tag: timeline group by code toggle button.</summary>
    public const string TagTimelineGroupCode = "Tag.Timeline.GroupCode";
    /// <summary>Tag: timeline group by team toggle button.</summary>
    public const string TagTimelineGroupTeam = "Tag.Timeline.GroupTeam";
    /// <summary>Tag: timeline zoom out button.</summary>
    public const string TagTimelineZoomOut = "Tag.Timeline.ZoomOut";
    /// <summary>Tag: timeline zoom fit button.</summary>
    public const string TagTimelineZoomFit = "Tag.Timeline.ZoomFit";
    /// <summary>Tag: timeline zoom in button.</summary>
    public const string TagTimelineZoomIn = "Tag.Timeline.ZoomIn";
    /// <summary>Tag: timeline zoom level text.</summary>
    public const string TagTimelineZoomText = "Tag.Timeline.ZoomText";
    /// <summary>Tag: timeline filtered/total event count text.</summary>
    public const string TagTimelineCount = "Tag.Timeline.Count";
    /// <summary>Tag: timeline code filter combo.</summary>
    public const string TagTimelineFilterCode = "Tag.Timeline.FilterCode";
    /// <summary>Tag: timeline team filter combo.</summary>
    public const string TagTimelineFilterTeam = "Tag.Timeline.FilterTeam";
    /// <summary>Tag: timeline player filter combo.</summary>
    public const string TagTimelineFilterPlayer = "Tag.Timeline.FilterPlayer";
    /// <summary>Tag: timeline outcome filter combo.</summary>
    public const string TagTimelineFilterOutcome = "Tag.Timeline.FilterOutcome";
    /// <summary>Tag: timeline period filter combo.</summary>
    public const string TagTimelineFilterPeriod = "Tag.Timeline.FilterPeriod";
    /// <summary>Tag: timeline missing-only filter check box.</summary>
    public const string TagTimelineFilterMissing = "Tag.Timeline.FilterMissing";
    /// <summary>Tag: timeline clear filters button.</summary>
    public const string TagTimelineFilterClear = "Tag.Timeline.FilterClear";
    /// <summary>Tag: timeline vertical scroll viewer.</summary>
    public const string TagTimelineScroll = "Tag.Timeline.Scroll";
    /// <summary>Tag: timeline row headers items control.</summary>
    public const string TagTimelineRowHeaders = "Tag.Timeline.RowHeaders";
    /// <summary>Tag: timeline track canvas.</summary>
    public const string TagTimelineCanvas = "Tag.Timeline.Canvas";
    /// <summary>Tag: timeline horizontal scroll bar.</summary>
    public const string TagTimelineHorizontalScroll = "Tag.Timeline.HScroll";
    /// <summary>Tag: timeline selected event summary text.</summary>
    public const string TagTimelineDetailSummary = "Tag.Timeline.DetailSummary";
    /// <summary>Tag: timeline detail jump to start button.</summary>
    public const string TagTimelineDetailJump = "Tag.Timeline.DetailJump";
    /// <summary>Tag: timeline detail code combo.</summary>
    public const string TagTimelineDetailCode = "Tag.Timeline.DetailCode";
    /// <summary>Tag: timeline detail team combo.</summary>
    public const string TagTimelineDetailTeam = "Tag.Timeline.DetailTeam";
    /// <summary>Tag: timeline detail player combo.</summary>
    public const string TagTimelineDetailPlayer = "Tag.Timeline.DetailPlayer";
    /// <summary>Tag: timeline detail outcome combo.</summary>
    public const string TagTimelineDetailOutcome = "Tag.Timeline.DetailOutcome";
    /// <summary>Tag: timeline detail soft delete button.</summary>
    public const string TagTimelineDetailDelete = "Tag.Timeline.DetailDelete";

    /// <summary>Context menu item id: jump to start.</summary>
    public static readonly string TagTimelineCtxJump = "Tag.Timeline.CtxJump";
    /// <summary>Context menu item id: change code.</summary>
    public static readonly string TagTimelineCtxCode = "Tag.Timeline.CtxCode";
    /// <summary>Context menu item id: change team.</summary>
    public static readonly string TagTimelineCtxTeam = "Tag.Timeline.CtxTeam";
    /// <summary>Context menu item id: change player.</summary>
    public static readonly string TagTimelineCtxPlayer = "Tag.Timeline.CtxPlayer";
    /// <summary>Context menu item id: change outcome.</summary>
    public static readonly string TagTimelineCtxOutcome = "Tag.Timeline.CtxOutcome";
    /// <summary>Context menu item id: soft delete event.</summary>
    public static readonly string TagTimelineCtxDelete = "Tag.Timeline.CtxDelete";

    /// <summary>Review: the pitch map (mini map) drawing.</summary>
    public const string ReviewMiniMap = "Review.MiniMap";

    /// <summary>Review: the pitch map status text.</summary>
    public const string ReviewMiniMapStatus = "Review.MiniMap.Status";

    /// <summary>Review: the pitch map line about the selected track.</summary>
    public const string ReviewMiniMapSelected = "Review.MiniMap.Selected";

    /// <summary>Review: the pitch position calculation status text.</summary>
    public const string ReviewProjectionStatus = "Review.Projection.Status";

    /// <summary>Review: the pitch position calculation progress bar.</summary>
    public const string ReviewProjectionProgress = "Review.Projection.Progress";

    /// <summary>Review: stop the pitch position calculation button.</summary>
    public const string ReviewProjectionCancel = "Review.Projection.Cancel";

    /// <summary>Review: run the pitch position calculation again button.</summary>
    public const string ReviewProjectionRetry = "Review.Projection.Retry";

    /// <summary>Review: side panel scroll viewer.</summary>
    public const string ReviewScroll = "Review.Scroll";

    /// <summary>Review: overlay visibility toggle.</summary>
    public const string ReviewOverlayToggle = "Review.OverlayToggle";

    /// <summary>Review: overlay status text.</summary>
    public const string ReviewOverlayStatus = "Review.OverlayStatus";

    /// <summary>Review: bound video selector.</summary>
    public const string ReviewVideoSelect = "Review.VideoSelect";

    /// <summary>Review: open selected video in player button.</summary>
    public const string ReviewOpenVideo = "Review.OpenVideo";

    /// <summary>Review: VFR warning text.</summary>
    public const string ReviewVfrWarning = "Review.VfrWarning";

    /// <summary>Review: device selector.</summary>
    public const string ReviewDeviceSelect = "Review.DeviceSelect";

    /// <summary>Review: full video frame range radio button.</summary>
    public const string ReviewRangeFull = "Review.RangeFull";

    /// <summary>Review: custom frame range radio button.</summary>
    public const string ReviewRangeCustom = "Review.RangeCustom";

    /// <summary>Review: text that says the frame range is not available yet.</summary>
    public const string ReviewRangeUnavailable = "Review.RangeUnavailable";

    /// <summary>Review: match team kit colour mapping summary.</summary>
    public const string ReviewTeamMappingSummary = "Review.TeamMappingSummary";

    /// <summary>Review: run CV button.</summary>
    public const string ReviewRun = "Review.Run";

    /// <summary>Review: resume CV button.</summary>
    public const string ReviewResume = "Review.Resume";

    /// <summary>Review: cancel CV button.</summary>
    public const string ReviewCancel = "Review.Cancel";

    /// <summary>Review: progress bar.</summary>
    public const string ReviewProgress = "Review.Progress";

    /// <summary>Review: current stage text.</summary>
    public const string ReviewStageText = "Review.StageText";

    /// <summary>Review: per-stage steps text.</summary>
    public const string ReviewStageSteps = "Review.StageSteps";

    /// <summary>Review: progress detail text.</summary>
    public const string ReviewProgressText = "Review.ProgressText";

    /// <summary>Review: ETA text.</summary>
    public const string ReviewEtaText = "Review.EtaText";

    /// <summary>Review: run status summary text.</summary>
    public const string ReviewStatus = "Review.Status";

    /// <summary>Review: warning banner text.</summary>
    public const string ReviewWarning = "Review.Warning";

    /// <summary>Review: error text.</summary>
    public const string ReviewError = "Review.Error";

    /// <summary>Review: technical error detail text.</summary>
    public const string ReviewErrorDetail = "Review.ErrorDetail";

    /// <summary>Review: open log file button.</summary>
    public const string ReviewOpenLog = "Review.OpenLog";

    /// <summary>Calibrate: right-hand column scroll area.</summary>
    public const string CalibrateScroll = "Calibrate.Scroll";

    /// <summary>Calibrate: picture area (click, drag, zoom).</summary>
    public const string CalibrateImage = "Calibrate.Image";

    /// <summary>Calibrate: pitch diagram.</summary>
    public const string CalibrateDiagram = "Calibrate.Diagram";

    /// <summary>Calibrate: text that says a project or a video is missing.</summary>
    public const string CalibrateMissing = "Calibrate.Missing";

    /// <summary>Calibrate: frame slider.</summary>
    public const string CalibrateFrameSlider = "Calibrate.Frame.Slider";

    /// <summary>Calibrate: 10 frames back button.</summary>
    public const string CalibrateStepBack10 = "Calibrate.Frame.Back10";

    /// <summary>Calibrate: 1 frame back button.</summary>
    public const string CalibrateStepBack = "Calibrate.Frame.Back";

    /// <summary>Calibrate: 1 frame forward button.</summary>
    public const string CalibrateStepForward = "Calibrate.Frame.Forward";

    /// <summary>Calibrate: 10 frames forward button.</summary>
    public const string CalibrateStepForward10 = "Calibrate.Frame.Forward10";

    /// <summary>Calibrate: frame number text.</summary>
    public const string CalibrateFrameText = "Calibrate.Frame.Text";

    /// <summary>Calibrate: zoom in button.</summary>
    public const string CalibrateZoomIn = "Calibrate.Zoom.In";

    /// <summary>Calibrate: zoom out button.</summary>
    public const string CalibrateZoomOut = "Calibrate.Zoom.Out";

    /// <summary>Calibrate: fit-to-area button.</summary>
    public const string CalibrateZoomFit = "Calibrate.Zoom.Fit";

    /// <summary>Calibrate: pitch length box.</summary>
    public const string CalibrateSizeLength = "Calibrate.Size.Length";

    /// <summary>Calibrate: pitch width box.</summary>
    public const string CalibrateSizeWidth = "Calibrate.Size.Width";

    /// <summary>Calibrate: confirm pitch size button.</summary>
    public const string CalibrateSizeConfirm = "Calibrate.Size.Confirm";

    /// <summary>Calibrate: pitch size status text.</summary>
    public const string CalibrateSizeStatus = "Calibrate.Size.Status";

    /// <summary>Calibrate: pitch size error text.</summary>
    public const string CalibrateSizeError = "Calibrate.Size.Error";

    /// <summary>Calibrate: G1 on the left option.</summary>
    public const string CalibrateG1Left = "Calibrate.G1.Left";

    /// <summary>Calibrate: G1 on the right option.</summary>
    public const string CalibrateG1Right = "Calibrate.G1.Right";

    /// <summary>Calibrate: text under the diagram.</summary>
    public const string CalibrateDiagramText = "Calibrate.Diagram.Text";

    /// <summary>Calibrate: text that says what to click next.</summary>
    public const string CalibratePending = "Calibrate.Pending";

    /// <summary>Calibrate: cancel waiting point button.</summary>
    public const string CalibratePendingCancel = "Calibrate.Pending.Cancel";

    /// <summary>Calibrate: list of pitch points.</summary>
    public const string CalibrateLandmarks = "Calibrate.Landmarks";

    /// <summary>Calibrate: list of pairs.</summary>
    public const string CalibratePairs = "Calibrate.Pairs";

    /// <summary>Calibrate: text that says there is no pair.</summary>
    public const string CalibratePairsEmpty = "Calibrate.Pairs.Empty";

    /// <summary>Calibrate: undo button.</summary>
    public const string CalibrateUndo = "Calibrate.Undo";

    /// <summary>Calibrate: redo button.</summary>
    public const string CalibrateRedo = "Calibrate.Redo";

    /// <summary>Calibrate: valid / not valid text.</summary>
    public const string CalibrateResultStatus = "Calibrate.Result.Status";

    /// <summary>Calibrate: reprojection error text.</summary>
    public const string CalibrateReproj = "Calibrate.Result.Reproj";

    /// <summary>Calibrate: check error text.</summary>
    public const string CalibrateCheckError = "Calibrate.Result.CheckError";

    /// <summary>Calibrate: warning that the accuracy was not measured.</summary>
    public const string CalibrateAccuracyWarning = "Calibrate.Result.AccuracyWarning";

    /// <summary>Calibrate: list of reasons the calibration is not valid.</summary>
    public const string CalibrateIssues = "Calibrate.Result.Issues";

    /// <summary>Calibrate: note about saved pairs that were left out.</summary>
    public const string CalibrateDropped = "Calibrate.Dropped";

    /// <summary>Calibrate: first frame box.</summary>
    public const string CalibrateSpanStart = "Calibrate.Span.Start";

    /// <summary>Calibrate: last frame box.</summary>
    public const string CalibrateSpanEnd = "Calibrate.Span.End";

    /// <summary>Calibrate: first frame = current frame button.</summary>
    public const string CalibrateSpanStartCurrent = "Calibrate.Span.StartCurrent";

    /// <summary>Calibrate: last frame = current frame button.</summary>
    public const string CalibrateSpanEndCurrent = "Calibrate.Span.EndCurrent";

    /// <summary>Calibrate: whole video button.</summary>
    public const string CalibrateSpanWhole = "Calibrate.Span.Whole";

    /// <summary>Calibrate: frame range error text.</summary>
    public const string CalibrateSpanError = "Calibrate.Span.Error";

    /// <summary>Calibrate: save button.</summary>
    public const string CalibrateSave = "Calibrate.Save";

    /// <summary>Calibrate: new calibration button.</summary>
    public const string CalibrateNew = "Calibrate.New";

    /// <summary>Calibrate: new / editing text.</summary>
    public const string CalibrateMode = "Calibrate.Mode";

    /// <summary>Calibrate: saved / deleted / failure text.</summary>
    public const string CalibrateStatus = "Calibrate.Status";

    /// <summary>Calibrate: list of saved calibrations.</summary>
    public const string CalibrateSaved = "Calibrate.Saved";

    /// <summary>Calibrate: text that says none is saved.</summary>
    public const string CalibrateSavedEmpty = "Calibrate.Saved.Empty";

    /// <summary>Calibrate: edit selected button.</summary>
    public const string CalibrateSavedOpen = "Calibrate.Saved.Open";

    /// <summary>Calibrate: delete selected button.</summary>
    public const string CalibrateSavedDelete = "Calibrate.Saved.Delete";

    /// <summary>Calibrate: pair row part: the check-point box.</summary>
    public static readonly string CalibratePartCheck = "Check";

    /// <summary>Calibrate: pair row part: the label.</summary>
    public static readonly string CalibratePartLabel = "Label";

    /// <summary>Calibrate: pair row part: the remove button.</summary>
    public static readonly string CalibratePartRemove = "Remove";

    /// <summary>Present: scroll area of the right-hand column.</summary>
    public const string PresentScroll = "Present.Scroll";

    /// <summary>Present: text shown when no project is open.</summary>
    public const string PresentNoProject = "Present.NoProject";

    /// <summary>Present: count of listed events.</summary>
    public const string PresentClipCount = "Present.ClipCount";

    /// <summary>Present: code filter combo.</summary>
    public const string PresentFilterCode = "Present.Filter.Code";

    /// <summary>Present: team filter combo.</summary>
    public const string PresentFilterTeam = "Present.Filter.Team";

    /// <summary>Present: player filter combo.</summary>
    public const string PresentFilterPlayer = "Present.Filter.Player";

    /// <summary>Present: outcome filter combo.</summary>
    public const string PresentFilterOutcome = "Present.Filter.Outcome";

    /// <summary>Present: period filter combo.</summary>
    public const string PresentFilterPeriod = "Present.Filter.Period";

    /// <summary>Present: missing-only check box.</summary>
    public const string PresentFilterMissing = "Present.Filter.Missing";

    /// <summary>Present: clear filters button.</summary>
    public const string PresentFilterClear = "Present.Filter.Clear";

    /// <summary>Present: clip list.</summary>
    public const string PresentClipList = "Present.ClipList";

    /// <summary>Present: text shown when no event passes the filters.</summary>
    public const string PresentNoClips = "Present.NoClips";

    /// <summary>Present: check all button.</summary>
    public const string PresentCheckAll = "Present.CheckAll";

    /// <summary>Present: uncheck all button.</summary>
    public const string PresentUncheckAll = "Present.UncheckAll";

    /// <summary>Present: add checked clips to the playlist button.</summary>
    public const string PresentAddChecked = "Present.AddChecked";

    /// <summary>Present: playlist combo.</summary>
    public const string PresentPlaylistSelect = "Present.Playlist.Select";

    /// <summary>Present: playlist name text box.</summary>
    public const string PresentPlaylistName = "Present.Playlist.Name";

    /// <summary>Present: new playlist button.</summary>
    public const string PresentPlaylistNew = "Present.Playlist.New";

    /// <summary>Present: rename playlist button.</summary>
    public const string PresentPlaylistRename = "Present.Playlist.Rename";

    /// <summary>Present: delete playlist button.</summary>
    public const string PresentPlaylistDelete = "Present.Playlist.Delete";

    /// <summary>Present: playlist error text.</summary>
    public const string PresentPlaylistError = "Present.Playlist.Error";

    /// <summary>Present: text shown when the project has no playlist.</summary>
    public const string PresentNoPlaylists = "Present.Playlist.None";

    /// <summary>Present: playlist items list.</summary>
    public const string PresentItemList = "Present.ItemList";

    /// <summary>Present: text shown when the playlist has no item.</summary>
    public const string PresentItemsEmpty = "Present.ItemsEmpty";

    /// <summary>Present: move item up button.</summary>
    public const string PresentMoveUp = "Present.MoveUp";

    /// <summary>Present: move item down button.</summary>
    public const string PresentMoveDown = "Present.MoveDown";

    /// <summary>Present: remove item button.</summary>
    public const string PresentRemoveItem = "Present.RemoveItem";

    /// <summary>Present: play playlist button.</summary>
    public const string PresentPlay = "Present.Play";

    /// <summary>Present: stop playing button.</summary>
    public const string PresentStop = "Present.Stop";

    /// <summary>Present: what the player is doing.</summary>
    public const string PresentPlaybackText = "Present.PlaybackText";

    /// <summary>Present: encoder combo.</summary>
    public const string PresentEncoderSelect = "Present.Export.Encoder";

    /// <summary>Present: export folder text box.</summary>
    public const string PresentFolder = "Present.Export.Folder";

    /// <summary>Present: browse folder button.</summary>
    public const string PresentBrowse = "Present.Export.Browse";

    /// <summary>Present: export button.</summary>
    public const string PresentExport = "Present.Export.Start";

    /// <summary>Present: cancel export button.</summary>
    public const string PresentExportCancel = "Present.Export.Cancel";

    /// <summary>Present: export progress bar.</summary>
    public const string PresentExportProgress = "Present.Export.Progress";

    /// <summary>Present: export progress text.</summary>
    public const string PresentExportProgressText = "Present.Export.ProgressText";

    /// <summary>Present: export status text.</summary>
    public const string PresentExportStatus = "Present.Export.Status";

    /// <summary>Present: export error text.</summary>
    public const string PresentExportError = "Present.Export.Error";

    /// <summary>Present: one line per exported clip.</summary>
    public const string PresentExportResult = "Present.Export.Result";

    /// <summary>Present: clip row part: the check box.</summary>
    public static readonly string PresentPartCheck = "Check";

    /// <summary>Present: clip row part: the label.</summary>
    public static readonly string PresentPartLabel = "Label";

    /// <summary>Present: clip row part: the play button.</summary>
    public static readonly string PresentPartPlay = "Play";

    /// <summary>Gets the registered areas (first part of every id).</summary>
    public static IReadOnlyList<string> Areas { get; } = ["Shell", "Nav", "Status", "Page", "Import", "Project", "Video", "Match", "Color", "Tag", "Review", "Present", "Calibrate", "Analyze"];

    /// <summary>Id of a team editor field: <c>Match.&lt;side&gt;.&lt;part&gt;</c>.</summary>
    public static string MatchTeam(string side, string part) => $"Match.{side}.{part}";

    /// <summary>Id of a player row field: <c>Match.&lt;side&gt;.Player.Row&lt;index&gt;.&lt;part&gt;</c>.</summary>
    public static string MatchPlayer(string side, int index, string part) => $"Match.{side}.Player.Row{index}.{part}";

    /// <summary>Id of a period row field: <c>Match.Period.Row&lt;index&gt;.&lt;part&gt;</c>.</summary>
    public static string MatchPeriod(int index, string part) => $"Match.Period.Row{index}.{part}";

    /// <summary>Id of a code button slot: <c>Tag.Button.Slot&lt;slot&gt;</c>.</summary>
    public static string TagButton(int slot) => $"Tag.Button.Slot{slot}";

    /// <summary>Id of an outcome option: <c>Tag.Outcome.Row&lt;index&gt;</c>.</summary>
    public static string TagOutcome(int index) => $"Tag.Outcome.Row{index}";

    /// <summary>Id of a missing event row: <c>Tag.Missing.Row&lt;index&gt;</c>.</summary>
    public static string TagMissingRow(int index) => $"Tag.Missing.Row{index}";

    /// <summary>Id of a missing event row's location button: <c>Tag.Missing.Row&lt;index&gt;.Location</c>.</summary>
    public static string TagMissingLocation(int index) => $"Tag.Missing.Row{index}.Location";

    /// <summary>Id of a recent event row: <c>Tag.Recent.Row&lt;index&gt;</c>.</summary>
    public static string TagRecentRow(int index) => $"Tag.Recent.Row{index}";

    /// <summary>Id of a recent event row's location button: <c>Tag.Recent.Row&lt;index&gt;.Location</c>.</summary>
    public static string TagRecentLocation(int index) => $"Tag.Recent.Row{index}.Location";

    /// <summary>Id of a timeline pin/bar by EventId: <c>Tag.Timeline.Event.E&lt;32-hex&gt;</c>.</summary>
    public static string TimelineEvent(Guid eventId) => $"Tag.Timeline.Event.E{eventId:N}";

    /// <summary>Id of a template editor row field: <c>Tag.Editor.Row&lt;index&gt;.&lt;part&gt;</c>.</summary>
    public static string TagEditorRow(int index, string part) => $"Tag.Editor.Row{index}.{part}";

    /// <summary>Id of a recent-project button: <c>Project.Recent.Row&lt;index&gt;</c>.</summary>
    public static string ProjectRecent(int index) => $"Project.Recent.Row{index}";

    /// <summary>Id of a part of a bound-video row: <c>Project.Video.Row&lt;index&gt;.&lt;part&gt;</c> (the parts are the <c>ProjectVideoPart…</c> values).</summary>
    public static string ProjectVideo(int index, string part) => $"Project.Video.Row{index}.{part}";

    /// <summary>Id of a part of a pair row: <c>Calibrate.Pair.Row&lt;index&gt;.&lt;part&gt;</c> (the parts are the <c>CalibratePart...</c> values).</summary>
    public static string CalibratePair(int index, string part) => $"Calibrate.Pair.Row{index}.{part}";

    /// <summary>Id of a part of a clip row: <c>Present.Clip.Row&lt;index&gt;.&lt;part&gt;</c> (the parts are the <c>PresentPart...</c> values).</summary>
    public static string PresentClip(int index, string part) => $"Present.Clip.Row{index}.{part}";

    /// <summary>Id of a part of a playlist item row: <c>Present.Item.Row&lt;index&gt;.&lt;part&gt;</c>.</summary>
    public static string PresentItem(int index, string part) => $"Present.Item.Row{index}.{part}";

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
