using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Sptb.Storage.Export;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>A progress sink that runs the callback on the exporting thread at once (Progress&lt;T&gt; would post it later, which makes cancel tests racy).</summary>
internal sealed class SyncProgress(Action<ExportProgress> onReport) : IProgress<ExportProgress>
{
    public void Report(ExportProgress value) => onReport(value);
}

/// <summary>T23 acceptance 6 to 8: reproducible bytes, the manifest, Sportscode XML, cancel and the destination rules.</summary>
public sealed class ExportBehaviourTests(ExportFixture fixture) : IClassFixture<ExportFixture>
{
    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static string Id(Guid id) => id.ToString("D");

    private static Dictionary<string, string> Hashes(string folder, bool withManifest = false) =>
        Directory.GetFiles(folder).Where(f => withManifest || Path.GetFileName(f) != "manifest.json").ToDictionary(f => Path.GetFileName(f), Sha, StringComparer.Ordinal);

    private static string ManifestWithoutTime(string folder) =>
        string.Join("\n", File.ReadAllLines(Path.Combine(folder, "manifest.json")).Where(l => !l.Contains("\"created_at_utc\"", StringComparison.Ordinal)));

    // ------------------------------------------------------------------ acceptance 6: reproducible

    [Fact]
    public async Task Two_exports_of_the_same_data_have_the_same_bytes_in_every_file_except_the_manifest_time()
    {
        var baseline = Hashes(fixture.Folder);
        Assert.Equal(ExportSchema.All.Count * 2 + 3, baseline.Count); // 12 CSV + 12 Parquet + dictionary csv + dictionary md + sportscode.xml
        await Task.Delay(1100); // the clock of the second export is a different second
        fixture.Project.Export("again");
        Assert.Equal(baseline, Hashes(fixture.Project.Folder("again")));
        Assert.Equal(ManifestWithoutTime(fixture.Folder), ManifestWithoutTime(fixture.Project.Folder("again")));
        Assert.NotEqual(Sha(Path.Combine(fixture.Folder, "manifest.json")), Sha(fixture.Project.Folder("again/manifest.json")));
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    public void The_same_bytes_come_out_under_another_culture(string culture)
    {
        var baseline = Hashes(fixture.Folder);
        var saved = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
            fixture.Project.Export("culture_" + culture);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = saved;
        }

        Assert.Equal(baseline, Hashes(fixture.Project.Folder("culture_" + culture)));
        Assert.Equal(ManifestWithoutTime(fixture.Folder), ManifestWithoutTime(fixture.Project.Folder("culture_" + culture)));
    }

