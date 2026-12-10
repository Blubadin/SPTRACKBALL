using System.Globalization;
using Sptb.Domain;
using Sptb.Storage.Export;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>One synthetic project and one export of it, shared by the tests that only read the result.</summary>
public sealed class ExportFixture : IAsyncLifetime
{
    internal ExportProject Project { get; private set; } = null!;

    internal ExportResult Result { get; private set; } = null!;

    internal string Folder => Project.Folder("base");

    public async Task InitializeAsync()
    {
        Project = await ExportProject.CreateAsync();
        Result = Project.Export("base");
    }

    public Task DisposeAsync()
    {
        Project.Dispose();
        return Task.CompletedTask;
    }

    internal ReadTable Csv(string table) => CsvReader.Read(Path.Combine(Folder, table + ".csv"), ExportSchema.Find(table));

    internal Task<ReadTable> ParquetAsync(string table) => ParquetTableReader.ReadAsync(Path.Combine(Folder, table + ".parquet"));
}

/// <summary>T23 acceptance 2 to 5: the files hold exactly what the database holds, UNKNOWN is empty plus a reason, CSV and Parquet are the same, and the dictionary describes every column.</summary>
public sealed class ExportDataTests(ExportFixture fixture) : IClassFixture<ExportFixture>
{
    private const string Actor = Kit.Actor;

    private static readonly string[] TableNames = [.. ExportSchema.All.Select(t => t.Name)];

    private ProjectStore Store => fixture.Project.Store;

    // ------------------------------------------------------------------ expected rows, built from the store's own entities (never from the export code)

    private static void Unk<T>(List<object?> row, Known<T> value, Func<T, object> convert)
    {
        row.Add(value.TryGetValue(out var v) ? convert(v) : null);
        row.Add(value.Reason?.ToString());
    }

    private static void Point(List<object?> row, Known<PitchPoint> value)
    {
        row.Add(value.TryGetValue(out var p) ? p.X : null);
        row.Add(value.TryGetValue(out p) ? p.Y : null);
        row.Add(value.Reason?.ToString());
    }

    private static string Id(Guid id) => id.ToString("D");

