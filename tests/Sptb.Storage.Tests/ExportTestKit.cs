using System.Globalization;
using System.Text;
using Parquet;
using Parquet.Schema;
using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Sptb.Storage.Export;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>The two statistics-library functions the export needs, built from the real Analytics code (the app does the same in Sptb.Desktop).</summary>
internal static class ExportKit
{
    public static ExportDerivations Derivations { get; } = new()
    {
        AttackNormalize = AttackNormalizer.Normalize,
        SpadlCategory = (type, code) =>
        {
            if (type.TryGetValue(out var t))
            {
                return SpadlTypeMap.TryGet(t, out var info) ? Known.Of(info.Category.ToString()) : Known.Unknown<string>(UnknownReason.NotApplicable);
            }

            return type.Reason == UnknownReason.Ambiguous && SpadlTypeMap.TryGetUnspecifiedSetPiece(code, out var unspecified)
                ? Known.Of(unspecified.Category.ToString())
                : Known.Unknown<string>(type.Reason!.Value);
        },
    };

    public static ExportRequest Request(string destination, Guid? match = null, bool csv = true, bool parquet = true, bool sportscode = true, bool deletedTracks = false) => new()
    {
        MatchId = match ?? Kit.MatchId,
        DestinationFolder = destination,
        Derivations = Derivations,
        Csv = csv,
        Parquet = parquet,
        Sportscode = sportscode,
        IncludeDeletedTracks = deletedTracks,
        AppVersion = "test-1.0",
        GitCommit = "0123456789abcdef",
    };
}

/// <summary>A table read back from a file: the header and the cells, each cell null (empty / null), long, double, bool or string.</summary>
internal sealed record ReadTable(string[] Columns, List<object?[]> Rows)
{
    /// <summary>The Parquet fields (null for a CSV table).</summary>
    public DataField[]? Fields { get; init; }

    public object? Cell(int row, string column) => Rows[row][Array.IndexOf(Columns, column)];
}

/// <summary>An independent CSV reader (RFC 4180, UTF-8 with BOM) so that the tests do not trust the writer's own code.</summary>
internal static class CsvReader
{
    public static ReadTable Read(string path, TableSpec? spec = null)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, $"{path} does not start with a UTF-8 BOM.");
        var text = new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var fieldStarted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(ch);
                }
            }
            else if (ch == '"' && !fieldStarted)
            {
                quoted = true;
                fieldStarted = true;
            }
            else if (ch == ',')
            {
                record.Add(field.ToString());
                field.Clear();
                fieldStarted = false;
            }
            else if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                record.Add(field.ToString());
                field.Clear();
                fieldStarted = false;
                records.Add(record);
                record = [];
                i++;
            }
            else
            {
                field.Append(ch);
                fieldStarted = true;
            }
        }

        Assert.False(quoted, "unterminated quote");
        Assert.True(record.Count == 0 && field.Length == 0, "the file must end with CRLF");
        var header = records[0].ToArray();
        var rows = new List<object?[]>();
        foreach (var r in records.Skip(1))
        {
            Assert.Equal(header.Length, r.Count);
            var cells = new object?[header.Length];
            for (var i = 0; i < header.Length; i++)
            {
                cells[i] = spec is null ? (r[i].Length == 0 ? null : r[i]) : Convert(spec.Columns[i], r[i]);
            }

            rows.Add(cells);
        }

        return new ReadTable(header, rows);
    }

    private static object? Convert(ColumnSpec column, string text)
    {
        if (text.Length == 0) return column.Type == ColType.String && column.Nullability == ColNullability.Never ? string.Empty : null;
        return column.Type switch
        {
            ColType.Int64 => long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture),
            ColType.Float64 => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture),
            ColType.Bool => text switch { "true" => true, "false" => false, _ => throw new FormatException(text) },
            _ => text,
        };
    }
}

