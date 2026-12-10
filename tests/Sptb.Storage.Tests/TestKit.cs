using System.Text.Json;
using Parquet;
using Parquet.Schema;
using Sptb.Domain;

namespace Sptb.Storage.Tests;

/// <summary>A temp folder for one test (deleted at Dispose). Lives under %TEMP%, which is local on the test machines (not OneDrive).</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sptb-t06-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A killed child may still be releasing a handle; the OS temp cleanup removes the rest.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Fixed test data: one video, two teams, one match, one template.</summary>
internal static class Kit
{
    public const string Actor = "test";
    public const string PtsSha = "1111111111111111111111111111111111111111111111111111111111111111";
    public static readonly VideoId VideoId = VideoId.Parse("abababababababababababababababababababababababababababababababab");
    public static readonly Guid Home = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    public static readonly Guid Away = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    public static readonly Guid MatchId = Guid.Parse("00000000-0000-0000-0000-00000000c0de");
    public static readonly Guid TemplateId = Guid.Parse("00000000-0000-0000-0000-0000000000ff");
    public const long FrameCount = 1000;
    public const int Width = 1920;
    public const int Height = 1080;

    public static VerifiedVideo Verified(long? decoded = FrameCount, string ptsSha = PtsSha, VideoId? id = null, int width = Width, long frameCount = FrameCount) =>
        new(id ?? VideoId, width, Height, frameCount, ptsSha, 1, 12800, 25, 1, true, TimeSpan.FromSeconds(40).Ticks,
            decoded is { } d ? Known.Of(d) : Known.Unknown<long>(UnknownReason.NotObserved));

    public static Team Team(Guid id, string name) => new()
    {
        Id = id,
        Name = name,
        ShortName = name[..3],
        KitPrimary = Known.Of(new Rgb(200, 10, 10)),
        KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
        GoalkeeperKit = Known.Of(new Rgb(0, 200, 0)),
        IsSavedForReuse = true,
    };

    /// <summary>Video, teams, match and template: what an event needs.</summary>
    public static void Seed(ProjectStore store)
    {
        store.BindVideo(Verified(), @"C:\video\match.mp4", Actor);
        store.SaveTeam(Team(Home, "Home United"), Actor);
        store.SaveTeam(Team(Away, "Away Rovers"), Actor);
        store.SaveMatch(new Match
        {
            Id = MatchId,
            Title = "Home v Away",
            Date = Known.Of(new DateOnly(2026, 12, 1)),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Of("Stadium"),
            PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
            PitchWidth = Known.Of(68.0),
            HomeTeamId = Home,
            AwayTeamId = Away,
        }, Actor);
        store.SaveTemplate(new CodeTemplate { Id = TemplateId, Name = "Basic", Level = TemplateLevel.Basic, Version = 1 },
            [
                new CodeButton
                {
                    TemplateId = TemplateId, Code = "SHOT", LabelTh = "ยิง", LabelEn = "Shot", Kind = ButtonKind.Instant, LeadMs = 5000, LagMs = 3000,
                    RequiresLocation = true, AllowsEndLocation = false, Outcomes = ["goal", "saved"], Descriptors = ["foot"], SpadlType = Known.Of("shot"),
                    Hotkey = "S", PadBinding = "A",
                },
            ], Actor);
    }

    public static Event Event(Guid? id = null, Guid? commandId = null, long frame = 100) => new()
    {
        Id = id ?? Guid.NewGuid(),
        CommandId = commandId ?? Guid.NewGuid(),
        MatchId = MatchId,
        VideoId = VideoId,
        TemplateId = TemplateId,
        TemplateVersion = 1,
        Code = "SHOT",
        Span = FrameSpan.Instant(frame),
        TeamId = Known.Of(Home),
        PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
        Location = Known.Unknown<PitchPoint>(UnknownReason.NotTagged),
        EndLocation = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
        Outcome = Known.Of("goal"),
        Descriptors = new Dictionary<string, string> { ["foot"] = "left" },
        TimeQuality = Known.Of(TimeQuality.VideoTagged),
        LocationSource = Known.Unknown<Source>(UnknownReason.NotTagged),
        LocationTrackId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
        LocationFrame = Known.Unknown<long>(UnknownReason.NotApplicable),
        LocationConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
        Source = Source.Human,
        Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
        CreatedBy = Actor,
        CreatedAt = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero),
    };

    public static CreateEventCommand Create(Event e, Guid? group = null) => new(e.CommandId, group ?? Guid.NewGuid(), Actor, e);
}