    private static string Iso(DateTimeOffset at) => at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static string Hex(Rgb c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Known<double> Seconds(long frame, Video v) =>
        v.IsConstantFrameRate ? Known.Of(frame * (double)v.FrameRateDen / v.FrameRateNum) : Known.Unknown<double>(UnknownReason.NotApplicable);

    private static void AssertRows(TableSpec spec, List<List<object?>> expected, ReadTable actual)
    {
        Assert.Equal(spec.Columns.Select(c => c.Name), actual.Columns);
        Assert.Equal(expected.Count, actual.Rows.Count);
        for (var r = 0; r < expected.Count; r++)
        {
            Assert.Equal(spec.Columns.Count, expected[r].Count);
            for (var c = 0; c < spec.Columns.Count; c++)
            {
                Assert.True(Equals(expected[r][c], actual.Rows[r][c]), $"{spec.Name} row {r} column {spec.Columns[c].Name}: expected '{expected[r][c] ?? "(null)"}' but the file has '{actual.Rows[r][c] ?? "(null)"}'");
            }
        }
    }

    private List<List<object?>> ExpectedMatch()
    {
        var m = Store.GetMatch(Kit.MatchId)!;
        var row = new List<object?> { Id(m.Id), m.Title };
        Unk(row, m.Date, d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Unk(row, m.Competition, s => s);
        Unk(row, m.Venue, s => s);
        Unk(row, m.PitchLength, d => d);
        Unk(row, m.PitchWidth, d => d);
        row.Add(Id(m.HomeTeamId));
        row.Add(Id(m.AwayTeamId));
        return [row];
    }

    private List<List<object?>> ExpectedTeams() => [.. new[] { (Kit.Home, "home"), (Kit.Away, "away") }.Select(x =>
    {
        var t = Store.GetTeam(x.Item1)!;
        var row = new List<object?> { Id(t.Id), x.Item2, t.Name, t.ShortName };
        Unk(row, t.KitPrimary, Hex);
        Unk(row, t.KitSecondary, Hex);
        Unk(row, t.GoalkeeperKit, Hex);
        return row;
    })];

    private List<List<object?>> ExpectedPlayers() => [.. new[] { (Kit.Home, "home"), (Kit.Away, "away") }.SelectMany(x => Store.ListPlayers(x.Item1)
        .OrderBy(p => p.ShirtNumber.IsKnown ? 0 : 1).ThenBy(p => p.ShirtNumber.IsKnown ? p.ShirtNumber.Value : 0).ThenBy(p => p.DisplayName, StringComparer.Ordinal).Select(p =>
        {
            var row = new List<object?> { Id(p.Id), Id(p.TeamId), x.Item2, p.DisplayName };
            Unk(row, p.ShirtNumber, n => (long)n);
            Unk(row, p.Position, s => s);
            return row;
        }))];

    private List<List<object?>> ExpectedVideos(Dictionary<string, string> boundAt) => [.. Store.ListVideos().Select(v => new List<object?>
    {
        v.Id.Hex, (long)v.Width, (long)v.Height, v.FrameCount, (long)v.FrameRateNum, (long)v.FrameRateDen, (double)v.FrameRateNum / v.FrameRateDen, v.IsConstantFrameRate, v.DurationTicks,
        (long)v.TimeBaseNum, (long)v.TimeBaseDen, v.PtsSha256, boundAt[v.Id.Hex],
    })];

    private List<List<object?>> ExpectedHalves()
    {
        var dirs = Store.ListAttackingDirections(Kit.MatchId);
        Known<PlayDirection> DirOf(int index, Guid team) => dirs.FirstOrDefault(d => d.PeriodIndex == index && d.TeamId == team)?.Direction ?? Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
        return [.. Store.ListPeriods(Kit.MatchId).OrderBy(p => p.Index).Select(p =>
        {
            var v = Store.GetVideo(p.VideoId)!;
            var row = new List<object?> { Id(p.MatchId), (long)p.Index, p.VideoId.Hex };
            Unk(row, p.Span.Start, x => x);
            Unk(row, p.Span.End, x => x);
            Unk(row, p.Span.Start.TryGetValue(out var s) ? Seconds(s, v) : Known.Unknown<double>(p.Span.Start.Reason!.Value), x => x);
            Unk(row, p.Span.End.TryGetValue(out var e) ? Seconds(e, v) : Known.Unknown<double>(p.Span.End.Reason!.Value), x => x);
            Unk(row, DirOf(p.Index, Kit.Home), d => d.ToString());
            Unk(row, DirOf(p.Index, Kit.Away), d => d.ToString());
            return row;
        })];
    }

    private List<List<object?>> ExpectedTracks(bool includeDeleted)
    {
        var rows = new List<List<object?>>();
        foreach (var video in Store.ListVideos())
        {
            foreach (var t in Store.ListTracks(video.Id, includeDeleted).OrderBy(t => t.CvRunId is null ? 0 : 1).ThenBy(t => t.CvRunId?.ToString("D"), StringComparer.Ordinal).ThenBy(t => t.CvTrackId).ThenBy(t => Id(t.Id), StringComparer.Ordinal))
            {
                var points = Store.ListTrackPoints(t.Id);
                var row = new List<object?> { Id(t.Id), t.VideoId.Hex, t.CvRunId is { } r ? Id(r) : null, t.CvTrackId, t.IsPinned, t.NeedsReview, t.IsDeleted };
                Unk(row, t.Role, x => x.ToString());
                Unk(row, t.TeamId, Id);
                Unk(row, t.TeamId, x => x == Kit.Home ? "home" : x == Kit.Away ? "away" : "other");
                Unk(row, t.TeamConfidence, x => x);
                row.Add(t.KitColourLab.TryGetValue(out var lab) ? lab.L : null);
                row.Add(t.KitColourLab.TryGetValue(out lab) ? lab.A : null);
                row.Add(t.KitColourLab.TryGetValue(out lab) ? lab.B : null);
                row.Add(t.KitColourLab.Reason?.ToString());
                Unk(row, t.PlayerId, Id);
                row.Add(t.IdentitySource.ToString());
                row.Add(t.Source.ToString());
                Unk(row, t.Confidence, x => x);
                Unk(row, t.CvTeamLabel, x => ProjectStore.CvLabelToDb(x));
                row.Add((long)points.Count);
                row.Add(points.Count == 0 ? null : points.Min(p => p.Frame));
                row.Add(points.Count == 0 ? null : points.Max(p => p.Frame));
                rows.Add(row);
            }
        }

        return rows;
    }

    private List<List<object?>> ExpectedTrackPoints(bool includeDeleted)
    {
        var rows = new List<List<object?>>();
        foreach (var video in Store.ListVideos())
        {
            foreach (var t in Store.ListTracks(video.Id, includeDeleted).OrderBy(t => t.CvRunId is null ? 0 : 1).ThenBy(t => t.CvRunId?.ToString("D"), StringComparer.Ordinal).ThenBy(t => t.CvTrackId).ThenBy(t => Id(t.Id), StringComparer.Ordinal))
            {
                foreach (var p in Store.ListTrackPoints(t.Id).OrderBy(p => p.Frame))
                {
                    var row = new List<object?> { Id(p.TrackId), p.Frame };
                    Unk(row, Seconds(p.Frame, video), x => x);
                    row.AddRange([p.BBox.X1, p.BBox.Y1, p.BBox.X2, p.BBox.Y2, p.Foot.X, p.Foot.Y]);
                    Point(row, p.Pitch);
                    Unk(row, p.InPitch, x => x);
                    row.Add(p.Source.ToString());
                    Unk(row, p.Confidence, x => x);
                    rows.Add(row);
                }
            }
        }

        return rows;
    }

    private List<List<object?>> ExpectedBall() => [.. Store.ListVideos().SelectMany(v => Store.ListBallPoints(v.Id).OrderBy(b => b.Frame).Select(b =>
    {
        var row = new List<object?> { b.VideoId.Hex, b.Frame };
        Unk(row, Seconds(b.Frame, v), x => x);
        Unk(row, b.State, x => x.ToString());
        row.Add(b.Image.TryGetValue(out var i) ? i.X : null);
        row.Add(b.Image.TryGetValue(out i) ? i.Y : null);
        row.Add(b.Image.Reason?.ToString());
        Point(row, b.Pitch);
        row.Add(b.Source.ToString());
        Unk(row, b.Confidence, x => x);
        row.Add(Store.ListCvRuns(v.Id).Count == 0 ? null : Id(Store.ListCvRuns(v.Id)[0].Id));
        return row;
    }))];

    private List<List<object?>> ExpectedCalibrations() => [.. Store.ListVideos().SelectMany(v => Store.ListCalibrations(v.Id).Select(c =>
    {
        var row = new List<object?> { Id(c.Id), c.VideoId.Hex, "homography", c.ValidSpan.Start, c.ValidSpan.End, c.IsValid };
        Unk(row, c.G1Side, x => x.ToString());
        var usable = c.IsValid && c.Homography.Count == 9 && c.Homography.Any(h => h != 0);
        for (var i = 0; i < 9; i++) row.Add(usable ? c.Homography[i] : null);
        row.Add(usable ? null : "NoCalibration");
        Unk(row, c.ReprojectionErrorPx, x => x);
        Unk(row, c.CheckErrorM, x => x);
        row.Add((long)c.Pairs.Count);
        row.Add((long)c.Pairs.Count(p => p.IsCheck));
        Unk(row, c.ConfirmedBy, x => x);
        var cylinder = c.ModelKind == CalibrationModelKind.Cylinder;
        row[2] = cylinder ? "cylinder" : "homography";
        row.Add(cylinder ? System.Text.Json.JsonSerializer.Serialize(c.ModelParams) : "[]");
        row.Add(cylinder ? "straightened_image_to_pitch" : "image_to_pitch");
        return row;
    }))];

    private List<List<object?>> ExpectedPairs() => [.. Store.ListVideos().SelectMany(v => Store.ListCalibrations(v.Id).SelectMany(c => c.Pairs.Select((p, i) =>
        new List<object?> { Id(c.Id), (long)i, p.Image.X, p.Image.Y, p.Pitch.X, p.Pitch.Y, p.IsCheck })))];

    private static string Sha256Of(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    /// <summary>The manifest as the export writes it: the path of the video is gone (everything else of the fixture has no path).</summary>
    private static string SanitisedManifest(string stored)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(stored)!.AsObject();
        node["video"]!.AsObject()["path"] = null;
        return node.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private List<List<object?>> ExpectedCvRuns() => [.. Store.ListVideos().SelectMany(v => Store.ListCvRuns(v.Id).Select(r =>
    {
        var row = new List<object?> { Id(r.Id), r.VideoId.Hex, r.ContractVersion, r.Status.ToString(), Iso(r.ImportedAt), Actor, r.FramesDone.Start, r.FramesDone.End };
        Unk(row, r.TeamA, Id);
        Unk(row, r.TeamB, Id);
        row.AddRange(["yolox-m", new string('a', 64), new string('b', 64), "Apache-2.0", null, "dml", "DmlExecutionProvider;CPUExecutionProvider", null, "2026-12-02T00:00:00Z", null, "{\"detector\":\"synthetic\"}", null, Sha256Of(r.ManifestJson), SanitisedManifest(r.ManifestJson)]);
        return row;
    }))];

    private static readonly System.Text.Json.JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The events table, built from the store's own events and buttons with the rules of the contract (never from the export code).</summary>
    private List<List<object?>> ExpectedEvents()
    {
        var match = Store.GetMatch(Kit.MatchId)!;
        var periods = Store.ListPeriods(Kit.MatchId);
        var dirs = Store.ListAttackingDirections(Kit.MatchId);

        (Known<int> Half, Period? Period) HalfOf(Event e)
        {
            var mine = periods.Where(p => p.VideoId == e.VideoId).ToList();
            var frame = e.Span.Start;
            var definite = mine.Where(p => p.Span.Start.TryGetValue(out var s) && p.Span.End.TryGetValue(out var en) && frame >= s && frame <= en).ToList();
            var possible = mine.Where(p => !(p.Span.Start.IsKnown && p.Span.End.IsKnown)
                && (!p.Span.Start.TryGetValue(out var s) || frame >= s) && (!p.Span.End.TryGetValue(out var en) || frame <= en)).ToList();
            if (definite.Count == 1 && possible.Count == 0) return (Known.Of(definite[0].Index), definite[0]);
            return (Known.Unknown<int>(mine.Count == 0 || definite.Count + possible.Count == 0 ? UnknownReason.NotApplicable : UnknownReason.Ambiguous), null);
        }

        return [.. Store.ListEvents(Kit.MatchId)
            .OrderBy(e => e.VideoId.Hex, StringComparer.Ordinal).ThenBy(e => e.Span.Start).ThenBy(e => e.Span.End).ThenBy(e => Id(e.Id), StringComparer.Ordinal)
            .Select(e =>
            {
                var video = Store.GetVideo(e.VideoId)!;
                var button = Store.GetButton(e.TemplateId, e.TemplateVersion, e.Code);
                var spadl = button?.SpadlType ?? Known.Unknown<string>(UnknownReason.MissingData);
                var (half, period) = HalfOf(e);
                var row = new List<object?> { Id(e.Id), Id(e.CommandId), Id(e.MatchId), e.VideoId.Hex, Id(e.TemplateId), (long)e.TemplateVersion, e.Code };
                if (button is null) row.AddRange([null, null, "MissingData"]);
                else row.AddRange([button.LabelTh, button.LabelEn, null]);
                Unk(row, spadl, s => s);
                Unk(row, ExportKit.Derivations.SpadlCategory(spadl, e.Code), s => s);
                row.Add(e.Span.Start);
                row.Add(e.Span.End);
                Unk(row, Seconds(e.Span.Start, video), x => x);
                Unk(row, Seconds(e.Span.End, video), x => x);
                Unk(row, half, h => (long)h);
                if (period is not null)
                {
                    var inHalf = e.Span.Start - period.Span.Start.Value;
                    Unk(row, Known.Of(inHalf), x => x);
                    Unk(row, Seconds(inHalf, video), x => x);
                }
                else
                {
                    Unk(row, Known.Unknown<long>(half.Reason!.Value), x => x);
                    Unk(row, Known.Unknown<double>(half.Reason!.Value), x => x);
                }

                Unk(row, e.TeamId, Id);
                Unk(row, e.TeamId.TryGetValue(out var team) ? Known.Of(team == match.HomeTeamId ? "home" : team == match.AwayTeamId ? "away" : "other") : Known.Unknown<string>(e.TeamId.Reason!.Value), s => s);
                Unk(row, e.PlayerId, Id);
                Unk(row, e.Outcome, s => s);
                row.Add(System.Text.Json.JsonSerializer.Serialize(new SortedDictionary<string, string>(e.Descriptors.ToDictionary(k => k.Key, k => k.Value), StringComparer.Ordinal), Relaxed));
                Unk(row, e.TimeQuality, q => q.ToString());
                Point(row, e.Location);
                Point(row, e.EndLocation);
                Known<PlayDirection> direction = half.TryGetValue(out var h) && e.TeamId.TryGetValue(out var t)
                    ? dirs.FirstOrDefault(d => d.PeriodIndex == h && d.TeamId == t)?.Direction ?? Known.Unknown<PlayDirection>(UnknownReason.NotTagged)
                    : Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
                Unk(row, direction, d => d.ToString());
                Point(row, ExportKit.Derivations.AttackNormalize(e.Location, direction, match.PitchLength, match.PitchWidth));
                Point(row, ExportKit.Derivations.AttackNormalize(e.EndLocation, direction, match.PitchLength, match.PitchWidth));
                Unk(row, e.LocationSource, s => s.ToString());
                Unk(row, e.LocationTrackId, Id);
                Unk(row, e.LocationFrame, x => x);
                Unk(row, e.LocationConfidence, x => x);
                row.Add(e.Source.ToString());
                Unk(row, e.Confidence, x => x);
                row.Add(e.CreatedBy);
                row.Add(Iso(e.CreatedAt));
                return row;
            })];
    }

    // ------------------------------------------------------------------ acceptance 2: every file has rows and the values equal the database

    [Fact]
    public void Match_teams_players_videos_and_halves_equal_the_database()
    {
        AssertRows(ExportSchema.Match, ExpectedMatch(), fixture.Csv("match"));
        AssertRows(ExportSchema.Teams, ExpectedTeams(), fixture.Csv("teams"));
        AssertRows(ExportSchema.Players, ExpectedPlayers(), fixture.Csv("players"));
        var boundAt = new Dictionary<string, string>(StringComparer.Ordinal);
        var videos = fixture.Csv("videos");
        for (var i = 0; i < videos.Rows.Count; i++) boundAt[(string)videos.Cell(i, "video_id")!] = (string)videos.Cell(i, "bound_at")!;
        Assert.All(boundAt.Values, v => Assert.True(DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)));
        AssertRows(ExportSchema.Videos, ExpectedVideos(boundAt), videos);
        AssertRows(ExportSchema.Halves, ExpectedHalves(), fixture.Csv("halves"));
        Assert.Equal(2, fixture.Csv("teams").Rows.Count);
        Assert.Equal(3, fixture.Csv("players").Rows.Count);
        Assert.Equal(3, fixture.Csv("halves").Rows.Count);
    }

    [Fact]
    public void Tracks_track_points_ball_calibrations_and_cv_runs_equal_the_database()
    {
        AssertRows(ExportSchema.Tracks, ExpectedTracks(includeDeleted: false), fixture.Csv("tracks"));
        AssertRows(ExportSchema.TrackPoints, ExpectedTrackPoints(includeDeleted: false), fixture.Csv("track_points"));
        AssertRows(ExportSchema.BallPoints, ExpectedBall(), fixture.Csv("ball_points"));
        AssertRows(ExportSchema.Calibrations, ExpectedCalibrations(), fixture.Csv("calibrations"));
        AssertRows(ExportSchema.CalibrationPairs, ExpectedPairs(), fixture.Csv("calibration_pairs"));
        Assert.Equal(3, fixture.Csv("tracks").Rows.Count); // the deleted track is left out
        Assert.Equal(200 + 300 + 20, fixture.Csv("track_points").Rows.Count);
        Assert.Equal(4, fixture.Csv("ball_points").Rows.Count);
        Assert.Equal(2, fixture.Csv("calibrations").Rows.Count);
        Assert.Equal(6, fixture.Csv("calibration_pairs").Rows.Count);
        Assert.Single(fixture.Csv("cv_runs").Rows);
    }

    [Fact]
    public void The_cv_run_row_carries_the_models_the_runtime_and_the_whole_manifest()
    {
        var cv = fixture.Csv("cv_runs");
        var run = Store.ListCvRuns(Kit.VideoId).Single();
        Assert.Equal(Id(run.Id), cv.Cell(0, "cv_run_id"));
        Assert.Equal("yolox-m", cv.Cell(0, "model_names"));
        Assert.Equal(new string('a', 64), cv.Cell(0, "model_onnx_sha256s"));
        Assert.Equal(new string('b', 64), cv.Cell(0, "model_source_sha256s"));
        Assert.Equal("Apache-2.0", cv.Cell(0, "model_weights_licenses"));
        Assert.Null(cv.Cell(0, "models_unknown_reason"));
        Assert.Equal("dml", cv.Cell(0, "device"));
        Assert.Equal("DmlExecutionProvider;CPUExecutionProvider", cv.Cell(0, "providers"));
        Assert.Equal("2026-12-02T00:00:00Z", cv.Cell(0, "cv_created_at"));
        Assert.Equal("{\"detector\":\"synthetic\"}", cv.Cell(0, "config_effective_json"));
        Assert.Equal(Sha256Of(run.ManifestJson), cv.Cell(0, "manifest_sha256"));
        Assert.Equal(SanitisedManifest(run.ManifestJson), cv.Cell(0, "manifest_json"));
        AssertRows(ExportSchema.CvRuns, ExpectedCvRuns(), cv); // including team_a_id / team_b_id
        Assert.Equal(Actor, cv.Cell(0, "imported_by"));
    }

    [Fact]
    public async Task A_cv_run_without_models_has_unknown_models_with_a_reason_not_an_empty_list()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var run = new CvRunBuilder { Tracks = [.. CvRunBuilder.Walk(1, 0, 9, 1, 1)], Teams = [new TeamRow(1, "player", "a")] };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Actor);
        store.ExportData(ExportKit.Request(temp.File("out")));
        var cv = CsvReader.Read(temp.File("out/cv_runs.csv"), ExportSchema.CvRuns);
        Assert.Null(cv.Cell(0, "model_names"));
        Assert.Equal("MissingData", cv.Cell(0, "models_unknown_reason"));
        Assert.Null(cv.Cell(0, "device"));
        Assert.Equal("MissingData", cv.Cell(0, "runtime_unknown_reason"));
    }

