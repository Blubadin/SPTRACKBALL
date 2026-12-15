using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Sptb.Domain;
using Sptb.Storage.Export;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    private sealed partial class ExportJob
    {
        /// <summary>
        /// Writes <c>manifest.json</c>: what was exported and how, the version of the program and of the project schema, and the name, size, rows and SHA-256 of every file. The only value that changes when the same data is
        /// exported again is <c>created_at_utc</c> (export-v1 section 8).
        /// </summary>
        private string WriteManifest()
        {
            var path = Path.Combine(_temp, ExportConstants.ManifestFileName);
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                json.WriteStartObject();
                json.WriteString("export_format", ExportConstants.FormatName);
                json.WriteString("created_at_utc", Iso(Now));
                json.WriteStartObject("app");
                json.WriteString("version", _request.AppVersion);
                if (_request.GitCommit is { } commit) json.WriteString("git_commit", commit);
                else json.WriteNull("git_commit");
                json.WriteEndObject();

                json.WriteStartObject("project");
                json.WriteString("project_id", Sql.Id(_info.Id));
                json.WriteNumber("schema_version", _info.SchemaVersion);
                json.WriteString("created_at", Iso(_info.CreatedAt));
                json.WriteString("created_by_app_version", _info.AppVersion);
                json.WriteEndObject();

                json.WriteStartObject("match");
                json.WriteString("match_id", Sql.Id(_match.Id));
                json.WriteString("title", _match.Title);
                json.WriteEndObject();

                json.WriteStartObject("options");
                json.WriteBoolean("csv", _request.Csv);
                json.WriteBoolean("parquet", _request.Parquet);
                json.WriteBoolean("sportscode", _request.Sportscode);
                json.WriteBoolean("include_deleted_tracks", _request.IncludeDeletedTracks);
                json.WriteEndObject();

                if (_trackStats is { } stats)
                {
                    // export-v1.1: what the numbers of the three statistics tables were made with (every parameter, as text of the invariant culture), and which engine made them.
                    json.WriteStartObject("track_stats_engine");
                    json.WriteString("name", stats.EngineName);
                    json.WriteString("version", stats.EngineVersion);
                    json.WriteEndObject();
                    json.WriteStartObject("track_stats_options");
                    foreach (var (name, value) in stats.Options) json.WriteString(name, value);
                    json.WriteEndObject();
                }

                json.WriteStartObject("left_out");
                json.WriteNumber("deleted_events", _deletedEventsLeftOut);
                json.WriteNumber("deleted_tracks", _deletedTracksLeftOut);
                json.WriteNumber("sportscode_events_without_exact_time", _sportscodeSkipped);
                json.WriteEndObject();

                json.WriteStartArray("videos");
                foreach (var v in _videos)
                {
                    json.WriteStartObject();
                    json.WriteString("video_id", v.Id.Hex);
                    json.WriteNumber("frame_count", v.FrameCount);
                    json.WriteNumber("frame_rate_num", v.FrameRateNum);
                    json.WriteNumber("frame_rate_den", v.FrameRateDen);
                    json.WriteBoolean("is_constant_frame_rate", v.IsConstantFrameRate);
                    json.WriteString("pts_sha256", v.PtsSha256);
                    if (_projections.TryGetValue(v.Id, out var projection) && projection is not null)
                    {
                        json.WriteStartObject("pitch_projection");
                        json.WriteString("fingerprint", projection.Fingerprint);
                        json.WriteNumber("row_count", projection.Rows);
                        json.WriteString("completed_at", Iso(projection.CompletedAt));
                        json.WriteEndObject();
                    }
                    else
                    {
                        json.WriteNull("pitch_projection");
                    }

                    // Were the pitch positions of the track points computed from the calibration as it is now? true / false, or null when the caller did not say (not checked).
                    if (_request.CurrentProjectionFingerprints is { } current && current.TryGetValue(v.Id.Hex, out var now))
                    {
                        json.WriteBoolean("pitch_projection_current", _projections.TryGetValue(v.Id, out var stored) && stored is not null && string.Equals(stored.Fingerprint, now, StringComparison.Ordinal));
                    }
                    else
                    {
                        json.WriteNull("pitch_projection_current");
                    }

                    json.WriteEndObject();
                }

                json.WriteEndArray();

                json.WriteStartArray("cv_runs");
                foreach (var run in _cvRuns)
                {
                    json.WriteStartObject();
                    json.WriteString("cv_run_id", Sql.Id(run.Id));
                    json.WriteString("video_id", run.VideoId.Hex);
                    json.WriteString("contract_version", run.ContractVersion);
                    json.WriteString("status", run.Status.ToString());
                    json.WriteString("imported_at", Iso(run.ImportedAt));
                    if (CvManifestFacts.Read(CvManifestPrivacy.Sanitize(run.ManifestJson)).Models is { } models)
                    {
                        json.WriteStartArray("models");
                        foreach (var m in models.Items)
                        {
                            json.WriteStartObject();
                            json.WriteString("name", m.Name);
                            json.WriteString("onnx_sha256", m.OnnxSha256);
                            json.WriteString("source_sha256", m.SourceSha256);
                            json.WriteString("weights_license", m.WeightsLicense);
                            json.WriteEndObject();
                        }

                        json.WriteEndArray();
                    }
                    else
                    {
                        json.WriteNull("models");
                    }

                    json.WriteEndObject();
                }

                json.WriteEndArray();

                json.WriteStartArray("files");
                foreach (var f in _files)
                {
                    json.WriteStartObject();
                    json.WriteString("name", f.Name);
                    json.WriteString("kind", f.Kind);
                    json.WriteString("format", f.Format);
                    if (f.Table is { } table) json.WriteString("table", table);
                    else json.WriteNull("table");
                    if (f.Rows is { } rows) json.WriteNumber("rows", rows);
                    else json.WriteNull("rows");
                    json.WriteNumber("bytes", f.Bytes);
                    json.WriteString("sha256", f.Sha256);
                    if (f.VideoId is { } fileVideo) json.WriteString("video_id", fileVideo);
                    else json.WriteNull("video_id");
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            using var read = File.OpenRead(path);
            return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(read));
        }
    }
}