/// <summary>An independent Parquet reader (Parquet.Net) that gives the same cell types as <see cref="CsvReader"/>.</summary>
internal static class ParquetTableReader
{
    public static async Task<ReadTable> ReadAsync(string path)
    {
        await using var reader = await ParquetReader.CreateAsync(path);
        var fields = reader.Schema.GetDataFields();
        var rows = new List<object?[]>();
        for (var g = 0; g < reader.RowGroupCount; g++)
        {
            using var group = reader.OpenRowGroupReader(g);
            var count = checked((int)group.RowCount);
            var columns = new List<object?[]>();
            foreach (var field in fields)
            {
                columns.Add(await ReadColumnAsync(group, field, count));
            }

            for (var r = 0; r < count; r++)
            {
                rows.Add([.. columns.Select(c => c[r])]);
            }
        }

        return new ReadTable([.. fields.Select(f => f.Name)], rows) { Fields = fields };
    }

    private static async Task<object?[]> ReadColumnAsync(ParquetRowGroupReader group, DataField field, int count)
    {
        var type = field.ClrType == typeof(ReadOnlyMemory<char>) ? typeof(string) : field.ClrType;
        if (type == typeof(long)) return await Struct<long>(group, field, count);
        if (type == typeof(double)) return await Struct<double>(group, field, count);
        if (type == typeof(bool)) return await Struct<bool>(group, field, count);
        if (type == typeof(string))
        {
            var strings = new string?[count];
            await group.ReadAsync(field, strings.AsMemory());
            return [.. strings];
        }

        throw new NotSupportedException($"column {field.Name} has the type {field.ClrType}");
    }

    private static async Task<object?[]> Struct<T>(ParquetRowGroupReader group, DataField field, int count)
        where T : struct
    {
        if (field.IsNullable)
        {
            var nullable = new T?[count];
            await group.ReadAsync<T>(field, (Memory<T?>)nullable);
            return [.. nullable.Select(v => (object?)v)];
        }

        var plain = new T[count];
        await group.ReadAsync<T>(field, (Memory<T>)plain);
        return [.. plain.Select(v => (object?)v)];
    }
}

/// <summary>A small synthetic project that has every kind of value and every kind of UNKNOWN the export has to carry (T23 acceptance 2 and 3).</summary>
internal sealed class ExportProject : IDisposable
{
    public static readonly VideoId VideoB = VideoId.Parse(new string('b', 64));
    public static readonly Guid Other = Guid.Parse("00000000-0000-0000-0000-0000000000c3");
    public static readonly Guid Template2 = Guid.Parse("00000000-0000-0000-0000-0000000000f2");
    public static readonly Guid PlayerAlice = Guid.Parse("00000000-0000-0000-0000-00000000d001");
    public static readonly Guid PlayerBob = Guid.Parse("00000000-0000-0000-0000-00000000d002");
    public static readonly Guid PlayerGk = Guid.Parse("00000000-0000-0000-0000-00000000d003");
    public static readonly Guid ShotA = Guid.Parse("00000000-0000-0000-0000-00000000e001");
    public static readonly Guid ShotB = Guid.Parse("00000000-0000-0000-0000-00000000e002");
    public static readonly Guid PassAway = Guid.Parse("00000000-0000-0000-0000-00000000e003");
    public static readonly Guid CornerHome = Guid.Parse("00000000-0000-0000-0000-00000000e004");
    public static readonly Guid Possession = Guid.Parse("00000000-0000-0000-0000-00000000e005");
    public static readonly Guid Inferred = Guid.Parse("00000000-0000-0000-0000-00000000e006");
    public static readonly Guid OnVideoB = Guid.Parse("00000000-0000-0000-0000-00000000e007");
    public static readonly Guid ByOtherTeam = Guid.Parse("00000000-0000-0000-0000-00000000e008");
    public static readonly Guid Deleted = Guid.Parse("00000000-0000-0000-0000-00000000e009");
    public static readonly Guid Tricky = Guid.Parse("00000000-0000-0000-0000-00000000e00a");
    public static readonly Guid Ghost = Guid.Parse("00000000-0000-0000-0000-00000000e00b");
    public static readonly Guid PlaylistId = Guid.Parse("00000000-0000-0000-0000-00000000a0a0");

    private ExportProject(TempFolder temp, ProjectStore store)
    {
        Temp = temp;
        Store = store;
    }

    public TempFolder Temp { get; }

    public ProjectStore Store { get; }