    [Fact]
    public void Every_column_of_every_event_equals_what_the_store_holds()
    {
        var expected = ExpectedEvents();
        Assert.Equal(10, expected.Count); // the nine events of the fixture and the one whose button is not in the template (deleted event left out)
        AssertRows(ExportSchema.Events, expected, fixture.Csv("events"));
        Assert.Contains(expected, row => Equals(row[9], "MissingData")); // the label=MissingData path is really in the comparison
    }

    [Fact]
    public void Events_are_in_the_documented_order_without_the_deleted_event()
    {
        var events = fixture.Csv("events");
        var ids = Enumerable.Range(0, events.Rows.Count).Select(i => (string)events.Cell(i, "event_id")!).ToList();
        Guid[] expected = [ExportProject.ByOtherTeam, ExportProject.Tricky, ExportProject.Ghost, ExportProject.ShotA, ExportProject.Possession, ExportProject.PassAway, ExportProject.CornerHome, ExportProject.ShotB, ExportProject.Inferred, ExportProject.OnVideoB];
        Assert.Equal(expected.Select(Id), ids);
        Assert.DoesNotContain(Id(ExportProject.Deleted), ids);
    }

    private object? E(Guid id, string column)
    {
        var events = fixture.Csv("events");
        for (var i = 0; i < events.Rows.Count; i++)
        {
            if ((string)events.Cell(i, "event_id")! == Id(id)) return events.Cell(i, column);
        }

