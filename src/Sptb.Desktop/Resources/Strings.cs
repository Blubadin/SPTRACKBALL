namespace Sptb.Desktop.Resources;

/// <summary>
/// Keys of the UI text in <c>Strings.resx</c> (English, neutral) and <c>Strings.th.resx</c> (Thai). Code reads text through <c>Loc</c> with these keys; XAML uses
/// <c>{loc:Tr Key}</c>. Tests check that both files have every key with the same placeholders.
/// </summary>
public static class Strings
{
    /// <summary>Key of "SPTRACKBALL".</summary>
    public const string AppTitle = "App_Title";

    /// <summary>Key of "Light theme".</summary>
    public const string ShellThemeToLight = "Shell_Theme_ToLight";

    /// <summary>Key of "Dark theme".</summary>
    public const string ShellThemeToDark = "Shell_Theme_ToDark";

    /// <summary>Key of "Switch between the dark and the light theme".</summary>
    public const string ShellThemeHelp = "Shell_Theme_Help";

    /// <summary>Key of "ไทย".</summary>
    public const string ShellLanguageOther = "Shell_Language_Other";

    /// <summary>Key of "Switch the language to Thai".</summary>
    public const string ShellLanguageHelp = "Shell_Language_Help";

    /// <summary>Key of "Workspaces".</summary>
    public const string ShellPageBar = "Shell_PageBar";

    /// <summary>Key of "Import".</summary>
    public const string NavPageImport = "Nav_Page_Import";

    /// <summary>Key of "Calibrate".</summary>
    public const string NavPageCalibrate = "Nav_Page_Calibrate";

    /// <summary>Key of "Tag".</summary>
    public const string NavPageTag = "Nav_Page_Tag";

    /// <summary>Key of "Review Tracks".</summary>
    public const string NavPageReview = "Nav_Page_Review";

    /// <summary>Key of "Analyze".</summary>
    public const string NavPageAnalyze = "Nav_Page_Analyze";

    /// <summary>Key of "Present".</summary>
    public const string NavPagePresent = "Nav_Page_Present";

    /// <summary>Key of "Ctrl+{0}".</summary>
    public const string NavShortcut = "Nav_Shortcut";

    /// <summary>Key of "{0} (Ctrl+{1})".</summary>
    public const string NavPageHelp = "Nav_Page_Help";

    /// <summary>Key of "Project: {0}".</summary>
    public const string StatusProject = "Status_Project";

    /// <summary>Key of "No project open".</summary>
    public const string StatusNoProject = "Status_NoProject";

    /// <summary>Key of "Frame {0}".</summary>
    public const string StatusFrame = "Status_Frame";

    /// <summary>Key of "Frame: none".</summary>
    public const string StatusFrameNone = "Status_FrameNone";

    /// <summary>Key of "Time {0}".</summary>
    public const string StatusTimecode = "Status_Timecode";

    /// <summary>Key of "Time: UNKNOWN (not CFR)".</summary>
    public const string StatusTimecodeUnknown = "Status_TimecodeUnknown";

    /// <summary>Key of "Time: none".</summary>
    public const string StatusTimecodeNone = "Status_TimecodeNone";

    /// <summary>Key of "GPU: not checked yet (T15)".</summary>
    public const string StatusGpu = "Status_Gpu";

    /// <summary>Key of "Test player (simulated, T05m pending)".</summary>
    public const string StatusPlayerSimulated = "Status_Player_Simulated";

    /// <summary>Key of "Video player ready".</summary>
    public const string StatusPlayerReal = "Status_Player_Real";

    /// <summary>Key of "Import video".</summary>
    public const string ImportTitle = "Import_Title";

    /// <summary>Key of "Choose a video file to read its size, frame rate, frame count and video ID. Saving it into a project comes with T06.".</summary>
    public const string ImportHint = "Import_Hint";

    /// <summary>Key of "Choose video file…".</summary>
    public const string ImportChoose = "Import_Choose";

    /// <summary>Key of "Cancel".</summary>
    public const string ImportCancel = "Import_Cancel";

    /// <summary>Key of "Choose a video file".</summary>
    public const string ImportDialogTitle = "Import_DialogTitle";

    /// <summary>Key of "Video files|*.mp4;*.mov;*.mkv;*.avi;*.m4v;*.mts|All files|*.*".</summary>
    public const string ImportDialogFilter = "Import_DialogFilter";

    /// <summary>Key of "No file chosen yet.".</summary>
    public const string ImportNoFile = "Import_NoFile";

    /// <summary>Key of "Reading the file and building the frame index…".</summary>
    public const string ImportOpening = "Import_Opening";

    /// <summary>Key of "Opened. The Tag and Review Tracks pages show this video.".</summary>
    public const string ImportOpened = "Import_Opened";

    /// <summary>Key of "Cancelled. Nothing was opened.".</summary>
    public const string ImportCancelled = "Import_Cancelled";

    /// <summary>Key of "Building the frame index: {0}%".</summary>
    public const string ImportProgress = "Import_Progress";

    /// <summary>Key of "The FFmpeg video library (LGPL DLLs) was not found, so no video can be opened. …".</summary>
    public const string ImportLibraryMissing = "Import_LibraryMissing";

    /// <summary>Key of "The FFmpeg DLLs that were found are not an LGPL build (GPL or nonfree), so they were refused …".</summary>
    public const string ImportLibraryRefused = "Import_LibraryRefused";

    /// <summary>Key of "Time base".</summary>
    public const string ImportLabelTimeBase = "Import_Label_TimeBase";

    /// <summary>Key of "Frame times hash (PTS SHA-256)".</summary>
    public const string ImportLabelPtsHash = "Import_Label_PtsHash";

    /// <summary>Key of "Video ID check".</summary>
    public const string ImportLabelVideoIdCheck = "Import_Label_VideoIdCheck";

    /// <summary>Key of "{0}/{1} s".</summary>
    public const string ImportValueTimeBase = "Import_Value_TimeBase";

    /// <summary>Key of "Full SHA-256 of the file, computed on this open".</summary>
    public const string ImportValueVideoIdFull = "Import_Value_VideoIdFull";

    /// <summary>Key of "Reused from an earlier open of the same unchanged file (not hashed again)".</summary>
    public const string ImportValueVideoIdReused = "Import_Value_VideoIdReused";

    /// <summary>Key of "UNKNOWN (this player does not say)".</summary>
    public const string ImportValueVideoIdUnknown = "Import_Value_VideoIdUnknown";

    /// <summary>Key of "Could not open the file. Nothing was opened.".</summary>
    public const string ImportFailed = "Import_Failed";

    /// <summary>Key of "Test player: size, frame rate and frame count are simulated until the real player (T05m) is connected. The video ID is the real SHA-256 of the file.".</summary>
    public const string ImportSimulatedNote = "Import_SimulatedNote";

    /// <summary>Key of "File".</summary>
    public const string ImportLabelFile = "Import_Label_File";

    /// <summary>Key of "Size".</summary>
    public const string ImportLabelSize = "Import_Label_Size";

    /// <summary>Key of "Frame rate".</summary>
    public const string ImportLabelFrameRate = "Import_Label_FrameRate";

    /// <summary>Key of "Frames".</summary>
    public const string ImportLabelFrameCount = "Import_Label_FrameCount";

    /// <summary>Key of "Duration".</summary>
    public const string ImportLabelDuration = "Import_Label_Duration";

    /// <summary>Key of "Frame timing".</summary>
    public const string ImportLabelRateMode = "Import_Label_RateMode";

    /// <summary>Key of "Video ID (SHA-256)".</summary>
    public const string ImportLabelVideoId = "Import_Label_VideoId";

    /// <summary>Key of "{0} × {1} px".</summary>
    public const string ImportValueSize = "Import_Value_Size";

    /// <summary>Key of "{0} fps ({1}/{2})".</summary>
    public const string ImportValueFrameRate = "Import_Value_FrameRate";

    /// <summary>Key of "{0} frames".</summary>
    public const string ImportValueFrameCount = "Import_Value_FrameCount";

    /// <summary>Key of "Constant (CFR)".</summary>
    public const string ImportValueCfr = "Import_Value_Cfr";

    /// <summary>Key of "Variable (VFR): times show as UNKNOWN".</summary>
    public const string ImportValueVfr = "Import_Value_Vfr";

    /// <summary>Key of "Calibrate".</summary>
    public const string CalibrateTitle = "Calibrate_Title";

    /// <summary>Key of "Open or create a project first (Import page).".</summary>
    public const string CalibrateNoProject = "Calibrate_NoProject";

    /// <summary>Key of "Open a video first (Import page).".</summary>
    public const string CalibrateNoVideo = "Calibrate_NoVideo";

    /// <summary>Key of "1) Click a pitch-line point in the picture. 2) Click the same point on the diagram or pick it in the list. Use at least 4 points; mark extra ones as check points to measure the error.".</summary>
    public const string CalibrateHint = "Calibrate_Hint";

    /// <summary>Key of "Pitch size".</summary>
    public const string CalibrateSectionSize = "Calibrate_Section_Size";

    /// <summary>Key of "Length (m)".</summary>
    public const string CalibrateLabelLength = "Calibrate_Label_Length";

    /// <summary>Key of "Width (m)".</summary>
    public const string CalibrateLabelWidth = "Calibrate_Label_Width";

    /// <summary>Key of "Confirm size".</summary>
    public const string CalibrateConfirmSize = "Calibrate_ConfirmSize";

    /// <summary>Key of "{0} × {1} m is only a proposal (UNKNOWN until you confirm it).".</summary>
    public const string CalibrateSizeProposed = "Calibrate_SizeProposed";

    /// <summary>Key of "Confirmed: {0} × {1} m.".</summary>
    public const string CalibrateSizeConfirmed = "Calibrate_SizeConfirmed";

    /// <summary>Key of "{0} × {1} m is not confirmed yet (the match keeps its old size).".</summary>
    public const string CalibrateSizeEdited = "Calibrate_SizeEdited";

    /// <summary>Key of "The pitch size cannot be used (length 40 to 200 m, width 41 to 200 m).".</summary>
    public const string CalibrateSizeBad = "Calibrate_SizeBad";

    /// <summary>Key of "Pitch size saved to the match.".</summary>
    public const string CalibrateSizeSaved = "Calibrate_SizeSaved";

    /// <summary>Key of "Where is goal G1 in the picture?".</summary>
    public const string CalibrateSectionG1 = "Calibrate_Section_G1";

    /// <summary>Key of "G1 on the left".</summary>
    public const string CalibrateG1Left = "Calibrate_G1Left";

    /// <summary>Key of "G1 on the right".</summary>
    public const string CalibrateG1Right = "Calibrate_G1Right";

    /// <summary>Key of "Diagram: G1 on the left, T1 at the top.".</summary>
    public const string CalibrateDiagramLeft = "Calibrate_DiagramLeft";

    /// <summary>Key of "Diagram turned 180°: G1 on the right, T1 at the bottom.".</summary>
    public const string CalibrateDiagramRight = "Calibrate_DiagramRight";

    /// <summary>Key of "Choose the side of G1: it is UNKNOWN now.".</summary>
    public const string CalibrateDiagramNoSide = "Calibrate_DiagramNoSide";

    /// <summary>Key of "Points".</summary>
    public const string CalibrateSectionPoints = "Calibrate_Section_Points";

    /// <summary>Key of "Click a point in the picture.".</summary>
    public const string CalibratePendingNone = "Calibrate_PendingNone";

    /// <summary>Key of "Point ({0}, {1}) is waiting: click its place on the diagram or pick it in the list.".</summary>
    public const string CalibratePendingSet = "Calibrate_PendingSet";

    /// <summary>Key of "Cancel point".</summary>
    public const string CalibrateCancelPending = "Calibrate_CancelPending";

    /// <summary>Key of "Pitch points".</summary>
    public const string CalibrateLandmarks = "Calibrate_Landmarks";

    /// <summary>Key of "Pairs".</summary>
    public const string CalibratePairs = "Calibrate_Pairs";

    /// <summary>Key of "No pairs yet.".</summary>
    public const string CalibratePairsEmpty = "Calibrate_PairsEmpty";

    /// <summary>Key of "{0}. {1} at ({2}, {3})".</summary>
    public const string CalibratePairRow = "Calibrate_PairRow";

    /// <summary>Key of "Check point".</summary>
    public const string CalibratePairCheck = "Calibrate_PairCheck";

    /// <summary>Key of "Remove".</summary>
    public const string CalibratePairRemove = "Calibrate_PairRemove";

    /// <summary>Key of "Undo".</summary>
    public const string CalibrateUndo = "Calibrate_Undo";

    /// <summary>Key of "Redo".</summary>
    public const string CalibrateRedo = "Calibrate_Redo";

    /// <summary>Key of "Result".</summary>
    public const string CalibrateSectionResult = "Calibrate_Section_Result";

    /// <summary>Key of "Reprojection error: {0} px".</summary>
    public const string CalibrateReprojPx = "Calibrate_ReprojPx";

    /// <summary>Key of "Reprojection error: not applicable with exactly 4 pairs.".</summary>
    public const string CalibrateReprojNa = "Calibrate_ReprojNa";

    /// <summary>Key of "Reprojection error: not computed.".</summary>
    public const string CalibrateReprojNone = "Calibrate_ReprojNone";

    /// <summary>Key of "Check error: {0} m over {1} check points".</summary>
    public const string CalibrateCheckM = "Calibrate_CheckM";

    /// <summary>Key of "Check error: no check points (UNKNOWN).".</summary>
    public const string CalibrateCheckNone = "Calibrate_CheckNone";

    /// <summary>Key of "Check error: not computed.".</summary>
    public const string CalibrateCheckNotComputed = "Calibrate_CheckNotComputed";

    /// <summary>Key of "Add at least 4 pairs.".</summary>
    public const string CalibrateStatusEmpty = "Calibrate_StatusEmpty";

    /// <summary>Key of "Calibration is valid.".</summary>
    public const string CalibrateStatusValid = "Calibrate_StatusValid";

    /// <summary>Key of "Calibration is NOT valid:".</summary>
    public const string CalibrateStatusInvalid = "Calibrate_StatusInvalid";

    /// <summary>Key of "Fewer than 4 used points (check points do not count).".</summary>
    public const string CalibrateIssueTooFew = "Calibrate_Issue_TooFew";

    /// <summary>Key of "The used points are on one line or too close together.".</summary>
    public const string CalibrateIssueDegenerate = "Calibrate_Issue_Degenerate";

    /// <summary>Key of "The points give a flat (singular) mapping.".</summary>
    public const string CalibrateIssueSingular = "Calibrate_Issue_Singular";

    /// <summary>Key of "A point would be behind the camera.".</summary>
    public const string CalibrateIssueBehind = "Calibrate_Issue_Behind";

    /// <summary>Key of "A coordinate is not a number.".</summary>
    public const string CalibrateIssueNotNumber = "Calibrate_Issue_NotNumber";

    /// <summary>Key of "The picture size is UNKNOWN.".</summary>
    public const string CalibrateIssueImageSize = "Calibrate_Issue_ImageSize";

    /// <summary>Key of "The side of G1 is UNKNOWN: choose it.".</summary>
    public const string CalibrateIssueG1 = "Calibrate_Issue_G1";

    /// <summary>Key of "The pitch size is UNKNOWN: confirm it.".</summary>
    public const string CalibrateIssuePitchSize = "Calibrate_Issue_PitchSize";

    /// <summary>Key of "A pair is not on a pitch point of this pitch size.".</summary>
    public const string CalibrateIssueNotOnModel = "Calibrate_Issue_NotOnModel";

    /// <summary>Key of "The reprojection error is too large (over 0.5% of the picture diagonal).".</summary>
    public const string CalibrateIssueReproj = "Calibrate_Issue_Reproj";

    /// <summary>Key of "The check error is too large (over 1.0 m).".</summary>
    public const string CalibrateIssueCheck = "Calibrate_Issue_Check";

    /// <summary>Key of "{0} saved pair(s) did not fit this pitch size and were left out.".</summary>
    public const string CalibrateDroppedPairs = "Calibrate_DroppedPairs";

    /// <summary>Key of "Frames this calibration is valid for".</summary>
    public const string CalibrateSectionSpan = "Calibrate_Section_Span";

    /// <summary>Key of "First frame".</summary>
    public const string CalibrateLabelSpanStart = "Calibrate_Label_SpanStart";

    /// <summary>Key of "Last frame".</summary>
    public const string CalibrateLabelSpanEnd = "Calibrate_Label_SpanEnd";

    /// <summary>Key of "Use current frame".</summary>
    public const string CalibrateUseCurrent = "Calibrate_UseCurrent";

    /// <summary>Key of "Whole video".</summary>
    public const string CalibrateSpanWhole = "Calibrate_SpanWhole";

    /// <summary>Key of "Use whole numbers: first frame at most the last, between 0 and {0}.".</summary>
    public const string CalibrateSpanBad = "Calibrate_SpanBad";

    /// <summary>Key of "Frames {0} to {1} already belong to another calibration of this video: change the range or delete that one.".</summary>
    public const string CalibrateSpanOverlap = "Calibrate_SpanOverlap";

    /// <summary>Key of "Save calibration".</summary>
    public const string CalibrateSave = "Calibrate_Save";

    /// <summary>Key of "New calibration".</summary>
    public const string CalibrateNew = "Calibrate_New";

    /// <summary>Key of "Editing: a new calibration".</summary>
    public const string CalibrateModeNew = "Calibrate_ModeNew";

    /// <summary>Key of "Editing: a saved calibration".</summary>
    public const string CalibrateModeEdit = "Calibrate_ModeEdit";

    /// <summary>Key of "Saved ({0}).".</summary>
    public const string CalibrateSaved = "Calibrate_Saved";

    /// <summary>Key of "Could not save: {0}".</summary>
    public const string CalibrateSaveFailed = "Calibrate_SaveFailed";

    /// <summary>Key of "Deleted.".</summary>
    public const string CalibrateDeleted = "Calibrate_Deleted";

