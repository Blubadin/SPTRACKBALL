using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Sptb.Storage.Export;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T23 review R1: no user path in any file, the models in the manifest, strict writer checks, projection currency, and the rules for replacing an earlier export.</summary>
public sealed class ExportHardeningTests(ExportFixture fixture) : IClassFixture<ExportFixture>
{
    private const string Actor = Kit.Actor;

    private static string Id(Guid id) => id.ToString("D");

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // ------------------------------------------------------------------ MUST 1: no path of the user leaves the project

    private static string[] PathSpellings(string path) => [path, path.Replace("\\", "\\\\", StringComparison.Ordinal), path.Replace('\\', '/'), path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("/", "\\/", StringComparison.Ordinal)];

    [Fact]
    public async Task No_exported_file_contains_the_path_of_a_video_not_even_inside_the_cv_manifest()
    {
        const string cvPath = @"C:\video\match.mp4"; // TestKit.CvRunBuilder writes this as video.path of the CV manifest
        const string boundPath = @"C:\video\b.mp4";   // the second video of the fixture is bound with this path
        var folder = fixture.Folder;
        foreach (var file in Directory.GetFiles(folder))
        {
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            foreach (var path in new[] { cvPath, boundPath })
            {
                foreach (var spelling in PathSpellings(path))
                {
                    Assert.DoesNotContain(spelling, text, StringComparison.Ordinal);
                }
            }

            Assert.DoesNotContain(@"C:\", text, StringComparison.Ordinal);
            Assert.DoesNotContain(@"C:\\", text, StringComparison.Ordinal);
        }

        // Parquet may compress its strings, so the cells are read back and looked at too.
        foreach (var table in ExportSchema.All)
        {
            var parquet = await fixture.ParquetAsync(table.Name);
            foreach (var row in parquet.Rows)
            {
                foreach (var cell in row)
                {
                    if (cell is string s) Assert.DoesNotContain("video\\", s.Replace("\\\\", "\\", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void The_cv_run_keeps_a_hash_of_the_stored_manifest_so_its_origin_can_still_be_checked()
    {
        var run = fixture.Project.Store.ListCvRuns(Kit.VideoId).Single();
        var cv = fixture.Csv("cv_runs");
        Assert.Equal(Sha(Encoding.UTF8.GetBytes(run.ManifestJson)), cv.Cell(0, "manifest_sha256"));
        using var exported = JsonDocument.Parse((string)cv.Cell(0, "manifest_json")!);
        Assert.Equal(JsonValueKind.Null, exported.RootElement.GetProperty("video").GetProperty("path").ValueKind);
        using var stored = JsonDocument.Parse(run.ManifestJson);
        Assert.Equal(stored.RootElement.GetProperty("video").GetProperty("video_id").GetString(), exported.RootElement.GetProperty("video").GetProperty("video_id").GetString()); // the rest of video is kept
    }

    [Fact]
    public async Task Every_full_path_anywhere_in_the_manifest_and_the_config_is_reduced_to_its_file_name()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 9, 1, 1)],
            Teams = [new TeamRow(1, "player", "a")],
            Config = new Dictionary<string, object>
            {
                ["detector"] = "synthetic",
                ["weights"] = @"D:\models\yolox\yolox_m.onnx",
                ["list"] = new[] { "C:/data/a/b.txt", "relative/ok.txt", "plain" },
                ["share"] = @"\\server\share\f.bin",
                ["unix"] = "/home/someone/clips/x.mp4",
                ["nested"] = new Dictionary<string, object> { ["dir"] = @"E:\deep\er\folder\run.json", ["n"] = 3 },
            },
        };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Actor);
        store.ExportData(ExportKit.Request(temp.File("out")));
        var cv = CsvReader.Read(temp.File("out/cv_runs.csv"), ExportSchema.CvRuns);

        using var config = JsonDocument.Parse((string)cv.Cell(0, "config_effective_json")!);
        var c = config.RootElement;
        Assert.Equal("synthetic", c.GetProperty("detector").GetString());
        Assert.Equal("yolox_m.onnx", c.GetProperty("weights").GetString());
        Assert.Equal(["b.txt", "relative/ok.txt", "plain"], c.GetProperty("list").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal("f.bin", c.GetProperty("share").GetString());
        Assert.Equal("x.mp4", c.GetProperty("unix").GetString());
        Assert.Equal("run.json", c.GetProperty("nested").GetProperty("dir").GetString());
        Assert.Equal(3, c.GetProperty("nested").GetProperty("n").GetInt32());

        var manifest = (string)cv.Cell(0, "manifest_json")!;
        foreach (var leak in new[] { "D:", "C:/", @"\\server", "/home/someone", "E:", "match.mp4" })
        {
            Assert.DoesNotContain(leak, manifest.Replace("\\\\", "\\", StringComparison.Ordinal), StringComparison.Ordinal);
        }

        Assert.Contains("yolox_m.onnx", manifest, StringComparison.Ordinal);
        var stored = store.ListCvRuns(Kit.VideoId).Single().ManifestJson;
        Assert.Contains(@"D:\\models", stored, StringComparison.Ordinal); // the project itself still holds the original; only the export is cleaned
        Assert.Equal(Sha(Encoding.UTF8.GetBytes(stored)), cv.Cell(0, "manifest_sha256"));
    }

    // ------------------------------------------------------------------ S5: the models are listed per CV run in manifest.json

    [Fact]
    public void The_manifest_lists_the_models_of_every_cv_run()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.Folder, "manifest.json")));
        var run = manifest.RootElement.GetProperty("cv_runs").EnumerateArray().Single();
        var model = run.GetProperty("models").EnumerateArray().Single();
        Assert.Equal("yolox-m", model.GetProperty("name").GetString());
        Assert.Equal(new string('a', 64), model.GetProperty("onnx_sha256").GetString());
        Assert.Equal(new string('b', 64), model.GetProperty("source_sha256").GetString());
        Assert.Equal("Apache-2.0", model.GetProperty("weights_license").GetString());
    }

    [Fact]
    public async Task A_cv_run_whose_manifest_has_no_models_has_null_models_in_the_manifest_not_an_empty_list()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var run = new CvRunBuilder { Tracks = [.. CvRunBuilder.Walk(1, 0, 9, 1, 1)], Teams = [new TeamRow(1, "player", "a")] };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Actor);
        store.ExportData(ExportKit.Request(temp.File("out")));
        using var manifest = JsonDocument.Parse(File.ReadAllText(temp.File("out/manifest.json")));
        Assert.Equal(JsonValueKind.Null, manifest.RootElement.GetProperty("cv_runs")[0].GetProperty("models").ValueKind);
    }

    // ------------------------------------------------------------------ S6: the writer refuses what the contract does not allow

    [Fact]
    public void The_writer_refuses_a_number_that_is_not_finite_and_text_that_is_empty()
    {
        using var temp = new TempFolder();
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            using var output = new TableOutput(ExportSchema.CalibrationPairs, temp.File("pairs" + bad + ".csv"), null);
            output.Text(Id(Guid.NewGuid()));
            output.Long(0);
            var error = Assert.Throws<StorageException>(() => output.Double(bad));
            Assert.Equal(StorageErrorCodes.Corrupt, error.Code);
        }

        using var texts = new TableOutput(ExportSchema.Teams, temp.File("teams.csv"), null);
        var empty = Assert.Throws<StorageException>(() => texts.Text(string.Empty));
        Assert.Equal(StorageErrorCodes.Corrupt, empty.Code);
    }

    [Fact]
    public void The_dictionary_writes_an_empty_unit_or_values_as_null_and_never_as_empty_text()
    {
        var dictionary = fixture.Csv("data_dictionary");
        var unitColumn = Array.IndexOf(dictionary.Columns, "unit");
        Assert.True(dictionary.Rows.Count > 100);
        Assert.Contains(dictionary.Rows, r => r[unitColumn] is null);
        Assert.DoesNotContain(dictionary.Rows, r => r.Any(cell => cell is string s && s.Length == 0));
        foreach (var name in new[] { "unit", "reason_column", "values" })
        {
            Assert.Equal("structural", ExportSchema.DictionaryTable.Columns.Single(c => c.Name == name).NullabilityName);
        }
    }

    // ------------------------------------------------------------------ S3: is the stored pitch projection current?

    [Fact]
    public void The_manifest_says_per_video_whether_the_stored_projection_was_made_from_the_current_inputs()
    {
        var current = new Dictionary<string, string> { [Kit.VideoId.Hex] = new string('c', 64), [ExportProject.VideoB.Hex] = new string('d', 64) };
        var result = fixture.Project.Store.ExportData(ExportKit.Request(fixture.Project.Folder("proj_ok")) with { CurrentProjectionFingerprints = current });
        Assert.NotNull(result);
        using var ok = JsonDocument.Parse(File.ReadAllText(fixture.Project.Folder("proj_ok/manifest.json")));
        var videos = ok.RootElement.GetProperty("videos").EnumerateArray().ToDictionary(v => v.GetProperty("video_id").GetString()!);
        Assert.True(videos[Kit.VideoId.Hex].GetProperty("pitch_projection_current").GetBoolean());   // stored fingerprint cccc... equals the current one
        Assert.False(videos[ExportProject.VideoB.Hex].GetProperty("pitch_projection_current").GetBoolean()); // nothing was ever computed for it

        var stale = new Dictionary<string, string> { [Kit.VideoId.Hex] = new string('e', 64) };
        fixture.Project.Store.ExportData(ExportKit.Request(fixture.Project.Folder("proj_stale")) with { CurrentProjectionFingerprints = stale });
        using var changed = JsonDocument.Parse(File.ReadAllText(fixture.Project.Folder("proj_stale/manifest.json")));
        var staleVideos = changed.RootElement.GetProperty("videos").EnumerateArray().ToDictionary(v => v.GetProperty("video_id").GetString()!);
        Assert.False(staleVideos[Kit.VideoId.Hex].GetProperty("pitch_projection_current").GetBoolean()); // the calibration changed after the positions were computed
        Assert.Equal(JsonValueKind.Null, staleVideos[ExportProject.VideoB.Hex].GetProperty("pitch_projection_current").ValueKind); // not asked about this video: not checked

        using var unchecked_ = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.Folder, "manifest.json")));
        Assert.All(unchecked_.RootElement.GetProperty("videos").EnumerateArray(), v => Assert.Equal(JsonValueKind.Null, v.GetProperty("pitch_projection_current").ValueKind));
    }

    // ------------------------------------------------------------------ nits

    [Fact]
    public void A_folder_is_replaced_only_when_it_holds_exactly_the_files_of_the_earlier_export()
    {
        fixture.Project.Export("strict");
        var note = fixture.Project.Folder("strict/my notes.txt");
        File.WriteAllText(note, "a person put this here");
        var error = Assert.Throws<StorageException>(() => fixture.Project.Export("strict"));
        Assert.Equal(ExportErrorCodes.DestinationNotEmpty, error.Code);
        Assert.True(File.Exists(note));
        Assert.True(File.Exists(fixture.Project.Folder("strict/events.csv")));

        File.Delete(note);
        fixture.Project.Export("strict"); // exactly its own files again: replaced

        fixture.Project.Export("strict2");
        File.Delete(fixture.Project.Folder("strict2/events.csv")); // a file of the export is missing: still its own files only, so it may be replaced
        fixture.Project.Export("strict2");
        Assert.True(File.Exists(fixture.Project.Folder("strict2/events.csv")));
        Directory.CreateDirectory(fixture.Project.Folder("strict2/sub"));
        Assert.Equal(ExportErrorCodes.DestinationNotEmpty, Assert.Throws<StorageException>(() => fixture.Project.Export("strict2")).Code);
    }

    [Fact]
    public void The_temporary_folder_is_hidden_while_the_export_is_written()
    {
        FileAttributes? seen = null;
        fixture.Project.Export("hidden", progress: new SyncProgress(p =>
        {
            if (p.Stage != "tables" || seen is not null) return;
            var temp = Directory.GetDirectories(fixture.Project.Temp.Path, ".sptb-export-*").SingleOrDefault();
            if (temp is not null) seen = new DirectoryInfo(temp).Attributes;
        }));
        Assert.NotNull(seen);
        Assert.True(seen!.Value.HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void The_sportscode_file_names_its_video_in_the_result_and_in_the_manifest()
    {
        var sportscode = fixture.Result.Files.Single(f => f.Kind == "sportscode"); // only one video has events with an exact time, so the file is sportscode.xml
        Assert.Equal(Kit.VideoId.Hex, sportscode.VideoId);
        Assert.All(fixture.Result.Files.Where(f => f.Kind != "sportscode"), f => Assert.Null(f.VideoId));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.Folder, "manifest.json")));
        var entries = manifest.RootElement.GetProperty("files").EnumerateArray().Where(f => f.GetProperty("kind").GetString() == "sportscode").ToList();
        Assert.NotEmpty(entries);
        foreach (var entry in entries)
        {
            var name = entry.GetProperty("name").GetString()!;
            Assert.Equal(fixture.Result.Files.Single(f => f.Name == name).VideoId, entry.GetProperty("video_id").GetString());
        }
    }

    // ------------------------------------------------------------------ the dictionary's lists of values follow the domain

    [Fact]
    public void The_values_the_dictionary_lists_are_the_names_of_the_enums_the_code_writes()
    {
        static HashSet<string> Names<T>() where T : struct, Enum => [.. Enum.GetNames<T>()];
        var cvLabels = Enum.GetValues<CvTeamLabel>().Select(ProjectStore.CvLabelToDb).ToHashSet(StringComparer.Ordinal);
        // column name -> the names the code can write, and whether the dictionary must list all of them (exact) or may list a subset
        var known = new Dictionary<string, (HashSet<string> Names, bool Exact)>(StringComparer.Ordinal)
        {
            ["home_attacking_direction"] = (Names<PlayDirection>(), true),
            ["away_attacking_direction"] = (Names<PlayDirection>(), true),
            ["attack_direction"] = (Names<PlayDirection>(), true),
            ["time_quality"] = (Names<TimeQuality>(), true),
            ["location_source"] = (Names<Source>(), false),
            ["source"] = (Names<Source>(), true),
            ["identity_source"] = (Names<Source>(), true),
            ["role"] = (Names<TrackRole>(), true),
            ["cv_team_label"] = (cvLabels, true),
            ["state"] = (Names<BallState>(), true),
            ["g1_side"] = (Names<ImageSide>(), true),
            ["status"] = (Names<CvRunStatus>(), true),
            ["spadl_category"] = (Names<ActionCategory>(), true),
            ["side"] = (["home", "away"], true),
            ["team_side"] = (["home", "away", "other"], false), // players: home | away; events and tracks also have other
            ["nullability"] = (["never", "unknown", "structural", "reason"], true),
            ["type"] = (["int64", "float64", "bool", "string"], true),
            ["model"] = (["homography", "cylinder"], true), // cylinder is written (and tested) by ExportCalibrationModelTests
            ["matrix_maps"] = (["image_to_pitch", "straightened_image_to_pitch"], true),
            ["is_pinned"] = (["true", "false"], true),
            ["needs_review"] = (["true", "false"], true),
            ["is_deleted"] = (["true", "false"], true),
            ["in_pitch"] = (["true", "false"], true),
            ["is_valid"] = (["true", "false"], true),
            ["is_check"] = (["true", "false"], true),
            ["is_constant_frame_rate"] = (["true", "false"], true),
        };
        var listed = ExportSchema.AllWithDictionary.SelectMany(t => t.Columns.Select(c => (Table: t.Name, Column: c))).Where(x => x.Column.Values.Length > 0).ToList();
        Assert.NotEmpty(listed);
        foreach (var (table, column) in listed)
        {
            var allowed = column.NullabilityName == "reason" ? (Names: Names<UnknownReason>(), Exact: true) : known.GetValueOrDefault(column.Name);
            Assert.True(allowed.Names is not null, $"{table}.{column.Name} lists values but the drift test does not know which enum they come from");
            var values = column.Values.Split(" | ", StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            Assert.True(values.IsSubsetOf(allowed.Names), $"{table}.{column.Name} lists {string.Join(", ", values.Except(allowed.Names))}, which the code never writes");
            if (allowed.Exact) Assert.True(values.SetEquals(allowed.Names), $"{table}.{column.Name} does not list {string.Join(", ", allowed.Names.Except(values))}");
        }
    }

    // ------------------------------------------------------------------ an empty text field must never stop an export

    [Fact]
    public async Task Text_a_user_left_empty_or_blank_exports_as_null_in_csv_and_parquet_and_never_fails_the_export()
    {
        using var project = await ExportProject.CreateAsync();
        var store = project.Store;
        var blankTemplate = Guid.Parse("00000000-0000-0000-0000-0000000000f3");
        var blankPlayer = Guid.Parse("00000000-0000-0000-0000-00000000d0aa");
        var blankEvent = Guid.Parse("00000000-0000-0000-0000-00000000e0aa");
        store.SaveMatch(store.GetMatch(Kit.MatchId)! with { Title = "   ", Competition = Known.Of(string.Empty), Venue = Known.Of("  ") }, Actor);
        store.SaveTeam(store.GetTeam(Kit.Away)! with { Name = string.Empty, ShortName = " " }, Actor);
        store.SavePlayer(new Player { Id = blankPlayer, TeamId = Kit.Home, DisplayName = string.Empty, ShirtNumber = Known.Of(77), Position = Known.Of(string.Empty) }, Actor);
        store.SaveTemplate(new CodeTemplate { Id = blankTemplate, Name = "Blank", Level = TemplateLevel.Basic, Version = 1 },
        [
            new CodeButton
            {
                TemplateId = blankTemplate, Code = "BLANK", LabelTh = " ", LabelEn = string.Empty, Kind = ButtonKind.Instant, LeadMs = 1000, LagMs = 1000, RequiresLocation = false, AllowsEndLocation = false,
                Outcomes = [], Descriptors = ["note"], SpadlType = Known.Unknown<string>(UnknownReason.NotApplicable), Hotkey = null, PadBinding = null,
            },
        ], Actor);
        var e = Kit.Event(blankEvent, frame: 300) with
        {
            TemplateId = blankTemplate, Code = "BLANK", Outcome = Known.Of(" "), PlayerId = Known.Of(blankPlayer), TeamId = Known.Of(Kit.Home), Descriptors = new Dictionary<string, string> { ["note"] = string.Empty },
        };
        Assert.Equal(CommandOutcome.Applied, store.CreateEvent(Kit.Create(e)));
        var calibration = store.ListCalibrations(Kit.VideoId)[0];
        store.SaveCalibration(calibration with { ConfirmedBy = Known.Of(string.Empty) }, Actor);

        project.Export("blank"); // must not throw

        var folder = project.Folder("blank");
        foreach (var spec in ExportSchema.All)
        {
            var csv = CsvReader.Read(Path.Combine(folder, spec.Name + ".csv"), spec);
            var parquet = await ParquetTableReader.ReadAsync(Path.Combine(folder, spec.Name + ".parquet"));
            Assert.Equal(csv.Rows.Count, parquet.Rows.Count);
            for (var r = 0; r < csv.Rows.Count; r++)
            {
                for (var c = 0; c < csv.Columns.Length; c++)
                {
                    Assert.True(Equals(csv.Rows[r][c], parquet.Rows[r][c]), $"{spec.Name} row {r} column {csv.Columns[c]}: CSV and Parquet differ");
                    if (spec.Columns[c].Type == ColType.String) Assert.False(csv.Rows[r][c] is string s && string.IsNullOrWhiteSpace(s), $"{spec.Name}.{csv.Columns[c]} row {r} holds blank text");
                }
            }
        }

        var match = CsvReader.Read(Path.Combine(folder, "match.csv"), ExportSchema.Match);
        Assert.Null(match.Cell(0, "title"));
        Assert.Null(match.Cell(0, "competition"));
        Assert.Equal("NotTagged", match.Cell(0, "competition_unknown_reason"));
        Assert.Null(match.Cell(0, "venue"));
        Assert.Equal("NotTagged", match.Cell(0, "venue_unknown_reason"));
        var teams = CsvReader.Read(Path.Combine(folder, "teams.csv"), ExportSchema.Teams);
        var away = teams.Rows.Single(r => (string)r[Array.IndexOf(teams.Columns, "team_id")]! == Kit.Away.ToString("D"));
        Assert.Null(away[Array.IndexOf(teams.Columns, "name")]);
        Assert.Null(away[Array.IndexOf(teams.Columns, "short_name")]);
        var players = CsvReader.Read(Path.Combine(folder, "players.csv"), ExportSchema.Players);
        var nameless = players.Rows.Single(r => (string)r[Array.IndexOf(players.Columns, "player_id")]! == blankPlayer.ToString("D"));
        Assert.Null(nameless[Array.IndexOf(players.Columns, "display_name")]);
        Assert.Null(nameless[Array.IndexOf(players.Columns, "position")]);
        Assert.Equal("NotTagged", nameless[Array.IndexOf(players.Columns, "position_unknown_reason")]);
        var events = CsvReader.Read(Path.Combine(folder, "events.csv"), ExportSchema.Events);
        var row = events.Rows.Single(r => (string)r[Array.IndexOf(events.Columns, "event_id")]! == blankEvent.ToString("D"));
        Assert.Null(row[Array.IndexOf(events.Columns, "label_th")]);
        Assert.Null(row[Array.IndexOf(events.Columns, "label_en")]);
        Assert.Equal("NotTagged", row[Array.IndexOf(events.Columns, "label_unknown_reason")]);
        Assert.Null(row[Array.IndexOf(events.Columns, "outcome")]);
        Assert.Equal("NotTagged", row[Array.IndexOf(events.Columns, "outcome_unknown_reason")]);
        var calibrations = CsvReader.Read(Path.Combine(folder, "calibrations.csv"), ExportSchema.Calibrations);
        Assert.Null(calibrations.Rows.Select(r => r[Array.IndexOf(calibrations.Columns, "confirmed_by")]).First());
        Assert.DoesNotContain("<text></text>", File.ReadAllText(Directory.GetFiles(folder, "sportscode*.xml")[0]), StringComparison.Ordinal); // no empty Sportscode label
    }

    [Fact]
    public async Task A_cv_manifest_with_blank_model_fields_or_no_providers_is_missing_data_and_not_a_failed_export()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 9, 1, 1)],
            Teams = [new TeamRow(1, "player", "a")],
            Models = [new Dictionary<string, object> { ["name"] = " ", ["onnx_sha256"] = "a", ["source_sha256"] = "b", ["weights_license"] = "MIT" }],
            Runtime = new Dictionary<string, object> { ["device"] = string.Empty, ["providers"] = Array.Empty<string>() },
        };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Actor);
        store.ExportData(ExportKit.Request(temp.File("out")));
        var cv = CsvReader.Read(temp.File("out/cv_runs.csv"), ExportSchema.CvRuns);
        Assert.Null(cv.Cell(0, "model_names"));
        Assert.Equal("MissingData", cv.Cell(0, "models_unknown_reason"));
        Assert.Null(cv.Cell(0, "device"));
        Assert.Equal("MissingData", cv.Cell(0, "runtime_unknown_reason"));
    }
}