        throw new InvalidOperationException("no such event row");
    }

    [Fact]
    public void A_shot_in_the_first_half_has_its_clock_half_and_unturned_attack_position()
    {
        var shot = ExportProject.ShotA;
        Assert.Equal("SHOT", E(shot, "code"));
        Assert.Equal("ยิง", E(shot, "label_th"));
        Assert.Equal("Shot", E(shot, "label_en"));
        Assert.Equal("shot", E(shot, "spadl_type"));
        Assert.Equal("Shot", E(shot, "spadl_category"));
        Assert.Equal(100L, E(shot, "start_frame"));
        Assert.Equal(4.0, E(shot, "start_time_s"));
        Assert.Equal(1L, E(shot, "half_index"));
        Assert.Equal(100L, E(shot, "frame_in_half"));
        Assert.Equal(4.0, E(shot, "time_in_half_s"));
        Assert.Equal("home", E(shot, "team_side"));
        Assert.Equal(Id(ExportProject.PlayerAlice), E(shot, "player_id"));
        Assert.Equal("goal", E(shot, "outcome"));
        Assert.Equal("{\"foot\":\"left\"}", E(shot, "descriptors_json"));
        Assert.Equal(90.0, E(shot, "location_x_m"));
        Assert.Equal(30.0, E(shot, "location_y_m"));
        Assert.Equal("TowardG2", E(shot, "attack_direction"));
        Assert.Equal(90.0, E(shot, "location_attack_x_m"));
        Assert.Equal(30.0, E(shot, "location_attack_y_m"));
        Assert.Equal("Human", E(shot, "location_source"));
    }