    /// <summary>Key of "Saved calibrations of this video".</summary>
    public const string CalibrateSectionSaved = "Calibrate_Section_Saved";

    /// <summary>Key of "Frames {0} to {1}, {2} pairs, {3}".</summary>
    public const string CalibrateSavedRow = "Calibrate_SavedRow";

    /// <summary>Key of "valid".</summary>
    public const string CalibrateRowValid = "Calibrate_RowValid";

    /// <summary>Key of "not valid".</summary>
    public const string CalibrateRowInvalid = "Calibrate_RowInvalid";

    /// <summary>Key of "None saved yet.".</summary>
    public const string CalibrateSavedEmpty = "Calibrate_SavedEmpty";

    /// <summary>Key of "Edit selected".</summary>
    public const string CalibrateOpenSaved = "Calibrate_OpenSaved";

    /// <summary>Key of "Delete selected".</summary>
    public const string CalibrateDeleteSaved = "Calibrate_DeleteSaved";

    /// <summary>Key of "Zoom in".</summary>
    public const string CalibrateZoomIn = "Calibrate_ZoomIn";

    /// <summary>Key of "Zoom out".</summary>
    public const string CalibrateZoomOut = "Calibrate_ZoomOut";

    /// <summary>Key of "Fit".</summary>
    public const string CalibrateZoomFit = "Calibrate_ZoomFit";

    /// <summary>Key of "Frame".</summary>
    public const string CalibrateFrameSlider = "Calibrate_FrameSlider";

    /// <summary>Key of "Corner".</summary>
    public const string CalibrateKindCorner = "Calibrate_Kind_Corner";

    /// <summary>Key of "Halfway line end".</summary>
    public const string CalibrateKindHalfway = "Calibrate_Kind_Halfway";

    /// <summary>Key of "Centre spot".</summary>
    public const string CalibrateKindCentreSpot = "Calibrate_Kind_CentreSpot";

    /// <summary>Key of "Penalty spot".</summary>
    public const string CalibrateKindPenaltySpot = "Calibrate_Kind_PenaltySpot";

    /// <summary>Key of "Penalty box, goal-line corner".</summary>
    public const string CalibrateKindPenaltyGoalLine = "Calibrate_Kind_PenaltyGoalLine";

    /// <summary>Key of "Penalty box, inner corner".</summary>
    public const string CalibrateKindPenaltyInner = "Calibrate_Kind_PenaltyInner";

    /// <summary>Key of "Goal area, goal-line corner".</summary>
    public const string CalibrateKindGoalAreaGoalLine = "Calibrate_Kind_GoalAreaGoalLine";

    /// <summary>Key of "Goal area, inner corner".</summary>
    public const string CalibrateKindGoalAreaInner = "Calibrate_Kind_GoalAreaInner";

    /// <summary>Key of "Centre circle on the halfway line".</summary>
    public const string CalibrateKindCentreCircle = "Calibrate_Kind_CentreCircle";

    /// <summary>Key of "goal {0}".</summary>
    public const string CalibrateGoalName = "Calibrate_GoalName";

    /// <summary>Key of "T1 = left of G1, facing G2".</summary>
    public const string CalibrateSideT1 = "Calibrate_Side_T1";

    /// <summary>Key of "T2 = right of G1, facing G2".</summary>
    public const string CalibrateSideT2 = "Calibrate_Side_T2";

    /// <summary>Key of "The pairs are a mirror image: T1 and T2 (or G1 and G2) are swapped. Check which touchline is T1.".</summary>
    public const string CalibrateIssueMirrored = "Calibrate_Issue_Mirrored";

    /// <summary>Key of "Accuracy not measured: add check points.".</summary>
    public const string CalibrateAccuracyWarning = "Calibrate_AccuracyWarning";

    /// <summary>Key of "pitch size changed: reopen and confirm".</summary>
    public const string CalibrateRowStale = "Calibrate_RowStale";

    /// <summary>Key of "Pitch size changed: {0} saved calibration(s) are no longer valid. Reopen and confirm.".</summary>
    public const string CalibrateStaleStatus = "Calibrate_StaleStatus";

    /// <summary>Key of "Could not read the calibrations: {0}".</summary>
    public const string CalibrateLoadFailed = "Calibrate_LoadFailed";

    /// <summary>Key of "Not built yet".</summary>
    public const string PagePending = "Page_Pending";

    /// <summary>Key of "Play (Space)".</summary>
    public const string VideoPlay = "Video_Play";

    /// <summary>Key of "Pause (Space)".</summary>
    public const string VideoPause = "Video_Pause";

    /// <summary>Key of "Back 1 frame".</summary>
    public const string VideoStepBack = "Video_StepBack";

    /// <summary>Key of "Forward 1 frame".</summary>
    public const string VideoStepForward = "Video_StepForward";

    /// <summary>Key of "Back 10 frames".</summary>
    public const string VideoStepBack10 = "Video_StepBack10";

    /// <summary>Key of "Forward 10 frames".</summary>
    public const string VideoStepForward10 = "Video_StepForward10";

    /// <summary>Key of "Speed".</summary>
    public const string VideoSpeed = "Video_Speed";

    /// <summary>Key of "Frame number".</summary>
    public const string VideoGoToFrame = "Video_GoToFrame";

    /// <summary>Key of "Go".</summary>
    public const string VideoGo = "Video_Go";

    /// <summary>Key of "Frame {0} / {1}".</summary>
    public const string VideoFrameShown = "Video_FrameShown";

    /// <summary>Key of "No video open. Open one on the Import page (Ctrl+1).".</summary>
    public const string VideoNoVideo = "Video_NoVideo";

    /// <summary>Key of "Type a frame number from 0 to {0}.".</summary>
    public const string VideoBadFrame = "Video_BadFrame";

    /// <summary>Key of "The video player reported a problem.".</summary>
    public const string VideoError = "Video_Error";

    /// <summary>Key of "Team A".</summary>
    public const string VideoOverlayTeamA = "Video_Overlay_TeamA";

    /// <summary>Key of "Team B".</summary>
    public const string VideoOverlayTeamB = "Video_Overlay_TeamB";
    /// <summary>Key of "Project".</summary>
    public const string ProjectTitle = "Project_Title";

    /// <summary>Key of "A project is one .sptb file. It holds the videos you add, the match se".</summary>
    public const string ProjectHint = "Project_Hint";

    /// <summary>Key of "New project…".</summary>
    public const string ProjectNew = "Project_New";

    /// <summary>Key of "Open project…".</summary>
    public const string ProjectOpen = "Project_Open";

    /// <summary>Key of "Close project".</summary>
    public const string ProjectClose = "Project_Close";

    /// <summary>Key of "Cancel".</summary>
    public const string ProjectCancel = "Project_Cancel";

    /// <summary>Key of "Name".</summary>
    public const string ProjectLabelName = "Project_Label_Name";

    /// <summary>Key of "File".</summary>
    public const string ProjectLabelFile = "Project_Label_File";

    /// <summary>Key of "Recent projects".</summary>
    public const string ProjectRecent = "Project_Recent";

    /// <summary>Key of "No recent projects yet.".</summary>
    public const string ProjectRecentNone = "Project_RecentNone";

    /// <summary>Key of "Creating the project…".</summary>
    public const string ProjectCreating = "Project_Creating";

    /// <summary>Key of "Opening the project…".</summary>
    public const string ProjectOpening = "Project_Opening";

    /// <summary>Key of "Project created and open.".</summary>
    public const string ProjectCreated = "Project_Created";

    /// <summary>Key of "Project open.".</summary>
    public const string ProjectOpened = "Project_Opened";

    /// <summary>Key of "Project closed.".</summary>
    public const string ProjectClosed = "Project_Closed";

    /// <summary>Key of "Cancelled. Nothing was saved.".</summary>
    public const string ProjectCancelled = "Project_Cancelled";

    /// <summary>Key of "New project".</summary>
    public const string ProjectDialogNewTitle = "Project_Dialog_NewTitle";

    /// <summary>Key of "Open project".</summary>
    public const string ProjectDialogOpenTitle = "Project_Dialog_OpenTitle";

    /// <summary>Key of "Find the moved video".</summary>
    public const string ProjectDialogLocateTitle = "Project_Dialog_LocateTitle";

    /// <summary>Key of "SPTRACKBALL project (*.sptb)|*.sptb|All files|*.*".</summary>
    public const string ProjectDialogFilter = "Project_Dialog_Filter";

    /// <summary>Key of "New match".</summary>
    public const string ProjectDefaultFileName = "Project_DefaultFileName";

    /// <summary>Key of "The project file cannot be kept in a cloud-sync folder (OneDrive, Drop".</summary>
    public const string ProjectErrorSyncFolder = "Project_Error_SyncFolder";

    /// <summary>Key of "The project file cannot be kept on a network drive. If the network dro".</summary>
    public const string ProjectErrorNetworkPath = "Project_Error_NetworkPath";

    /// <summary>Key of "This project is already open in another SPTRACKBALL window. Close it t".</summary>
    public const string ProjectErrorLocked = "Project_Error_Locked";

    /// <summary>Key of "The project file was not found. It may have been moved or deleted.".</summary>
    public const string ProjectErrorMissing = "Project_Error_Missing";

    /// <summary>Key of "A project with that name already exists in that folder. Choose another".</summary>
    public const string ProjectErrorExists = "Project_Error_Exists";

    /// <summary>Key of "The project could not be created or opened. Nothing was changed.".</summary>
    public const string ProjectErrorGeneric = "Project_Error_Generic";

    /// <summary>Key of "Suggested folder, outside OneDrive: {0}".</summary>
    public const string ProjectSuggestion = "Project_Suggestion";

    /// <summary>Key of "Create it in the suggested folder".</summary>
    public const string ProjectUseSuggested = "Project_UseSuggested";

    /// <summary>Key of "Warning: the program could not tell whether this project's folder is s".</summary>
    public const string ProjectLocationUnknown = "Project_LocationUnknown";

    /// <summary>Key of "Videos in this project".</summary>
    public const string ProjectVideos = "Project_Videos";

    /// <summary>Key of "No video added yet. Choose a video file below and press Add to project".</summary>
    public const string ProjectNoVideos = "Project_NoVideos";

    /// <summary>Key of "Add to project".</summary>
    public const string ProjectAdd = "Project_Add";

    /// <summary>Key of "Choose a video file first.".</summary>
    public const string ProjectAddNeedsFile = "Project_Add_NeedsFile";

    /// <summary>Key of "Create or open a project first, then add this video.".</summary>
    public const string ProjectAddNeedsProject = "Project_Add_NeedsProject";

    /// <summary>Key of "Adding videos is not available with the test player (it cannot check a".</summary>
    public const string ProjectAddNotAvailable = "Project_Add_NotAvailable";

    /// <summary>Key of "This video is already in the project.".</summary>
    public const string ProjectAddAlready = "Project_Add_Already";

    /// <summary>Key of "Checking the video: the whole file is read to get its ID, then every f".</summary>
    public const string ProjectChecking = "Project_Checking";

    /// <summary>Key of "Reading the whole file for its ID: {0}%".</summary>
    public const string ProjectCheckHashing = "Project_Check_Hashing";

    /// <summary>Key of "Counting every frame: {0}%".</summary>
    public const string ProjectCheckCounting = "Project_Check_Counting";

    /// <summary>Key of "Video added to the project. Its ID and frame count were checked on the".</summary>
    public const string ProjectVideoAdded = "Project_VideoAdded";

    /// <summary>Key of "This video has a variable frame rate (VFR). You can tag it, but CV wil".</summary>
    public const string ProjectVfrWarning = "Project_VfrWarning";

    /// <summary>Key of "The file is not the same as the one that was shown (its ID changed whi".</summary>
    public const string ProjectErrorFileChanged = "Project_Error_FileChanged";

    /// <summary>Key of "That file is not the same video: its ID differs from the one in the pr".</summary>
    public const string ProjectErrorWrongFile = "Project_Error_WrongFile";

    /// <summary>Key of "The video could not be checked, so nothing was added or changed.".</summary>
    public const string ProjectErrorCheckFailed = "Project_Error_CheckFailed";

    /// <summary>Key of "File found".</summary>
    public const string ProjectRowFound = "Project_Row_Found";

    /// <summary>Key of "File not found at the saved location. Press Locate file and choose whe".</summary>
    public const string ProjectRowMissing = "Project_Row_Missing";

    /// <summary>Key of "Open".</summary>
    public const string ProjectRowOpen = "Project_Row_Open";

    /// <summary>Key of "Locate file…".</summary>
    public const string ProjectRowLocate = "Project_Row_Locate";

    /// <summary>Key of "{0} x {1}, {2} fps, {3} frames, {4}".</summary>
    public const string ProjectRowSummary = "Project_Row_Summary";

    /// <summary>Key of "File found again: its ID matches the video in the project.".</summary>
    public const string ProjectRelocated = "Project_Relocated";

    /// <summary>Key of "Video &amp; Project".</summary>
    public const string ImportTabVideo = "Import_Tab_Video";

    /// <summary>Key of "Match Setup".</summary>
    public const string ImportTabMatchSetup = "Import_Tab_MatchSetup";

    /// <summary>Key of "Match setup".</summary>
    public const string MatchTitle = "Match_Title";

    /// <summary>Key of match setup hint.</summary>
    public const string MatchHint = "Match_Hint";

    /// <summary>Key of "Match title".</summary>
    public const string MatchLabelTitle = "Match_Label_Title";

    /// <summary>Key of "Date (yyyy-MM-dd)".</summary>
    public const string MatchLabelDate = "Match_Label_Date";

    /// <summary>Key of "Competition".</summary>
    public const string MatchLabelCompetition = "Match_Label_Competition";

    /// <summary>Key of "Venue".</summary>
    public const string MatchLabelVenue = "Match_Label_Venue";

    /// <summary>Key of "Pitch length (m)".</summary>
    public const string MatchLabelPitchLength = "Match_Label_PitchLength";

    /// <summary>Key of "Pitch width (m)".</summary>
    public const string MatchLabelPitchWidth = "Match_Label_PitchWidth";

    /// <summary>Key of "Confirm 105 × 68 m".</summary>
    public const string MatchPitchUseStandard = "Match_Pitch_UseStandard";

    /// <summary>Key of unconfirmed assumed pitch size text.</summary>
    public const string MatchPitchAssumed = "Match_Pitch_Assumed";

    /// <summary>Key of confirmed pitch size text.</summary>
    public const string MatchPitchConfirmed = "Match_Pitch_Confirmed";

    /// <summary>Key of "Save match setup".</summary>
    public const string MatchSave = "Match_Save";

    /// <summary>Key of "Match setup saved to project.".</summary>
    public const string MatchSaved = "Match_Saved";

    /// <summary>Key of "Open or create a project first to set up a match.".</summary>
    public const string MatchNeedsProject = "Match_NeedsProject";

    /// <summary>Key of "Saved teams library".</summary>
    public const string MatchSavedTeamsTitle = "Match_SavedTeams_Title";

    /// <summary>Key of "Load → Home".</summary>
    public const string MatchSavedTeamsLoadHome = "Match_SavedTeams_LoadHome";

    /// <summary>Key of "Load → Away".</summary>
    public const string MatchSavedTeamsLoadAway = "Match_SavedTeams_LoadAway";

    /// <summary>Key of "Remove".</summary>
    public const string MatchSavedTeamsDelete = "Match_SavedTeams_Delete";

    /// <summary>Key of "Home team".</summary>
    public const string MatchTeamHome = "Match_Team_Home";

    /// <summary>Key of "Away team".</summary>
    public const string MatchTeamAway = "Match_Team_Away";

    /// <summary>Key of "Team name".</summary>
    public const string MatchTeamName = "Match_Team_Name";

    /// <summary>Key of "Short name".</summary>
    public const string MatchTeamShortName = "Match_Team_ShortName";

    /// <summary>Key of "Primary kit".</summary>
    public const string MatchTeamKitPrimary = "Match_Team_KitPrimary";

    /// <summary>Key of "Secondary kit".</summary>
    public const string MatchTeamKitSecondary = "Match_Team_KitSecondary";

    /// <summary>Key of "Goalkeeper kit".</summary>
    public const string MatchTeamKitGoalkeeper = "Match_Team_KitGoalkeeper";

    /// <summary>Key of "Pick".</summary>
    public const string MatchTeamPickColor = "Match_Team_PickColor";

    /// <summary>Key of "Eyedrop".</summary>
    public const string MatchTeamEyedrop = "Match_Team_Eyedrop";

    /// <summary>Key of "Clear".</summary>
    public const string MatchTeamClearColor = "Match_Team_ClearColor";

    /// <summary>Key of "UNKNOWN".</summary>
    public const string MatchTeamColorUnknown = "Match_Team_ColorUnknown";

    /// <summary>Text next to the swatch of a main kit colour the user has not picked (F-33).</summary>
    public const string MatchTeamKitNotPicked = "Match_Team_KitNotPicked";

    /// <summary>Key of "Save team for reuse".</summary>
    public const string MatchTeamSaveLibrary = "Match_Team_SaveLibrary";

    /// <summary>Key of "Saved team '{0}' to library.".</summary>
    public const string MatchTeamSavedToLibrary = "Match_Team_SavedToLibrary";

    /// <summary>Key of "Players".</summary>
    public const string MatchPlayersTitle = "Match_Players_Title";

    /// <summary>Key of "Add player".</summary>
    public const string MatchPlayersAdd = "Match_Players_Add";

    /// <summary>Key of "Player name".</summary>
    public const string MatchPlayersName = "Match_Players_Name";

    /// <summary>Key of "No.".</summary>
    public const string MatchPlayersShirt = "Match_Players_Shirt";

    /// <summary>Key of "Pos.".</summary>
    public const string MatchPlayersPosition = "Match_Players_Position";

    /// <summary>Key of "Remove".</summary>
    public const string MatchPlayersRemove = "Match_Players_Remove";

