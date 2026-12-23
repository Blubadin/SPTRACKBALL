using System.Globalization;
using Microsoft.Data.Sqlite;
using Sptb.Analytics.Calibration;
using Sptb.Analytics.Projection;
using Sptb.Desktop.MatchSetup;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Tests.EventFill;

/// <summary>
/// T19b test data on a project that has a bound video and two teams: a match with a confirmed pitch, tracks with pitch positions, ball rows and a calibration
/// with its completed projection claim. The ball lies at (10, 20); track 0 (a confirmed home player) is 0.5 m from it, the others are far away.
/// Test code only: tracks and points are raw rows, as in <see cref="SyntheticMatchProject"/>.
/// </summary>
internal sealed class EventFillSeed
{
    public static readonly Guid Template = Guid.Parse("22222222-3333-4444-5555-666666666666");
    public const string Actor = "test";

    public required ProjectStore Store { get; init; }

    public required string Path { get; init; }

    public required VideoId VideoId { get; init; }

    public required Guid MatchId { get; init; }

    public required Guid Home { get; init; }

    public required Player Near { get; init; }

    public IReadOnlyList<Guid> Tracks { get; init; } = [];

    public static EventFillSeed Apply(ProjectStore store, string path, VideoId videoId, int trackCount = 2, long frames = 600, bool pitch = true, bool ball = true, bool calibrate = true)
    {
        var match = ActiveMatchResolver.Resolve(store.ListMatches());
        Guid home, away;
        if (match is null)
        {
            (home, away) = (Guid.NewGuid(), Guid.NewGuid());
            store.SaveTeam(Team(home, "Home FC"), Actor);
            store.SaveTeam(Team(away, "Away SC"), Actor);
        }
        else
        {
            (home, away) = (match.HomeTeamId, match.AwayTeamId);
        }

        var matchId = match?.Id ?? Guid.NewGuid();
        store.SaveMatch(new Match
        {
            Id = matchId,
            Title = "Home v Away",
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = Known.Of(105.0),
            PitchWidth = Known.Of(68.0),
            HomeTeamId = home,
            AwayTeamId = away,
        }, Actor);
        var near = Player(home, "Nearman", 9);
        store.SavePlayer(near, Actor);
        store.SaveTemplate(new CodeTemplate { Id = Template, Name = "Fill test", Level = TemplateLevel.Custom, Version = 1 }, [Button("PASS", false), Button("SHOT", true)], Actor);

        var tracks = Enumerable.Range(0, trackCount).Select(_ => Guid.NewGuid()).ToList();
        if (trackCount > 0) InsertTracks(path, videoId, tracks, frames, home, away, pitch);
        if (ball) InsertBall(path, videoId, frames);
        if (calibrate) store.SaveCalibration(Calibrate(store, videoId, frames), Actor);
        if (trackCount > 0) store.SetTrackIdentity(tracks[0], Known.Of(TrackRole.Player), Known.Of(home), Known.Of(near.Id), Actor);

        var seed = new EventFillSeed { Store = store, Path = path, VideoId = videoId, MatchId = matchId, Home = home, Near = near, Tracks = tracks };
        seed.ClaimProjection();
        return seed;
    }

    /// <summary>Claims the pitch positions as computed for the calibration and pitch size stored now.</summary>
    public void ClaimProjection()
    {
        var video = Store.GetVideo(VideoId)!;
        var match = ActiveMatchResolver.Resolve(Store.ListMatches())!;
        var projector = TrackPitchProjector.Create(Store.ListCalibrations(VideoId), match.PitchLength, match.PitchWidth, video.Width, video.Height);
        if (!Store.CompletePitchProjection(VideoId, projector.Fingerprint, 1, Store.GetTrackDataRevision(VideoId), Actor)) throw new InvalidOperationException("claim refused");
    }

    public static Player Player(Guid team, string name, int shirt) => new() { Id = Guid.NewGuid(), TeamId = team, DisplayName = name, ShirtNumber = Known.Of(shirt), Position = Known.Unknown<string>(UnknownReason.NotTagged) };

    public Event Add(long frame = 100, string code = "PASS", Func<Event, Event>? change = null)
    {
        var e = new Event
        {
            Id = Guid.NewGuid(),
            CommandId = Guid.NewGuid(),
            MatchId = MatchId,
            VideoId = VideoId,
            TemplateId = Template,
            TemplateVersion = 1,
            Code = code,
            Span = FrameSpan.Instant(frame),
            TeamId = Known.Of(Home),
            PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
            Location = Known.Unknown<PitchPoint>(UnknownReason.NotTagged),
            EndLocation = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
            Outcome = Known.Unknown<string>(UnknownReason.NotTagged),
            Descriptors = new Dictionary<string, string>(),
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
        e = change?.Invoke(e) ?? e;
        Store.CreateEvent(new CreateEventCommand(e.CommandId, Guid.NewGuid(), Actor, e));
        return Store.GetEvent(e.Id)!;
    }

    /// <summary>Every column of every event, and how many audit entries there are.</summary>
    public string Dump()
    {
        var text = new System.Text.StringBuilder();
        using var connection = Open(Path, SqliteOpenMode.ReadOnly);
        foreach (var sql in new[] { "select * from events order by id", "select count(*) from audit_entries" })
        {
            using var command = connection.CreateCommand();
#pragma warning disable CA2100 // constants above
            command.CommandText = sql;
#pragma warning restore CA2100
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                for (var i = 0; i < reader.FieldCount; i++) text.Append(reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)).Append('|');
                text.Append('\n');
            }
        }