    [Fact]
    public void A_shot_in_the_second_half_is_turned_with_the_pitch_size()
    {
        var shot = ExportProject.ShotB;
        Assert.Equal(2L, E(shot, "half_index"));
        Assert.Equal(100L, E(shot, "frame_in_half")); // 600 - 500: the half starts at frame 500
        Assert.Equal("TowardG1", E(shot, "attack_direction"));
        Assert.Equal(10.0, E(shot, "location_x_m"));
        Assert.Equal(20.0, E(shot, "location_y_m"));
        Assert.Equal(95.0, E(shot, "location_attack_x_m")); // L - X = 105 - 10
        Assert.Equal(48.0, E(shot, "location_attack_y_m")); // W - Y = 68 - 20
        Assert.Equal("FrameVerified", E(shot, "time_quality"));
    }

    [Fact]
    public void A_pass_of_the_away_team_has_an_end_position_turned_too()
    {
        var pass = ExportProject.PassAway;
        Assert.Equal("away", E(pass, "team_side"));
        Assert.Equal("TowardG1", E(pass, "attack_direction"));
        Assert.Equal("Pass", E(pass, "spadl_category"));
        Assert.Equal("Pass", E(pass, "label_en"));
        Assert.Equal("ส่งบอล", E(pass, "label_th"));
        Assert.Equal(85.0, E(pass, "location_attack_x_m"));
        Assert.Equal(38.0, E(pass, "location_attack_y_m"));
        Assert.Equal(40.0, E(pass, "end_location_x_m"));
        Assert.Equal(65.0, E(pass, "end_location_attack_x_m"));
        Assert.Equal(33.0, E(pass, "end_location_attack_y_m"));
    }

