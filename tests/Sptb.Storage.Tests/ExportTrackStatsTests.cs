using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Export;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>
/// T21b (export-v1.1): the three track statistics tables are written only when asked for, are the same in CSV and Parquet, carry UNKNOWN as empty + a reason, are reproducible, are described by the dictionary, and leave every
/// file of v1.0 byte for byte as it was. The numbers come from a hand-made <see cref="TrackStatsExportData"/> here (Storage does not know the statistics library); the test of the real calculator is in the desktop tests.
/// </summary>
public sealed class ExportTrackStatsTests(ExportFixture fixture) : IClassFixture<ExportFixture>
{
    private static readonly Guid TeamHome = Kit.Home;
    private static readonly Guid TeamOther = ExportProject.Other;
    private static readonly Guid PlayerAlice = ExportProject.PlayerAlice;
    private static readonly Guid TrackA = Guid.Parse("00000000-0000-0000-0000-00000000aa01");
    private static readonly Guid TrackB = Guid.Parse("00000000-0000-0000-0000-00000000aa02");

    private static string Id(Guid id) => id.ToString("D");

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static TrackStatsMetricsRow Known1() => new()
    {
        ObservedSeconds = 600.5, ObservedFrames = 15012, PointsGiven = 15100, PointsDropped = 88,
        WindowFrames = Known.Of(30000L), FractionOfWindow = Known.Of(0.5004), SpannedFrames = 29000, FractionOfSpan = Known.Of(0.51765),
        TotalDistanceMetres = Known.Of(3456.75),
        ZoneMetres = [Known.Of(1000.0), Known.Of(1500.25), Known.Of(700.5), Known.Of(200.0), Known.Of(56.0)],
        MaxSpeedKmh = Known.Of(29.4), MeanSpeedKmh = Known.Of(7.1), Sprints = Known.Of(3L),
        StepSeconds = 590.25, NoSpeedSeconds = 1.5, HeldEdgeSeconds = 0.75, DistanceBelowStationaryMetres = 12.5, ZoneDeadbandKmh = 2.0,
    };

    private static TrackStatsMetricsRow Unknown1(UnknownReason reason = UnknownReason.NoCalibration) => new()
    {
        ObservedSeconds = 0, ObservedFrames = 0, PointsGiven = 40, PointsDropped = 40,
        WindowFrames = Known.Unknown<long>(UnknownReason.NotTagged), FractionOfWindow = Known.Unknown<double>(UnknownReason.NotTagged), SpannedFrames = 0, FractionOfSpan = Known.Unknown<double>(UnknownReason.NotObserved),
        TotalDistanceMetres = Known.Unknown<double>(reason),
        ZoneMetres = [.. Enumerable.Range(0, 5).Select(_ => Known.Unknown<double>(reason))],
        MaxSpeedKmh = Known.Unknown<double>(reason), MeanSpeedKmh = Known.Unknown<double>(reason), Sprints = Known.Unknown<long>(reason),
        StepSeconds = 0, NoSpeedSeconds = 0, HeldEdgeSeconds = 0, DistanceBelowStationaryMetres = 0, ZoneDeadbandKmh = 2.0,
    };