    /// <summary>Key of duplicate jersey warning.</summary>
    public const string MatchPlayersDuplicateShirt = "Match_Players_DuplicateShirt";

    /// <summary>Key of "Periods &amp; attacking directions".</summary>
    public const string MatchPeriodsTitle = "Match_Periods_Title";

    /// <summary>Key of "Add period".</summary>
    public const string MatchPeriodsAdd = "Match_Periods_Add";

    /// <summary>Key of "Period {0}".</summary>
    public const string MatchPeriodLabel = "Match_Period_Label";

    /// <summary>Key of "Video".</summary>
    public const string MatchPeriodVideo = "Match_Period_Video";

    /// <summary>Key of "Start frame".</summary>
    public const string MatchPeriodStartFrame = "Match_Period_StartFrame";

    /// <summary>Key of "End frame".</summary>
    public const string MatchPeriodEndFrame = "Match_Period_EndFrame";

    /// <summary>Key of "Home attacks".</summary>
    public const string MatchPeriodHomeDir = "Match_Period_HomeDir";

    /// <summary>Key of "Away attacks".</summary>
    public const string MatchPeriodAwayDir = "Match_Period_AwayDir";

    /// <summary>Key of "Valid frames: 0–{0} ({1} frames)".</summary>
    public const string MatchPeriodRangeHint = "Match_Period_RangeHint";

    /// <summary>Key of "Add a video to the project first.".</summary>
    public const string MatchPeriodNoVideo = "Match_Period_NoVideo";

    /// <summary>Key of "UNKNOWN".</summary>
    public const string MatchDirUnknown = "Match_Dir_Unknown";

    /// <summary>Key of "Toward G2".</summary>
    public const string MatchDirTowardG2 = "Match_Dir_TowardG2";

    /// <summary>Key of "Toward G1".</summary>
    public const string MatchDirTowardG1 = "Match_Dir_TowardG1";

    /// <summary>Key of "Colour picker ({0})".</summary>
    public const string MatchColorPickerTitle = "Match_ColorPicker_Title";

    /// <summary>Key of "Done".</summary>
    public const string MatchColorPickerClose = "Match_ColorPicker_Close";

    /// <summary>Key of eyedropper prompt.</summary>
    public const string MatchEyedropperHint = "Match_Eyedropper_Hint";

    /// <summary>Key of "Cancel eyedropper".</summary>
    public const string MatchEyedropperCancel = "Match_Eyedropper_Cancel";

    /// <summary>Key of video preview heading in match setup.</summary>
    public const string MatchEyedropperVideoTitle = "Match_Eyedropper_VideoTitle";

    /// <summary>Key of "Hex".</summary>
    public const string ColorHex = "Color_Hex";

    /// <summary>Key of "R".</summary>
    public const string ColorRed = "Color_Red";

    /// <summary>Key of "G".</summary>
    public const string ColorGreen = "Color_Green";

    /// <summary>Key of "B".</summary>
    public const string ColorBlue = "Color_Blue";

    /// <summary>Key of "Match title is required.".</summary>
    public const string MatchErrorTitleRequired = "Match_Error_TitleRequired";

    /// <summary>Key of date format error.</summary>
    public const string MatchErrorDateFormat = "Match_Error_DateFormat";

    /// <summary>Key of pitch dimensions error.</summary>
    public const string MatchErrorPitchDimensions = "Match_Error_PitchDimensions";

    /// <summary>Key of team name error.</summary>
    public const string MatchErrorTeamRequired = "Match_Error_TeamRequired";

    /// <summary>Key of player name error.</summary>
    public const string MatchErrorPlayerNameRequired = "Match_Error_PlayerNameRequired";

    /// <summary>Key of shirt number error.</summary>
    public const string MatchErrorPlayerShirtInvalid = "Match_Error_PlayerShirtInvalid";

    /// <summary>Key of period video error.</summary>
    public const string MatchErrorPeriodVideoRequired = "Match_Error_PeriodVideoRequired";

    /// <summary>Key of period frame range error.</summary>
    public const string MatchErrorPeriodFrameRange = "Match_Error_PeriodFrameRange";

    /// <summary>Key of "Could not save match setup.".</summary>
    public const string MatchErrorSaveFailed = "Match_Error_SaveFailed";

    /// <summary>Key of "Could not load match setup.".</summary>
    public const string MatchErrorLoadFailed = "Match_Error_LoadFailed";

    // --- T08 Tag Page ---
    public const string TagTemplateLabel = "Tag_Template_Label";
    public const string TagPageNext = "Tag_Page_Next";
    public const string TagPageIndicator = "Tag_Page_Indicator";
    public const string TagEditTemplate = "Tag_EditTemplate";
    public const string TagKeyBindings = "Tag_KeyBindings";
    public const string TagKeyMap = "Tag_KeyMap";
    public const string TagUndo = "Tag_Undo";
    public const string TagRedo = "Tag_Redo";
    public const string TagUndoDone = "Tag_Undo_Done";
    public const string TagRedoDone = "Tag_Redo_Done";
    public const string TagDraftTeam = "Tag_Draft_Team";
    public const string TagDraftPlayer = "Tag_Draft_Player";
    public const string TagDraftUnassigned = "Tag_Draft_Unassigned";
    public const string TagDraftPlayerOptional = "Tag_Draft_PlayerOptional";
    public const string TagNoMatch = "Tag_NoMatch";
    public const string TagNeedProject = "Tag_NeedProject";
    public const string TagNeedVideo = "Tag_NeedVideo";
    public const string TagNeedBoundVideo = "Tag_NeedBoundVideo";
    public const string TagDurationStarted = "Tag_Duration_Started";
    public const string TagDurationInvalidOrder = "Tag_Duration_InvalidOrder";
    public const string TagOutcomePickerTitle = "Tag_OutcomePicker_Title";
    public const string TagOutcomeConfirm = "Tag_Outcome_Confirm";
    public const string TagOutcomeUnknown = "Tag_Outcome_Unknown";
    public const string TagOutcomeHint = "Tag_Outcome_Hint";
    public const string TagMissingHeader = "Tag_Missing_Header";
    public const string TagMissingNone = "Tag_Missing_None";
    public const string TagMissingLocation = "Tag_Missing_Location";
    public const string TagMissingOutcome = "Tag_Missing_Outcome";
    public const string TagMissingBoth = "Tag_Missing_Both";
    public const string TagRecentHeader = "Tag_Recent_Header";
    public const string TagKeyMapTitle = "Tag_KeyMap_Title";
    public const string TagKeyMapClose = "Tag_KeyMap_Close";
    public const string TagPadMapTitle = "Tag_PadMap_Title";
    public const string TagPadGroupNone = "Tag_PadMap_Group_None";
    public const string TagPadGroupLeftBumper = "Tag_PadMap_Group_LB";
    public const string TagPadGroupView = "Tag_PadMap_Group_View";
    public const string TagPadGroupMenu = "Tag_PadMap_Group_Menu";
    public const string TagPadDisconnected = "Tag_Pad_Disconnected";
    public const string TagPadWaitPicker = "Tag_Pad_WaitPicker";
    public const string TagPadWaitMiniPitch = "Tag_Pad_WaitMiniPitch";
    public const string TagPadWaitDialog = "Tag_Pad_WaitDialog";
    public const string TagPadLaneConnected = "Tag_Pad_LaneConnected";
    public const string TagPadModeTwo = "Tag_Pad_ModeTwo";
    public const string TagPadModeOne = "Tag_Pad_ModeOne";
    public const string TagPadSettings = "Tag_PadSettings";
    public const string TagPadSettingsTitle = "Tag_PadSettings_Title";
    public const string TagPadSettingsHint = "Tag_PadSettings_Hint";
    public const string TagPadSettingsChange = "Tag_PadSettings_Change";
    public const string TagPadSettingsCancelCapture = "Tag_PadSettings_CancelCapture";
    public const string TagPadSettingsReset = "Tag_PadSettings_Reset";
    public const string TagPadSettingsSwapTeams = "Tag_PadSettings_SwapTeams";
    public const string TagPadSettingsClose = "Tag_PadSettings_Close";
    public const string TagPadSettingsTeams = "Tag_PadSettings_Teams";
    public const string TagPadSettingsPressButton = "Tag_PadSettings_PressButton";
    public const string TagPadSettingsApplied = "Tag_PadSettings_Applied";
    public const string TagPadSettingsConflict = "Tag_PadSettings_Conflict";
    public const string TagPadSettingsInvalid = "Tag_PadSettings_Invalid";
    public const string TagPadSettingsTimedOut = "Tag_PadSettings_TimedOut";
    public const string TagPadSettingsResetDone = "Tag_PadSettings_ResetDone";
    public const string TagPadSettingsTeamsSwapped = "Tag_PadSettings_TeamsSwapped";
    public const string TagPadSettingsSaveFailed = "Tag_PadSettings_SaveFailed";
    public const string TagLayerNormal = "Tag_Layer_Normal";
    public const string TagLayerOutcomePicker = "Tag_Layer_OutcomePicker";
    public const string TagLayerMiniPitch = "Tag_Layer_MiniPitch";
    public const string TagLayerDialog = "Tag_Layer_Dialog";
    public const string TagLayerPresent = "Tag_Layer_Present";
    public const string TagPadLaneLost = "Tag_Pad_LaneLost";
    public const string TagPadLaneHome = "Tag_Pad_LaneHome";
    public const string TagPadLaneAway = "Tag_Pad_LaneAway";
    public const string TagPadLaneRow = "Tag_Pad_LaneRow";
    public const string TagPadLanesTitle = "Tag_Pad_LanesTitle";
    public const string TagPadTeamFixed = "Tag_Pad_TeamFixed";
    public const string TagPadDurationDropped = "Tag_Pad_DurationDropped";
    public const string TagPadFileBad = "Tag_Pad_FileBad";
    public const string TagPadFileNewer = "Tag_Pad_FileNewer";
    public const string PresentPadNothingSelected = "Present_Pad_NothingSelected";
    public const string PresentPadNoPlaylist = "Present_Pad_NoPlaylist";
    public const string TagRebindTitle = "Tag_Rebind_Title";
    public const string TagRebindChange = "Tag_Rebind_Change";
    public const string TagRebindReset = "Tag_Rebind_Reset";
    public const string TagRebindClose = "Tag_Rebind_Close";
    public const string TagRebindUnbound = "Tag_Rebind_Unbound";
    public const string TagRebindPressKey = "Tag_Rebind_PressKey";
    public const string TagRebindInvalidKey = "Tag_Rebind_InvalidKey";
    public const string TagRebindApplied = "Tag_Rebind_Applied";
    public const string TagRebindUpdated = "Tag_Rebind_Updated";
    public const string TagRebindCancelled = "Tag_Rebind_Cancelled";
    public const string TagRebindResetDone = "Tag_Rebind_ResetDone";
    public const string TagRebindConflictPrompt = "Tag_Rebind_ConflictPrompt";
    public const string TagRebindSwap = "Tag_Rebind_Swap";
    public const string TagRebindReplace = "Tag_Rebind_Replace";
    public const string TagRebindCancel = "Tag_Rebind_Cancel";
    public const string TagEditorTitle = "Tag_Editor_Title";
    public const string TagEditorBuiltInNotice = "Tag_Editor_BuiltInNotice";
    public const string TagEditorCustomVersionNotice = "Tag_Editor_CustomVersionNotice";
    public const string TagEditorNameLabel = "Tag_Editor_NameLabel";
    public const string TagEditorAddButton = "Tag_Editor_AddButton";
    public const string TagEditorRemove = "Tag_Editor_Remove";
    public const string TagEditorSave = "Tag_Editor_Save";
    public const string TagEditorCancel = "Tag_Editor_Cancel";
    public const string TagEditorColCode = "Tag_Editor_ColCode";
    public const string TagEditorColLabelTh = "Tag_Editor_ColLabelTh";
    public const string TagEditorColLabelEn = "Tag_Editor_ColLabelEn";
    public const string TagEditorColKind = "Tag_Editor_ColKind";
    public const string TagEditorColLead = "Tag_Editor_ColLead";
    public const string TagEditorColLag = "Tag_Editor_ColLag";
    public const string TagEditorColLocation = "Tag_Editor_ColLocation";
    public const string TagEditorColOutcomes = "Tag_Editor_ColOutcomes";
    public const string TagEditorErrEmpty = "Tag_Editor_ErrEmpty";
    public const string TagEditorErrCodeAscii = "Tag_Editor_ErrCodeAscii";
    public const string TagEditorErrDuplicateCode = "Tag_Editor_ErrDuplicateCode";
    public const string TagEditorErrLabels = "Tag_Editor_ErrLabels";
    public const string TagEditorErrLeadLag = "Tag_Editor_ErrLeadLag";

    // --- T12 Mini-Pitch ---
    public const string TagMiniPitchTitle = "Tag_MiniPitch_Title";
    public const string TagMiniPitchAssumed = "Tag_MiniPitch_Assumed";
    public const string TagMiniPitchDimensions = "Tag_MiniPitch_Dimensions";
    public const string TagMiniPitchDirG2 = "Tag_MiniPitch_DirG2";
    public const string TagMiniPitchDirG1 = "Tag_MiniPitch_DirG1";
    public const string TagMiniPitchDirUnknown = "Tag_MiniPitch_DirUnknown";
    public const string TagMiniPitchCursor = "Tag_MiniPitch_Cursor";
    public const string TagMiniPitchHint = "Tag_MiniPitch_Hint";
    public const string TagMiniPitchConfirm = "Tag_MiniPitch_Confirm";
    public const string TagMiniPitchSkip = "Tag_MiniPitch_Skip";
    public const string TagMiniPitchEditLoc = "Tag_MiniPitch_EditLoc";

    // --- T10 Timeline ---
    public const string TimelineTitle = "Timeline_Title";
    public const string TimelineGroupByCode = "Timeline_Group_ByCode";
    public const string TimelineGroupByTeam = "Timeline_Group_ByTeam";
    public const string TimelineZoomIn = "Timeline_ZoomIn";
    public const string TimelineZoomOut = "Timeline_ZoomOut";
    public const string TimelineZoomFit = "Timeline_ZoomFit";
    public const string TimelineEventCount = "Timeline_EventCount";
    public const string TimelineNoVideo = "Timeline_NoVideo";
    public const string TimelineFilterAll = "Timeline_Filter_All";
    public const string TimelineFilterCode = "Timeline_Filter_Code";
    public const string TimelineFilterTeam = "Timeline_Filter_Team";
    public const string TimelineFilterPlayer = "Timeline_Filter_Player";
    public const string TimelineFilterOutcome = "Timeline_Filter_Outcome";
    public const string TimelineFilterPeriod = "Timeline_Filter_Period";
    public const string TimelineFilterMissingOnly = "Timeline_Filter_MissingOnly";
    public const string TimelineFilterClear = "Timeline_Filter_Clear";
    public const string TimelineOutcomeUnknown = "Timeline_Outcome_Unknown";
    public const string TimelineMissingBadge = "Timeline_Missing_Badge";
    public const string TimelineDetailJump = "Timeline_Detail_Jump";
    public const string TimelineDetailDelete = "Timeline_Detail_Delete";
    public const string TimelineCtxJump = "Timeline_Ctx_Jump";
    public const string TimelineCtxCode = "Timeline_Ctx_Code";
    public const string TimelineCtxTeam = "Timeline_Ctx_Team";
    public const string TimelineCtxPlayer = "Timeline_Ctx_Player";
    public const string TimelineCtxOutcome = "Timeline_Ctx_Outcome";
    public const string TimelineCtxDelete = "Timeline_Ctx_Delete";

    // --- T15-UI Review Tracks Page ---
    public const string ReviewTitle = "Review_Title";
    public const string ReviewSectionVideo = "Review_Section_Video";
    public const string ReviewOverlayToggle = "Review_OverlayToggle";
    public const string ReviewOverlayStatusCount = "Review_OverlayStatus_Count";
    public const string ReviewOverlayStatusHidden = "Review_OverlayStatus_Hidden";
    public const string ReviewOverlayStatusNoVideo = "Review_OverlayStatus_NoVideo";
    public const string ReviewOverlayStatusNoTracks = "Review_OverlayStatus_NoTracks";
    public const string ReviewOverlayStatusLoading = "Review_OverlayStatus_Loading";
    public const string ReviewOverlayStatusFailed = "Review_OverlayStatus_Failed";
    public const string ReviewLabelVideo = "Review_Label_Video";
    public const string ReviewNoVideos = "Review_NoVideos";
    public const string ReviewOpenVideo = "Review_OpenVideo";
    public const string ReviewVfrWarning = "Review_VfrWarning";
    public const string ReviewSectionOptions = "Review_Section_Options";
    public const string ReviewLabelDevice = "Review_Label_Device";
    public const string ReviewDeviceDirectMl = "Review_Device_DirectMl";
    public const string ReviewDeviceCpu = "Review_Device_Cpu";
    public const string ReviewLabelFrameRange = "Review_Label_FrameRange";
    public const string ReviewRangeFull = "Review_Range_Full";
    public const string ReviewRangeCustom = "Review_Range_Custom";
    public const string ReviewRangeComingSoon = "Review_Range_ComingSoon";
    public const string ReviewTeamsConfigured = "Review_Teams_Configured";
    public const string ReviewTeamsDisabled = "Review_Teams_Disabled";

    /// <summary>Review Tracks note when the main kit colours of the teams were not both picked: the CV groups the teams by shirt colour itself (F-33).</summary>
    public const string ReviewTeamsCvOwn = "Review_Teams_CvOwn";

    /// <summary>Title of the confirmation when the window is closed while clips are being exported (F-32).</summary>
    public const string PresentCloseConfirmTitle = "Present_CloseConfirm_Title";

    /// <summary>Body of the confirmation when the window is closed while clips are being exported (F-32).</summary>
    public const string PresentCloseConfirmBody = "Present_CloseConfirm_Body";

    /// <summary>Title of the single confirmation when the window is closed while both a CV run and a clip export are active.</summary>
    public const string CloseConfirmBothTitle = "Close_ConfirmBoth_Title";