    [Fact]
    public void Every_kind_of_unknown_in_an_event_is_empty_with_its_own_reason()
    {
        var corner = ExportProject.CornerHome;
        Assert.Null(E(corner, "spadl_type"));
        Assert.Equal("Ambiguous", E(corner, "spadl_type_unknown_reason"));
        Assert.Equal("SetPiece", E(corner, "spadl_category")); // the unspecified corner is still a set piece, like the Analyze page counts it
        Assert.Null(E(corner, "outcome"));
        Assert.Equal("NotTagged", E(corner, "outcome_unknown_reason"));
        Assert.Null(E(corner, "location_x_m"));
        Assert.Null(E(corner, "location_y_m"));
        Assert.Equal("NotTagged", E(corner, "location_unknown_reason"));
        Assert.Null(E(corner, "location_attack_x_m"));
        Assert.Equal("NotTagged", E(corner, "location_attack_unknown_reason"));
        Assert.Equal("NotApplicable", E(corner, "end_location_unknown_reason"));

        var possession = ExportProject.Possession;
        Assert.Equal(140L, E(possession, "end_frame"));
        Assert.Equal(5.6, E(possession, "end_time_s"));
        Assert.Equal("NotApplicable", E(possession, "spadl_type_unknown_reason"));
        Assert.Equal("NotApplicable", E(possession, "spadl_category_unknown_reason"));
        Assert.Null(E(possession, "team_id"));
        Assert.Equal("NotTagged", E(possession, "team_id_unknown_reason"));
        Assert.Equal("NotTagged", E(possession, "team_side_unknown_reason"));
        Assert.Equal("NotTagged", E(possession, "attack_direction_unknown_reason"));

        var inferred = ExportProject.Inferred;
        Assert.Null(E(inferred, "half_index"));
        Assert.Equal("NotApplicable", E(inferred, "half_index_unknown_reason"));
        Assert.Equal("NotApplicable", E(inferred, "frame_in_half_unknown_reason"));
        Assert.Equal("NotApplicable", E(inferred, "time_in_half_s_unknown_reason"));
        Assert.Equal("Inferred", E(inferred, "location_source"));
        Assert.Equal(968L, E(inferred, "location_frame"));
        Assert.Equal(0.8, E(inferred, "location_confidence"));
        Assert.Equal("Cv", E(inferred, "source"));
        Assert.Equal(0.6, E(inferred, "confidence"));
        Assert.Equal(52.5, E(inferred, "location_x_m"));
        Assert.Null(E(inferred, "location_attack_x_m")); // the position is known but the direction is not, so the turned position is UNKNOWN, never the raw one
        Assert.Equal("NotTagged", E(inferred, "location_attack_unknown_reason"));

        var onB = ExportProject.OnVideoB;
        Assert.Null(E(onB, "half_index"));
        Assert.Equal("Ambiguous", E(onB, "half_index_unknown_reason")); // a half of this video has an unknown edge that could hold the frame
        Assert.Null(E(onB, "start_time_s"));
        Assert.Equal("NotApplicable", E(onB, "start_time_s_unknown_reason")); // the video is not constant frame rate

        Assert.Equal("other", E(ExportProject.ByOtherTeam, "team_side"));
        Assert.Equal("NotTagged", E(ExportProject.ByOtherTeam, "attack_direction_unknown_reason"));
    }

    [Fact]
    public void Text_with_commas_quotes_and_line_breaks_comes_back_unchanged_and_descriptors_are_sorted()
    {
        Assert.Equal("a,b \"q\"\r\nline ไทย", E(ExportProject.Tricky, "outcome"));
        Assert.Equal("{\"foot\":\"ซ้าย\",\"note\":\"x & y \\u0001 ok\",\"zone\":\"<left>\"}", E(ExportProject.Tricky, "descriptors_json"));
        var players = fixture.Csv("players");
        Assert.Contains("สมชาย, \"บ๊อบ\"", Enumerable.Range(0, players.Rows.Count).Select(i => (string)players.Cell(i, "display_name")!));
    }

    // ------------------------------------------------------------------ acceptance 3: UNKNOWN is empty plus the right reason, in CSV and in Parquet

    [Fact]
    public void Unknown_values_are_empty_with_a_reason_and_never_zero_or_minus_one()
    {
        var players = fixture.Csv("players");
        var bob = Enumerable.Range(0, players.Rows.Count).Single(i => (string)players.Cell(i, "player_id")! == Id(ExportProject.PlayerBob));
        Assert.Null(players.Cell(bob, "shirt_number"));
        Assert.Equal("NotTagged", players.Cell(bob, "shirt_number_unknown_reason"));
        Assert.Null(players.Cell(bob, "position"));
        Assert.Equal("NotTagged", players.Cell(bob, "position_unknown_reason"));

        var teams = fixture.Csv("teams");
        Assert.Null(teams.Cell(0, "kit_secondary_hex"));
        Assert.Equal("NotTagged", teams.Cell(0, "kit_secondary_hex_unknown_reason"));

        var points = fixture.Csv("track_points");
        var noPitch = Enumerable.Range(0, points.Rows.Count).Count(i => points.Cell(i, "pitch_x_m") is null);
        Assert.True(noPitch > 0);
        for (var i = 0; i < points.Rows.Count; i++)
        {
            if (points.Cell(i, "pitch_x_m") is null)
            {
                Assert.Null(points.Cell(i, "pitch_y_m"));
                Assert.NotNull(points.Cell(i, "pitch_unknown_reason"));
            }
            else
            {
                Assert.Null(points.Cell(i, "pitch_unknown_reason"));
            }
        }

        var ball = fixture.Csv("ball_points");
        var unknownState = Enumerable.Range(0, ball.Rows.Count).Single(i => ball.Cell(i, "state") is null);
        Assert.NotNull(ball.Cell(unknownState, "state_unknown_reason"));
        Assert.Null(ball.Cell(unknownState, "image_x_px")); // not 0, not -1
        Assert.Null(ball.Cell(unknownState, "image_y_px"));
        Assert.NotNull(ball.Cell(unknownState, "image_unknown_reason"));
        var notVisible = Enumerable.Range(0, ball.Rows.Count).Single(i => (string?)ball.Cell(i, "state") == "NotVisible");
        Assert.Null(ball.Cell(notVisible, "image_x_px"));

        var cal = fixture.Csv("calibrations");
        var invalid = Enumerable.Range(0, cal.Rows.Count).Single(i => (bool)cal.Cell(i, "is_valid")! == false);
        Assert.Null(cal.Cell(invalid, "h00"));
        Assert.Null(cal.Cell(invalid, "h22"));
        Assert.Equal("NoCalibration", cal.Cell(invalid, "homography_unknown_reason"));
        Assert.Equal("NotApplicable", cal.Cell(invalid, "reprojection_error_px_unknown_reason"));
        Assert.Equal("NotObserved", cal.Cell(invalid, "check_error_m_unknown_reason"));
        Assert.Equal("NotTagged", cal.Cell(invalid, "g1_side_unknown_reason"));
        Assert.Equal("homography", cal.Cell(invalid, "model"));
        var valid = 1 - invalid;
        Assert.Equal(1.0, cal.Cell(valid, "h22"));
        Assert.Null(cal.Cell(valid, "homography_unknown_reason"));
        Assert.Equal(5L, cal.Cell(valid, "pair_count"));
        Assert.Equal(1L, cal.Cell(valid, "check_pair_count"));
    }