    private static TrackStatsExportData Data() => new()
    {
        EngineName = "Sptb.Analytics.Tracking.TrackStatsCalculator",
        EngineVersion = "9.9.9-test",
        Options = [new("smoothing", "SavitzkyGolay"), new("speed_zones_kmh", "walk=0;jog=7;run=14.4;high_speed=19.8;sprint=25.2"), new("heatmap_cell_metres", "1")],
        Subjects =
        [
            new TrackStatsSubjectRow { Scope = "half", HalfIndex = Known.Of(1L), TeamId = Known.Of(TeamHome), PlayerId = Known.Of(PlayerAlice), TrackIds = [TrackA, TrackB], Role = Known.Of("Player"), Metrics = Known1() },
            new TrackStatsSubjectRow { Scope = "outside_halves", HalfIndex = Known.Unknown<long>(UnknownReason.NotTagged), TeamId = Known.Unknown<Guid>(UnknownReason.Ambiguous), PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged), TrackIds = [TrackB], Role = Known.Unknown<string>(UnknownReason.Ambiguous), Metrics = Unknown1() },
            new TrackStatsSubjectRow { Scope = "total", HalfIndex = Known.Unknown<long>(UnknownReason.NotApplicable), TeamId = Known.Of(TeamOther), PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged), TrackIds = [TrackA], Role = Known.Of("Goalkeeper"), Metrics = Known1() },
        ],
        Teams =
        [
            new TrackStatsTeamRow { Scope = "half", HalfIndex = Known.Of(2L), TeamId = Known.Of(Kit.Away), SubjectCount = 11, Metrics = Known1() },
            new TrackStatsTeamRow { Scope = "total", HalfIndex = Known.Unknown<long>(UnknownReason.NotApplicable), TeamId = Known.Unknown<Guid>(UnknownReason.NotTagged), SubjectCount = 2, Metrics = Unknown1(UnknownReason.NotObserved) },
        ],
        Shapes =
        [
            new TeamShapeRow
            {
                TeamId = TeamHome, VideoId = Kit.VideoId, Frame = 25, Seconds = 1.0, HalfIndex = Known.Of(1L), PlayersUsed = 10, WidthMetres = Known.Of(41.5), LengthMetres = Known.Of(33.25), HullAreaSquareMetres = Known.Of(901.125),
                DefensiveLineHeightMetres = Known.Of(22.5), LineMeansXJson = Known.Of("[20.5,35.25,50]"), LineSpacingsJson = Known.Of("[14.75,14.75]"),
            },
            new TeamShapeRow
            {
                TeamId = TeamHome, VideoId = Kit.VideoId, Frame = 50, Seconds = 2.0, HalfIndex = Known.Unknown<long>(UnknownReason.NotTagged), PlayersUsed = 3, WidthMetres = Known.Unknown<double>(UnknownReason.NotObserved),
                LengthMetres = Known.Unknown<double>(UnknownReason.NotObserved), HullAreaSquareMetres = Known.Unknown<double>(UnknownReason.NotObserved), DefensiveLineHeightMetres = Known.Unknown<double>(UnknownReason.NotObserved),
                LineMeansXJson = Known.Unknown<string>(UnknownReason.NotObserved), LineSpacingsJson = Known.Unknown<string>(UnknownReason.NotObserved),
            },
        ],
    };

    private static ExportRequest Request(string destination, Func<TrackStatsSource, TrackStatsExportData>? compute = null, bool csv = true, bool parquet = true) =>
        ExportKit.Request(destination, csv: csv, parquet: parquet) with { TrackStats = new ExportTrackStatsRequest { Compute = compute ?? (_ => Data()) } };

    private string Export(string name, Func<TrackStatsSource, TrackStatsExportData>? compute = null)
    {
        var folder = fixture.Project.Folder(name);
        fixture.Project.Store.ExportData(Request(folder, compute));
        return folder;
    }

    // ------------------------------------------------------------------ expected rows (written out by hand: the columns are the dictionary's, in order)

    private static List<object?> Metrics(bool known, UnknownReason reason = UnknownReason.NoCalibration)
    {
        if (known)
        {
            return [600.5, 15012L, 15100L, 88L, 30000L, null, 0.5004, null, 29000L, 0.51765, null, 3456.75, null, 1000.0, null, 1500.25, null, 700.5, null, 200.0, null, 56.0, null, 29.4, null, 7.1, null, 3L, null, 590.25, 1.5, 0.75, 12.5, 2.0];
        }

        var r = reason.ToString();
        return [0.0, 0L, 40L, 40L, null, "NotTagged", null, "NotTagged", 0L, null, "NotObserved", null, r, null, r, null, r, null, r, null, r, null, r, null, r, null, r, null, r, 0.0, 0.0, 0.0, 0.0, 2.0];
    }

    [Fact]
    public void The_subject_table_has_the_rows_of_the_data_with_empty_cells_and_reasons_for_what_is_unknown()
    {
        var folder = Export("subjects");
        var table = CsvReader.Read(Path.Combine(folder, "track_stats_subjects.csv"), ExportSchema.TrackStatsSubjects);
        Assert.Equal(ExportSchema.TrackStatsSubjects.Columns.Select(c => c.Name), table.Columns);
        var expected = new List<List<object?>>
        {
            new List<object?> { "half", 1L, null, Id(TeamHome), null, "home", null, Id(PlayerAlice), null, Id(TrackA) + ";" + Id(TrackB), "Player", null }.Concat(Metrics(true)).ToList(),
            new List<object?> { "outside_halves", null, "NotTagged", null, "Ambiguous", null, "Ambiguous", null, "NotTagged", Id(TrackB), null, "Ambiguous" }.Concat(Metrics(false)).ToList(),
            new List<object?> { "total", null, "NotApplicable", Id(TeamOther), null, "other", null, null, "NotTagged", Id(TrackA), "Goalkeeper", null }.Concat(Metrics(true)).ToList(),
        };
        AssertRows(ExportSchema.TrackStatsSubjects, expected, table);
    }

    [Fact]
    public void The_team_and_shape_tables_have_the_rows_of_the_data()
    {
        var folder = Export("teams_shape");
        var teams = CsvReader.Read(Path.Combine(folder, "track_stats_teams.csv"), ExportSchema.TrackStatsTeams);
        AssertRows(ExportSchema.TrackStatsTeams,
        [
            new List<object?> { "half", 2L, null, Id(Kit.Away), null, "away", null, 11L }.Concat(Metrics(true)).ToList(),
            new List<object?> { "total", null, "NotApplicable", null, "NotTagged", null, "NotTagged", 2L }.Concat(Metrics(false, UnknownReason.NotObserved)).ToList(),
        ], teams);

        var shape = CsvReader.Read(Path.Combine(folder, "team_shape.csv"), ExportSchema.TeamShape);
        AssertRows(ExportSchema.TeamShape,
        [
            [Id(TeamHome), "home", Kit.VideoId.Hex, 25L, 1.0, 1L, null, 10L, 41.5, null, 33.25, null, 901.125, null, 22.5, null, "[20.5,35.25,50]", null, "[14.75,14.75]", null],
            [Id(TeamHome), "home", Kit.VideoId.Hex, 50L, 2.0, null, "NotTagged", 3L, null, "NotObserved", null, "NotObserved", null, "NotObserved", null, "NotObserved", null, "NotObserved", null, "NotObserved"],
        ], shape);
    }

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

    // ------------------------------------------------------------------ CSV = Parquet, the rule of UNKNOWN

    [Fact]
    public async Task Csv_and_parquet_of_the_new_tables_hold_the_same_cells_and_types()
    {
        var folder = Export("csv_parquet");
        foreach (var spec in ExportSchema.TrackStatsTables)
        {
            var csv = CsvReader.Read(Path.Combine(folder, spec.Name + ".csv"), spec);
            var parquet = await ParquetTableReader.ReadAsync(Path.Combine(folder, spec.Name + ".parquet"));
            Assert.Equal(csv.Columns, parquet.Columns);
            Assert.Equal(csv.Rows.Count, parquet.Rows.Count);
            for (var r = 0; r < csv.Rows.Count; r++)
            {
                for (var c = 0; c < csv.Columns.Length; c++)
                {
                    var col = spec.Columns[c];
                    if (col.Type == ColType.String && col.Nullability == ColNullability.Never)
                    {
                        Assert.Equal((string?)csv.Rows[r][c] ?? string.Empty, (string?)parquet.Rows[r][c] ?? string.Empty);
                        continue;
                    }

                    Assert.True(Equals(csv.Rows[r][c], parquet.Rows[r][c]), $"{spec.Name} row {r} column {col.Name}: CSV '{csv.Rows[r][c] ?? "(empty)"}' but Parquet '{parquet.Rows[r][c] ?? "(null)"}'");
                }
            }

            for (var c = 0; c < spec.Columns.Count; c++)
            {
                Assert.Equal(spec.Columns[c].Nullability != ColNullability.Never, parquet.Fields![c].IsNullable);
            }
        }
    }

    [Fact]
    public void Every_unknown_value_has_a_reason_and_every_known_value_has_none()
    {
        var folder = Export("reasons");
        foreach (var spec in ExportSchema.TrackStatsTables)
        {
            var table = CsvReader.Read(Path.Combine(folder, spec.Name + ".csv"), spec);
            foreach (var column in spec.Columns.Where(c => c.Nullability == ColNullability.Unknown))
            {
                var reasonIndex = Array.IndexOf(table.Columns, column.ReasonColumn);
                var valueIndex = Array.IndexOf(table.Columns, column.Name);
                Assert.True(reasonIndex >= 0, column.Name);
                foreach (var row in table.Rows) Assert.True((row[valueIndex] is null) == (row[reasonIndex] is not null), $"{spec.Name}.{column.Name}: empty value and reason must go together");
            }
        }
    }

    // ------------------------------------------------------------------ the dictionary, the manifest, the file list

    [Fact]
    public void The_dictionary_of_an_export_with_statistics_describes_the_new_tables_and_the_manifest_says_what_made_the_numbers()
    {
        var folder = Export("dictionary");
        var dictionary = CsvReader.Read(Path.Combine(folder, "data_dictionary.csv"), ExportSchema.DictionaryTable);
        var seen = Enumerable.Range(0, dictionary.Rows.Count).Select(i => ((string)dictionary.Cell(i, "file")!, (string)dictionary.Cell(i, "column")!)).ToList();
        Assert.Equal(ExportSchema.AllWithTrackStats.SelectMany(t => t.Columns.Select(c => (t.Name, c.Name))).ToList(), seen);
        Assert.Equal(DataDictionary.Markdown(withTrackStats: true), File.ReadAllText(Path.Combine(folder, "data_dictionary.md")));
        foreach (var table in ExportSchema.TrackStatsTables) Assert.Contains("## " + table.Name + "\n", File.ReadAllText(Path.Combine(folder, "data_dictionary.md")), StringComparison.Ordinal);

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        var root = manifest.RootElement;
        Assert.Equal("sptb-export-v1", root.GetProperty("export_format").GetString());
        Assert.Equal("Sptb.Analytics.Tracking.TrackStatsCalculator", root.GetProperty("track_stats_engine").GetProperty("name").GetString());
        Assert.Equal("9.9.9-test", root.GetProperty("track_stats_engine").GetProperty("version").GetString());
        var options = root.GetProperty("track_stats_options").EnumerateObject().Select(p => (p.Name, p.Value.GetString()!)).ToList();
        Assert.Equal(new[] { ("smoothing", "SavitzkyGolay"), ("speed_zones_kmh", "walk=0;jog=7;run=14.4;high_speed=19.8;sprint=25.2"), ("heatmap_cell_metres", "1") }, options);

        var files = root.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("name").GetString()!).ToList();
        foreach (var table in ExportSchema.TrackStatsTables)
        {
            Assert.Contains(table.Name + ".csv", files);
            Assert.Contains(table.Name + ".parquet", files);
        }

        foreach (var file in root.GetProperty("files").EnumerateArray().Where(f => f.GetProperty("table").GetString() is "track_stats_subjects" or "track_stats_teams" or "team_shape"))
        {
            var name = file.GetProperty("name").GetString()!;
            Assert.Equal(Sha(Path.Combine(folder, name)), file.GetProperty("sha256").GetString());
            Assert.Equal(new FileInfo(Path.Combine(folder, name)).Length, file.GetProperty("bytes").GetInt64());
        }

        Assert.Equal(6, root.GetProperty("files").EnumerateArray().Count(f => f.GetProperty("table").GetString() is "track_stats_subjects" or "track_stats_teams" or "team_shape")); // CSV and Parquet of each
    }

    [Fact]
    public void Two_exports_of_the_same_data_have_the_same_bytes_in_the_new_tables()
    {
        var first = Export("twice_1");
        var second = Export("twice_2");
        foreach (var spec in ExportSchema.TrackStatsTables)
        {
            Assert.Equal(Sha(Path.Combine(first, spec.Name + ".csv")), Sha(Path.Combine(second, spec.Name + ".csv")));
            Assert.Equal(Sha(Path.Combine(first, spec.Name + ".parquet")), Sha(Path.Combine(second, spec.Name + ".parquet")));
        }
    }

    // ------------------------------------------------------------------ the files of v1.0 do not change

    [Fact]
    public void An_export_without_statistics_has_no_new_files_no_new_manifest_keys_and_the_v1_0_dictionary()
    {
        var files = Directory.GetFiles(fixture.Folder).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(files, f => f!.StartsWith("track_stats", StringComparison.Ordinal) || f!.StartsWith("team_shape", StringComparison.Ordinal));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.Folder, "manifest.json")));
        Assert.False(manifest.RootElement.TryGetProperty("track_stats_options", out _));
        Assert.False(manifest.RootElement.TryGetProperty("track_stats_engine", out _));
        Assert.Equal(DataDictionary.Markdown(withTrackStats: false), File.ReadAllText(Path.Combine(fixture.Folder, "data_dictionary.md")));
    }

    /// <summary>Hashes taken from the export of T23 (v1.0) BEFORE T21b changed any code: the files that do not hold a random id (a command id, a track id) must still have exactly these bytes.</summary>
    [Theory]
    [InlineData("match.csv", "fb338b1a40fe636a19c3f03236dc7e3223721e960fbecc63ac89f477bc166e40")]
    [InlineData("teams.csv", "1a1a5e3953f2ae3de221a5088a1dc3a159f0054256a438db995ddd3f1c321d55")]
    [InlineData("players.csv", "626e39e343ef935158ab6c6831f2b374d1c7a9cc7223d5644de7f3f54417dc87")]
    [InlineData("halves.csv", "5881922cb8a26166aedb7a2b1b7f648fd46f8b28e01d288049730649eec6256f")]
    [InlineData("calibrations.csv", "4b98cefab70c7543aa30532a4265cb82ccabc9a301fa14ccabb3645e388df068")]
    [InlineData("calibration_pairs.csv", "652e8839ac020f3e629f1760e7db7586f45364d9ed12165bcd505a0d2587321d")]
    [InlineData("match.parquet", "0be70ced0d16515a7ab59ff1db0ea9ff39df7227058d77bd643d73f811b6833f")]
    [InlineData("halves.parquet", "edb88f6f133ad92b5d1f46d7890f9a5d712548b635d29315b6140275072702d6")]
    [InlineData("calibrations.parquet", "cb995865e5e71a9ca54d303b66b79820477acbfd889161f02394a5165d320b2d")]
    [InlineData("teams.parquet", "57eafbbe8cabe7248923565d514096aba494a6b01a2b558da9c928d5889e5c5e")]
    [InlineData("players.parquet", "15c2451f71ba9c3f55fc84e6572e0eb3e8f807bdfc64478cc93cd02a967c9330")]
    [InlineData("calibration_pairs.parquet", "3f62983e4f9b9bf44842025ecf14aec889521a3491f647d78f29e9a667ad3814")]
    [InlineData("sportscode.xml", "332d3a4d3a48f1448a9141b70d2750be850dcb4c452d2b3acfc9286af1ba3d8c")]
    [InlineData("data_dictionary.csv", "a3cbb11f3a9e20dad553a81722b1252278b24bb3954e5143c897a588e4b144dd")]
    [InlineData("data_dictionary.md", "adb49d2105f590f71cb6c0a06485c971f48850eb3d0ef63a279bd9c2562b7887")]
    public void The_v1_0_files_that_hold_no_random_id_have_the_bytes_they_had_before_T21b(string file, string sha256) =>
        Assert.Equal(sha256, Sha(Path.Combine(fixture.Folder, file)));

    [Fact]
    public void Asking_for_statistics_does_not_change_one_byte_of_the_twelve_tables_of_v1_0()
    {
        var withStats = Export("with_stats");
        foreach (var spec in ExportSchema.All)
        {
            Assert.Equal(Sha(Path.Combine(fixture.Folder, spec.Name + ".csv")), Sha(Path.Combine(withStats, spec.Name + ".csv")));
            Assert.Equal(Sha(Path.Combine(fixture.Folder, spec.Name + ".parquet")), Sha(Path.Combine(withStats, spec.Name + ".parquet")));
        }
    }

    // ------------------------------------------------------------------ what the function is given, and what happens when it is wrong

    [Fact]
    public void The_function_gets_the_source_of_the_export_transaction_with_every_point_of_every_track_that_is_not_deleted()
    {
        TrackStatsSource? seen = null;
        Export("source", source =>
        {
            seen = source;
            return Data();
        });
        var store = fixture.Project.Store;
        var expected = store.ReadTrackStatsSource(Kit.MatchId);
        Assert.NotNull(seen);
        Assert.Equal(Kit.MatchId, seen.Match.Id);
        Assert.Equal(expected.Tracks.Select(t => t.Track.Id), seen.Tracks.Select(t => t.Track.Id));
        Assert.Equal(expected.Tracks.Select(t => t.Points.Count), seen.Tracks.Select(t => t.Points.Count));
        Assert.Equal(3, seen.Tracks.Count); // the fixture has 4 tracks, one is deleted
        Assert.DoesNotContain(seen.Tracks, t => t.Track.IsDeleted);
        Assert.Equal(store.ListVideos().Select(v => v.Id), seen.Videos.Select(v => v.Id));
        Assert.Equal(store.ListPeriods(Kit.MatchId).Select(p => p.Index), seen.Periods.Select(p => p.Index));
        Assert.Equal(2, seen.Teams.Count);
        Assert.Equal(store.ListAttackingDirections(Kit.MatchId).Count, seen.AttackingDirections.Count);
        foreach (var t in seen.Tracks) Assert.Equal(store.ListTrackPoints(t.Track.Id), t.Points); // also the points that have no pitch position
        Assert.Contains(seen.Tracks.SelectMany(t => t.Points), p => !p.Pitch.IsKnown);
    }

    [Fact]
    public async Task A_write_between_the_first_read_and_the_point_reads_makes_the_read_start_again_and_a_read_with_no_write_gives_the_same_source()
    {
        using var project = await ExportProject.CreateAsync(); // its own project: the shared fixture must not change
        var store = project.Store;
        var quiet = store.ReadTrackStatsSource(Kit.MatchId);
        var attempts = new List<int>();
        store.BetweenTrackStatsReads = attempt =>
        {
            attempts.Add(attempt);
            if (attempt == 0)
            {
                var team = store.GetTeam(Kit.Home)!;
                store.SaveTeam(team with { Name = team.Name + " (renamed)" }, "test"); // a write by another part of the program
            }
        };
        var after = store.ReadTrackStatsSource(Kit.MatchId);
        Assert.Equal([0, 1], attempts); // the first attempt met the write and was thrown away; the second was quiet
        Assert.EndsWith("(renamed)", after.Teams.First(t => t.Id == Kit.Home).Name, StringComparison.Ordinal);
        Assert.Equal(quiet.Tracks.Select(t => t.Track.Id), after.Tracks.Select(t => t.Track.Id));
        Assert.Equal(quiet.Tracks.Select(t => t.Points.Count), after.Tracks.Select(t => t.Points.Count));
        for (var i = 0; i < quiet.Tracks.Count; i++) Assert.Equal(quiet.Tracks[i].Points, after.Tracks[i].Points);

        // Writes every time: after three attempts the read is done in one transaction and still comes back, with the newest data.
        var calls = 0;
        store.BetweenTrackStatsReads = attempt =>
        {
            calls++;
            var team = store.GetTeam(Kit.Home)!;
            store.SaveTeam(team with { Name = team.Name + "+" }, "test");
        };
        var forced = store.ReadTrackStatsSource(Kit.MatchId);
        Assert.Equal(3, calls);
        Assert.EndsWith("+", forced.Teams.First(t => t.Id == Kit.Home).Name, StringComparison.Ordinal);
        for (var i = 0; i < quiet.Tracks.Count; i++) Assert.Equal(quiet.Tracks[i].Points, forced.Tracks[i].Points);
    }

    [Fact]
    public async Task The_change_token_moves_with_an_edit_and_stays_when_nothing_was_written_and_the_source_carries_it()
    {
        using var project = await ExportProject.CreateAsync();
        var store = project.Store;
        var first = store.ReadTrackStatsChangeToken();
        Assert.Equal(first, store.ReadTrackStatsChangeToken()); // reading changes nothing
        var source = store.ReadTrackStatsSource(Kit.MatchId);
        Assert.Equal(first, source.ChangeToken); // the token of the transaction the points were read in
        Assert.Equal(first, store.ReadTrackStatsSource(Kit.MatchId, singleTransaction: true).ChangeToken);

        var team = store.GetTeam(Kit.Home)!;
        store.SaveTeam(team with { Name = team.Name + " (renamed)" }, "test");
        var second = store.ReadTrackStatsChangeToken();
        Assert.NotEqual(first, second);
        Assert.Equal(second, store.ReadTrackStatsSource(Kit.MatchId).ChangeToken);
    }

    [Fact]
    public async Task A_read_in_one_transaction_gives_the_same_source_as_the_parallel_read()
    {
        using var project = await ExportProject.CreateAsync();
        var store = project.Store;
        var parallel = store.ReadTrackStatsSource(Kit.MatchId);
        var single = store.ReadTrackStatsSource(Kit.MatchId, singleTransaction: true);
        Assert.Equal(parallel.ChangeToken, single.ChangeToken);
        Assert.Equal(parallel.Tracks.Select(t => t.Track.Id), single.Tracks.Select(t => t.Track.Id));
        for (var i = 0; i < parallel.Tracks.Count; i++) Assert.Equal(parallel.Tracks[i].Points, single.Tracks[i].Points);
        Assert.Equal(parallel.Teams.Select(t => t.Id), single.Teams.Select(t => t.Id));
    }

    [Fact]
    public async Task A_read_that_is_cancelled_before_it_starts_or_while_it_runs_throws_and_changes_nothing()
    {
        using var project = await ExportProject.CreateAsync();
        var store = project.Store;
        using var already = new CancellationTokenSource();
        await already.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => store.ReadTrackStatsSource(Kit.MatchId, false, already.Token));

        using var during = new CancellationTokenSource();
        store.BetweenTrackStatsReads = _ => during.Cancel(); // after the first read, before the points
        Assert.ThrowsAny<OperationCanceledException>(() => store.ReadTrackStatsSource(Kit.MatchId, false, during.Token));
        store.BetweenTrackStatsReads = null;
        Assert.NotEmpty(store.ReadTrackStatsSource(Kit.MatchId).Tracks); // the next read is not hurt by the abandoned one
    }

    [Fact]
    public async Task Several_settings_are_written_in_one_transaction_and_a_bad_entry_writes_none_of_them()
    {
        using var project = await ExportProject.CreateAsync();
        var store = project.Store;
        store.SetSetting("a.keep", "old", "test");
        Assert.Throws<ArgumentNullException>(() => store.SetSettings([("a.keep", "new"), ("b.bad", null!)], "test"));
        Assert.Equal("old", store.GetSetting("a.keep")); // the good entry before the bad one was not written either
        Assert.Null(store.GetSetting("b.bad"));
        Assert.Throws<ArgumentException>(() => store.SetSettings([("a.keep", "new"), (string.Empty, "x")], "test"));
        Assert.Equal("old", store.GetSetting("a.keep"));

        store.SetSettings([("a.keep", "new"), ("b.other", "2")], "test");
        Assert.Equal("new", store.GetSetting("a.keep"));
        Assert.Equal("2", store.GetSetting("b.other"));
        store.DeleteSettings(["a.keep", "b.other", "c.missing"], "test");
        Assert.Null(store.GetSetting("a.keep"));
        Assert.Null(store.GetSetting("b.other"));
    }

    [Fact]
    public void A_match_that_is_not_in_the_project_is_refused()
    {
        var error = Assert.Throws<StorageException>(() => fixture.Project.Store.ReadTrackStatsSource(Guid.NewGuid()));
        Assert.Equal(StorageErrorCodes.NotFound, error.Code);
    }

    [Fact]
    public void A_function_that_fails_leaves_nothing_at_the_destination()
    {
        var folder = fixture.Project.Folder("fails");
        Assert.Throws<InvalidOperationException>(() => fixture.Project.Store.ExportData(Request(folder, _ => throw new InvalidOperationException("boom"))));
        Assert.False(Directory.Exists(folder));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(folder)!, ".sptb-export-*"));
    }

    [Fact]
    public void A_row_with_the_wrong_number_of_zones_is_refused_and_nothing_is_written()
    {
        var folder = fixture.Project.Folder("zones");
        var bad = Data() with { Subjects = [new TrackStatsSubjectRow { Scope = "total", HalfIndex = Known.Unknown<long>(UnknownReason.NotApplicable), TeamId = Known.Of(TeamHome), PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged), TrackIds = [TrackA], Role = Known.Of("Player"), Metrics = Known1() with { ZoneMetres = [Known.Of(1.0)] } }] };
        var error = Assert.Throws<StorageException>(() => fixture.Project.Store.ExportData(Request(folder, _ => bad)));
        Assert.Equal(StorageErrorCodes.Corrupt, error.Code);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void A_number_that_is_not_finite_is_refused_not_written_as_something_else()
    {
        var folder = fixture.Project.Folder("nan");
        var bad = Data() with { Teams = [new TrackStatsTeamRow { Scope = "total", HalfIndex = Known.Unknown<long>(UnknownReason.NotApplicable), TeamId = Known.Of(TeamHome), SubjectCount = 1, Metrics = Known1() with { TotalDistanceMetres = Known.Of(double.NaN) } }] };
        var error = Assert.Throws<StorageException>(() => fixture.Project.Store.ExportData(Request(folder, _ => bad)));
        Assert.Equal(StorageErrorCodes.Corrupt, error.Code);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Only_the_chosen_formats_are_written_for_the_new_tables_too()
    {
        var folder = fixture.Project.Folder("csv_only_stats");
        fixture.Project.Store.ExportData(Request(folder, csv: true, parquet: false));
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).ToList();
        Assert.Contains("team_shape.csv", files);
        Assert.DoesNotContain("team_shape.parquet", files);
    }

    // ------------------------------------------------------------------ the settings store (migration 8)

    [Fact]
    public async Task A_setting_that_was_never_set_is_null_a_set_one_is_kept_after_closing_and_a_deleted_one_is_null_again()
    {
        using var temp = new TempFolder();
        var path = temp.File("settings.sptb");
        using (var store = ProjectStore.Create(path))
        {
            Assert.Null(store.GetSetting("track_stats.speed_zones_kmh"));
            store.SetSetting("track_stats.speed_zones_kmh", "walk=0;jog=8", "test");
            store.SetSetting("other", string.Empty, "test");
            store.SetSetting("track_stats.speed_zones_kmh", "walk=0;jog=9", "test"); // replaces
            Assert.Equal("walk=0;jog=9", store.GetSetting("track_stats.speed_zones_kmh"));
            Assert.Equal(string.Empty, store.GetSetting("other"));
            Assert.Throws<ArgumentException>(() => store.SetSetting(string.Empty, "x", "test"));
            Assert.Throws<ArgumentException>(() => store.SetSetting("k", "x", " "));
        }

        using (var again = ProjectStore.Open(path))
        {
            Assert.Equal("walk=0;jog=9", again.GetSetting("track_stats.speed_zones_kmh"));
            again.DeleteSetting("track_stats.speed_zones_kmh", "test");
            again.DeleteSetting("never_there", "test");
            Assert.Null(again.GetSetting("track_stats.speed_zones_kmh"));
            Assert.Equal(string.Empty, again.GetSetting("other"));
        }

        await Task.CompletedTask;
    }

    [Fact]
    public void A_project_made_before_the_settings_table_opens_and_gives_the_default_then_keeps_a_new_setting()
    {
        using var temp = new TempFolder();
        var path = temp.File("old.sptb");
        using (var created = ProjectStore.Create(path))
        {
            created.SaveTeam(Kit.Team(Kit.Home, "Home"), "test");
        }

        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "drop table project_settings; pragma user_version = 7;";
            command.ExecuteNonQuery();
        }

        using (var migrated = ProjectStore.Open(path))
        {
            Assert.Equal(8, migrated.GetProjectInfo().SchemaVersion);
            Assert.Equal(path + ".bak-7", migrated.MigrationBackupPath);
            Assert.True(migrated.CheckIntegrity().IsOk);
            Assert.Null(migrated.GetSetting("track_stats.speed_zones_kmh"));
            Assert.NotNull(migrated.GetTeam(Kit.Home)); // nothing else changed
            migrated.SetSetting("track_stats.speed_zones_kmh", "walk=0;jog=8", "test");
        }

        using var again = ProjectStore.Open(path);
        Assert.Equal("walk=0;jog=8", again.GetSetting("track_stats.speed_zones_kmh"));
    }

    [Fact]
    public void The_compact_track_point_read_matches_ListTrackPoints_across_chunk_boundaries_and_unknown_variants()
    {
        using var temp = new TempFolder();
        var path = temp.File("compact.sptb");
        var videoId = Kit.VideoId;
        var trackWithPoints = Guid.Parse("00000000-0000-0000-0000-00000000cc01");
        var emptyTrack = Guid.Parse("00000000-0000-0000-0000-00000000cc02");

        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
        }

        // Insert 515 points (> 512 chunk boundary) covering every Source and Known/Unknown variant, plus an empty track.
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var tx = raw.BeginTransaction();
            using var tCmd = raw.CreateCommand();
            tCmd.Transaction = tx;
            tCmd.CommandText = "insert into tracks(id, video_id, is_pinned, needs_review, role, team_id_unk, team_confidence_unk, kit_unk, player_id_unk, identity_source, source, confidence_unk, is_deleted) "
                + "values ($id, $vid, 0, 0, 'Player', 'NotTagged', 'NotApplicable', 'MissingData', 'NotTagged', 'Cv', 'Cv', 'NotApplicable', 0)";
            tCmd.Parameters.AddWithValue("$id", Id(trackWithPoints));
            tCmd.Parameters.AddWithValue("$vid", videoId.Hex);
            tCmd.ExecuteNonQuery();
            tCmd.Parameters["$id"].Value = Id(emptyTrack);
            tCmd.ExecuteNonQuery();

            var sources = new[] { "Cv", "Human", "Interpolated", "Inferred", "Imported" };
            var reasons = new[] { "NotObserved", "NotTagged", "LowConfidence", "NoCalibration", "Ambiguous", "NotApplicable", "MissingData" };
            using var pCmd = raw.CreateCommand();
            pCmd.Transaction = tx;
            pCmd.CommandText = "insert into track_points(track_id, frame, x1, y1, x2, y2, foot_x, foot_y, pitch_x, pitch_y, pitch_unk, in_pitch, in_pitch_unk, source, confidence, confidence_unk) "
                + "values ($tid, $f, $x1, $y1, $x2, $y2, $fx, $fy, $px, $py, $punk, $ip, $ipunk, $src, $conf, $cunk)";
            for (var i = 0; i < 515; i++)
            {
                pCmd.Parameters.Clear();
                pCmd.Parameters.AddWithValue("$tid", Id(trackWithPoints));
                pCmd.Parameters.AddWithValue("$f", (long)i);
                pCmd.Parameters.AddWithValue("$x1", i * 0.5);
                pCmd.Parameters.AddWithValue("$y1", i * 0.25);
                pCmd.Parameters.AddWithValue("$x2", (i * 0.5) + 10.0);
                pCmd.Parameters.AddWithValue("$y2", (i * 0.25) + 20.0);
                pCmd.Parameters.AddWithValue("$fx", (i * 0.5) + 5.0);
                pCmd.Parameters.AddWithValue("$fy", (i * 0.25) + 20.0);
                var pitchKnown = (i % 3) != 0;
                pCmd.Parameters.AddWithValue("$px", pitchKnown ? (object)(10.0 + (i * 0.1)) : DBNull.Value);
                pCmd.Parameters.AddWithValue("$py", pitchKnown ? (object)(20.0 + (i * 0.05)) : DBNull.Value);
                pCmd.Parameters.AddWithValue("$punk", pitchKnown ? DBNull.Value : (object)reasons[i % reasons.Length]);
                var inPitchKind = i % 3; // 0 = false, 1 = true, 2 = unknown
                pCmd.Parameters.AddWithValue("$ip", inPitchKind < 2 ? (object)(long)inPitchKind : DBNull.Value);
                pCmd.Parameters.AddWithValue("$ipunk", inPitchKind < 2 ? DBNull.Value : (object)reasons[(i + 1) % reasons.Length]);
                pCmd.Parameters.AddWithValue("$src", sources[i % sources.Length]);
                var confKnown = (i % 2) == 0;
                pCmd.Parameters.AddWithValue("$conf", confKnown ? (object)((i % 100) / 100.0) : DBNull.Value);
                pCmd.Parameters.AddWithValue("$cunk", confKnown ? DBNull.Value : (object)reasons[(i + 2) % reasons.Length]);
                pCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        using var store2 = ProjectStore.Open(path);
        foreach (var singleTx in new[] { false, true })
        {
            var source = store2.ReadTrackStatsSource(Kit.MatchId, singleTransaction: singleTx);
            var full = source.Tracks.Single(t => t.Track.Id == trackWithPoints).Points;
            var empty = source.Tracks.Single(t => t.Track.Id == emptyTrack).Points;
            var expected = store2.ListTrackPoints(trackWithPoints);

            Assert.Equal(515, full.Count);
            Assert.Equal(expected, full); // enumerator matches ListTrackPoints bit-for-bit across the 512 boundary
            Assert.Equal(expected[0], full[0]);
            Assert.Equal(expected[511], full[511]);
            Assert.Equal(expected[512], full[512]);
            Assert.Equal(expected[514], full[514]);
            Assert.Throws<ArgumentOutOfRangeException>(() => full[-1]);
            Assert.Throws<ArgumentOutOfRangeException>(() => full[515]);

            Assert.Empty(empty);
            Assert.Throws<ArgumentOutOfRangeException>(() => empty[0]);
        }
    }
}
