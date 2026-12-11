using Sptb.Domain;

namespace Sptb.Storage.Export;

/// <summary>Stable names of the export (docs/contracts/export-v1.md).</summary>
public static class ExportConstants
{
    /// <summary>The value of <c>export_format</c> in <c>manifest.json</c>. A change of meaning of any column makes a new format name.</summary>
    public const string FormatName = "sptb-export-v1";

    /// <summary>Name of the manifest file.</summary>
    public const string ManifestFileName = "manifest.json";

    /// <summary>Name of the data dictionary (CSV).</summary>
    public const string DictionaryCsvFileName = "data_dictionary.csv";

    /// <summary>Name of the data dictionary (Markdown).</summary>
    public const string DictionaryMarkdownFileName = "data_dictionary.md";

    /// <summary>Name of the Sportscode file when the export has one video with events.</summary>
    public const string SportscodeFileName = "sportscode.xml";

    /// <summary>The value of the <c>model</c> column of <c>calibrations</c> for the calibration of T16 (a homography).</summary>
    public const string CalibrationModelHomography = "homography";

    /// <summary>The value of the <c>model</c> column of <c>calibrations</c> for the curved-panorama calibration of T16p (a cylinder).</summary>
    public const string CalibrationModelCylinder = "cylinder";

    /// <summary>The value of the <c>matrix_maps</c> column when the nine matrix values map the picture point to the pitch (a homography).</summary>
    public const string CalibrationMatrixImage = "image_to_pitch";

    /// <summary>The value of the <c>matrix_maps</c> column when the nine matrix values map the straightened picture to the pitch (a cylinder).</summary>
    public const string CalibrationMatrixStraightened = "straightened_image_to_pitch";
}

/// <summary>Error codes of the export (thrown inside a <see cref="StorageException"/>).</summary>
public static class ExportErrorCodes
{
    /// <summary>The destination folder holds something that is not an earlier export of this program: nothing was written.</summary>
    public const string DestinationNotEmpty = "ST-EXPORT-DEST";

    /// <summary>The destination is not an absolute path, or its parent folder cannot be made.</summary>
    public const string DestinationInvalid = "ST-EXPORT-PATH";

    /// <summary>The match is not in the project.</summary>
    public const string MatchNotFound = "ST-EXPORT-MATCH";

    /// <summary>No output format was chosen (CSV and Parquet both off).</summary>
    public const string NothingToWrite = "ST-EXPORT-NOFORMAT";
}

/// <summary>
/// The two derived values the export takes from the statistics library (<c>Sptb.Analytics.Tagging</c>), which Storage may not reference. The caller passes the library's own functions, so that the export and the
/// Analyze page can never disagree about "attacking left to right" or about which group a SPADL type is in.
/// </summary>
public sealed record ExportDerivations
{
    /// <summary>
    /// Turns a pitch point so that the team attacks left to right (<c>AttackNormalizer.Normalize</c>): (point, direction of the team in that half, pitch length, pitch width) to the turned point, UNKNOWN with a reason when
    /// something is unknown.
    /// </summary>
    public required Func<Known<PitchPoint>, Known<PlayDirection>, Known<double>, Known<double>, Known<PitchPoint>> AttackNormalize { get; init; }

    /// <summary>The group of a SPADL type (shot, pass, set piece, ...): (SPADL type of the button, code of the button) to the group name, UNKNOWN with a reason when the type is unknown or has no group.</summary>
    public required Func<Known<string>, string, Known<string>> SpadlCategory { get; init; }
}

/// <summary>What to export and where (T23).</summary>
public sealed record ExportRequest
{
    /// <summary>The match to export. Its teams, players, halves and events are written; video-level data (tracks, ball, calibrations, CV runs) is written for every video bound to the project.</summary>
    public required Guid MatchId { get; init; }

    /// <summary>
    /// The folder that will hold the files. It must not exist, or be empty, or hold an earlier export of this format (which is then replaced as a whole; files are never mixed). The files are written to a hidden folder next
    /// to it first and that folder is renamed to this name at the very end, so a cancelled or failed export leaves nothing here.
    /// </summary>
    public required string DestinationFolder { get; init; }