    /// <summary>Body of the single confirmation when the window is closed while both a CV run and a clip export are active.</summary>
    public const string CloseConfirmBothBody = "Close_ConfirmBoth_Body";
    public const string ReviewRun = "Review_Run";
    public const string ReviewResume = "Review_Resume";
    public const string ReviewCancel = "Review_Cancel";
    public const string ReviewOpenLog = "Review_OpenLog";
    public const string ReviewStageIdle = "Review_Stage_Idle";
    public const string ReviewStageVerifying = "Review_Stage_Verifying";
    public const string ReviewStageHash = "Review_Stage_Hash";
    public const string ReviewStageIndex = "Review_Stage_Index";
    public const string ReviewStageDetect = "Review_Stage_Detect";
    public const string ReviewStageTrack = "Review_Stage_Track";
    public const string ReviewStageTeam = "Review_Stage_Team";
    public const string ReviewStageWrite = "Review_Stage_Write";
    public const string ReviewStageImporting = "Review_Stage_Importing";
    public const string ReviewStageStepsFormat = "Review_Stage_StepsFormat";
    public const string ReviewProgressFrames = "Review_Progress_Frames";
    public const string ReviewProgressFramesFps = "Review_Progress_FramesFps";
    public const string ReviewProgressBytes = "Review_Progress_Bytes";
    public const string ReviewEtaUnknown = "Review_Eta_Unknown";
    public const string ReviewEtaValue = "Review_Eta_Value";
    public const string ReviewStatusCompleted = "Review_Status_Completed";
    public const string ReviewStatusCancelledImported = "Review_Status_CancelledImported";
    public const string ReviewStatusCancelledNotImported = "Review_Status_CancelledNotImported";
    public const string ReviewWarningProviderFallback = "Review_Warning_ProviderFallback";
    public const string ReviewWarningProtocolErrors = "Review_Warning_ProtocolErrors";
    public const string ReviewErrorStalled = "Review_Error_Stalled";
    public const string ReviewErrorCancelTimeout = "Review_Error_CancelTimeout";
    public const string ReviewErrorCrashed = "Review_Error_Crashed";
    public const string ReviewErrorUsage = "Review_Error_Usage";
    public const string ReviewErrorFailed = "Review_Error_Failed";
    public const string ReviewErrorHost = "Review_Error_Host";
    public const string ReviewErrorImportRejected = "Review_Error_ImportRejected";
    public const string ReviewErrorVideoVerify = "Review_Error_VideoVerify";
    public const string ReviewErrorOpenLog = "Review_Error_OpenLog";
    public const string ReviewStCvCoverage = "Review_St_CvCoverage";
    public const string ReviewStCvVideoMismatch = "Review_St_CvVideoMismatch";
    public const string ReviewStCvFrameCount = "Review_St_CvFrameCount";
    public const string ReviewStCvManifest = "Review_St_CvManifest";
    public const string ReviewStCvContract = "Review_St_CvContract";
    public const string ReviewStCvStatus = "Review_St_CvStatus";
    public const string ReviewStCvPart = "Review_St_CvPart";
    public const string ReviewStVideoNotBound = "Review_St_VideoNotBound";
    public const string ReviewCloseConfirmTitle = "Review_CloseConfirm_Title";
    public const string ReviewCloseConfirmBody = "Review_CloseConfirm_Body";
    public const string TagShutdownSaveFailedTitle = "Tag_Shutdown_SaveFailed_Title";
    public const string TagShutdownSaveFailedBody = "Tag_Shutdown_SaveFailed_Body";
    public const string TagShutdownTimeout = "Tag_Shutdown_Timeout";

    /// <summary>Key of "Events".</summary>
    public const string PresentClipsHeader = "Present_Clips_Header";

    /// <summary>Key of "Playlist".</summary>
    public const string PresentPlaylistHeader = "Present_Playlist_Header";

    /// <summary>Key of "Export MP4".</summary>
    public const string PresentExportHeader = "Present_Export_Header";

    /// <summary>Key of "Open a project to see its clips.".</summary>
    public const string PresentNoProject = "Present_NoProject";

    /// <summary>Key of "No event matches the filters.".</summary>
    public const string PresentNoClips = "Present_NoClips";

    /// <summary>Key of "{0} of {1} events".</summary>
    public const string PresentClipCount = "Present_ClipCount";

    /// <summary>Key of "Check all".</summary>
    public const string PresentCheckAll = "Present_CheckAll";

    /// <summary>Key of "Uncheck all".</summary>
    public const string PresentUncheckAll = "Present_UncheckAll";

    /// <summary>Key of "Add checked to playlist".</summary>
    public const string PresentAddChecked = "Present_AddChecked";

    /// <summary>Key of "Clip: frames {0} to {1}".</summary>
    public const string PresentClipRange = "Present_Clip_Range";

    /// <summary>Key of "Clip: UNKNOWN".</summary>
    public const string PresentClipRangeUnknown = "Present_Clip_RangeUnknown";

    /// <summary>Key of "(default lead/lag: button not found)".</summary>
    public const string PresentClipDefaultLeadLag = "Present_Clip_DefaultLeadLag";

    /// <summary>Key of "Play clip".</summary>
    public const string PresentClipPlay = "Present_Clip_Play";

    /// <summary>Key of "Name".</summary>
    public const string PresentPlaylistNameLabel = "Present_Playlist_NameLabel";

    /// <summary>Key of "New".</summary>
    public const string PresentPlaylistNew = "Present_Playlist_New";

    /// <summary>Key of "Rename".</summary>
    public const string PresentPlaylistRename = "Present_Playlist_Rename";

    /// <summary>Key of "Delete".</summary>
    public const string PresentPlaylistDelete = "Present_Playlist_Delete";

    /// <summary>Key of "Playlist {0}".</summary>
    public const string PresentDefaultName = "Present_DefaultName";

    /// <summary>Key of "No playlist yet. Type a name and press New.".</summary>
    public const string PresentNoPlaylists = "Present_NoPlaylists";

    /// <summary>Key of "The playlist is empty. Check clips and add them.".</summary>
    public const string PresentItemsEmpty = "Present_ItemsEmpty";

    /// <summary>Key of "Event deleted".</summary>
    public const string PresentEventDeleted = "Present_EventDeleted";

    /// <summary>Key of "Up".</summary>
    public const string PresentMoveUp = "Present_MoveUp";

    /// <summary>Key of "Down".</summary>
    public const string PresentMoveDown = "Present_MoveDown";

    /// <summary>Key of "Remove".</summary>
    public const string PresentRemoveItem = "Present_RemoveItem";

    /// <summary>Key of "Play playlist".</summary>
    public const string PresentPlay = "Present_Play";

    /// <summary>Key of "Stop".</summary>
    public const string PresentStop = "Present_Stop";

    /// <summary>Key of "Playing clip {0} of {1}: {2}".</summary>
    public const string PresentPlaying = "Present_Playing";

    /// <summary>Key of "Playlist finished.".</summary>
    public const string PresentPlayFinished = "Present_PlayFinished";

    /// <summary>Key of "Stopped.".</summary>
    public const string PresentPlayStopped = "Present_PlayStopped";

    /// <summary>Key of "No clip in the list can be played.".</summary>
    public const string PresentPlayNothing = "Present_PlayNothing";

    /// <summary>Key of "The video of this clip is not available. Open or locate it on the Import page.".</summary>
    public const string PresentVideoUnavailable = "Present_VideoUnavailable";

    /// <summary>Key of "Playlist change failed: {0}".</summary>
    public const string PresentPlaylistError = "Present_PlaylistError";

    /// <summary>Key of "event not found".</summary>
    public const string PresentSkipMissing = "Present_Skip_Missing";

    /// <summary>Key of "video is not in the project".</summary>
    public const string PresentSkipNoVideo = "Present_Skip_NoVideo";

    /// <summary>Key of "outside the video".</summary>
    public const string PresentSkipOutside = "Present_Skip_Outside";

    /// <summary>Key of "Encoder".</summary>
    public const string PresentEncoderLabel = "Present_Encoder_Label";

    /// <summary>Key of "MF (Windows built-in)".</summary>
    public const string PresentEncoderMf = "Present_Encoder_Mf";

    /// <summary>Key of "NVENC (NVIDIA)".</summary>
    public const string PresentEncoderNvenc = "Present_Encoder_Nvenc";

    /// <summary>Key of "AMF (AMD)".</summary>
    public const string PresentEncoderAmf = "Present_Encoder_Amf";

    /// <summary>Key of "QSV (Intel)".</summary>
    public const string PresentEncoderQsv = "Present_Encoder_Qsv";

    /// <summary>Key of "Folder".</summary>
    public const string PresentFolderLabel = "Present_Folder_Label";

    /// <summary>Key of "Browse...".</summary>
    public const string PresentBrowse = "Present_Browse";

    /// <summary>Key of "Choose the folder for the clips".</summary>
    public const string PresentFolderDialogTitle = "Present_Folder_DialogTitle";

    /// <summary>Key of "Export".</summary>
    public const string PresentExport = "Present_Export";

    /// <summary>Key of "Cancel export".</summary>
    public const string PresentExportCancel = "Present_Export_Cancel";

    /// <summary>Key of "Clip {0} of {1}: {2}%".</summary>
    public const string PresentExportProgress = "Present_Export_Progress";

    /// <summary>Key of "Exported {0} of {1} clips to {2}".</summary>
    public const string PresentExportDone = "Present_Export_Done";

    /// <summary>Key of "Stopped: {0} of {1} clips exported".</summary>
    public const string PresentExportFailed = "Present_Export_Failed";

    /// <summary>Key of "Cancelled after {0} of {1} clips. Nothing half-written is kept.".</summary>
    public const string PresentExportCancelled = "Present_Export_Cancelled";

    /// <summary>Key of "No clip can be exported from this playlist.".</summary>
    public const string PresentExportNothing = "Present_Export_Nothing";

    /// <summary>Key of "No encoder could write {0}:".</summary>
    public const string PresentExportAllFailed = "Present_Export_AllFailed";

    /// <summary>Key of "{0} failed: {1}".</summary>
    public const string PresentExportClipFailed = "Present_Export_ClipFailed";

    /// <summary>Key of "Type a full folder path, for example C:\Clips".</summary>
    public const string PresentExportFolderInvalid = "Present_Export_FolderInvalid";

    /// <summary>Key of "Export needs the real video player, not the simulated one.".</summary>
    public const string PresentExportNeedsRealPlayer = "Present_Export_NeedsRealPlayer";

    /// <summary>Key of "{0}: written with {1}".</summary>
    public const string PresentExportLineDone = "Present_Export_Line_Done";

    /// <summary>Key of "{0}: failed ({1})".</summary>
    public const string PresentExportLineFailed = "Present_Export_Line_Failed";

    /// <summary>Key of "{0}: cancelled, nothing kept".</summary>
    public const string PresentExportLineCancelled = "Present_Export_Line_Cancelled";

    /// <summary>Key of "{0}: not started".</summary>
    public const string PresentExportLineNotStarted = "Present_Export_Line_NotStarted";

    /// <summary>Key of "{0}: left out ({1})".</summary>
    public const string PresentExportLineSkipped = "Present_Export_Line_Skipped";

    /// <summary>Key of "Playlist".</summary>
    public const string PresentPlaylistLabel = "Present_Playlist_Label";

    /// <summary>Key of "Stopped: 3 clips in a row failed with the same error. {0} of {1} clips exported".</summary>
    public const string PresentExportRepeatedFailure = "Present_Export_RepeatedFailure";

    /// <summary>Key of "Pitch map (positions on the pitch)".</summary>
    public const string MiniMapTitle = "MiniMap_Title";

    /// <summary>Key of "Pitch map of this frame, goal G1 on the left".</summary>
    public const string MiniMapName = "MiniMap_Name";

    /// <summary>Key of "No video to show on the map".</summary>
    public const string MiniMapStatusNoVideo = "MiniMap_Status_NoVideo";

    /// <summary>Key of "Reading the positions of this frame...".</summary>
    public const string MiniMapStatusLoading = "MiniMap_Status_Loading";

    /// <summary>Key of "Could not read the positions of this frame (this does not mean nobody is on the pitch)".</summary>
    public const string MiniMapStatusFailed = "MiniMap_Status_Failed";

    /// <summary>Key of "The pitch size is not confirmed on the Calibrate page, so positions on the pitch are UNKNOWN".</summary>
    public const string MiniMapStatusNoSize = "MiniMap_Status_NoSize";

    /// <summary>Key of "No tracks in this frame".</summary>
    public const string MiniMapStatusNoTracks = "MiniMap_Status_NoTracks";

    /// <summary>Key of "This frame has {0} tracks but none has a known position on the pitch (no usable calibration for this span)".</summary>
    public const string MiniMapStatusAllUnknown = "MiniMap_Status_AllUnknown";

    /// <summary>Key of "{0} dots on the pitch · {1} tracks with unknown position".</summary>
    public const string MiniMapStatusCount = "MiniMap_Status_Count";

    /// <summary>Key of "{0} tracks have no pitch position yet · calculating {1}%".</summary>
    public const string MiniMapStatusUnknownComputing = "MiniMap_Status_UnknownComputing";

    /// <summary>Key of "Selected {0}: x = {1} m, y = {2} m".</summary>
    public const string MiniMapSelectedPosition = "MiniMap_Selected_Position";

    /// <summary>Key of "Selected {0}: pitch position unknown".</summary>
    public const string MiniMapSelectedUnknown = "MiniMap_Selected_Unknown";

    /// <summary>Key of "Selected {0}: not in this frame".</summary>
    public const string MiniMapSelectedAbsent = "MiniMap_Selected_Absent";

    /// <summary>Key of "This frame has {0} tracks whose pitch position is ambiguous (a point at or behind the horizon of the camera, or calibrations that overlap)".</summary>
    public const string MiniMapStatusAllAmbiguous = "MiniMap_Status_AllAmbiguous";

    /// <summary>Key of "{0} tracks of this frame have no known pitch position".</summary>
    public const string MiniMapStatusAllOther = "MiniMap_Status_AllOther";

    /// <summary>Key of "{0} tracks have no pitch position · the calculation was stopped".</summary>
    public const string MiniMapStatusUnknownCancelled = "MiniMap_Status_UnknownCancelled";

    /// <summary>Key of "{0} tracks have no pitch position · the calculation failed".</summary>
    public const string MiniMapStatusUnknownFailed = "MiniMap_Status_UnknownFailed";

    /// <summary>Key of "Pitch position calculation".</summary>
    public const string ProjectionTitle = "Projection_Title";

    /// <summary>Key of "Pitch positions not calculated yet".</summary>
    public const string ProjectionStatusIdle = "Projection_Status_Idle";

    /// <summary>Key of "Checking whether the pitch positions need calculating...".</summary>
    public const string ProjectionStatusChecking = "Projection_Status_Checking";

    /// <summary>Key of "Calculating pitch positions {0}%".</summary>
    public const string ProjectionStatusComputing = "Projection_Status_Computing";

    /// <summary>Key of "Pitch positions are up to date".</summary>
    public const string ProjectionStatusUpToDate = "Projection_Status_UpToDate";

    /// <summary>Key of "No usable calibration yet, so pitch positions are UNKNOWN".</summary>
    public const string ProjectionStatusNoCalibration = "Projection_Status_NoCalibration";

    /// <summary>Key of "Calculation stopped; some positions are still old. Press "Calculate again" to continue".</summary>
    public const string ProjectionStatusCancelled = "Projection_Status_Cancelled";

    /// <summary>Key of "Calculating the pitch positions failed (the project file could not be read or written). Press "Calculate again" to try again".</summary>
    public const string ProjectionStatusFailed = "Projection_Status_Failed";

    /// <summary>Key of "Stop calculating".</summary>
    public const string ProjectionCancel = "Projection_Cancel";

    /// <summary>Key of "Calculate again".</summary>
    public const string ProjectionRetry = "Projection_Retry";

    /// <summary>Key of "Pitch position calculation progress".</summary>
    public const string ProjectionProgressName = "Projection_Progress_Name";

    /// <summary>Key of "The track display is turned off".</summary>
    public const string MiniMapStatusHidden = "MiniMap_Status_Hidden";

    // ---- T18b: editing tracks (one block; the Analyze work of T20b adds its own block elsewhere)

    /// <summary>Key of "Selected track".</summary>
    public const string TrackEditSectionSelected = "TrackEdit_Section_Selected";

    /// <summary>Key of "Edit tracks".</summary>
    public const string TrackEditSectionEdit = "TrackEdit_Section_Edit";

    /// <summary>Key of "Needs review".</summary>
    public const string TrackEditSectionReview = "TrackEdit_Section_Review";

    /// <summary>Key of "CV colour groups".</summary>
    public const string TrackEditSectionGroups = "TrackEdit_Section_Groups";

    /// <summary>Key of "No track selected. Click a box on the video or a dot on the map.".</summary>
    public const string TrackEditNone = "TrackEdit_None";

    /// <summary>Key of "Track: {0}".</summary>
    public const string TrackEditInfoId = "TrackEdit_Info_Id";

    /// <summary>Key of "Frames: {0} to {1} ({2} points)".</summary>
    public const string TrackEditInfoSpan = "TrackEdit_Info_Span";

    /// <summary>Key of "Frames: none (the track has no points)".</summary>
    public const string TrackEditInfoNoPoints = "TrackEdit_Info_NoPoints";

    /// <summary>Key of "Role: {0}".</summary>
    public const string TrackEditInfoRole = "TrackEdit_Info_Role";

    /// <summary>Key of "Team: {0}".</summary>
    public const string TrackEditInfoTeam = "TrackEdit_Info_Team";

    /// <summary>Key of "Player: {0}".</summary>
    public const string TrackEditInfoPlayer = "TrackEdit_Info_Player";

    /// <summary>Key of "Identity set by: {0}".</summary>
    public const string TrackEditInfoSource = "TrackEdit_Info_Source";

