namespace Sptb.Desktop.Shell;

/// <summary>AutomationIds of the raw data export panel on the Analyze page (T23), kept in one block so that it merges cleanly.</summary>
public static partial class AutomationIds
{
    /// <summary>Analyze export: button that shows or hides the export panel.</summary>
    public const string AnalyzeExportToggle = "Analyze.Export.Toggle";

    /// <summary>Analyze export: the export panel.</summary>
    public const string AnalyzeExportPanel = "Analyze.Export.Panel";

    /// <summary>Analyze export: folder box.</summary>
    public const string AnalyzeExportFolder = "Analyze.Export.Folder";

    /// <summary>Analyze export: button that asks for the folder.</summary>
    public const string AnalyzeExportBrowse = "Analyze.Export.Browse";

    /// <summary>Analyze export: check box: CSV tables.</summary>
    public const string AnalyzeExportCsv = "Analyze.Export.Csv";

    /// <summary>Analyze export: check box: Parquet tables.</summary>
    public const string AnalyzeExportParquet = "Analyze.Export.Parquet";

    /// <summary>Analyze export: check box: Sportscode XML.</summary>
    public const string AnalyzeExportSportscode = "Analyze.Export.Sportscode";

    /// <summary>Analyze export: check box: include deleted tracks.</summary>
    public const string AnalyzeExportDeletedTracks = "Analyze.Export.DeletedTracks";

    /// <summary>Analyze export: check box: include the track statistics tables (T21b).</summary>
    public const string AnalyzeExportTrackStats = "Analyze.Export.TrackStats";

    /// <summary>Analyze export: start button.</summary>
    public const string AnalyzeExportStart = "Analyze.Export.Start";

    /// <summary>Analyze export: cancel button.</summary>
    public const string AnalyzeExportCancel = "Analyze.Export.Cancel";

    /// <summary>Analyze export: progress bar.</summary>
    public const string AnalyzeExportProgress = "Analyze.Export.Progress";

    /// <summary>Analyze export: progress line.</summary>
    public const string AnalyzeExportProgressText = "Analyze.Export.ProgressText";

    /// <summary>Analyze export: result line.</summary>
    public const string AnalyzeExportStatus = "Analyze.Export.Status";

    /// <summary>Analyze export: translated error.</summary>
    public const string AnalyzeExportError = "Analyze.Export.Error";
}