    /// <summary>Statistics-library functions (see <see cref="ExportDerivations"/>).</summary>
    public required ExportDerivations Derivations { get; init; }

    /// <summary>Write <c>&lt;table&gt;.csv</c> (UTF-8 with BOM).</summary>
    public bool Csv { get; init; } = true;

    /// <summary>Write <c>&lt;table&gt;.parquet</c> (the same tables, the same rows).</summary>
    public bool Parquet { get; init; } = true;

    /// <summary>Write the Hudl Sportscode XML.</summary>
    public bool Sportscode { get; init; } = true;

    /// <summary>Also write tracks a person deleted (T18b); they are marked <c>is_deleted = true</c>. Off: they are left out.</summary>
    public bool IncludeDeletedTracks { get; init; }

    /// <summary>
    /// Asks for the three track statistics tables (<c>track_stats_subjects</c>, <c>track_stats_teams</c>, <c>team_shape</c>; export-v1.1) and the <c>track_stats_options</c> and <c>track_stats_engine</c> of the manifest. Null (default):
    /// none of them, and every file is exactly what v1.0 wrote.
    /// </summary>
    public ExportTrackStatsRequest? TrackStats { get; init; }

    /// <summary>Version of the program, written to the manifest.</summary>
    public string AppVersion { get; init; } = "unknown";

    /// <summary>Git commit of the program when known, written to the manifest; null: not known (written as null).</summary>
    public string? GitCommit { get; init; }

    /// <summary>
    /// The fingerprint of the calibration inputs as they are NOW, by video id (hex), worked out by the caller (the application owns the projector that makes it). The manifest says per video whether the stored pitch
    /// projection (the pitch positions of the track points) was computed from exactly these inputs. Null: not checked (the manifest says so with null).
    /// </summary>
    public IReadOnlyDictionary<string, string>? CurrentProjectionFingerprints { get; init; }
}

/// <summary>Where the export is. <see cref="RowsTotal"/> is counted before writing starts, so <see cref="Fraction"/> is real progress of the table rows.</summary>
/// <param name="Stage">What is going on: <c>tables</c>, <c>dictionary</c>, <c>sportscode</c>, <c>manifest</c>, <c>finishing</c>.</param>
/// <param name="Table">The table being written, or null.</param>
/// <param name="RowsDone">Rows written so far, all tables together.</param>
/// <param name="RowsTotal">Rows that will be written in all tables.</param>
public sealed record ExportProgress(string Stage, string? Table, long RowsDone, long RowsTotal)
{
    /// <summary>0 to 1.</summary>
    public double Fraction => RowsTotal <= 0 ? 0 : Math.Min(1.0, (double)RowsDone / RowsTotal);
}

/// <summary>One file of an export, as the manifest lists it.</summary>
/// <param name="Name">File name inside the export folder.</param>
/// <param name="Kind"><c>table</c>, <c>dictionary</c> or <c>sportscode</c>.</param>
/// <param name="Format"><c>csv</c>, <c>parquet</c>, <c>md</c> or <c>xml</c>.</param>
/// <param name="Table">The table name for a table file; null otherwise.</param>
/// <param name="Rows">Data rows (not counting a header); instances for Sportscode; null for Markdown.</param>
/// <param name="Bytes">Size of the file.</param>
/// <param name="Sha256">SHA-256 of the file, lower-case hex.</param>
/// <param name="VideoId">The video a Sportscode file is about (its times count from the start of that video); null for every other file.</param>
public sealed record ExportFile(string Name, string Kind, string Format, string? Table, long? Rows, long Bytes, string Sha256, string? VideoId = null);

/// <summary>What an export produced.</summary>
/// <param name="Folder">The destination folder (now complete).</param>
/// <param name="Files">Every file except <c>manifest.json</c>, in the order of the manifest.</param>
/// <param name="ManifestSha256">SHA-256 of <c>manifest.json</c>.</param>
/// <param name="SportscodeInstancesSkipped">Events left out of the Sportscode file because their time cannot be worked out (video not constant frame rate, or the event is after the last frame).</param>
public sealed record ExportResult(string Folder, IReadOnlyList<ExportFile> Files, string ManifestSha256, int SportscodeInstancesSkipped);