    /// <summary>Key of "Needs review: {0}".</summary>
    public const string TrackEditInfoReview = "TrackEdit_Info_Review";

    /// <summary>Key of "yes".</summary>
    public const string TrackEditYes = "TrackEdit_Yes";

    /// <summary>Key of "no".</summary>
    public const string TrackEditNo = "TrackEdit_No";

    /// <summary>Key of "UNKNOWN".</summary>
    public const string TrackEditUnknown = "TrackEdit_Unknown";

    /// <summary>Key of "(deleted)".</summary>
    public const string TrackEditDeletedMark = "TrackEdit_DeletedMark";

    /// <summary>Key of "Player".</summary>
    public const string TrackEditRolePlayer = "TrackEdit_Role_Player";

    /// <summary>Key of "Goalkeeper".</summary>
    public const string TrackEditRoleGoalkeeper = "TrackEdit_Role_Goalkeeper";

    /// <summary>Key of "Referee".</summary>
    public const string TrackEditRoleReferee = "TrackEdit_Role_Referee";

    /// <summary>Key of "Other".</summary>
    public const string TrackEditRoleOther = "TrackEdit_Role_Other";

    /// <summary>Key of "Role not set".</summary>
    public const string TrackEditRoleUnknownChoice = "TrackEdit_Role_UnknownChoice";

    /// <summary>Key of "a person".</summary>
    public const string TrackEditSourceHuman = "TrackEdit_Source_Human";

    /// <summary>Key of "the CV".</summary>
    public const string TrackEditSourceCv = "TrackEdit_Source_Cv";

    /// <summary>Key of "interpolation".</summary>
    public const string TrackEditSourceInterpolated = "TrackEdit_Source_Interpolated";

    /// <summary>Key of "inference".</summary>
    public const string TrackEditSourceInferred = "TrackEdit_Source_Inferred";

    /// <summary>Key of "an import".</summary>
    public const string TrackEditSourceImported = "TrackEdit_Source_Imported";

    /// <summary>Key of "Home: {0}".</summary>
    public const string TrackEditTeamHome = "TrackEdit_Team_Home";

    /// <summary>Key of "Away: {0}".</summary>
    public const string TrackEditTeamAway = "TrackEdit_Team_Away";

    /// <summary>Key of "Team not set".</summary>
    public const string TrackEditTeamUnknownChoice = "TrackEdit_Team_UnknownChoice";

    /// <summary>Key of "Role".</summary>
    public const string TrackEditLabelRole = "TrackEdit_Label_Role";

    /// <summary>Key of "Team".</summary>
    public const string TrackEditLabelTeam = "TrackEdit_Label_Team";

    /// <summary>Key of "Shirt number".</summary>
    public const string TrackEditLabelShirt = "TrackEdit_Label_Shirt";

    /// <summary>Key of "Find player".</summary>
    public const string TrackEditApplyShirt = "TrackEdit_ApplyShirt";

    /// <summary>Key of "Merge the two tracks".</summary>
    public const string TrackEditMerge = "TrackEdit_Merge";

    /// <summary>Key of "Split at this frame".</summary>
    public const string TrackEditSplit = "TrackEdit_Split";

    /// <summary>Key of "Delete track".</summary>
    public const string TrackEditDelete = "TrackEdit_Delete";

    /// <summary>Key of "Undo".</summary>
    public const string TrackEditUndo = "TrackEdit_Undo";

    /// <summary>Key of "Redo".</summary>
    public const string TrackEditRedo = "TrackEdit_Redo";

    /// <summary>Key of "Use selected as 2nd track".</summary>
    public const string TrackEditPickSecond = "TrackEdit_PickSecond";

    /// <summary>Key of "Clear 2nd track".</summary>
    public const string TrackEditClearSecond = "TrackEdit_ClearSecond";

    /// <summary>Key of "2nd track (to merge with): none. Ctrl+click a box or a dot, or press the button.".</summary>
    public const string TrackEditSecondNone = "TrackEdit_Second_None";

    /// <summary>Key of "2nd track (to merge with): {0}".</summary>
    public const string TrackEditSecondSet = "TrackEdit_Second_Set";

    /// <summary>Key of "Ctrl+Z undoes and Ctrl+Y redoes track edits (tagging has its own undo). Every edit pins the tracks it touches, so a new CV run keeps it.".</summary>
    public const string TrackEditKeysHint = "TrackEdit_KeysHint";

    /// <summary>Key of "Merged: {0} points moved into track {1}.".</summary>
    public const string TrackEditDoneMerge = "TrackEdit_Done_Merge";

    /// <summary>Key of "Split: {0} points moved into the new track {1}.".</summary>
    public const string TrackEditDoneSplit = "TrackEdit_Done_Split";

    /// <summary>Key of "Track {0} deleted (Undo brings it back).".</summary>
    public const string TrackEditDoneDelete = "TrackEdit_Done_Delete";

    /// <summary>Key of "Track {0} updated.".</summary>
    public const string TrackEditDoneIdentity = "TrackEdit_Done_Identity";

    /// <summary>Key of "Player {0} set on track {1}.".</summary>
    public const string TrackEditDonePlayer = "TrackEdit_Done_Player";

    /// <summary>Key of "Undone.".</summary>
    public const string TrackEditDoneUndo = "TrackEdit_Done_Undo";

    /// <summary>Key of "Redone.".</summary>
    public const string TrackEditDoneRedo = "TrackEdit_Done_Redo";

    /// <summary>Key of "The review flag was cleared.".</summary>
    public const string TrackEditDoneDismiss = "TrackEdit_Done_Dismiss";

    /// <summary>Key of "Proposal accepted: the identity moved to the new track.".</summary>
    public const string TrackEditDoneAccept = "TrackEdit_Done_Accept";

    /// <summary>Key of "Proposal rejected.".</summary>
    public const string TrackEditDoneReject = "TrackEdit_Done_Reject";

    /// <summary>Key of "The colour groups were saved: {0} tracks changed team.".</summary>
    public const string TrackEditDoneMapping = "TrackEdit_Done_Mapping";

    /// <summary>Key of "These two tracks both have points in the same frames, so they cannot be merged. {0}".</summary>
    public const string TrackEditErrOverlap = "TrackEdit_Err_Overlap";

    /// <summary>Key of "People set different roles, teams or players on the two tracks. Make them agree first.".</summary>
    public const string TrackEditErrConflict = "TrackEdit_Err_Conflict";

    /// <summary>Key of "That track is deleted.".</summary>
    public const string TrackEditErrDeleted = "TrackEdit_Err_Deleted";

    /// <summary>Key of "A split needs points before this frame and from this frame on. Move the video to a frame inside the track.".</summary>
    public const string TrackEditErrSplitRange = "TrackEdit_Err_SplitRange";

    /// <summary>Key of "The two tracks belong to different videos.".</summary>
    public const string TrackEditErrVideo = "TrackEdit_Err_Video";

    /// <summary>Key of "That track no longer exists.".</summary>
    public const string TrackEditErrNotFound = "TrackEdit_Err_NotFound";

    /// <summary>Key of "That proposal was already decided.".</summary>
    public const string TrackEditErrProposal = "TrackEdit_Err_Proposal";

    /// <summary>Key of "Cannot undo or redo: the track was changed after that edit. Nothing was changed.".</summary>
    public const string TrackEditErrUndoConflict = "TrackEdit_Err_UndoConflict";

    /// <summary>Key of "There is nothing to undo or redo.".</summary>
    public const string TrackEditErrNothing = "TrackEdit_Err_Nothing";


    /// <summary>Key of "The edit failed and nothing was changed: {0}".</summary>
    public const string TrackEditErrGeneric = "TrackEdit_Err_Generic";

    /// <summary>Key of "Pick two different tracks.".</summary>
    public const string TrackEditErrSameTrack = "TrackEdit_Err_SameTrack";

    /// <summary>Key of "No video frame is shown.".</summary>
    public const string TrackEditErrNoFrame = "TrackEdit_Err_NoFrame";

    /// <summary>Key of "Type a whole number from 0 to 999.".</summary>
    public const string TrackEditShirtInvalid = "TrackEdit_Shirt_Invalid";

    /// <summary>Key of "The team of this track is UNKNOWN, so a shirt number cannot be looked up. Set the team first.".</summary>
    public const string TrackEditShirtTeamUnknown = "TrackEdit_Shirt_TeamUnknown";

    /// <summary>Key of "The team has no player with number {0}. No player was created; add the player in Match Setup.".</summary>
    public const string TrackEditShirtNotFound = "TrackEdit_Shirt_NotFound";

    /// <summary>Key of "The team has more than one player with number {0}. Nothing was chosen.".</summary>
    public const string TrackEditShirtAmbiguous = "TrackEdit_Shirt_Ambiguous";

    /// <summary>Key of "Nothing needs review.".</summary>
    public const string TrackEditReviewEmpty = "TrackEdit_Review_Empty";

    /// <summary>Key of "{0} to check".</summary>
    public const string TrackEditReviewCount = "TrackEdit_Review_Count";

    /// <summary>Key of "{0} is flagged for review (frames {1} to {2}).".</summary>
    public const string TrackEditReviewFlagged = "TrackEdit_Review_Flagged";

    /// <summary>Key of "{0}, which a person edited, may be {1} of the newer run (overlap {2} frames, IoU {3}).".</summary>
    public const string TrackEditReviewProposal = "TrackEdit_Review_Proposal";

    /// <summary>Key of "{0}, which a person deleted, may be {1} of the newer run (overlap {2} frames, IoU {3}). Accepting deletes {1} too.".</summary>
    public const string TrackEditReviewProposalDeleted = "TrackEdit_Review_ProposalDeleted";

    /// <summary>Key of "Go to frame".</summary>
    public const string TrackEditReviewJump = "TrackEdit_Review_Jump";

    /// <summary>Key of "Mark as checked".</summary>
    public const string TrackEditReviewDismiss = "TrackEdit_Review_Dismiss";

    /// <summary>Key of "Accept".</summary>
    public const string TrackEditReviewAccept = "TrackEdit_Review_Accept";

    /// <summary>Key of "Reject".</summary>
    public const string TrackEditReviewReject = "TrackEdit_Review_Reject";

    /// <summary>Key of "This video has no CV run yet.".</summary>
    public const string TrackEditGroupsNoRun = "TrackEdit_Groups_NoRun";

    /// <summary>Key of "This run was imported before colour groups were saved, so they are UNKNOWN. Run the CV again to get them.".</summary>
    public const string TrackEditGroupsMissing = "TrackEdit_Groups_Missing";

    /// <summary>Key of "Set up the match (home and away teams) first.".</summary>
    public const string TrackEditGroupsNoMatch = "TrackEdit_Groups_NoMatch";

    /// <summary>Key of "Group A: {0} tracks".</summary>
    public const string TrackEditGroupsA = "TrackEdit_Groups_A";

    /// <summary>Key of "Group B: {0} tracks".</summary>
    public const string TrackEditGroupsB = "TrackEdit_Groups_B";

    /// <summary>Key of "approximate shirt colour {0}".</summary>
    public const string TrackEditGroupsColour = "TrackEdit_Groups_Colour";

    /// <summary>Key of "shirt colour UNKNOWN".</summary>
    public const string TrackEditGroupsColourUnknown = "TrackEdit_Groups_ColourUnknown";

    /// <summary>Key of "Group A is".</summary>
    public const string TrackEditGroupsTeamA = "TrackEdit_Groups_TeamA";

    /// <summary>Key of "Group B is".</summary>
    public const string TrackEditGroupsTeamB = "TrackEdit_Groups_TeamB";

    /// <summary>Key of "Not set".</summary>
    public const string TrackEditGroupsChoiceNone = "TrackEdit_Groups_ChoiceNone";

    /// <summary>Key of "Save".</summary>
    public const string TrackEditGroupsApply = "TrackEdit_Groups_Apply";

    /// <summary>Key of "Swap A and B".</summary>
    public const string TrackEditGroupsSwap = "TrackEdit_Groups_Swap";

    /// <summary>Key of "Group A and group B cannot be the same team.".</summary>
    public const string TrackEditGroupsSame = "TrackEdit_Groups_Same";

    /// <summary>Key of "Choose a team for both groups.".</summary>
    public const string TrackEditGroupsNeedBoth = "TrackEdit_Groups_NeedBoth";

    /// <summary>Key of "Only tracks whose team came from the CV change. A team a person chose stays.".</summary>
    public const string TrackEditGroupsHint = "TrackEdit_Groups_Hint";

    /// <summary>Key of "Colour of group A".</summary>
    public const string TrackEditSwatchA = "TrackEdit_Swatch_A";

    /// <summary>Key of "Colour of group B".</summary>
    public const string TrackEditSwatchB = "TrackEdit_Swatch_B";

    /// <summary>Key of "Cannot accept: the old track holds boxes you drew in frames the new track also covers, and accepting would hide them. Nothing was changed. Reject the proposal instead.".</summary>
    public const string TrackEditErrProposalHumanPoints = "TrackEdit_Err_ProposalHumanPoints";

    /// <summary>Key of "A player can only be set when the team of the track is known. Set the team first.".</summary>
    public const string TrackEditErrPlayerNeedsTeam = "TrackEdit_Err_PlayerNeedsTeam";

    /// <summary>Key of "That player does not belong to the team of the track.".</summary>
    public const string TrackEditErrPlayerTeam = "TrackEdit_Err_PlayerTeam";

    /// <summary>Key of "That track is not waiting for review (it may have been checked already).".</summary>
    public const string TrackEditErrNotFlagged = "TrackEdit_Err_NotFlagged";

    /// <summary>Key of "The split could not give the new track an id because one with that id exists. Try again.".</summary>
    public const string TrackEditErrNewIdInUse = "TrackEdit_Err_NewIdInUse";

    /// <summary>Key of "They share frames {0} to {1}.".</summary>
    public const string TrackEditErrOverlapFrames = "TrackEdit_Err_OverlapFrames";

    /// <summary>Key of "{0}, which a person deleted, may be back: it fits several tracks of the newer run (it covered frames {1} to {2}).".</summary>
    public const string TrackEditReviewFlaggedDeleted = "TrackEdit_Review_FlaggedDeleted";
    /// <summary>Key of "Match statistics".</summary>
    public const string AnalyzeTitle = "Analyze_Title";

    /// <summary>Key of "Calculate again".</summary>
    public const string AnalyzeRefresh = "Analyze_Refresh";

    /// <summary>Key of "Read the tags again and recalculate the numbers".</summary>
    public const string AnalyzeRefreshHelp = "Analyze_Refresh_Help";

    /// <summary>Key of "Show everything".</summary>
    public const string AnalyzeClearFilters = "Analyze_ClearFilters";

    /// <summary>Key of "Half".</summary>
    public const string AnalyzeFilterPeriod = "Analyze_Filter_Period";

    /// <summary>Key of "Team".</summary>
    public const string AnalyzeFilterTeam = "Analyze_Filter_Team";

    /// <summary>Key of "Player".</summary>
    public const string AnalyzeFilterPlayer = "Analyze_Filter_Player";

    /// <summary>Key of "Calculating the statistics".</summary>
    public const string AnalyzeBusyName = "Analyze_Busy_Name";

    /// <summary>Key of "Open or create a project on the Import page to see its statistics.".</summary>
    public const string AnalyzeNoProject = "Analyze_NoProject";

    /// <summary>Key of "This project has no match yet. Set one up on the Import page or tag an event.".</summary>
    public const string AnalyzeNoMatch = "Analyze_NoMatch";

    /// <summary>Key of "No events are tagged in this match yet.".</summary>
    public const string AnalyzeNoEvents = "Analyze_NoEvents";

    /// <summary>Key of "The statistics could not be calculated (the project could not be read).".</summary>
    public const string AnalyzeFailed = "Analyze_Failed";

    /// <summary>Key of "The video of this event could not be opened (its file is missing or it is not in this project).".</summary>
    public const string AnalyzeJumpFailed = "Analyze_Jump_Failed";

    /// <summary>Key of "{0} vs {1}".</summary>
    public const string AnalyzeMatchText = "Analyze_Match_Text";

    /// <summary>Key of "{0} events counted".</summary>
    public const string AnalyzeStatusCounted = "Analyze_Status_Counted";

    /// <summary>Key of "Left out of the count: {0} deleted, {1} of another match".</summary>
    public const string AnalyzeStatusLeftOut = "Analyze_Status_LeftOut";

    /// <summary>Key of "Counted as tagged: {0} players not in the roster, {1} players of the other team".</summary>
    public const string AnalyzeStatusRoster = "Analyze_Status_Roster";

    /// <summary>Key of "Pitch {0} x {1} m".</summary>
    public const string AnalyzePitchSize = "Analyze_Pitch_Size";

    /// <summary>Key of "Pitch size is UNKNOWN: 105 x 68 m is used only to draw the maps".</summary>
    public const string AnalyzePitchAssumed = "Analyze_Pitch_Assumed";

    /// <summary>Key of "UNKNOWN".</summary>
    public const string AnalyzeUnknown = "Analyze_Unknown";

    /// <summary>Key of "Overview by team".</summary>
    public const string AnalyzeCardsTitle = "Analyze_Cards_Title";

    /// <summary>Key of "Team UNKNOWN".</summary>
    public const string AnalyzeCardUnknownTeam = "Analyze_Card_UnknownTeam";

    /// <summary>Key of "Team not in the roster".</summary>
    public const string AnalyzeCardTeamMissing = "Analyze_Card_TeamMissing";

    /// <summary>Key of "Events".</summary>
    public const string AnalyzeLineEvents = "Analyze_Line_Events";

    /// <summary>Key of "Shots".</summary>
    public const string AnalyzeLineShotsTotal = "Analyze_Line_ShotsTotal";

    /// <summary>Key of "Shots on target (goals, saved, on target)".</summary>
    public const string AnalyzeLineShotsOnTarget = "Analyze_Line_ShotsOnTarget";