    [Fact]
    public void In_every_file_a_value_is_empty_exactly_when_its_reason_is_filled_and_reasons_are_real_names()
    {
        var names = Enum.GetNames<UnknownReason>().ToHashSet(StringComparer.Ordinal);
        foreach (var spec in ExportSchema.All)
        {
            var table = fixture.Csv(spec.Name);
            Assert.NotEmpty(table.Rows);
            for (var r = 0; r < table.Rows.Count; r++)
            {
                for (var c = 0; c < spec.Columns.Count; c++)
                {
                    var col = spec.Columns[c];
                    var cell = table.Rows[r][c];
                    switch (col.Nullability)
                    {
                        case ColNullability.Never:
                            Assert.True(cell is not null || col.Type == ColType.String, $"{spec.Name}.{col.Name} row {r} is empty but never is");
                            break;
                        case ColNullability.Unknown:
                            var reason = table.Rows[r][Array.IndexOf(table.Columns, col.ReasonColumn)];
                            Assert.True((cell is null) == (reason is not null), $"{spec.Name}.{col.Name} row {r}: value {cell ?? "(empty)"} with reason {reason ?? "(empty)"}");
                            break;
                        case ColNullability.Reason:
                            Assert.True(cell is null || names.Contains((string)cell), $"{spec.Name}.{col.Name} row {r} holds '{cell}', which is not an UnknownReason");
                            break;
                    }
                }
            }
        }
    }

    [Fact]
    public async Task An_unknown_pitch_size_makes_the_turned_position_unknown_but_leaves_an_unturned_one_alone()
    {
        using var small = await ExportProject.CreateAsync(pitchLengthKnown: false);
        small.Export("o");
        var events = CsvReader.Read(small.Folder("o/events.csv"), ExportSchema.Events);
        int Row(Guid id) => Enumerable.Range(0, events.Rows.Count).Single(i => (string)events.Cell(i, "event_id")! == Id(id));
        var second = Row(ExportProject.ShotB); // TowardG1 needs L and W; L is unknown
        Assert.Null(events.Cell(second, "location_attack_x_m"));
        Assert.Equal("NotTagged", events.Cell(second, "location_attack_unknown_reason")); // the reason of the unknown length
        Assert.Equal(10.0, events.Cell(second, "location_x_m"));
        var first = Row(ExportProject.ShotA); // TowardG2 needs nothing
        Assert.Equal(90.0, events.Cell(first, "location_attack_x_m"));
        var match = CsvReader.Read(small.Folder("o/match.csv"), ExportSchema.Match);
        Assert.Null(match.Cell(0, "pitch_length_m"));
        Assert.Equal("NotTagged", match.Cell(0, "pitch_length_m_unknown_reason"));
        Assert.Equal(68.0, match.Cell(0, "pitch_width_m"));
    }

    // ------------------------------------------------------------------ acceptance 4: CSV and Parquet are the same

    [Fact]
    public async Task Csv_and_parquet_hold_the_same_rows_columns_and_types()
    {
        foreach (var spec in ExportSchema.All)
        {
            var csv = fixture.Csv(spec.Name);
            var parquet = await fixture.ParquetAsync(spec.Name);
            Assert.Equal(csv.Columns, parquet.Columns);
            Assert.Equal(csv.Rows.Count, parquet.Rows.Count);
            for (var r = 0; r < csv.Rows.Count; r++)
            {
                for (var c = 0; c < csv.Columns.Length; c++)
                {
                    var a = csv.Rows[r][c];
                    var b = parquet.Rows[r][c];
                    var col = spec.Columns[c];
                    if (col.Type == ColType.String && col.Nullability == ColNullability.Never)
                    {
                        // An empty required string: CSV reads it as "" and Parquet as "".
                        Assert.Equal((string?)a ?? string.Empty, (string?)b ?? string.Empty);
                        continue;
                    }

                    Assert.True(Equals(a, b), $"{spec.Name} row {r} column {col.Name}: CSV '{a ?? "(empty)"}' ({a?.GetType().Name}) but Parquet '{b ?? "(null)"}' ({b?.GetType().Name})");
                }
            }
        }
    }

    [Fact]
    public async Task Csv_cells_of_a_nullable_string_that_is_empty_text_are_not_confused_with_null()
    {
        // A nullable string column never holds "" as a value (an empty string would read back as null in CSV); the export writes null for UNKNOWN only.
        foreach (var spec in ExportSchema.All)
        {
            var parquet = await fixture.ParquetAsync(spec.Name);
            for (var c = 0; c < spec.Columns.Count; c++)
            {
                if (spec.Columns[c].Type != ColType.String || spec.Columns[c].Nullability == ColNullability.Never) continue;
                Assert.DoesNotContain(parquet.Rows, row => row[c] is string s && s.Length == 0);
            }
        }
    }

    [Fact]
    public async Task Parquet_columns_have_the_types_of_the_dictionary_and_empty_means_null()
    {
        foreach (var spec in ExportSchema.All)
        {
            var parquet = await fixture.ParquetAsync(spec.Name);
            for (var c = 0; c < spec.Columns.Count; c++)
            {
                var expected = spec.Columns[c].Type switch { ColType.Int64 => typeof(long), ColType.Float64 => typeof(double), ColType.Bool => typeof(bool), _ => typeof(string) };
                var field = parquet.Fields![c];
                Assert.Equal(spec.Columns[c].Nullability != ColNullability.Never, field.IsNullable);
                Assert.Equal(expected, field.ClrType == typeof(ReadOnlyMemory<char>) ? typeof(string) : field.ClrType);
                Assert.All(parquet.Rows, row => Assert.True(row[c] is null || row[c]!.GetType() == expected, $"{spec.Name}.{spec.Columns[c].Name} has a {row[c]?.GetType().Name}"));
            }
        }
    }

    // ------------------------------------------------------------------ acceptance 5: the dictionary is complete in Thai and English