    [Fact]
    public void The_manifest_lists_every_file_with_the_real_size_rows_and_hash_and_nothing_else()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.Folder, "manifest.json")));
        var root = manifest.RootElement;
        Assert.Equal("sptb-export-v1", root.GetProperty("export_format").GetString());
        Assert.True(DateTimeOffset.TryParse(root.GetProperty("created_at_utc").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at));
        Assert.Equal(TimeSpan.Zero, at.Offset);
        Assert.Equal("test-1.0", root.GetProperty("app").GetProperty("version").GetString());
        Assert.Equal("0123456789abcdef", root.GetProperty("app").GetProperty("git_commit").GetString());
        Assert.Equal(Id(Kit.MatchId), root.GetProperty("match").GetProperty("match_id").GetString());
        Assert.Equal(fixture.Project.Store.GetProjectInfo().SchemaVersion, root.GetProperty("project").GetProperty("schema_version").GetInt32());
        Assert.Equal(1, root.GetProperty("left_out").GetProperty("deleted_events").GetInt32());
        Assert.Equal(1, root.GetProperty("left_out").GetProperty("deleted_tracks").GetInt32());
        Assert.Equal(1, root.GetProperty("left_out").GetProperty("sportscode_events_without_exact_time").GetInt32());

        var listed = root.GetProperty("files").EnumerateArray().ToList();
        var onDisk = Directory.GetFiles(fixture.Folder).Select(Path.GetFileName).Where(f => f != "manifest.json").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(onDisk, listed.Select(f => f.GetProperty("name").GetString()).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(fixture.Result.Files.Select(f => f.Name), listed.Select(f => f.GetProperty("name").GetString())); // the manifest keeps the order of the export
        foreach (var f in listed)
        {
            var path = Path.Combine(fixture.Folder, f.GetProperty("name").GetString()!);
            Assert.Equal(new FileInfo(path).Length, f.GetProperty("bytes").GetInt64());
            Assert.Equal(Sha(path), f.GetProperty("sha256").GetString());
            if (f.GetProperty("format").GetString() == "csv")
            {
                // rows = lines of the file minus the header, counted by the independent reader
                var table = f.GetProperty("table").GetString()!;
                var read = CsvReader.Read(path, ExportSchema.AllWithDictionary.Single(t => t.Name == table));
                Assert.Equal(read.Rows.Count, f.GetProperty("rows").GetInt64());
            }
        }

        Assert.Equal(fixture.Result.ManifestSha256, Sha(Path.Combine(fixture.Folder, "manifest.json")));
        var videos = root.GetProperty("videos").EnumerateArray().ToList();
        Assert.Equal(2, videos.Count);
        var projection = videos.Single(v => v.GetProperty("video_id").GetString() == Kit.VideoId.Hex).GetProperty("pitch_projection");
        Assert.Equal(new string('c', 64), projection.GetProperty("fingerprint").GetString());
        Assert.Equal(JsonValueKind.Null, videos.Single(v => v.GetProperty("video_id").GetString() == ExportProject.VideoB.Hex).GetProperty("pitch_projection").ValueKind);
        Assert.Single(root.GetProperty("cv_runs").EnumerateArray());
    }

    // ------------------------------------------------------------------ acceptance 7: Sportscode XML

    [Fact]
    public void Sportscode_xml_has_one_instance_per_event_with_times_from_the_frame_and_the_button_lead_and_lag()
    {
        var path = Path.Combine(fixture.Folder, "sportscode.xml");
        var xml = XDocument.Load(path);
        Assert.Equal("file", xml.Root!.Name.LocalName);
        var instances = xml.Root.Element("ALL_INSTANCES")!.Elements("instance").ToList();
        Assert.Equal(9, instances.Count); // 10 events, the one on the variable-frame-rate video has no exact time
        Assert.Equal(Enumerable.Range(1, 9).Select(i => i.ToString(CultureInfo.InvariantCulture)), instances.Select(i => i.Element("ID")!.Value));

        XElement Instance(string code, string start, string? player = null) => instances.Single(i => i.Element("code")!.Value == code && i.Element("start")!.Value == start
            && (player is null || i.Elements("label").Any(l => l.Element("group")!.Value == "Player" && l.Element("text")!.Value == player)));
        string Label(XElement i, string group) => i.Elements("label").Single(l => l.Element("group")!.Value == group).Element("text")!.Value;

        // SHOT at frame 100 (25 fps): lead 5000 ms = 125 frames cuts at frame 0; lag 3000 ms = 75 frames, so the last frame is 175 and the clip ends where frame 176 starts: 7.04 s.
        var shot = Instance("SHOT", "0.000000", player: "Alice");
        Assert.Equal("7.040000", shot.Element("end")!.Value);
        Assert.Equal("Home United", Label(shot, "Team"));
        Assert.Equal("Alice", Label(shot, "Player"));
        Assert.Equal("goal", Label(shot, "Outcome"));
        Assert.Equal("1", Label(shot, "Half"));
        Assert.Equal("shot", Label(shot, "SPADL"));
        Assert.Equal("left", Label(shot, "foot"));
        Assert.Equal("Highlights", Label(shot, "Playlist"));

        // SHOT at frame 600, second half: times count from the start of the VIDEO FILE (frame 600 - 125 lead = 475 = 19 s), not from the start of the half.
        var second = Instance("SHOT", "19.000000");
        Assert.Equal("27.040000", second.Element("end")!.Value); // (600 + 75 + 1) / 25
        Assert.Equal("2", Label(second, "Half"));
        Assert.DoesNotContain(second.Elements("label"), l => l.Element("group")!.Value == "Outcome"); // unknown values get no label
        Assert.DoesNotContain(second.Elements("label"), l => l.Element("group")!.Value == "Player");

        // POSSESSION is a duration of frames 100 to 140 with lead = lag = 0: it starts at 4 s and ends where frame 141 starts.
        var possession = Instance("POSSESSION", "4.000000");
        Assert.Equal("5.640000", possession.Element("end")!.Value);
        Assert.DoesNotContain(possession.Elements("label"), l => l.Element("group")!.Value == "Team");

        var corner = instances.Single(i => i.Element("code")!.Value == "CORNER");
        Assert.DoesNotContain(corner.Elements("label"), l => l.Element("group")!.Value == "SPADL"); // the button says ambiguous, so no SPADL label
    }

    [Fact]
    public void Sportscode_xml_keeps_text_exactly_and_drops_only_characters_xml_cannot_hold()
    {
        var xml = XDocument.Load(Path.Combine(fixture.Folder, "sportscode.xml"));
        var tricky = xml.Root!.Element("ALL_INSTANCES")!.Elements("instance")
            .Single(i => i.Elements("label").Any(l => l.Element("group")!.Value == "Outcome" && l.Element("text")!.Value.StartsWith("a,b", StringComparison.Ordinal)));
        Assert.Equal("a,b \"q\"\r\nline ไทย", tricky.Elements("label").Single(l => l.Element("group")!.Value == "Outcome").Element("text")!.Value);
        Assert.Equal("x & y  ok", tricky.Elements("label").Single(l => l.Element("group")!.Value == "note").Element("text")!.Value); // U+0001 is not an XML character
        Assert.Equal("<left>", tricky.Elements("label").Single(l => l.Element("group")!.Value == "zone").Element("text")!.Value);
        var bytes = File.ReadAllBytes(Path.Combine(fixture.Folder, "sportscode.xml"));
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "the XML file must not have a BOM");
    }

    [Theory]
    [InlineData(0L, 25, 1, "0.000000")]
    [InlineData(176L, 25, 1, "7.040000")]
    [InlineData(1L, 30000, 1001, "0.033367")] // 1001 / 30000 = 0.0333666...
    [InlineData(30000L, 30000, 1001, "1001.000000")] // exact: no double rounding
    [InlineData(2_000_000_000L, 60000, 1001, "33366666.666667")]
    public void Sportscode_seconds_come_from_the_exact_fraction_with_six_digits(long frame, int num, int den, string expected) =>
        Assert.Equal(expected, SportscodeTime.SecondsText(frame, num, den));

    [Fact]
    public void An_event_on_a_variable_frame_rate_video_is_left_out_of_sportscode_and_counted()
    {
        Assert.Equal(1, fixture.Result.SportscodeInstancesSkipped);
        var xml = File.ReadAllText(Path.Combine(fixture.Folder, "sportscode.xml"));
        Assert.DoesNotContain(Id(ExportProject.OnVideoB), xml, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ acceptance 8: cancel leaves nothing, destination rules

    private static string[] Leftovers(string parent) => Directory.Exists(parent) ? [.. Directory.GetFileSystemEntries(parent).Select(Path.GetFileName).Where(n => n!.StartsWith(".sptb-", StringComparison.Ordinal))!] : [];

    [Fact]
    public void Cancelling_after_the_tables_are_written_leaves_no_destination_and_no_temporary_folder()
    {
        using var cts = new CancellationTokenSource();
        var sawTemp = false;
        var progress = new SyncProgress(p =>
        {
            if (p.Stage != "dictionary") return;
            var temps = Leftovers(fixture.Project.Temp.Path); // the tables are on disk in a hidden folder next to the destination
            sawTemp = temps.Length == 1 && Directory.GetFiles(Path.Combine(fixture.Project.Temp.Path, temps[0])).Length >= ExportSchema.All.Count * 2;
            cts.Cancel();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => fixture.Project.Export("cancelled", progress: progress, ct: cts.Token));
        Assert.True(sawTemp, "the test must really cancel while files exist");
        Assert.False(Directory.Exists(fixture.Project.Folder("cancelled")));
        Assert.Empty(Leftovers(fixture.Project.Temp.Path));
    }

    [Fact]
    public void Cancelling_before_the_start_changes_nothing_and_cancelling_over_an_earlier_export_keeps_it_whole()
    {
        fixture.Project.Export("keep");
        var before = Hashes(fixture.Project.Folder("keep"), withManifest: true);
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p.Stage == "sportscode") cts.Cancel();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => fixture.Project.Export("keep", progress: progress, ct: cts.Token));
        Assert.Equal(before, Hashes(fixture.Project.Folder("keep"), withManifest: true));
        Assert.Empty(Leftovers(fixture.Project.Temp.Path));

        using var already = new CancellationTokenSource();
        already.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => fixture.Project.Export("never", ct: already.Token));
        Assert.False(Directory.Exists(fixture.Project.Folder("never")));
        Assert.Empty(Leftovers(fixture.Project.Temp.Path));
    }

    [Fact]
    public async Task Cancelling_in_the_middle_of_a_big_table_stops_within_a_few_thousand_rows_and_leaves_nothing()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("big.sptb"));
        Kit.Seed(store);
        var run = new CvRunBuilder { Tracks = [.. CvRunBuilder.Walk(1, 0, 999, 1, 1), .. CvRunBuilder.Walk(2, 0, 999, 1, 1), .. CvRunBuilder.Walk(3, 0, 999, 1, 1), .. CvRunBuilder.Walk(4, 0, 999, 1, 1), .. CvRunBuilder.Walk(5, 0, 999, 1, 1)], RowsPerPart = 1000 };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Kit.Actor);
        using var cts = new CancellationTokenSource();
        long seen = 0;
        var progress = new SyncProgress(p =>
        {
            if (p.Table == "track_points" && p.RowsDone > 0)
            {
                seen = p.RowsDone;
                cts.Cancel();
            }
        });
        Assert.ThrowsAny<OperationCanceledException>(() => store.ExportData(ExportKit.Request(temp.File("out")), progress, cts.Token));
        Assert.InRange(seen, 1, 4096 + 100); // the first report comes after one tick of rows, and the export stops at once
        Assert.False(Directory.Exists(temp.File("out")));
        Assert.Empty(Leftovers(temp.Path));
    }

    [Fact]
    public void An_existing_folder_that_is_not_an_earlier_export_is_refused_and_not_touched()
    {
        var folder = fixture.Project.Folder("not_mine");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "thesis.docx"), "precious");
        var error = Assert.Throws<StorageException>(() => fixture.Project.Export("not_mine"));
        Assert.Equal(ExportErrorCodes.DestinationNotEmpty, error.Code);
        Assert.Equal(["thesis.docx"], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName));
        Assert.Equal("precious", File.ReadAllText(Path.Combine(folder, "thesis.docx")));
        Assert.Empty(Leftovers(fixture.Project.Temp.Path));
    }

    [Fact]
    public void An_earlier_export_is_replaced_as_a_whole_so_no_old_file_stays_behind()
    {
        fixture.Project.Export("replace"); // CSV, Parquet, Sportscode
        Assert.True(File.Exists(fixture.Project.Folder("replace/events.parquet")));
        fixture.Project.Export("replace", parquet: false, sportscode: false);
        Assert.False(File.Exists(fixture.Project.Folder("replace/events.parquet")));
        Assert.False(File.Exists(fixture.Project.Folder("replace/sportscode.xml")));
        Assert.True(File.Exists(fixture.Project.Folder("replace/events.csv")));
        Assert.Empty(Leftovers(fixture.Project.Temp.Path));
    }

    [Fact]
    public void An_empty_or_missing_folder_is_fine_and_a_bad_request_is_refused_before_anything_is_written()
    {
        Directory.CreateDirectory(fixture.Project.Folder("empty"));
        fixture.Project.Export("empty");
        Assert.True(File.Exists(fixture.Project.Folder("empty/manifest.json")));
        fixture.Project.Export("deep/er/new");
        Assert.True(File.Exists(fixture.Project.Folder("deep/er/new/manifest.json")));

        Assert.Equal(ExportErrorCodes.DestinationInvalid, Assert.Throws<StorageException>(() => fixture.Project.Store.ExportData(ExportKit.Request(@"relative\folder"))).Code);
        Assert.Equal(ExportErrorCodes.NothingToWrite, Assert.Throws<StorageException>(() => fixture.Project.Export("nothing", csv: false, parquet: false)).Code);
        Assert.Equal(ExportErrorCodes.MatchNotFound, Assert.Throws<StorageException>(() => fixture.Project.Store.ExportData(ExportKit.Request(fixture.Project.Folder("nomatch"), match: Guid.NewGuid()))).Code);
        Assert.False(Directory.Exists(fixture.Project.Folder("nomatch")));
        Assert.False(Directory.Exists(fixture.Project.Folder("nothing")));
        Assert.Empty(Leftovers(fixture.Project.Temp.Path));
    }

    [Fact]
    public void Exporting_changes_nothing_in_the_project()
    {
        var before = new FileInfo(fixture.Project.Temp.File("export.sptb")).Length;
        var audit = fixture.Project.Store.ListAudit().Count;
        fixture.Project.Export("readonly");
        Assert.Equal(audit, fixture.Project.Store.ListAudit().Count);
        Assert.Equal(before, new FileInfo(fixture.Project.Temp.File("export.sptb")).Length);
    }

    // ------------------------------------------------------------------ the numbers agree with the Analyze page

    [Fact]
    public void Half_category_and_turned_positions_equal_what_the_tag_statistics_compute()
    {
        var store = fixture.Project.Store;
        var match = store.GetMatch(Kit.MatchId)!;
        var teams = new[] { Kit.Home, Kit.Away }.Select(id => store.GetTeam(id)!).ToList();
        var buttons = new Dictionary<(Guid, int), IReadOnlyList<CodeButton>>
        {
            [(Kit.TemplateId, 1)] = store.ListButtons(Kit.TemplateId, 1),
            [(ExportProject.Template2, 1)] = store.ListButtons(ExportProject.Template2, 1),
        };
        var result = TagStatsCalculator.Compute(new TagStatsInput
        {
            Match = match,
            Teams = teams,
            Players = [.. teams.SelectMany(t => store.ListPlayers(t.Id))],
            Periods = store.ListPeriods(Kit.MatchId),
            AttackingDirections = store.ListAttackingDirections(Kit.MatchId),
            Videos = store.ListVideos(),
            Events = store.ListEvents(Kit.MatchId),
            CodeButtons = buttons,
        });
        var events = fixture.Csv("events");
        Assert.Equal(result.Rows.Count, events.Rows.Count);
        for (var i = 0; i < result.Rows.Count; i++)
        {
            var row = result.Rows[i];
            Assert.Equal(Id(row.EventId), events.Cell(i, "event_id"));
            Assert.Equal(row.PeriodIndex.IsKnown ? (long)row.PeriodIndex.Value : null, events.Cell(i, "half_index"));
            Assert.Equal(row.PeriodIndex.Reason?.ToString(), events.Cell(i, "half_index_unknown_reason"));
            if (row.VideoId == Kit.VideoId) Assert.Equal(row.VideoSeconds.Value, events.Cell(i, "start_time_s")); // the other video is not constant frame rate: the export says UNKNOWN there, the page computes a clock anyway
            Assert.Equal(row.Category?.ToString(), events.Cell(i, "spadl_category"));
            Assert.Equal(row.Location.AttackLeftToRight.IsKnown ? row.Location.AttackLeftToRight.Value.X : null, events.Cell(i, "location_attack_x_m"));
            Assert.Equal(row.Location.AttackLeftToRight.IsKnown ? row.Location.AttackLeftToRight.Value.Y : null, events.Cell(i, "location_attack_y_m"));
            Assert.Equal(row.Location.AttackLeftToRight.Reason?.ToString(), events.Cell(i, "location_attack_unknown_reason"));
            Assert.Equal(row.EndLocation.AttackLeftToRight.IsKnown ? row.EndLocation.AttackLeftToRight.Value.X : null, events.Cell(i, "end_location_attack_x_m"));
            Assert.Equal(row.EndLocation.AttackLeftToRight.Reason?.ToString(), events.Cell(i, "end_location_attack_unknown_reason"));
        }
    }
}