/// <summary>One tracks row of a synthetic CV run.</summary>
internal sealed record TrackRow(long TrackId, long Frame, float X1, float Y1, float X2, float Y2, float Confidence = 0.9f, string Source = "cv", bool? InPitch = true);

/// <summary>One teams row.</summary>
internal sealed record TeamRow(long TrackId, string Role, string Team, float Confidence = 0.8f);

/// <summary>One ball row.</summary>
internal sealed record BallRow(long Frame, string State, float? X, float? Y, float Confidence = 0.7f, string Source = "cv");

/// <summary>Writes a synthetic cv-io-v1 result folder (manifest.json + part Parquet files) with Parquet.Net, the way the CV process lays it out (§6, §7).</summary>
internal sealed record CvRunBuilder
{
    public string Contract { get; init; } = "cv-io-v1";

    public string Status { get; init; } = "completed";

    public string VideoId { get; init; } = Kit.VideoId.Hex;

    public long Width { get; init; } = Kit.Width;

    public long Height { get; init; } = Kit.Height;

    public long IndexFrameCount { get; init; } = Kit.FrameCount;

    public long? DecodedFrameCount { get; init; } = Kit.FrameCount;

    public string PtsSha256 { get; init; } = Kit.PtsSha;

    public long FramesStart { get; init; }

    public long FramesEnd { get; init; } = Kit.FrameCount - 1;

    public List<TrackRow> Tracks { get; init; } = [];

    public List<TeamRow> Teams { get; init; } = [];

    public List<BallRow> Ball { get; init; } = [];

    /// <summary>Tracks rows per part (cv-io-v1 writes several parts).</summary>
    public int RowsPerPart { get; init; } = 50;

    /// <summary>The <c>models</c> list of the manifest (default: empty, as before).</summary>
    public object[] Models { get; init; } = [];

    /// <summary>The <c>config_effective</c> object of the manifest (T23 privacy tests put paths in it).</summary>
    public Dictionary<string, object> Config { get; init; } = new() { ["detector"] = "synthetic" };

    /// <summary>The <c>runtime</c> object of the manifest (default: only the Python version, as before).</summary>
    public Dictionary<string, object> Runtime { get; init; } = new() { ["python"] = "3.12.10" };

    /// <summary>Writes track x1 as float64 instead of float32 (contract violation).</summary>
    public bool WrongTypeX1 { get; init; }

    public async Task<string> WriteAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        var trackParts = new List<string>();
        var ordered = Tracks.OrderBy(r => r.Frame).ThenBy(r => r.TrackId).ToList();
        for (var i = 0; i * RowsPerPart < Math.Max(1, ordered.Count); i++)
        {
            var name = $"part-{i:D5}.parquet";
            await WriteTracksAsync(Path.Combine(folder, "tracks", name), ordered.Skip(i * RowsPerPart).Take(RowsPerPart).ToList());
            trackParts.Add(name);
        }

        var teamParts = new List<string>();
        if (Teams.Count > 0)
        {
            await WriteTeamsAsync(Path.Combine(folder, "teams", "part-00000.parquet"), Teams);
            teamParts.Add("part-00000.parquet");
        }

        var ballParts = new List<string>();
        if (Ball.Count > 0)
        {
            await WriteBallAsync(Path.Combine(folder, "ball", "part-00000.parquet"), Ball);
            ballParts.Add("part-00000.parquet");
        }