    public static async Task<ExportProject> CreateAsync(bool pitchLengthKnown = true)
    {
        var temp = new TempFolder();
        var store = ProjectStore.Create(temp.File("export.sptb"));
        var p = new ExportProject(temp, store);
        await p.BuildAsync(pitchLengthKnown);
        return p;
    }

    private static CodeButton Button(string code, string en, string th, ButtonKind kind, Known<string> spadl, int lead = 5000, int lag = 3000) => new()
    {
        TemplateId = Template2, Code = code, LabelTh = th, LabelEn = en, Kind = kind, LeadMs = lead, LagMs = lag, RequiresLocation = true, AllowsEndLocation = true,
        Outcomes = ["ok"], Descriptors = ["note", "zone"], SpadlType = spadl, Hotkey = null, PadBinding = null,
    };

    private static Event Make(Guid id, string code, long start, long? end = null, Guid? team = null, VideoId? video = null, Guid? template = null) =>
        Kit.Event(id, Guid.NewGuid(), start) with
        {
            Code = code,
            Span = new FrameSpan(start, end ?? start),
            TeamId = team is { } t ? Known.Of(t) : Known.Unknown<Guid>(UnknownReason.NotTagged),
            VideoId = video ?? Kit.VideoId,
            TemplateId = template ?? Kit.TemplateId,
        };