    /// <summary>Key of "Goals".</summary>
    public const string AnalyzeLineShotsGoals = "Analyze_Line_ShotsGoals";

    /// <summary>Key of "Shots, other known result".</summary>
    public const string AnalyzeLineShotsOtherResult = "Analyze_Line_ShotsOtherResult";

    /// <summary>Key of "Shots, result UNKNOWN".</summary>
    public const string AnalyzeLineShotsUnknown = "Analyze_Line_ShotsUnknown";

    /// <summary>Key of "xG (expected goals)".</summary>
    public const string AnalyzeLineXg = "Analyze_Line_Xg";

    /// <summary>Key of "Passes".</summary>
    public const string AnalyzeLinePassesTotal = "Analyze_Line_PassesTotal";

    /// <summary>Key of "Passes completed".</summary>
    public const string AnalyzeLinePassesSuccessful = "Analyze_Line_PassesSuccessful";

    /// <summary>Key of "Pass completion (known results only)".</summary>
    public const string AnalyzeLinePassesRate = "Analyze_Line_PassesRate";

    /// <summary>Key of "Passes, other result".</summary>
    public const string AnalyzeLinePassesOther = "Analyze_Line_PassesOther";

    /// <summary>Key of "Passes, result UNKNOWN".</summary>
    public const string AnalyzeLinePassesUnknown = "Analyze_Line_PassesUnknown";

    /// <summary>Key of "Fouls".</summary>
    public const string AnalyzeLineFoulsTotal = "Analyze_Line_FoulsTotal";

    /// <summary>Key of "Yellow cards".</summary>
    public const string AnalyzeLineFoulsYellow = "Analyze_Line_FoulsYellow";

    /// <summary>Key of "Red cards".</summary>
    public const string AnalyzeLineFoulsRed = "Analyze_Line_FoulsRed";

    /// <summary>Key of "Fouls, other result".</summary>
    public const string AnalyzeLineFoulsOther = "Analyze_Line_FoulsOther";

    /// <summary>Key of "Fouls, card UNKNOWN".</summary>
    public const string AnalyzeLineFoulsUnknown = "Analyze_Line_FoulsUnknown";

    /// <summary>Key of "Set pieces".</summary>
    public const string AnalyzeLineSetPieces = "Analyze_Line_SetPieces";

    /// <summary>Key of "Other events (no statistic)".</summary>
    public const string AnalyzeLineEventsOther = "Analyze_Line_EventsOther";

    /// <summary>Key of "No player named".</summary>
    public const string AnalyzeLineNoPlayer = "Analyze_Line_NoPlayer";

    /// <summary>Key of "Missing information in the events shown".</summary>
    public const string AnalyzeCompleteTitle = "Analyze_Complete_Title";

    /// <summary>Key of "Events {0}: team UNKNOWN {1}, player UNKNOWN {2}, result UNKNOWN {3}, location UNKNOWN {4}, half UNKNOWN {5}".</summary>
    public const string AnalyzeCompleteLine = "Analyze_Complete_Line";

    /// <summary>Key of "Shot map (attacking left to right)".</summary>
    public const string AnalyzeShotMapTitle = "Analyze_ShotMap_Title";

    /// <summary>Key of "Shot map".</summary>
    public const string AnalyzeShotMapName = "Analyze_ShotMap_Name";

    /// <summary>Key of "{0} shots, {1} drawn".</summary>
    public const string AnalyzeShotMapCounts = "Analyze_ShotMap_Counts";

    /// <summary>Key of "Not drawn: no location {0}; location known but attacking direction UNKNOWN {1}".</summary>
    public const string AnalyzeShotMapNotDrawn = "Analyze_ShotMap_NotDrawn";

    /// <summary>Key of "Star: goal. Triangle: on target or saved. Square: blocked. Circle: off target. Diamond: other, no goal with on-target not known, or result UNKNOWN.".</summary>
    public const string AnalyzeShotMapLegend = "Analyze_ShotMap_Legend";

    /// <summary>Key of "xG (expected goals): {0}".</summary>
    public const string AnalyzeShotMapXg = "Analyze_ShotMap_Xg";

    /// <summary>Key of "There is no xG model yet (decision F-38), so no number is shown instead of a guess.".</summary>
    public const string AnalyzeXgWhy = "Analyze_Xg_Why";

    /// <summary>Key of "Pass map (attacking left to right)".</summary>
    public const string AnalyzePassMapTitle = "Analyze_PassMap_Title";

    /// <summary>Key of "Pass map".</summary>
    public const string AnalyzePassMapName = "Analyze_PassMap_Name";

    /// <summary>Key of "{0} passes, {1} drawn ({2} without an end point, shown as dots)".</summary>
    public const string AnalyzePassMapCounts = "Analyze_PassMap_Counts";

    /// <summary>Key of "Not drawn: start location or attacking direction UNKNOWN {0}".</summary>
    public const string AnalyzePassMapNotDrawn = "Analyze_PassMap_NotDrawn";

    /// <summary>Key of "Solid arrow: completed. Dashed arrow: failed. Dotted arrow: other result. Thin arrow: result UNKNOWN. A dot alone: end UNKNOWN.".</summary>
    public const string AnalyzePassMapLegend = "Analyze_PassMap_Legend";

    /// <summary>Key of "Pass network: no receiver data yet ({0} passes). The receiver is never guessed from the next event.".</summary>
    public const string AnalyzePassNetworkNone = "Analyze_PassNetwork_None";

    /// <summary>Key of "Pass network: receivers are tagged ({0} passes)".</summary>
    public const string AnalyzePassNetworkKnown = "Analyze_PassNetwork_Known";

    /// <summary>Key of "Completed".</summary>
    public const string AnalyzePassSuccess = "Analyze_Pass_Success";

    /// <summary>Key of "Failed".</summary>
    public const string AnalyzePassFailed = "Analyze_Pass_Failed";

    /// <summary>Key of "Other result".</summary>
    public const string AnalyzePassOther = "Analyze_Pass_Other";

    /// <summary>Key of "Set pieces by kind and team".</summary>
    public const string AnalyzeSetPiecesTitle = "Analyze_SetPieces_Title";

    /// <summary>Key of "Total".</summary>
    public const string AnalyzeSetPiecesTotal = "Analyze_SetPieces_Total";

    /// <summary>Key of "Events".</summary>
    public const string AnalyzeEventsTitle = "Analyze_Events_Title";

    /// <summary>Key of "{0} events".</summary>
    public const string AnalyzeEventsCount = "Analyze_Events_Count";

    /// <summary>Key of "Double-click a row, or select it and press Enter, to open it in the video".</summary>
    public const string AnalyzeEventsHint = "Analyze_Events_Hint";

    /// <summary>Key of "Open in video".</summary>
    public const string AnalyzeEventsOpen = "Analyze_Events_Open";

    /// <summary>Key of "Half".</summary>
    public const string AnalyzeColHalf = "Analyze_Col_Half";

    /// <summary>Key of "Time".</summary>
    public const string AnalyzeColClock = "Analyze_Col_Clock";

    /// <summary>Key of "Frame".</summary>
    public const string AnalyzeColFrame = "Analyze_Col_Frame";

    /// <summary>Key of "Team".</summary>
    public const string AnalyzeColTeam = "Analyze_Col_Team";

    /// <summary>Key of "Player".</summary>
    public const string AnalyzeColPlayer = "Analyze_Col_Player";

    /// <summary>Key of "Event".</summary>
    public const string AnalyzeColLabel = "Analyze_Col_Label";

    /// <summary>Key of "Counted as".</summary>
    public const string AnalyzeColKind = "Analyze_Col_Kind";

    /// <summary>Key of "Result".</summary>
    public const string AnalyzeColOutcome = "Analyze_Col_Outcome";

    /// <summary>Key of "Location".</summary>
    public const string AnalyzeColLocation = "Analyze_Col_Location";

    /// <summary>Key of "End".</summary>
    public const string AnalyzeColEnd = "Analyze_Col_End";

    /// <summary>Key of "Source".</summary>
    public const string AnalyzeColSource = "Analyze_Col_Source";

    /// <summary>Key of "Time quality".</summary>
    public const string AnalyzeColQuality = "Analyze_Col_Quality";

    /// <summary>Key of "UNKNOWN (attacking direction not set)".</summary>
    public const string AnalyzeLocNoDirection = "Analyze_Loc_NoDirection";

    /// <summary>Analyze: a place that is known but could not be turned because the match has no pitch size.</summary>
    public const string AnalyzeLocNoPitchSize = "Analyze_Loc_NoPitchSize";

    /// <summary>Key of "Half {0}".</summary>
    public const string AnalyzeHalfShort = "Analyze_Half_Short";

    /// <summary>Key of "{0}, frame {1}".</summary>
    public const string AnalyzeTipTime = "Analyze_Tip_Time";

    /// <summary>Key of "xG {0}".</summary>
    public const string AnalyzeTipXg = "Analyze_Tip_Xg";

    /// <summary>Key of "Person".</summary>
    public const string AnalyzeSourceHuman = "Analyze_Source_Human";

    /// <summary>Key of "CV".</summary>
    public const string AnalyzeSourceCv = "Analyze_Source_Cv";

    /// <summary>Key of "Filled across a gap".</summary>
    public const string AnalyzeSourceInterpolated = "Analyze_Source_Interpolated";

    /// <summary>Key of "Derived from other data".</summary>
    public const string AnalyzeSourceInferred = "Analyze_Source_Inferred";

    /// <summary>Key of "Imported".</summary>
    public const string AnalyzeSourceImported = "Analyze_Source_Imported";

    /// <summary>Key of "Frame verified".</summary>
    public const string AnalyzeQualityVerified = "Analyze_Quality_Verified";

    /// <summary>Key of "Tagged from video".</summary>
    public const string AnalyzeQualityTagged = "Analyze_Quality_Tagged";

    /// <summary>Key of "All halves ({0})".</summary>
    public const string AnalyzeOptionAllPeriods = "Analyze_Option_AllPeriods";

    /// <summary>Key of "Half {0} ({1})".</summary>
    public const string AnalyzeOptionPeriod = "Analyze_Option_Period";

    /// <summary>Key of "Half UNKNOWN ({0})".</summary>
    public const string AnalyzeOptionPeriodUnknown = "Analyze_Option_PeriodUnknown";

    /// <summary>Key of "All teams ({0})".</summary>
    public const string AnalyzeOptionAllTeams = "Analyze_Option_AllTeams";

    /// <summary>Key of "Team UNKNOWN ({0})".</summary>
    public const string AnalyzeOptionTeamUnknown = "Analyze_Option_TeamUnknown";

    /// <summary>Key of "All players ({0})".</summary>
    public const string AnalyzeOptionAllPlayers = "Analyze_Option_AllPlayers";

    /// <summary>Key of "No player named ({0})".</summary>
    public const string AnalyzeOptionNoPlayer = "Analyze_Option_NoPlayer";

    /// <summary>Key of "Player not in the roster {0}".</summary>
    public const string AnalyzeOptionPlayerUnlisted = "Analyze_Option_PlayerUnlisted";

    /// <summary>Key of "Pass".</summary>
    public const string AnalyzeKindPass = "Analyze_Kind_Pass";

    /// <summary>Key of "Cross".</summary>
    public const string AnalyzeKindCross = "Analyze_Kind_Cross";

    /// <summary>Key of "Throw-in".</summary>
    public const string AnalyzeKindThrowIn = "Analyze_Kind_ThrowIn";

    /// <summary>Key of "Free kick, crossed".</summary>
    public const string AnalyzeKindFreekickCrossed = "Analyze_Kind_FreekickCrossed";

    /// <summary>Key of "Free kick, short".</summary>
    public const string AnalyzeKindFreekickShort = "Analyze_Kind_FreekickShort";

    /// <summary>Key of "Corner, crossed".</summary>
    public const string AnalyzeKindCornerCrossed = "Analyze_Kind_CornerCrossed";

    /// <summary>Key of "Corner, short".</summary>
    public const string AnalyzeKindCornerShort = "Analyze_Kind_CornerShort";

    /// <summary>Key of "Take-on".</summary>
    public const string AnalyzeKindTakeOn = "Analyze_Kind_TakeOn";

    /// <summary>Key of "Foul".</summary>
    public const string AnalyzeKindFoul = "Analyze_Kind_Foul";

    /// <summary>Key of "Tackle".</summary>
    public const string AnalyzeKindTackle = "Analyze_Kind_Tackle";

    /// <summary>Key of "Interception".</summary>
    public const string AnalyzeKindInterception = "Analyze_Kind_Interception";

    /// <summary>Key of "Shot".</summary>
    public const string AnalyzeKindShot = "Analyze_Kind_Shot";

    /// <summary>Key of "Penalty shot".</summary>
    public const string AnalyzeKindShotPenalty = "Analyze_Kind_ShotPenalty";

    /// <summary>Key of "Free-kick shot".</summary>
    public const string AnalyzeKindShotFreekick = "Analyze_Kind_ShotFreekick";

    /// <summary>Key of "Keeper save".</summary>
    public const string AnalyzeKindKeeperSave = "Analyze_Kind_KeeperSave";

    /// <summary>Key of "Keeper claim".</summary>
    public const string AnalyzeKindKeeperClaim = "Analyze_Kind_KeeperClaim";

    /// <summary>Key of "Keeper punch".</summary>
    public const string AnalyzeKindKeeperPunch = "Analyze_Kind_KeeperPunch";

    /// <summary>Key of "Keeper pick-up".</summary>
    public const string AnalyzeKindKeeperPickUp = "Analyze_Kind_KeeperPickUp";

    /// <summary>Key of "Clearance".</summary>
    public const string AnalyzeKindClearance = "Analyze_Kind_Clearance";

    /// <summary>Key of "Bad touch".</summary>
    public const string AnalyzeKindBadTouch = "Analyze_Kind_BadTouch";

    /// <summary>Key of "Dribble".</summary>
    public const string AnalyzeKindDribble = "Analyze_Kind_Dribble";

    /// <summary>Key of "Goal kick".</summary>
    public const string AnalyzeKindGoalkick = "Analyze_Kind_Goalkick";

    /// <summary>Key of "Corner (kind not tagged)".</summary>
    public const string AnalyzeKindCornerUnspecified = "Analyze_Kind_CornerUnspecified";

    /// <summary>Key of "Free kick (kind not tagged)".</summary>
    public const string AnalyzeKindFreekickUnspecified = "Analyze_Kind_FreekickUnspecified";

    /// <summary>Key of "Camera model" (Calibrate page section title, T16p).</summary>
    public const string CalibrateSectionModel = "Calibrate_Section_Model";

    /// <summary>Key of the straight-picture (homography) model choice.</summary>
    public const string CalibrateModelHomography = "Calibrate_Model_Homography";

    /// <summary>Key of the curved-panorama (cylinder) model choice.</summary>
    public const string CalibrateModelCylinder = "Calibrate_Model_Cylinder";

    /// <summary>Key of the note under the model choice.</summary>
    public const string CalibrateModelHint = "Calibrate_Model_Hint";

    /// <summary>Key of "the curved model did not settle" (a reason a calibration is not valid).</summary>
    public const string CalibrateIssueNotConverged = "Calibrate_Issue_NotConverged";

    /// <summary>Key of "the clicks span less than half the picture width, the curve cannot be measured" (a reason a curved-model calibration is not valid).</summary>
    public const string CalibrateIssueClicksTooNarrow = "Calibrate_Issue_ClicksTooNarrow";

    /// <summary>Key of "the curved model settled on a focal length that cannot be right".</summary>
    public const string CalibrateIssueModelImplausible = "Calibrate_Issue_ModelImplausible";

    /// <summary>Key of "some clicks are outside the field of view (about 160 degrees across) of the curved model".</summary>
    public const string CalibrateIssueOutsideFieldOfView = "Calibrate_Issue_OutsideFieldOfView";

    /// <summary>Key of "Export data...".</summary>
    public const string AnalyzeExportToggle = "Analyze_Export_Toggle";

    /// <summary>Key of "Write the raw data of this match as CSV, Parquet and Sportscode files".</summary>
    public const string AnalyzeExportToggleHelp = "Analyze_Export_Toggle_Help";

    /// <summary>Key of "Export raw data".</summary>
    public const string ExportTitle = "Export_Title";

    /// <summary>Key of "Writes the tables of the active match, a data dictionary (Thai and ...".</summary>
    public const string ExportIntro = "Export_Intro";

    /// <summary>Key of "Folder to export into".</summary>
    public const string ExportFolderLabel = "Export_Folder_Label";

    /// <summary>Key of "Browse...".</summary>
    public const string ExportBrowse = "Export_Browse";

    /// <summary>Key of "Choose the folder to export into".</summary>
    public const string ExportBrowseTitle = "Export_Browse_Title";

    /// <summary>Key of "CSV tables".</summary>
    public const string ExportCsv = "Export_Csv";

    /// <summary>Key of "Parquet tables".</summary>
    public const string ExportParquet = "Export_Parquet";

    /// <summary>Key of "Sportscode XML".</summary>
    public const string ExportSportscode = "Export_Sportscode";

    /// <summary>Key of "Include deleted tracks (marked as deleted)".</summary>
    public const string ExportDeletedTracks = "Export_DeletedTracks";

    /// <summary>Key of "Export".</summary>
    public const string ExportStart = "Export_Start";

    /// <summary>Key of "Cancel".</summary>
    public const string ExportCancel = "Export_Cancel";

    /// <summary>Key of "Export progress".</summary>
    public const string ExportBusyName = "Export_Busy_Name";

    /// <summary>Key of "{0}: {1}%".</summary>
    public const string ExportProgress = "Export_Progress";

    /// <summary>Key of "Writing tables".</summary>
    public const string ExportStageTables = "Export_Stage_Tables";

    /// <summary>Key of "Writing the data dictionary".</summary>
    public const string ExportStageDictionary = "Export_Stage_Dictionary";

    /// <summary>Key of "Writing Sportscode XML".</summary>
    public const string ExportStageSportscode = "Export_Stage_Sportscode";

