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

    /// <summary>Key of "No project yet (T06)".</summary>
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

    /// <summary>Key of "Task T16 fills this page: click at least 4 known points on the pitch, check the error and see the 2D mini-map.".</summary>
    public const string PageCalibrateBody = "Page_Calibrate_Body";

    /// <summary>Key of "Tasks T07–T12 add the match setup, code panel, gamepad, timeline, clips and pitch taps here.".</summary>
    public const string PageTagBody = "Page_Tag_Body";

    /// <summary>Key of "Task T18 draws boxes, IDs and the ball path over the video here and lets you merge or split IDs.".</summary>
    public const string PageReviewBody = "Page_Review_Body";

    /// <summary>Key of "Tasks T20–T22 and T27 fill this page: overview, shot map, passing network, heatmaps, team shape and physical data.".</summary>
    public const string PageAnalyzeBody = "Page_Analyze_Body";

    /// <summary>Key of "Tasks T11 and T23 fill this page: clip playlists, MP4 export and data export.".</summary>
    public const string PagePresentBody = "Page_Present_Body";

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
}