        var manifest = new Dictionary<string, object?>
        {
            ["contract"] = Contract,
            ["status"] = Status,
            ["video"] = new Dictionary<string, object?>
            {
                ["path"] = @"C:\video\match.mp4",
                ["video_id"] = VideoId,
                ["width"] = Width,
                ["height"] = Height,
                ["time_base"] = new[] { 1, 12800 },
                ["index_frame_count"] = IndexFrameCount,
                ["decoded_frame_count"] = DecodedFrameCount,
                ["pts_sha256"] = PtsSha256,
                ["fps_num"] = 25,
                ["fps_den"] = 1,
            },
            ["frames_done"] = new Dictionary<string, long> { ["start"] = FramesStart, ["end"] = FramesEnd },
            ["parts"] = new Dictionary<string, object> { ["detections"] = Array.Empty<string>(), ["tracks"] = trackParts, ["teams"] = teamParts, ["ball"] = ballParts },
            ["config_effective"] = Config,
            ["models"] = Models,
            ["runtime"] = Runtime,
            ["timing"] = new Dictionary<string, object> { ["elapsed_s"] = 0, ["fps"] = 0 },
            ["created_at"] = "2026-12-02T00:00:00Z",
        };
        await File.WriteAllTextAsync(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(manifest));
        return folder;
    }

    private async Task WriteTracksAsync(string path, List<TrackRow> rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        DataField x1 = WrongTypeX1 ? new DataField<double>("x1") : new DataField<float>("x1");
        var fields = new DataField[]
        {
            new DataField<long>("track_id"), new DataField<long>("frame"), x1, new DataField<float>("y1"), new DataField<float>("x2"), new DataField<float>("y2"),
            new DataField<float>("foot_x"), new DataField<float>("foot_y"), new DataField<float>("confidence"), new DataField<string>("source"),
            new DataField<bool?>("in_pitch"), new DataField<string>("extra_future_column"),
        };
        await using var stream = File.Create(path);
        await using var writer = await ParquetWriter.CreateAsync(new ParquetSchema(fields), stream);
        using var group = writer.CreateRowGroup();
        await group.WriteAsync<long>(fields[0], rows.Select(r => r.TrackId).ToArray().AsMemory());
        await group.WriteAsync<long>(fields[1], rows.Select(r => r.Frame).ToArray().AsMemory());
        if (WrongTypeX1) await group.WriteAsync<double>(fields[2], rows.Select(r => (double)r.X1).ToArray().AsMemory());
        else await group.WriteAsync<float>(fields[2], rows.Select(r => r.X1).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[3], rows.Select(r => r.Y1).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[4], rows.Select(r => r.X2).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[5], rows.Select(r => r.Y2).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[6], rows.Select(r => (r.X1 + r.X2) / 2).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[7], rows.Select(r => r.Y2).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[8], rows.Select(r => r.Confidence).ToArray().AsMemory());
        await group.WriteAsync(fields[9], rows.Select(r => r.Source).ToArray());
        await group.WriteAsync<bool>(fields[10], rows.Select(r => r.InPitch).ToArray().AsMemory());
        await group.WriteAsync(fields[11], rows.Select(_ => "ignored").ToArray());
    }

    private static async Task WriteTeamsAsync(string path, List<TeamRow> rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fields = new DataField[]
        {
            new DataField<long>("track_id"), new DataField<string>("role"), new DataField<string>("team"), new DataField<float?>("team_confidence"),
            new DataField<string>("team_source"), new DataField<float?>("colour_l"), new DataField<float?>("colour_a"), new DataField<float?>("colour_b"),
        };
        await using var stream = File.Create(path);
        await using var writer = await ParquetWriter.CreateAsync(new ParquetSchema(fields), stream);
        using var group = writer.CreateRowGroup();
        await group.WriteAsync<long>(fields[0], rows.Select(r => r.TrackId).ToArray().AsMemory());
        await group.WriteAsync(fields[1], rows.Select(r => r.Role).ToArray());
        await group.WriteAsync(fields[2], rows.Select(r => r.Team).ToArray());
        await group.WriteAsync<float>(fields[3], rows.Select(r => (float?)r.Confidence).ToArray().AsMemory());
        await group.WriteAsync(fields[4], rows.Select(_ => "cv").ToArray());
        await group.WriteAsync<float>(fields[5], rows.Select(_ => (float?)50f).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[6], rows.Select(_ => (float?)10f).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[7], rows.Select(_ => (float?)-5f).ToArray().AsMemory());
    }

    private static async Task WriteBallAsync(string path, List<BallRow> rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fields = new DataField[]
        {
            new DataField<long>("frame"), new DataField<string>("state"), new DataField<float?>("x"), new DataField<float?>("y"), new DataField<float>("confidence"),
            new DataField<string>("source"),
        };
        await using var stream = File.Create(path);
        await using var writer = await ParquetWriter.CreateAsync(new ParquetSchema(fields), stream);
        using var group = writer.CreateRowGroup();
        await group.WriteAsync<long>(fields[0], rows.Select(r => r.Frame).ToArray().AsMemory());
        await group.WriteAsync(fields[1], rows.Select(r => r.State).ToArray());
        await group.WriteAsync<float>(fields[2], rows.Select(r => r.X).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[3], rows.Select(r => r.Y).ToArray().AsMemory());
        await group.WriteAsync<float>(fields[4], rows.Select(r => r.Confidence).ToArray().AsMemory());
        await group.WriteAsync(fields[5], rows.Select(r => r.Source).ToArray());
    }

    /// <summary>A straight-moving player box: one row per frame in [from, to].</summary>
    public static IEnumerable<TrackRow> Walk(long trackId, long from, long to, float x, float y, float dx = 1f) =>
        Enumerable.Range(0, (int)(to - from + 1)).Select(i => new TrackRow(trackId, from + i, x + (dx * i), y, x + (dx * i) + 40, y + 100));
}