    private async Task BuildAsync(bool pitchLengthKnown)
    {
        const string actor = Kit.Actor;
        Kit.Seed(Store);
        if (pitchLengthKnown)
        {
            var match = Store.GetMatch(Kit.MatchId)!;
            Store.SaveMatch(match with { PitchLength = Known.Of(105.0) }, actor);
        }

        Store.SaveTeam(Kit.Team(Other, "Others FC") with { KitPrimary = Known.Unknown<Rgb>(UnknownReason.NotTagged) }, actor);
        Store.SaveTemplate(new CodeTemplate { Id = Template2, Name = "Research", Level = TemplateLevel.Research, Version = 1 },
        [
            Button("PASS", "Pass", "ส่งบอล", ButtonKind.Instant, Known.Of("pass")),
            Button("CORNER", "Corner", "เตะมุม", ButtonKind.Instant, Known.Unknown<string>(UnknownReason.Ambiguous)),
            Button("POSSESSION", "Possession", "ครองบอล", ButtonKind.Duration, Known.Unknown<string>(UnknownReason.NotApplicable), 0, 0),
        ], actor);

        Store.BindVideo(new VerifiedVideo(VideoB, 1280, 720, 600, new string('2', 64), 1, 30000, 30000, 1001, false, TimeSpan.FromSeconds(20).Ticks, Known.Of(600L)), @"C:\video\b.mp4", actor);

        Store.SavePeriod(new Period { MatchId = Kit.MatchId, Index = 1, VideoId = Kit.VideoId, Span = new KnownFrameSpan(Known.Of(0L), Known.Of(479L)) }, actor);
        Store.SavePeriod(new Period { MatchId = Kit.MatchId, Index = 2, VideoId = Kit.VideoId, Span = new KnownFrameSpan(Known.Of(500L), Known.Of(959L)) }, actor);
        Store.SavePeriod(new Period { MatchId = Kit.MatchId, Index = 3, VideoId = VideoB, Span = new KnownFrameSpan(Known.Unknown<long>(UnknownReason.NotTagged), Known.Unknown<long>(UnknownReason.NotTagged)) }, actor);
        Store.SaveAttackingDirection(new AttackingDirection { MatchId = Kit.MatchId, PeriodIndex = 1, TeamId = Kit.Home, Direction = Known.Of(PlayDirection.TowardG2) }, actor);
        Store.SaveAttackingDirection(new AttackingDirection { MatchId = Kit.MatchId, PeriodIndex = 2, TeamId = Kit.Home, Direction = Known.Of(PlayDirection.TowardG1) }, actor);
        Store.SaveAttackingDirection(new AttackingDirection { MatchId = Kit.MatchId, PeriodIndex = 1, TeamId = Kit.Away, Direction = Known.Of(PlayDirection.TowardG1) }, actor);
        Store.SaveAttackingDirection(new AttackingDirection { MatchId = Kit.MatchId, PeriodIndex = 2, TeamId = Kit.Away, Direction = Known.Unknown<PlayDirection>(UnknownReason.Ambiguous) }, actor);

        Store.SavePlayer(new Player { Id = PlayerAlice, TeamId = Kit.Home, DisplayName = "Alice", ShirtNumber = Known.Of(9), Position = Known.Of("FW") }, actor);
        Store.SavePlayer(new Player { Id = PlayerBob, TeamId = Kit.Home, DisplayName = "สมชาย, \"บ๊อบ\"", ShirtNumber = Known.Unknown<int>(UnknownReason.NotTagged), Position = Known.Unknown<string>(UnknownReason.NotTagged) }, actor);
        Store.SavePlayer(new Player { Id = PlayerGk, TeamId = Kit.Away, DisplayName = "Gina", ShirtNumber = Known.Of(1), Position = Known.Of("GK") }, actor);

        void Create(Event e) => Assert.Equal(CommandOutcome.Applied, Store.CreateEvent(Kit.Create(e)));
        Create(Make(ShotA, "SHOT", 100, team: Kit.Home) with { Location = Known.Of(new PitchPoint(90, 30)), LocationSource = Known.Of(Source.Human), PlayerId = Known.Of(PlayerAlice) });
        Create(Make(ShotB, "SHOT", 600, team: Kit.Home) with { Location = Known.Of(new PitchPoint(10, 20)), LocationSource = Known.Of(Source.Human), Outcome = Known.Unknown<string>(UnknownReason.NotTagged), TimeQuality = Known.Of(TimeQuality.FrameVerified) });
        Create(Make(PassAway, "PASS", 200, team: Kit.Away, template: Template2) with
        {
            Location = Known.Of(new PitchPoint(20, 30)), EndLocation = Known.Of(new PitchPoint(40, 35)), LocationSource = Known.Of(Source.Human), PlayerId = Known.Of(PlayerGk), Outcome = Known.Of("ok"),
        });
        Create(Make(CornerHome, "CORNER", 300, team: Kit.Home, template: Template2) with { Outcome = Known.Unknown<string>(UnknownReason.NotTagged) });
        Create(Make(Possession, "POSSESSION", 100, 140, template: Template2));
        var track = Guid.Parse("00000000-0000-0000-0000-0000000f0f0f");
        Create(Make(Inferred, "SHOT", 970, team: Kit.Home) with
        {
            Location = Known.Of(new PitchPoint(52.5, 34)), LocationSource = Known.Of(Source.Inferred), LocationTrackId = Known.Of(track), LocationFrame = Known.Of(968L), LocationConfidence = Known.Of(0.8),
            Source = Source.Cv, Confidence = Known.Of(0.6),
        });
        Create(Make(OnVideoB, "SHOT", 10, team: Kit.Away, video: VideoB));
        Create(Make(ByOtherTeam, "SHOT", 50, team: Other));
        Create(Make(Deleted, "SHOT", 60, team: Kit.Home));
        Assert.Equal(CommandOutcome.Applied, Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), actor, Deleted)));
        Create(Make(Tricky, "SHOT", 70, team: Kit.Home) with
        {
            Outcome = Known.Of("a,b \"q\"\r\nline ไทย"),
            Descriptors = new Dictionary<string, string> { ["zone"] = "<left>", ["note"] = "x & y \u0001 ok", ["foot"] = "ซ้าย" },
        });

        Create(Make(Ghost, "GHOST", 80, team: Kit.Home)); // its button is not in the template version it names: label and category become UNKNOWN(MissingData)

        Assert.Equal(CommandOutcome.Applied, Store.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), actor, PlaylistId, "Highlights")));
        Assert.Equal(CommandOutcome.Applied, Store.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), actor, PlaylistId, [ShotA, PassAway])));

        // CV run on video A: tracks 1 and 2 have a team, track 4 has none, track 3 is deleted by a person afterwards; ball with all three states.
        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 199, 100, 200), .. CvRunBuilder.Walk(2, 100, 399, 300, 250, 0.5f), .. CvRunBuilder.Walk(3, 0, 49, 10, 10), .. CvRunBuilder.Walk(4, 500, 519, 50, 60)],
            Teams = [new TeamRow(1, "player", "a"), new TeamRow(2, "goalkeeper", "b"), new TeamRow(3, "referee", "none")],
            Ball = [new BallRow(0, "visible", 500, 300), new BallRow(1, "not_visible", null, null), new BallRow(2, "unknown", null, null), new BallRow(30, "visible", 520.5f, 310.25f)],
            Models = [new Dictionary<string, object> { ["name"] = "yolox-m", ["onnx_sha256"] = new string('a', 64), ["source_sha256"] = new string('b', 64), ["weights_license"] = "Apache-2.0" }],
            Runtime = new Dictionary<string, object> { ["python"] = "3.12.10", ["device"] = "dml", ["providers"] = new[] { "DmlExecutionProvider", "CPUExecutionProvider" } },
        };
        await Store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(Temp.File("cvrun")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), actor);
        var tracks = Store.ListTracks(Kit.VideoId).ToDictionary(t => t.CvTrackId!.Value, t => t);
        Store.DeleteTrack(new DeleteTrackCommand(Guid.NewGuid(), Guid.NewGuid(), actor, tracks[3].Id));

        var firstPoints = Store.ListTrackPoints(tracks[1].Id).Take(30).ToList();
        var updates = firstPoints.Select((pt, i) => i % 5 == 4
            ? new PitchUpdate(pt.TrackId, pt.Frame, pt.Foot, Known.Unknown<PitchPoint>(UnknownReason.Ambiguous), Known.Unknown<bool>(UnknownReason.Ambiguous))
            : new PitchUpdate(pt.TrackId, pt.Frame, pt.Foot, Known.Of(new PitchPoint(10.125 + i, 20.5 - i)), Known.Of(i % 2 == 0))).ToList();
        Store.UpdatePitchPositions(Kit.VideoId, updates);
        Assert.True(Store.CompletePitchProjection(Kit.VideoId, new string('c', 64), 30, Store.GetTrackDataRevision(Kit.VideoId), actor));

        Store.SaveCalibration(new Calibration
        {
            Id = Guid.Parse("00000000-0000-0000-0000-00000000ca01"), VideoId = Kit.VideoId, ValidSpan = new FrameSpan(0, 499), G1Side = Known.Of(ImageSide.Left),
            Pairs = [new CalibrationPair(new ImagePoint(10.5, 20.25), new PitchPoint(0, 0)), new CalibrationPair(new ImagePoint(1900, 30), new PitchPoint(105, 0)), new CalibrationPair(new ImagePoint(1800, 1000), new PitchPoint(105, 68)),
                new CalibrationPair(new ImagePoint(20, 1000), new PitchPoint(0, 68)), new CalibrationPair(new ImagePoint(960, 540), new PitchPoint(52.5, 34), IsCheck: true)],
            Homography = [0.05, 0.001, -0.5, 0.002, 0.06, -1.25, 0.00001, 0.00002, 1], ReprojectionErrorPx = Known.Of(1.5), CheckErrorM = Known.Of(0.25), IsValid = true, ConfirmedBy = Known.Of("user"),
        }, actor);
        Store.SaveCalibration(new Calibration
        {
            Id = Guid.Parse("00000000-0000-0000-0000-00000000ca02"), VideoId = Kit.VideoId, ValidSpan = new FrameSpan(500, 999), G1Side = Known.Unknown<ImageSide>(UnknownReason.NotTagged),
            Pairs = [new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(3, 4))], Homography = [0, 0, 0, 0, 0, 0, 0, 0, 0],
            ReprojectionErrorPx = Known.Unknown<double>(UnknownReason.NotApplicable), CheckErrorM = Known.Unknown<double>(UnknownReason.NotObserved), IsValid = false, ConfirmedBy = Known.Unknown<string>(UnknownReason.NotTagged),
        }, actor);
    }

    public string Folder(string name) => Temp.File(name);

    public ExportResult Export(string name, bool csv = true, bool parquet = true, bool sportscode = true, bool deletedTracks = false, IProgress<ExportProgress>? progress = null, CancellationToken ct = default) =>
        Store.ExportData(ExportKit.Request(Folder(name), csv: csv, parquet: parquet, sportscode: sportscode, deletedTracks: deletedTracks), progress, ct);

    public void Dispose()
    {
        Store.Dispose();
        Temp.Dispose();
    }
}