        return text.ToString();
    }

    public string DumpEvents() => Dump()[..Dump().LastIndexOf('\n', Dump().Length - 2)];

    private static CodeButton Button(string code, bool requiresLocation) => new()
    {
        TemplateId = Template,
        Code = code,
        LabelTh = "ไทย " + code,
        LabelEn = "Label " + code,
        Kind = ButtonKind.Instant,
        LeadMs = 0,
        LagMs = 0,
        RequiresLocation = requiresLocation,
        AllowsEndLocation = false,
        Outcomes = [],
        Descriptors = [],
        SpadlType = Known.Unknown<string>(UnknownReason.NotTagged),
        Hotkey = null,
        PadBinding = null,
    };

    private static Team Team(Guid id, string name) => new()
    {
        Id = id,
        Name = name,
        ShortName = name[..3].ToUpperInvariant(),
        KitPrimary = Known.Of(new Rgb(200, 10, 10)),
        KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
        GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged),
        IsSavedForReuse = false,
    };

    /// <summary>The camera of <see cref="ProjectionKit"/> scaled to the video's picture.</summary>
    private static Domain.Calibration Calibrate(ProjectStore store, VideoId videoId, long frames)
    {
        var video = store.GetVideo(videoId)!;
        var scale = video.Width / (double)ProjectionKit.ImageWidth;
        var reference = ProjectionKit.Calibrate(videoId, 0, frames - 1);
        var pairs = reference.Pairs.Select(p => new CalibrationPair(new ImagePoint(p.Image.X * scale, p.Image.Y * scale), p.Pitch)).ToList();
        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(pairs, Known.Of(ImageSide.Left), Known.Of(105.0), Known.Of(68.0), video.Width, video.Height));
        if (!evaluation.IsValid) throw new InvalidOperationException("calibration: " + string.Join(",", evaluation.Issues));
        return reference with
        {
            Pairs = pairs,
            Homography = evaluation.HomographyValues,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = true,
        };
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static void InsertTracks(string path, VideoId video, List<Guid> ids, long frames, Guid home, Guid away, bool pitch)
    {
        using var connection = Open(path, SqliteOpenMode.ReadWrite);
        using var transaction = connection.BeginTransaction();
        var run = Guid.NewGuid().ToString("D");
        Exec(connection, transaction, "insert into cv_runs(id, video_id, manifest_json, contract_version, imported_at, imported_by, status, frames_start, frames_end, team_a, team_a_unk, team_b, team_b_unk) "
            + "values ($p0, $p1, '{}', 'cv-io-v1', $p2, 'test', 'Completed', 0, $p3, $p4, null, $p5, null)",
            run, video.Hex, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture), frames - 1, home.ToString("D"), away.ToString("D"));
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i].ToString("D");
            Exec(connection, transaction, "insert into tracks(id, video_id, cv_run_id, cv_track_id, is_pinned, needs_review, role, role_unk, team_id, team_id_unk, team_confidence, team_confidence_unk, "
                + "kit_l, kit_a, kit_b, kit_unk, player_id, player_id_unk, identity_source, source, confidence, confidence_unk) "
                + "values ($p0, $p1, $p2, $p3, 0, 0, 'Player', null, $p4, null, 0.9, null, null, null, null, 'NotTagged', null, 'NotTagged', 'Cv', 'Cv', null, 'NotApplicable')",
                id, video.Hex, run, i + 1, (i % 2 == 0 ? home : away).ToString("D"));
            var x = i == 0 ? 10.5 : 30 + (i * 3);
            Exec(connection, transaction, "with recursive f(n) as (select 0 union all select n + 1 from f where n + 1 < $p1) "
                + "insert into track_points(track_id, frame, x1, y1, x2, y2, foot_x, foot_y, pitch_x, pitch_y, pitch_unk, in_pitch, in_pitch_unk, source, confidence, confidence_unk) "
                + "select $p0, n, 100, 100, 130, 180, 115, 180, $p2, $p3, $p4, $p5, $p6, 'Cv', 0.9, null from f",
                id, frames, pitch ? x : null, pitch ? 20.0 : null, pitch ? null : "NoCalibration", pitch ? 1 : null, pitch ? null : "NotApplicable");
        }

        transaction.Commit();
    }

    private static void InsertBall(string path, VideoId video, long frames)
    {
        using var connection = Open(path, SqliteOpenMode.ReadWrite);
        using var transaction = connection.BeginTransaction();
        Exec(connection, transaction, "with recursive f(n) as (select 0 union all select n + 1 from f where n + 1 < $p1) "
            + "insert into ball_points(video_id, frame, state, state_unk, img_x, img_y, img_unk, pitch_x, pitch_y, pitch_unk, source, confidence, confidence_unk, cv_run_id) "
            + "select $p0, n, 'Visible', null, 500, 300, null, 10, 20, null, 'Cv', 0.9, null, null from f", video.Hex, frames);
        transaction.Commit();
    }

    private static void Exec(SqliteConnection connection, SqliteTransaction transaction, string sql, params object?[] values)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // test code: the SQL is a constant of this file
        command.CommandText = sql;
#pragma warning restore CA2100
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$p" + i.ToString(CultureInfo.InvariantCulture), values[i] ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