    [Fact]
    public async Task The_dictionary_has_exactly_one_row_per_column_of_every_file_with_thai_and_english_text()
    {
        var dictionary = CsvReader.Read(Path.Combine(fixture.Folder, "data_dictionary.csv"), ExportSchema.DictionaryTable);
        var thai = new System.Text.RegularExpressions.Regex("[฀-๿]");
        var seen = new List<(string, string)>();
        for (var i = 0; i < dictionary.Rows.Count; i++) seen.Add(((string)dictionary.Cell(i, "file")!, (string)dictionary.Cell(i, "column")!));

        var expected = ExportSchema.AllWithDictionary.SelectMany(t => t.Columns.Select(c => (t.Name, c.Name))).ToList();
        Assert.Equal(expected, seen); // no missing, no extra, same order
        Assert.Equal(seen.Count, seen.Distinct().Count());

        for (var i = 0; i < dictionary.Rows.Count; i++)
        {
            var th = (string)dictionary.Cell(i, "description_th")!;
            var en = (string)dictionary.Cell(i, "description_en")!;
            Assert.True(th.Length > 0 && thai.IsMatch(th), $"{seen[i]} has no Thai text");
            Assert.True(en.Length > 0 && !thai.IsMatch(en), $"{seen[i]} has no English-only text");
        }

        // The columns of the real files are the columns of the dictionary, in the same order, in both formats.
        foreach (var spec in ExportSchema.AllWithDictionary)
        {
            var fromDictionary = Enumerable.Range(0, dictionary.Rows.Count).Where(i => (string)dictionary.Cell(i, "file")! == spec.Name).Select(i => (string)dictionary.Cell(i, "column")!).ToList();
            var position = Enumerable.Range(0, dictionary.Rows.Count).Where(i => (string)dictionary.Cell(i, "file")! == spec.Name).Select(i => (long)dictionary.Cell(i, "position")!).ToList();
            Assert.Equal(Enumerable.Range(1, fromDictionary.Count).Select(x => (long)x), position);
            Assert.Equal(spec.Columns.Select(c => c.Name), fromDictionary);
            Assert.Equal(fromDictionary, spec.Name == "data_dictionary" ? dictionary.Columns : fixture.Csv(spec.Name).Columns);
            if (spec.Name == "data_dictionary") continue;
            Assert.Equal(fromDictionary, (await fixture.ParquetAsync(spec.Name)).Columns);
        }

        var markdown = File.ReadAllText(Path.Combine(fixture.Folder, "data_dictionary.md"));
        Assert.Equal(DataDictionary.Markdown(), markdown);
        foreach (var spec in ExportSchema.AllWithDictionary) Assert.Contains("## " + spec.Name + "\n", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_unknown_column_names_a_reason_column_of_the_same_table_and_the_dictionary_says_so()
    {
        var dictionary = CsvReader.Read(Path.Combine(fixture.Folder, "data_dictionary.csv"), ExportSchema.DictionaryTable);
        foreach (var spec in ExportSchema.All)
        {
            var names = spec.Columns.Select(c => c.Name).ToList();
            foreach (var column in spec.Columns.Where(c => c.Nullability == ColNullability.Unknown))
            {
                Assert.Contains(column.ReasonColumn, names);
                Assert.Equal(ColNullability.Reason, spec.Columns.Single(c => c.Name == column.ReasonColumn).Nullability);
            }
        }

        var reasonRows = Enumerable.Range(0, dictionary.Rows.Count).Where(i => (string)dictionary.Cell(i, "nullability")! == "reason").ToList();
        Assert.NotEmpty(reasonRows);
        Assert.All(reasonRows, i => Assert.EndsWith("_unknown_reason", (string)dictionary.Cell(i, "column")!, StringComparison.Ordinal));
    }

    [Fact]
    public void Deleted_tracks_are_left_out_by_default_and_marked_when_asked_for()
    {
        Assert.Equal(3, fixture.Csv("tracks").Rows.Count);
        Assert.All(Enumerable.Range(0, 3), i => Assert.Equal(false, fixture.Csv("tracks").Cell(i, "is_deleted")));
        fixture.Project.Export("with_deleted", deletedTracks: true);
        var tracks = CsvReader.Read(fixture.Project.Folder("with_deleted/tracks.csv"), ExportSchema.Tracks);
        Assert.Equal(4, tracks.Rows.Count);
        Assert.Equal(1, Enumerable.Range(0, 4).Count(i => (bool)tracks.Cell(i, "is_deleted")!));
        AssertRows(ExportSchema.Tracks, ExpectedTracks(includeDeleted: true), tracks);
        var points = CsvReader.Read(fixture.Project.Folder("with_deleted/track_points.csv"), ExportSchema.TrackPoints);
        AssertRows(ExportSchema.TrackPoints, ExpectedTrackPoints(includeDeleted: true), points);
        Assert.Equal(570, points.Rows.Count);
    }

    [Fact]
    public void Only_the_chosen_formats_are_written()
    {
        fixture.Project.Export("csv_only", parquet: false, sportscode: false);
        var files = Directory.GetFiles(fixture.Project.Folder("csv_only")).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(files, f => f!.EndsWith(".parquet", StringComparison.Ordinal));
        Assert.DoesNotContain("sportscode.xml", files);
        Assert.Contains("events.csv", files);
        Assert.Contains("data_dictionary.csv", files); // the dictionary and the manifest are always written
        Assert.Contains("manifest.json", files);

        fixture.Project.Export("parquet_only", csv: false, sportscode: false);
        var parquetFiles = Directory.GetFiles(fixture.Project.Folder("parquet_only")).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(parquetFiles, f => f!.StartsWith("events.csv", StringComparison.Ordinal));
        Assert.Contains("events.parquet", parquetFiles);
        Assert.Equal(TableNames.Length, parquetFiles.Count(f => f!.EndsWith(".parquet", StringComparison.Ordinal)));
    }
}