    /// <summary>Key of "Writing the manifest".</summary>
    public const string ExportStageManifest = "Export_Stage_Manifest";

    /// <summary>Key of "Finishing".</summary>
    public const string ExportStageFinishing = "Export_Stage_Finishing";

    /// <summary>Key of "Exported {0} files to {1}.".</summary>
    public const string ExportDone = "Export_Done";

    /// <summary>Key of "{0} events have no exact time and are not in the Sportscode file.".</summary>
    public const string ExportSportscodeSkipped = "Export_Sportscode_Skipped";

    /// <summary>Key of "Export cancelled. Nothing was written to the destination.".</summary>
    public const string ExportCancelled = "Export_Cancelled";

    /// <summary>Key of "Open a project first.".</summary>
    public const string ExportNoProject = "Export_Error_NoProject";

    /// <summary>Key of "This project has no match to export yet.".</summary>
    public const string ExportNoMatch = "Export_Error_NoMatch";

    /// <summary>Key of "Type or choose the full path of a folder (for example C:\Exports).".</summary>
    public const string ExportFolderInvalid = "Export_Error_Folder";

    /// <summary>Key of "Choose CSV, Parquet or both.".</summary>
    public const string ExportNoFormat = "Export_Error_NoFormat";

    /// <summary>Key of "The destination folder is not empty and is not an earlier export, s...".</summary>
    public const string ExportDestinationNotEmpty = "Export_Error_DestinationNotEmpty";

    /// <summary>Key of "The export failed and left nothing in the destination: {0}".</summary>
    public const string ExportFailed = "Export_Error_Failed";

    /// <summary>Key of "Close while exporting?".</summary>
    public const string DataExportCloseTitle = "DataExport_Close_Title";

    /// <summary>Key of "A data export is running. If you close now it is cancelled and noth...".</summary>
    public const string DataExportCloseBody = "DataExport_Close_Body";

    /// <summary>Key of "A data export and a CV run are going on. If you close now both are ...".</summary>
    public const string DataExportCloseWithCvBody = "DataExport_CloseWithCv_Body";

    /// <summary>Key of "Pitch positions still being calculated".</summary>
    public const string ExportProjectionPending = "Export_Error_ProjectionPending";

    /// <summary>Key of "From tags".</summary>
    public const string AnalyzeTabTags = "Analyze_Tab_Tags";

    /// <summary>Key of "From tracks".</summary>
    public const string AnalyzeTabTracks = "Analyze_Tab_Tracks";

    /// <summary>Key of "Player or track".</summary>
    public const string TrackAnalyzeColName = "TrackAnalyze_Col_Name";

    /// <summary>Key of "Team".</summary>
    public const string TrackAnalyzeColTeam = "TrackAnalyze_Col_Team";

    /// <summary>Key of "Observed time".</summary>
    public const string TrackAnalyzeColObserved = "TrackAnalyze_Col_Observed";

    /// <summary>Key of "Coverage".</summary>
    public const string TrackAnalyzeColCoverage = "TrackAnalyze_Col_Coverage";

    /// <summary>Key of "Distance (m)".</summary>
    public const string TrackAnalyzeColDistance = "TrackAnalyze_Col_Distance";

    /// <summary>Key of "Top speed (km/h)".</summary>
    public const string TrackAnalyzeColMaxSpeed = "TrackAnalyze_Col_MaxSpeed";

    /// <summary>Key of "Sprints".</summary>
    public const string TrackAnalyzeColSprints = "TrackAnalyze_Col_Sprints";

    /// <summary>Key of "Walk".</summary>
    public const string TrackAnalyzeZoneWalk = "TrackAnalyze_Zone_Walk";

    /// <summary>Key of "Jog".</summary>
    public const string TrackAnalyzeZoneJog = "TrackAnalyze_Zone_Jog";

    /// <summary>Key of "Run".</summary>
    public const string TrackAnalyzeZoneRun = "TrackAnalyze_Zone_Run";

    /// <summary>Key of "High speed".</summary>
    public const string TrackAnalyzeZoneHighSpeed = "TrackAnalyze_Zone_HighSpeed";

    /// <summary>Key of "Sprint".</summary>
    public const string TrackAnalyzeZoneSprint = "TrackAnalyze_Zone_Sprint";

    /// <summary>Key of "not observed (no track point in the range)".</summary>
    public const string TrackAnalyzeReasonNotObserved = "TrackAnalyze_Reason_NotObserved";

    /// <summary>Key of "not set (half, team, player or pitch size is missing)".</summary>
    public const string TrackAnalyzeReasonNotTagged = "TrackAnalyze_Reason_NotTagged";

    /// <summary>Key of "confidence too low".</summary>
    public const string TrackAnalyzeReasonLowConfidence = "TrackAnalyze_Reason_LowConfidence";

    /// <summary>Key of "no calibration for the video, so no pitch position".</summary>
    public const string TrackAnalyzeReasonNoCalibration = "TrackAnalyze_Reason_NoCalibration";

    /// <summary>Key of "ambiguous".</summary>
    public const string TrackAnalyzeReasonAmbiguous = "TrackAnalyze_Reason_Ambiguous";

    /// <summary>Key of "does not apply here".</summary>
    public const string TrackAnalyzeReasonNotApplicable = "TrackAnalyze_Reason_NotApplicable";

    /// <summary>Key of "data missing".</summary>
    public const string TrackAnalyzeReasonMissingData = "TrackAnalyze_Reason_MissingData";

    /// <summary>Key of "{0} vs {1} - {2} players or tracks shown - {3}".</summary>
    public const string TrackAnalyzeStatus = "TrackAnalyze_Status";

    /// <summary>Key of "pitch {0} x {1} m".</summary>
    public const string TrackAnalyzePitchKnown = "TrackAnalyze_PitchKnown";

    /// <summary>Key of "pitch size UNKNOWN (set it on the Import page)".</summary>
    public const string TrackAnalyzePitchUnknown = "TrackAnalyze_PitchUnknown";

    /// <summary>Key of "This match has no tracks yet. Import a CV run first (Review page).".</summary>
    public const string TrackAnalyzeNoTracks = "TrackAnalyze_NoTracks";

    /// <summary>Key of "The track statistics could not be calculated (the project could not be read).".</summary>
    public const string TrackAnalyzeFailed = "TrackAnalyze_Failed";

    /// <summary>Key of "Nothing to show for this filter.".</summary>
    public const string TrackAnalyzeNothing = "TrackAnalyze_Nothing";

    /// <summary>Key of "{0}, {1} track(s)".</summary>
    public const string TrackAnalyzeNameTip = "TrackAnalyze_NameTip";

    /// <summary>Key of "Total {0}".</summary>
    public const string TrackAnalyzeTeamTotal = "TrackAnalyze_TeamTotal";

    /// <summary>Key of "Total of the {0} players or tracks of this team shown here".</summary>
    public const string TrackAnalyzeTeamTotalTip = "TrackAnalyze_TeamTotalTip";

    /// <summary>Key of "Team UNKNOWN".</summary>
    public const string TrackAnalyzeTeamUnknown = "TrackAnalyze_TeamUnknown";

    /// <summary>Key of "Track {0}".</summary>
    public const string TrackAnalyzeTrackName = "TrackAnalyze_TrackName";

    /// <summary>Key of "{0} frames observed, {1} points given, {2} points dropped".</summary>
    public const string TrackAnalyzeObservedTip = "TrackAnalyze_ObservedTip";

    /// <summary>Key of "{0} of {1} frames of the chosen range observed".</summary>
    public const string TrackAnalyzeCoverageTip = "TrackAnalyze_CoverageTip";

    /// <summary>Key of "UNKNOWN: {0}".</summary>
    public const string TrackAnalyzeUnknownTip = "TrackAnalyze_UnknownTip";

    /// <summary>Key of "All halves".</summary>
    public const string TrackAnalyzeOptionAllHalves = "TrackAnalyze_Option_AllHalves";

    /// <summary>Key of "Half {0}".</summary>
    public const string TrackAnalyzeOptionHalf = "TrackAnalyze_Option_Half";

    /// <summary>Key of "Outside the halves".</summary>
    public const string TrackAnalyzeOptionOutsideHalves = "TrackAnalyze_Option_OutsideHalves";

    /// <summary>Key of "Both teams".</summary>
    public const string TrackAnalyzeOptionAllTeams = "TrackAnalyze_Option_AllTeams";

    /// <summary>Key of "Team UNKNOWN".</summary>
    public const string TrackAnalyzeOptionTeamUnknown = "TrackAnalyze_Option_TeamUnknown";

    /// <summary>Key of "All players".</summary>
    public const string TrackAnalyzeOptionAllPlayers = "TrackAnalyze_Option_AllPlayers";

    /// <summary>Key of "Tracks with no player".</summary>
    public const string TrackAnalyzeOptionNoPlayer = "TrackAnalyze_Option_NoPlayer";

    /// <summary>Key of "Choose one half to use a time range.".</summary>
    public const string TrackAnalyzeWindowNeedsHalf = "TrackAnalyze_Window_NeedsHalf";

    /// <summary>Key of "The time range is not valid: the start must be 0 or more and the end must be after the start (minutes).".</summary>
    public const string TrackAnalyzeWindowInvalid = "TrackAnalyze_Window_Invalid";

    /// <summary>Key of "The frames of this half are not set, so a time range cannot be used.".</summary>
    public const string TrackAnalyzeWindowUnknownHalf = "TrackAnalyze_Window_UnknownHalf";

    /// <summary>Key of "Seconds with no usable speed: {0} s (no distance added). Seconds whose speed was held from the nearest full window: {1} s. Distance of steps under {3} km/h (standing still, not counted): {2} m. Dead band of the zones: {3} km/h.".</summary>
    public const string TrackAnalyzeCoverageSummary = "TrackAnalyze_Coverage_Summary";

    /// <summary>Key of "Points given: {0}, dropped: {1} (no pitch position: {2}, of which no calibration: {3}). Tracks used: {4}, left out by role: {5}, on a video that cannot be used: {6}.".</summary>
    public const string TrackAnalyzeCoveragePoints = "TrackAnalyze_Coverage_Points";

    /// <summary>Key of "Speeds come from the pitch positions of CV tracks, smoothed over about one second, so short bursts are under-read and the top speed uses full windows only. The sprint count is a separate calculation. Steps under the dead band are treated as standing still and are not added to the distance. A person who is not seen for a while has no numbers for that time: the table shows the observed time and coverage, and nothing is filled in. Pitch positions depend on the calibration: with a wrong or missing calibration the numbers are wrong or UNKNOWN. These are estimates from video, not tracking-system measurements.".</summary>
    public const string TrackAnalyzeLimitations = "TrackAnalyze_Limitations";

    /// <summary>Key of "Coverage and limits".</summary>
    public const string TrackAnalyzeCoverageTitle = "TrackAnalyze_Coverage_Title";

    /// <summary>Key of "More / less".</summary>
    public const string TrackAnalyzeLimitationsToggle = "TrackAnalyze_Limitations_Toggle";

    /// <summary>Key of "Team: {0}".</summary>
    public const string TrackAnalyzeHeatTeam = "TrackAnalyze_Heat_Team";

    /// <summary>Key of "{0} - {1} s observed".</summary>
    public const string TrackAnalyzeHeatTitle = "TrackAnalyze_Heat_Title";

    /// <summary>Key of "Brighter or darker = more seconds in the cell (largest cell: {0} s, cell size {1} m). Attack is left to right.".</summary>
    public const string TrackAnalyzeHeatScale = "TrackAnalyze_Heat_Scale";

    /// <summary>Key of "In the grid: {0} s. Outside the pitch: {1} s. Not turned because the attack direction is unknown: {2} s.".</summary>
    public const string TrackAnalyzeHeatAside = "TrackAnalyze_Heat_Aside";

    /// <summary>Key of "x {0}-{1} m, y {2}-{3} m: {4} s".</summary>
    public const string TrackAnalyzeHeatCellTip = "TrackAnalyze_Heat_CellTip";

    /// <summary>Key of "Heatmap".</summary>
    public const string TrackAnalyzeHeatmapTitle = "TrackAnalyze_Heatmap_Title";

    /// <summary>Key of "Show the heatmap of".</summary>
    public const string TrackAnalyzeHeatmapChoice = "TrackAnalyze_Heatmap_Choice";

    /// <summary>Key of "Mean positions".</summary>
    public const string TrackAnalyzeMeanTitle = "TrackAnalyze_Mean_Title";

    /// <summary>Key of "No mean positions: the pitch size is UNKNOWN ({0}).".</summary>
    public const string TrackAnalyzeMeanNoPitch = "TrackAnalyze_Mean_NoPitch";

    /// <summary>Key of "First reason: {0}.".</summary>
    public const string TrackAnalyzeMeanNotDrawnWhy = "TrackAnalyze_Mean_NotDrawnWhy";

    /// <summary>Key of "{0} drawn, {1} not drawn (no position). A hollow faded dot with a star has a coverage under {2}%: its mean rests on little of the time.".</summary>
    public const string TrackAnalyzeMeanStatus = "TrackAnalyze_Mean_Status";

    /// <summary>Key of "Team {0}: mean x {1} m, y {2} m".</summary>
    public const string TrackAnalyzeMeanTeamTip = "TrackAnalyze_Mean_TeamTip";

    /// <summary>Key of "mean x {0} m, y {1} m, coverage {2}".</summary>
    public const string TrackAnalyzeMeanTip = "TrackAnalyze_Mean_Tip";

    /// <summary>Key of "T".</summary>
    public const string TrackAnalyzeMeanTrackMark = "TrackAnalyze_Mean_TrackMark";

    /// <summary>Key of "Team shape over time".</summary>
    public const string TrackAnalyzeShapeTitle = "TrackAnalyze_Shape_Title";

    /// <summary>Key of "Chart".</summary>
    public const string TrackAnalyzeShapeMetric = "TrackAnalyze_Shape_Metric";

    /// <summary>Key of "No team shape: it needs players with a team and pitch positions at the same instant.".</summary>
    public const string TrackAnalyzeShapeNone = "TrackAnalyze_Shape_None";

    /// <summary>Key of "A line is not drawn across a gap. Click a point (or press Enter on it) to open that moment in the video.".</summary>
    public const string TrackAnalyzeShapeHint = "TrackAnalyze_Shape_Hint";

    /// <summary>Key of "{0}: mean {1}, instants known {2} of {3} ({4})".</summary>
    public const string TrackAnalyzeShapeTeamLine = "TrackAnalyze_Shape_TeamLine";

    /// <summary>Key of "{0} at {1} (frame {2}): {3} {4}, from {5} players".</summary>
    public const string TrackAnalyzeShapePointTip = "TrackAnalyze_Shape_PointTip";

    /// <summary>Key of "{0} at {1} (frame {2}): UNKNOWN ({3}), {4} players".</summary>
    public const string TrackAnalyzeShapePointUnknownTip = "TrackAnalyze_Shape_PointUnknownTip";

    /// <summary>Key of "Width (m)".</summary>
    public const string TrackAnalyzeMetricWidth = "TrackAnalyze_Metric_Width";

    /// <summary>Key of "Length (m)".</summary>
    public const string TrackAnalyzeMetricLength = "TrackAnalyze_Metric_Length";

    /// <summary>Key of "Area (m2)".</summary>
    public const string TrackAnalyzeMetricArea = "TrackAnalyze_Metric_Area";

    /// <summary>Key of "Defensive line (m)".</summary>
    public const string TrackAnalyzeMetricDefensiveLine = "TrackAnalyze_Metric_DefensiveLine";

    /// <summary>Key of "From minute".</summary>
    public const string TrackAnalyzeWindowStart = "TrackAnalyze_Window_Start";

    /// <summary>Key of "To minute".</summary>
    public const string TrackAnalyzeWindowEnd = "TrackAnalyze_Window_End";

    /// <summary>Key of "Minutes from the start of the chosen half. Empty = the whole half. Needs one half chosen.".</summary>
    public const string TrackAnalyzeWindowHelp = "TrackAnalyze_Window_Help";

    /// <summary>Key of "Include referees".</summary>
    public const string TrackAnalyzeIncludeReferees = "TrackAnalyze_IncludeReferees";

    /// <summary>Key of "Referees are left out by default because they are not players.".</summary>
    public const string TrackAnalyzeIncludeRefereesHelp = "TrackAnalyze_IncludeReferees_Help";

    /// <summary>Key of "Physical table".</summary>
    public const string TrackAnalyzeTableTitle = "TrackAnalyze_Table_Title";

    /// <summary>Key of "A dash means UNKNOWN; point at it to see why. Faded rows have a coverage under the threshold. Click a heading to sort.".</summary>
    public const string TrackAnalyzeTableNote = "TrackAnalyze_Table_Note";

    /// <summary>Key of "Sort by this column (again: reverse, again: back)".</summary>
    public const string TrackAnalyzeSortHelp = "TrackAnalyze_Sort_Help";

    /// <summary>Key of "Speed zones and coverage threshold".</summary>
    public const string TrackAnalyzeZonesTitle = "TrackAnalyze_Zones_Title";

    /// <summary>Key of "Lower bound of each zone in km/h. The first is always 0 and each next must be higher. The zones are saved in the project and used by the screen and the export.".</summary>
    public const string TrackAnalyzeZonesHelp = "TrackAnalyze_Zones_Help";

    /// <summary>Key of "Coverage threshold (%)".</summary>
    public const string TrackAnalyzeCoverageMin = "TrackAnalyze_CoverageMin";

    /// <summary>Key of "A person seen for less than this share of the range is shown faded.".</summary>
    public const string TrackAnalyzeCoverageMinHelp = "TrackAnalyze_CoverageMin_Help";

    /// <summary>Key of "Apply".</summary>
    public const string TrackAnalyzeZonesApply = "TrackAnalyze_Zones_Apply";

    /// <summary>Key of "Restore defaults".</summary>
    public const string TrackAnalyzeZonesRestore = "TrackAnalyze_Zones_Restore";

