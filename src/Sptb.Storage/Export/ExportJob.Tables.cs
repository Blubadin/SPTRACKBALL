using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Export;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    private sealed partial class ExportJob
    {
        private static readonly JsonSerializerOptions DescriptorJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = false };

        private void WriteMatch()
        {
            var spec = ExportSchema.Match;
            using var o = Open(spec);
            o.Text(Sql.Id(_match.Id));
            o.FreeText(_match.Title);
            o.Unk(Map(_match.Date, d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            o.Unk(Free(_match.Competition));
            o.Unk(Free(_match.Venue));
            o.Unk(_match.PitchLength);
            o.Unk(_match.PitchWidth);
            o.Text(Sql.Id(_match.HomeTeamId));
            o.Text(Sql.Id(_match.AwayTeamId));
            o.EndRow();
            RowDone(spec.Name);
            Finish(spec, o);
        }

        private void WriteTeams()
        {
            var spec = ExportSchema.Teams;
            using var o = Open(spec);
            foreach (var (team, side) in _teams)
            {
                o.Text(Sql.Id(team.Id));
                o.Text(side);
                o.FreeText(team.Name);
                o.FreeText(team.ShortName);
                o.Unk(Map(team.KitPrimary, Hex));
                o.Unk(Map(team.KitSecondary, Hex));
                o.Unk(Map(team.GoalkeeperKit, Hex));
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private void WritePlayers()
        {
            var spec = ExportSchema.Players;
            using var o = Open(spec);
            foreach (var p in _players)
            {
                o.Text(Sql.Id(p.Id));
                o.Text(Sql.Id(p.TeamId));
                o.Text(SideText(p.TeamId));
                o.FreeText(p.DisplayName);
                o.Unk(Map(p.ShirtNumber, n => (long)n));
                o.Unk(Free(p.Position));
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private void WriteVideos()
        {
            var spec = ExportSchema.Videos;
            var boundAt = Sql.Query(_c, _t, "select video_id, bound_at from videos").ToDictionary(r => r.Str("video_id"), r => r.Str("bound_at"), StringComparer.Ordinal);
            using var o = Open(spec);
            foreach (var v in _videos)
            {
                o.Text(v.Id.Hex);
                o.Long(v.Width);
                o.Long(v.Height);
                o.Long(v.FrameCount);
                o.Long(v.FrameRateNum);
                o.Long(v.FrameRateDen);
                o.Double((double)v.FrameRateNum / v.FrameRateDen);
                o.Bool(v.IsConstantFrameRate);
                o.Long(v.DurationTicks);
                o.Long(v.TimeBaseNum);
                o.Long(v.TimeBaseDen);
                o.Text(v.PtsSha256);
                o.Text(boundAt[v.Id.Hex]);
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private Known<PlayDirection> DirectionOf(int period, Guid team) =>
            _directions.TryGetValue((period, team), out var d) ? d : Known.Unknown<PlayDirection>(UnknownReason.NotTagged);

        private void WriteHalves()
        {
            var spec = ExportSchema.Halves;
            using var o = Open(spec);
            foreach (var p in _periods)
            {
                _videoById.TryGetValue(p.VideoId, out var video);
                o.Text(Sql.Id(p.MatchId));
                o.Long(p.Index);
                o.Text(p.VideoId.Hex);
                o.Unk(p.Span.Start);
                o.Unk(p.Span.End);
                o.Unk(p.Span.Start.TryGetValue(out var s) ? TimeSeconds(s, video) : Known.Unknown<double>(p.Span.Start.Reason!.Value));
                o.Unk(p.Span.End.TryGetValue(out var e) ? TimeSeconds(e, video) : Known.Unknown<double>(p.Span.End.Reason!.Value));
                o.Unk(Name(DirectionOf(p.Index, _match.HomeTeamId)));
                o.Unk(Name(DirectionOf(p.Index, _match.AwayTeamId)));
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        /// <summary>The half of an event, the same rule as the Analyze page (<c>TagStatsCalculator</c>): the one period of its video whose known span holds the first frame.</summary>
        private (Known<int> Index, Period? Period) ResolveHalf(Event e)
        {
            if (!_periodsByVideo.TryGetValue(e.VideoId, out var list)) return (Known.Unknown<int>(UnknownReason.NotApplicable), null);
            var frame = e.Span.Start;
            int definite = 0, possible = 0;
            Period? found = null;
            foreach (var p in list)
            {
                var hasStart = p.Span.Start.TryGetValue(out var s);
                var hasEnd = p.Span.End.TryGetValue(out var en);
                if (hasStart && hasEnd)
                {
                    if (frame >= s && frame <= en)
                    {
                        definite++;
                        found = p;
                    }
                }
                else if ((!hasStart || frame >= s) && (!hasEnd || frame <= en))
                {
                    possible++;
                }
            }

            if (definite == 1 && possible == 0) return (Known.Of(found!.Index), found);
            return (Known.Unknown<int>(definite + possible == 0 ? UnknownReason.NotApplicable : UnknownReason.Ambiguous), null);
        }

        private CodeButton? ButtonOf(Event e)
        {
            var key = (e.TemplateId, e.TemplateVersion, e.Code);
            if (_buttons.TryGetValue(key, out var cached)) return cached;
            var button = Sql.Query(_c, _t, "select * from code_button_versions where template_id = $p0 and template_version = $p1 and code = $p2", Sql.Id(e.TemplateId), e.TemplateVersion, e.Code)
                .Select(ToButton).SingleOrDefault();
            _buttons[key] = button;
            return button;
        }

        internal static string DescriptorsJson(IReadOnlyDictionary<string, string> descriptors) =>
            JsonSerializer.Serialize(new SortedDictionary<string, string>(descriptors.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal), StringComparer.Ordinal), DescriptorJson);

        private void WriteEvents()
        {
            var spec = ExportSchema.Events;
            var derive = _request.Derivations;
            using var o = Open(spec);
            foreach (var e in _events)
            {
                _videoById.TryGetValue(e.VideoId, out var video);
                var button = ButtonOf(e);
                var spadl = button?.SpadlType ?? Known.Unknown<string>(UnknownReason.MissingData);
                var (half, period) = ResolveHalf(e);

                o.Text(Sql.Id(e.Id));
                o.Text(Sql.Id(e.CommandId));
                o.Text(Sql.Id(e.MatchId));
                o.Text(e.VideoId.Hex);
                o.Text(Sql.Id(e.TemplateId));
                o.Long(e.TemplateVersion);
                o.Text(e.Code);
                if (button is null)
                {
                    o.Null();
                    o.Null();
                    o.Reason(UnknownReason.MissingData);
                }
                else
                {
                    // A label the user left empty is "not entered": null, and the group says NotTagged.
                    o.FreeText(button.LabelTh);
                    o.FreeText(button.LabelEn);
                    o.Reason(string.IsNullOrWhiteSpace(button.LabelTh) || string.IsNullOrWhiteSpace(button.LabelEn) ? UnknownReason.NotTagged : null);
                }

                o.Unk(spadl);
                o.Unk(derive.SpadlCategory(spadl, e.Code));
                o.Long(e.Span.Start);
                o.Long(e.Span.End);
                o.Unk(TimeSeconds(e.Span.Start, video));
                o.Unk(TimeSeconds(e.Span.End, video));
                o.Unk(Map(half, i => (long)i));
                if (period is not null && period.Span.Start.TryGetValue(out var periodStart))
                {
                    var inHalf = e.Span.Start - periodStart;
                    o.Unk(Known.Of(inHalf));
                    o.Unk(TimeSeconds(inHalf, video));
                }
                else
                {
                    var reason = half.Reason ?? UnknownReason.MissingData;
                    o.Unk(Known.Unknown<long>(reason));
                    o.Unk(Known.Unknown<double>(reason));
                }

                o.Unk(TextOf(e.TeamId));
                o.Unk(Map(e.TeamId, SideText));
                o.Unk(TextOf(e.PlayerId));
                o.Unk(Free(e.Outcome));
                o.Text(DescriptorsJson(e.Descriptors));
                o.Unk(Name(e.TimeQuality));
                o.KnownPoint(e.Location);
                o.KnownPoint(e.EndLocation);

                var direction = half.TryGetValue(out var halfIndex) && e.TeamId.TryGetValue(out var team)
                    ? DirectionOf(halfIndex, team)
                    : Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
                o.Unk(Name(direction));
                o.KnownPoint(derive.AttackNormalize(e.Location, direction, _match.PitchLength, _match.PitchWidth));
                o.KnownPoint(derive.AttackNormalize(e.EndLocation, direction, _match.PitchLength, _match.PitchWidth));
                o.Unk(Name(e.LocationSource));
                o.Unk(TextOf(e.LocationTrackId));
                o.Unk(e.LocationFrame);
                o.Unk(e.LocationConfidence);
                o.Text(e.Source.ToString());
                o.Unk(e.Confidence);
                o.Text(e.CreatedBy);
                o.Text(Iso(e.CreatedAt));
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private void WriteTracks()
        {
            var spec = ExportSchema.Tracks;
            using var o = Open(spec);
            foreach (var row in _tracks)
            {
                var k = row.Track;
                o.Text(Sql.Id(k.Id));
                o.Text(k.VideoId.Hex);
                if (k.CvRunId is { } run) o.Text(Sql.Id(run));
                else o.Null();
                if (k.CvTrackId is { } cvTrack) o.Long(cvTrack);
                else o.Null();
                o.Bool(k.IsPinned);
                o.Bool(k.NeedsReview);
                o.Bool(k.IsDeleted);
                o.Unk(Name(k.Role));
                o.Unk(TextOf(k.TeamId));
                o.Unk(Map(k.TeamId, SideText));
                o.Unk(k.TeamConfidence);
                if (k.KitColourLab.TryGetValue(out var lab))
                {
                    o.Double(lab.L);
                    o.Double(lab.A);
                    o.Double(lab.B);
                    o.Reason(null);
                }
                else
                {
                    o.Null();
                    o.Null();
                    o.Null();
                    o.Reason(k.KitColourLab.Reason);
                }

                o.Unk(TextOf(k.PlayerId));
                o.Text(k.IdentitySource.ToString());
                o.Text(k.Source.ToString());
                o.Unk(k.Confidence);
                o.Unk(Map(k.CvTeamLabel, CvLabelToDb));
                o.Long(row.PointCount);
                if (row.FirstFrame is { } first) o.Long(first);
                else o.Null();
                if (row.LastFrame is { } last) o.Long(last);
                else o.Null();
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private static UnknownReason? ReasonOf(object? text, string column)
        {
            if (text is null) return null;
            var name = Convert.ToString(text, CultureInfo.InvariantCulture)!;
            return Enum.TryParse<UnknownReason>(name, ignoreCase: false, out var reason) && Enum.IsDefined(reason) && !name.Any(char.IsDigit)
                ? reason
                : throw new StorageException(StorageErrorCodes.Corrupt, $"Column {column} holds no valid reason.");
        }

        private void WriteTrackPoints()
        {
            var spec = ExportSchema.TrackPoints;
            using var o = Open(spec);
            const string sql = "select frame, x1, y1, x2, y2, foot_x, foot_y, pitch_x, pitch_y, pitch_unk, in_pitch, in_pitch_unk, source, confidence, confidence_unk from track_points where track_id = $p0 order by frame";
            foreach (var row in _tracks)
            {
                if (row.PointCount == 0) continue;
                var trackId = Sql.Id(row.Track.Id);
                _videoById.TryGetValue(row.Track.VideoId, out var video);
                var cfr = video is { IsConstantFrameRate: true, FrameRateNum: > 0, FrameRateDen: > 0 };
                using var command = Sql.Command(_c, _t, sql, trackId);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var frame = reader.GetInt64(0);
                    o.Text(trackId);
                    o.Long(frame);
                    if (cfr)
                    {
                        o.Double(frame * (double)video!.FrameRateDen / video.FrameRateNum);
                        o.Reason(null);
                    }
                    else
                    {
                        o.Null();
                        o.Reason(video is null ? UnknownReason.MissingData : UnknownReason.NotApplicable);
                    }

                    for (var i = 1; i <= 6; i++) o.Double(reader.GetDouble(i));
                    if (reader.IsDBNull(7))
                    {
                        o.Null();
                        o.Null();
                        o.Reason(ReasonOf(reader.GetValue(9), "track_points.pitch_unk") ?? throw new StorageException(StorageErrorCodes.Corrupt, "A track point has no pitch position and no reason."));
                    }
                    else
                    {
                        o.Double(reader.GetDouble(7));
                        o.Double(reader.GetDouble(8));
                        o.Reason(null);
                    }

                    if (reader.IsDBNull(10))
                    {
                        o.Null();
                        o.Reason(ReasonOf(reader.GetValue(11), "track_points.in_pitch_unk") ?? throw new StorageException(StorageErrorCodes.Corrupt, "A track point has no in_pitch and no reason."));
                    }
                    else
                    {
                        o.Bool(reader.GetInt64(10) != 0);
                        o.Reason(null);
                    }

                    o.Text(reader.GetString(12));
                    if (reader.IsDBNull(13))
                    {
                        o.Null();
                        o.Reason(ReasonOf(reader.GetValue(14), "track_points.confidence_unk") ?? throw new StorageException(StorageErrorCodes.Corrupt, "A track point has no confidence and no reason."));
                    }
                    else
                    {
                        o.Double(reader.GetDouble(13));
                        o.Reason(null);
                    }

                    o.EndRow();
                    RowDone(spec.Name);
                }
            }

            Finish(spec, o);
        }

        private void WriteBallPoints()
        {
            var spec = ExportSchema.BallPoints;
            using var o = Open(spec);
            foreach (var video in _videos)
            {
                if (_ballCounts[video.Id] == 0) continue;
                foreach (var r in Sql.Query(_c, _t, "select * from ball_points where video_id = $p0 order by frame", video.Id.Hex))
                {
                    var b = ToBallPoint(r);
                    o.Text(b.VideoId.Hex);
                    o.Long(b.Frame);
                    o.Unk(TimeSeconds(b.Frame, video));
                    o.Unk(Name(b.State));
                    if (b.Image.TryGetValue(out var image))
                    {
                        o.Double(image.X);
                        o.Double(image.Y);
                        o.Reason(null);
                    }
                    else
                    {
                        o.Null();
                        o.Null();
                        o.Reason(b.Image.Reason);
                    }

                    o.KnownPoint(b.Pitch);
                    o.Text(b.Source.ToString());
                    o.Unk(b.Confidence);
                    var run = r.GuidOrNull("cv_run_id");
                    if (run is { } runId) o.Text(Sql.Id(runId));
                    else o.Null();
                    o.EndRow();
                    RowDone(spec.Name);
                }
            }

            Finish(spec, o);
        }

        /// <summary>The matrix, or null when the calibration has none to use: it is not valid, has no 9 numbers, or they are all zero.</summary>
        private static double[]? UsableMatrix(Calibration c) =>
            c.IsValid && c.Homography.Count == 9 && c.Homography.Any(v => v != 0) ? [.. c.Homography] : null;

        private void WriteCalibrations()
        {
            var spec = ExportSchema.Calibrations;
            using var o = Open(spec);
            foreach (var c in _calibrations)
            {
                o.Text(Sql.Id(c.Id));
                o.Text(c.VideoId.Hex);
                var cylinder = c.ModelKind == CalibrationModelKind.Cylinder;
                o.Text(cylinder ? ExportConstants.CalibrationModelCylinder : ExportConstants.CalibrationModelHomography);
                o.Long(c.ValidSpan.Start);
                o.Long(c.ValidSpan.End);
                o.Bool(c.IsValid);
                o.Unk(Name(c.G1Side));
                var matrix = UsableMatrix(c);
                for (var i = 0; i < 9; i++)
                {
                    if (matrix is null) o.Null();
                    else o.Double(matrix[i]);
                }

                o.Reason(matrix is null ? UnknownReason.NoCalibration : null);
                o.Unk(c.ReprojectionErrorPx);
                o.Unk(c.CheckErrorM);
                o.Long(c.Pairs.Count);
                o.Long(c.Pairs.Count(p => p.IsCheck));
                o.Unk(Free(c.ConfirmedBy));
                o.Text(JsonSerializer.Serialize(cylinder ? c.ModelParams : []));
                o.Text(cylinder ? ExportConstants.CalibrationMatrixStraightened : ExportConstants.CalibrationMatrixImage);
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private void WriteCalibrationPairs()
        {
            var spec = ExportSchema.CalibrationPairs;
            using var o = Open(spec);
            foreach (var c in _calibrations)
            {
                for (var i = 0; i < c.Pairs.Count; i++)
                {
                    var p = c.Pairs[i];
                    o.Text(Sql.Id(c.Id));
                    o.Long(i);
                    o.Double(p.Image.X);
                    o.Double(p.Image.Y);
                    o.Double(p.Pitch.X);
                    o.Double(p.Pitch.Y);
                    o.Bool(p.IsCheck);
                    o.EndRow();
                    RowDone(spec.Name);
                }
            }

            Finish(spec, o);
        }

        private void WriteCvRuns()
        {
            var spec = ExportSchema.CvRuns;
            var importedBy = Sql.Query(_c, _t, "select id, imported_by from cv_runs").ToDictionary(r => r.Guid("id"), r => r.Str("imported_by"));
            using var o = Open(spec);
            foreach (var run in _cvRuns)
            {
                var cleaned = CvManifestPrivacy.Sanitize(run.ManifestJson); // no path of the user's machine leaves the project
                var facts = CvManifestFacts.Read(cleaned);
                o.Text(Sql.Id(run.Id));
                o.Text(run.VideoId.Hex);
                o.Text(run.ContractVersion);
                o.Text(run.Status.ToString());
                o.Text(Iso(run.ImportedAt));
                o.Text(importedBy[run.Id]);
                o.Long(run.FramesDone.Start);
                o.Long(run.FramesDone.End);
                o.Unk(TextOf(run.TeamA));
                o.Unk(TextOf(run.TeamB));
                if (facts.Models is { } models)
                {
                    o.Text(models.Names);
                    o.Text(models.OnnxSha256s);
                    o.Text(models.SourceSha256s);
                    o.Text(models.Licenses);
                    o.Reason(null);
                }
                else
                {
                    for (var i = 0; i < 4; i++) o.Null();
                    o.Reason(UnknownReason.MissingData);
                }

                if (facts.Device is { } device && facts.Providers is { } providers)
                {
                    o.Text(device);
                    o.Text(providers);
                    o.Reason(null);
                }
                else
                {
                    o.Null();
                    o.Null();
                    o.Reason(UnknownReason.MissingData);
                }

                o.Unk(facts.CreatedAt is { } created ? Known.Of(created) : Known.Unknown<string>(UnknownReason.MissingData));
                o.Unk(facts.ConfigEffectiveJson is { } config ? Known.Of(config) : Known.Unknown<string>(UnknownReason.MissingData));
                o.Text(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(run.ManifestJson))));
                o.Text(cleaned);
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        /// <summary>What the export reads from the CV manifest (cv-io-v1 section 7). A part that is missing or has the wrong type is simply not there: the columns become UNKNOWN(MissingData).</summary>
        private sealed record CvManifestFacts(ModelFacts? Models, string? Device, string? Providers, string? CreatedAt, string? ConfigEffectiveJson)
        {
            public static CvManifestFacts Read(string json)
            {
                try
                {
                    using var document = JsonDocument.Parse(json);
                    var root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) return new CvManifestFacts(null, null, null, null, null);

                    ModelFacts? models = null;
                    if (root.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
                    {
                        var items = new List<ModelEntry>();
                        var complete = true;
                        foreach (var m in list.EnumerateArray())
                        {
                            var name = Str(m, "name");
                            var o = Str(m, "onnx_sha256");
                            var s = Str(m, "source_sha256");
                            var l = Str(m, "weights_license");
                            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(o) || string.IsNullOrWhiteSpace(s) || string.IsNullOrWhiteSpace(l))
                            {
                                complete = false;
                                break;
                            }

                            items.Add(new ModelEntry(name, o, s, l));
                        }

                        if (complete) models = new ModelFacts(items);
                    }

                    string? device = null;
                    string? providers = null;
                    if (root.TryGetProperty("runtime", out var runtime) && runtime.ValueKind == JsonValueKind.Object)
                    {
                        device = Str(runtime, "device");
                        if (runtime.TryGetProperty("providers", out var p) && p.ValueKind == JsonValueKind.Array && p.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String))
                        {
                            var named = p.EnumerateArray().Select(x => x.GetString()!).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                            providers = named.Count == 0 ? null : string.Join(';', named);
                        }
                    }

                    var config = root.TryGetProperty("config_effective", out var c) && c.ValueKind != JsonValueKind.Null ? c.GetRawText() : null;
                    return new CvManifestFacts(models, device, providers, Str(root, "created_at"), config);
                }
                catch (JsonException)
                {
                    return new CvManifestFacts(null, null, null, null, null);
                }
            }

            private static string? Str(JsonElement element, string name) =>
                element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
        }

        /// <summary>One model of a CV run, as the CV manifest names it.</summary>
        private sealed record ModelEntry(string Name, string OnnxSha256, string SourceSha256, string WeightsLicense);

        private sealed record ModelFacts(IReadOnlyList<ModelEntry> Items)
        {
            public string Names => string.Join(';', Items.Select(m => m.Name));

            public string OnnxSha256s => string.Join(';', Items.Select(m => m.OnnxSha256));

            public string SourceSha256s => string.Join(';', Items.Select(m => m.SourceSha256));

            public string Licenses => string.Join(';', Items.Select(m => m.WeightsLicense));
        }
    }
}