    /// <summary>Key of "There must be exactly 5 speed zones.".</summary>
    public const string TrackZonesErrorCount = "Track_Zones_ErrorCount";

    /// <summary>Key of "Zone {0}: type a number.".</summary>
    public const string TrackZonesErrorNumber = "Track_Zones_ErrorNumber";

    /// <summary>Key of "Zone {0}: the speed cannot be negative.".</summary>
    public const string TrackZonesErrorNegative = "Track_Zones_ErrorNegative";

    /// <summary>Key of "Zone {0}: the first zone must start at 0.".</summary>
    public const string TrackZonesErrorFirst = "Track_Zones_ErrorFirst";

    /// <summary>Key of "Zone {0}: each zone must start higher than the one before it.".</summary>
    public const string TrackZonesErrorOrder = "Track_Zones_ErrorOrder";

    /// <summary>Key of "The coverage threshold must be a number from 0 to 100.".</summary>
    public const string TrackZonesErrorCoverage = "Track_Zones_ErrorCoverage";

    /// <summary>Key of "A stored setting could not be read, so the default is used: {0}".</summary>
    public const string TrackZonesStoredUnreadable = "Track_Zones_StoredUnreadable";

    /// <summary>Key of "Pitch positions are being recalculated...".</summary>
    public const string TrackAnalyzeProjectionBusy = "TrackAnalyze_ProjectionBusy";

    /// <summary>Key of "Saved in the project. The numbers use these zones now.".</summary>
    public const string TrackZonesSaved = "Track_Zones_Saved";

    /// <summary>Key of "Could not save the zones in the project: {0}".</summary>
    public const string TrackZonesSaveFailed = "Track_Zones_SaveFailed";

    /// <summary>Key of "Track statistics (track_stats_*, team_shape)".</summary>
    public const string ExportTrackStats = "Export_TrackStats";

    /// <summary>Key of "Adds the tables track_stats_subjects, track_stats_teams and team_shape (whole match, referees left out, with the speed zones of this project) and the manifest entries track_stats_options and track_stats_engine. Off: the export is the same as before.".</summary>
    public const string ExportTrackStatsHelp = "Export_TrackStats_Help";

    // --- T28 Pitch Mask (Calibrate) ---
    public const string CalibrateSectionMask = "Calibrate_Section_Mask";
    public const string CalibrateMaskHint = "Calibrate_Mask_Hint";
    public const string CalibrateMaskDetect = "Calibrate_Mask_Detect";
    public const string CalibrateMaskEdit = "Calibrate_Mask_Edit";
    public const string CalibrateMaskSave = "Calibrate_Mask_Save";
    public const string CalibrateMaskClear = "Calibrate_Mask_Clear";
    public const string CalibrateMaskNone = "Calibrate_Mask_None";
    public const string CalibrateMaskStatus = "Calibrate_Mask_Status";
    public const string CalibrateMaskStatusUnsaved = "Calibrate_Mask_StatusUnsaved";
    public const string CalibrateMaskGrassPct = "Calibrate_Mask_GrassPct";
    public const string CalibrateMaskSavedTag = "Calibrate_Mask_SavedTag";
    public const string CalibrateMaskSaved = "Calibrate_Mask_Saved";
    public const string CalibrateMaskCleared = "Calibrate_Mask_Cleared";
    public const string CalibrateMaskNotWide = "Calibrate_Mask_NotWide";
    public const string CalibrateMaskDetectFailed = "Calibrate_Mask_DetectFailed";
    public const string CalibrateMaskEditHint = "Calibrate_Mask_EditHint";
    public const string CalibrateMaskClearFailed = "Calibrate_Mask_ClearFailed";

    // --- T39 "seen" bars (Review Tracks) ---
    /// <summary>Key of "Where this track was seen".</summary>
    public const string SeenBarSelectedTitle = "SeenBar_Selected_Title";

    /// <summary>Key of "Coverage bar of the selected track".</summary>
    public const string SeenBarSelectedName = "SeenBar_Selected_Name";

    /// <summary>Key of "All tracks in this range".</summary>
    public const string SeenBarListTitle = "SeenBar_List_Title";

    /// <summary>Key of "Coverage bars of all tracks in this range".</summary>
    public const string SeenBarListName = "SeenBar_List_Name";

    /// <summary>Key of "Coverage bar of track {0}".</summary>
    public const string SeenBarRowName = "SeenBar_Row_Name";

    /// <summary>Key of "Seen {0}".</summary>
    public const string SeenBarRowSeen = "SeenBar_Row_Seen";

    /// <summary>Key of "Frames {0} to {1}. The numbers are for this range only.".</summary>
    public const string SeenBarRange = "SeenBar_Range";

    /// <summary>Key of "Seen: {0}".</summary>
    public const string SeenBarSeenShare = "SeenBar_Share_Seen";

    /// <summary>Key of "Filled in: {0}".</summary>
    public const string SeenBarFilledShare = "SeenBar_Share_Filled";

    /// <summary>Key of "Positions edited by a person: {0}".</summary>
    public const string SeenBarEditedShare = "SeenBar_Share_Edited";

    /// <summary>Key of "Missing or unknown: {0}".</summary>
    public const string SeenBarMissingShare = "SeenBar_Share_Missing";

    /// <summary>Key of "unknown".</summary>
    public const string SeenBarUnknown = "SeenBar_Unknown";

    /// <summary>Key of "reading...".</summary>
    public const string SeenBarReading = "SeenBar_Reading";

    /// <summary>Key of "less than 0.1%".</summary>
    public const string SeenBarLessThanTenth = "SeenBar_LessThanTenth";

    /// <summary>Key of "This track has no data".</summary>
    public const string SeenBarNoData = "SeenBar_NoData";

    /// <summary>Key of "Number of gaps: {0}".</summary>
    public const string SeenBarGaps = "SeenBar_Gaps";

    /// <summary>Key of "Longest gap: {0} seconds".</summary>
    public const string SeenBarLongest = "SeenBar_Longest";

    /// <summary>Key of "Longest gap: at least {0} seconds".</summary>
    public const string SeenBarLongestAtLeast = "SeenBar_Longest_AtLeast";

    /// <summary>Key of "Longest gap: no gap in this range".</summary>
    public const string SeenBarLongestNone = "SeenBar_Longest_None";

    /// <summary>Key of "Longest gap in seconds: unknown".</summary>
    public const string SeenBarLongestUnknown = "SeenBar_Longest_Unknown";

    /// <summary>Key of "This track is not in this range of frames.".</summary>
    public const string SeenBarOutside = "SeenBar_Outside";

    /// <summary>Key of "Previous gap".</summary>
    public const string SeenBarPrevious = "SeenBar_Previous";

    /// <summary>Key of "Next gap".</summary>
    public const string SeenBarNext = "SeenBar_Next";

    /// <summary>Key of "Reading the track data...".</summary>
    public const string SeenBarLoading = "SeenBar_Loading";

    /// <summary>Key of "Could not read the track data" and how to try again.</summary>
    public const string SeenBarFailed = "SeenBar_Failed";

    /// <summary>Key of "Open a video of the project to see the bars.".</summary>
    public const string SeenBarNoVideo = "SeenBar_NoVideo";

    /// <summary>Key of "No track in this range.".</summary>
    public const string SeenBarEmpty = "SeenBar_Empty";

    /// <summary>Key of "Looking for a gap... frame {0}".</summary>
    public const string SeenBarSearching = "SeenBar_Searching";

    /// <summary>Key of "No gap after this frame.".</summary>
    public const string SeenBarNoGapAfter = "SeenBar_NoGap_After";

    /// <summary>Key of "No gap before this frame.".</summary>
    public const string SeenBarNoGapBefore = "SeenBar_NoGap_Before";

    /// <summary>Key of "Seen".</summary>
    public const string SeenBarLegendSeen = "SeenBar_Legend_Seen";

    /// <summary>Key of "Filled in".</summary>
    public const string SeenBarLegendFilled = "SeenBar_Legend_Filled";

    /// <summary>Key of "Missing or unknown".</summary>
    public const string SeenBarLegendMissing = "SeenBar_Legend_Missing";

    /// <summary>Key of "Edited by a person".</summary>
    public const string SeenBarLegendEdited = "SeenBar_Legend_Edited";

    /// <summary>Key of "Outside the track".</summary>
    public const string SeenBarLegendOutside = "SeenBar_Legend_Outside";

    /// <summary>Key of "Fill locations from CV".</summary>
    public const string TagFillOpen = "Tag_Fill_Open";

    /// <summary>Key of "Fill locations from CV".</summary>
    public const string TagFillTitle = "Tag_Fill_Title";

    /// <summary>Key of "Close".</summary>
    public const string TagFillClose = "Tag_Fill_Close";

    /// <summary>Key of "Check again".</summary>
    public const string TagFillRefresh = "Tag_Fill_Refresh";

    /// <summary>Key of "Save what can be filled".</summary>
    public const string TagFillSave = "Tag_Fill_Save";

    /// <summary>Key of "Redo the locations CV filled before".</summary>
    public const string TagFillRecompute = "Tag_Fill_Recompute";

    /// <summary>Key of "This is a preview. Nothing is saved until you press Save. Click a row to see the moment.".</summary>
    public const string TagFillHint = "Tag_Fill_Hint";

    /// <summary>Key of "Working...".</summary>
    public const string TagFillWorking = "Tag_Fill_Working";

    /// <summary>Key of "Could not read the data: {0}".</summary>
    public const string TagFillFailed = "Tag_Fill_Failed";

    /// <summary>Key of "Saved: {0} filled, {1} marked unknown, {2} skipped. One Undo takes it all back.".</summary>
    public const string TagFillSaved = "Tag_Fill_Saved";

    /// <summary>Key of "The data changed, so nothing was saved. Check the new preview and press Save again.".</summary>
    public const string TagFillChanged = "Tag_Fill_Changed";

    /// <summary>Key of "Not saved. See the message in the status line.".</summary>
    public const string TagFillNotSaved = "Tag_Fill_NotSaved";

    /// <summary>Key of "Can fill {0} - unknown {1} - skipped {2}".</summary>
    public const string TagFillSummary = "Tag_Fill_Summary";

    /// <summary>Key of "Unknown: {0} ({1})".</summary>
    public const string TagFillSummaryUnknown = "Tag_Fill_Summary_Unknown";

    /// <summary>Key of "Skipped: {0} ({1})".</summary>
    public const string TagFillSummarySkipped = "Tag_Fill_Summary_Skipped";

    /// <summary>Key of "{0} at {1}".</summary>
    public const string TagFillRowTitle = "Tag_Fill_Row_Title";

    /// <summary>Key of "Will fill ({0}, {1})".</summary>
    public const string TagFillWillFill = "Tag_Fill_WillFill";

    /// <summary>Key of "Unknown".</summary>
    public const string TagFillUnknown = "Tag_Fill_Unknown";

    /// <summary>Key of "Unknown - saving removes the old CV location".</summary>
    public const string TagFillWillClear = "Tag_Fill_WillClear";

    /// <summary>Key of "Location not changed".</summary>
    public const string TagFillNotTouched = "Tag_Fill_NotTouched";

    /// <summary>Key of "Let CV help fill".</summary>
    public const string TagFillAsk = "Tag_Fill_Ask";

    /// <summary>Key of "{0} - {1} m".</summary>
    public const string TagFillSuggest = "Tag_Fill_Suggest";

    /// <summary>Key of "{0} - {1} m (also confirms team {2})".</summary>
    public const string TagFillSuggestTeam = "Tag_Fill_Suggest_Team";

    /// <summary>Key of "A player near the ball must be identified on the Review Tracks page first.".</summary>
    public const string TagFillIdentify = "Tag_Fill_Identify";

    /// <summary>Key of "CV filled ({0}, {1})".</summary>
    public const string TagFillCvFilled = "Tag_Fill_CvFilled";

    /// <summary>Key of "CV filled this location. Tap the pitch to replace it.".</summary>
    public const string TagFillCvFilledNote = "Tag_Fill_CvFilled_Note";

    /// <summary>Key of "Cannot undo yet: a player track used here was deleted, merged or split. Undo that change on the Review Tracks page first.".</summary>
    public const string TagFillUndoTrack = "Tag_Fill_Undo_Track";

    /// <summary>Key of "No project is open. Open a project first.".</summary>
    public const string TagFillBlockNoProject = "Tag_Fill_Block_NoProject";

    /// <summary>Key of "No video of this project is open. Open the video first.".</summary>
    public const string TagFillBlockNoVideo = "Tag_Fill_Block_NoVideo";

    /// <summary>Key of "This video has no tagged events yet. Tag events first.".</summary>
    public const string TagFillBlockNoEvents = "Tag_Fill_Block_NoEvents";

    /// <summary>Key of "No usable pitch calibration. Calibrate on the Calibrate page and confirm the pitch size.".</summary>
    public const string TagFillBlockNoCalibration = "Tag_Fill_Block_NoCalibration";

    /// <summary>Key of "Player positions on the pitch are not finished for the current calibration. Wait for the calculation, then press Check again.".</summary>
    public const string TagFillBlockPitchPending = "Tag_Fill_Block_PitchPending";

    /// <summary>Key of "This video has no player tracks. Run tracking on the Review Tracks page first.".</summary>
    public const string TagFillBlockNoTracks = "Tag_Fill_Block_NoTracks";

    /// <summary>Key of "This video has no ball data. Run tracking with ball detection first.".</summary>
    public const string TagFillBlockNoBall = "Tag_Fill_Block_NoBall";

    /// <summary>Key of "belongs to another video".</summary>
    public const string TagFillSkipOtherVideo = "Tag_Fill_Skip_OtherVideo";

    /// <summary>Key of "deleted event".</summary>
    public const string TagFillSkipDeleted = "Tag_Fill_Skip_Deleted";

    /// <summary>Key of "a person placed it".</summary>
    public const string TagFillSkipHuman = "Tag_Fill_Skip_Human";

    /// <summary>Key of "has a location from an unknown source".</summary>
    public const string TagFillSkipUnknownSource = "Tag_Fill_Skip_UnknownSource";

    /// <summary>Key of "CV already filled it".</summary>
    public const string TagFillSkipInferred = "Tag_Fill_Skip_Inferred";

    /// <summary>Key of "its button no longer exists".</summary>
    public const string TagFillSkipNoButton = "Tag_Fill_Skip_NoButton";

    /// <summary>Key of "this button is placed by a person".</summary>
    public const string TagFillSkipRequires = "Tag_Fill_Skip_Requires";

    /// <summary>Key of "the video frame rate is not constant".</summary>
    public const string TagFillWhyNotConstantRate = "Tag_Fill_Why_NotConstantRate";

    /// <summary>Key of "the video frame rate is unknown".</summary>
    public const string TagFillWhyNoFrameRate = "Tag_Fill_Why_NoFrameRate";

    /// <summary>Key of "the tag is outside the video".</summary>
    public const string TagFillWhyOutsideVideo = "Tag_Fill_Why_OutsideVideo";

    /// <summary>Key of "CV did not see the ball".</summary>
    public const string TagFillWhyBallNotSeen = "Tag_Fill_Why_BallNotSeen";

    /// <summary>Key of "the position on the pitch is missing".</summary>
    public const string TagFillWhyNoPitchPosition = "Tag_Fill_Why_NoPitchPosition";

    /// <summary>Key of "the ball detection is not sure enough".</summary>
    public const string TagFillWhyLowBall = "Tag_Fill_Why_LowBall";

    /// <summary>Key of "the ball has no confidence value".</summary>
    public const string TagFillWhyNoBallConfidence = "Tag_Fill_Why_NoBallConfidence";

    /// <summary>Key of "the ball data disagrees with itself".</summary>
    public const string TagFillWhyBallConflict = "Tag_Fill_Why_BallConflict";

    /// <summary>Key of "no player tracks at that moment".</summary>
    public const string TagFillWhyNoTrackData = "Tag_Fill_Why_NoTrackData";

    /// <summary>Key of "the track data disagrees with itself".</summary>
    public const string TagFillWhyTrackConflict = "Tag_Fill_Why_TrackConflict";

    /// <summary>Key of "nobody was close to the ball".</summary>
    public const string TagFillWhyNobodyNear = "Tag_Fill_Why_NobodyNear";

    /// <summary>Key of "two players were fighting for the ball".</summary>
    public const string TagFillWhyContested = "Tag_Fill_Why_Contested";

    /// <summary>Key of "nobody had the ball long enough".</summary>
    public const string TagFillWhyTooShort = "Tag_Fill_Why_TooShort";

    /// <summary>Key of "more than one player had the ball".</summary>
    public const string TagFillWhySeveral = "Tag_Fill_Why_Several";

    /// <summary>Key of "the player with the ball is not identified yet".</summary>
    public const string TagFillWhyNotConfirmed = "Tag_Fill_Why_NotConfirmed";

    /// <summary>Key of "only the other team had the ball".</summary>
    public const string TagFillWhyOtherTeam = "Tag_Fill_Why_OtherTeam";

    /// <summary>Key of "another player than the one named had the ball".</summary>
    public const string TagFillWhyNotTagged = "Tag_Fill_Why_NotTagged";

    /// <summary>Key of "the track has no confidence value".</summary>
    public const string TagFillWhyNoTrackConfidence = "Tag_Fill_Why_NoTrackConfidence";

    /// <summary>Key of "the player moved too much to use their position".</summary>
    public const string TagFillWhyFallbackSpread = "Tag_Fill_Why_FallbackSpread";

    /// <summary>Key of "the player is in the other team".</summary>
    public const string TagFillWhyFallbackTeam = "Tag_Fill_Why_FallbackTeam";

    /// <summary>Key of "Not saved: {0}".</summary>
    public const string TagFillNotSavedError = "Tag_Fill_NotSaved_Error";

    /// <summary>Key of "This location fill can no longer be undone or redone ...".</summary>
    public const string TagFillUndoSkipped = "Tag_Fill_Undo_Skipped";
}
