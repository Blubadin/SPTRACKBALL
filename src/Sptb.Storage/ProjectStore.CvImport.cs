using System.Globalization;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.CvImport;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Which project team the CV labels <c>a</c> / <c>b</c> stand for (the app decided it when it wrote the CV config, cv-io-v1 §2).</summary>
/// <param name="TeamA">Team for label <c>a</c>.</param>
/// <param name="TeamB">Team for label <c>b</c>.</param>
public sealed record CvTeamMapping(Known<Guid> TeamA, Known<Guid> TeamB);

/// <summary>What one CV import did.</summary>
public sealed record CvImportResult
{
    /// <summary>The new run.</summary>
    public required Guid CvRunId { get; init; }

    /// <summary>Completed or Cancelled (only <see cref="FramesReplaced"/> imported).</summary>
    public required CvRunStatus Status { get; init; }

    /// <summary>Frames whose CV data were replaced (all frames for a completed run, <c>frames_done</c> for a cancelled one).</summary>
    public required FrameSpan FramesReplaced { get; init; }

    /// <summary>Tracks created from this run.</summary>
    public required int TracksAdded { get; init; }

    /// <summary>Track points created from this run.</summary>
    public required long PointsAdded { get; init; }

    /// <summary>Unpinned CV tracks of earlier runs removed (whole or within the frames replaced).</summary>
    public required int OldTracksRemoved { get; init; }

    /// <summary>Pinned tracks kept unchanged.</summary>
    public required int PinnedTracksKept { get; init; }

    /// <summary>Ball points written.</summary>
    public required long BallPointsAdded { get; init; }

    /// <summary>Pinned tracks with exactly one clear match in this run (proposal waiting for a person).</summary>
    public required int IdentityProposals { get; init; }

    /// <summary>Pinned tracks flagged "needs review" (no match or more than one).</summary>
    public required int TracksFlaggedForReview { get; init; }

    /// <summary>Events whose inferred location pointed at a removed track: location set to UNKNOWN(MissingData) and queued for T19.</summary>
    public required IReadOnlyList<Guid> EventsRelocationQueued { get; init; }
}

/// <summary>CV import (cv-io-v1 §6, §9; domain-v1 §6 "people win over CV").</summary>
public sealed partial class ProjectStore
{
    private const double MinMeanIoU = 0.5;
    private const double MinOverlapShare = 0.5;

    private static readonly Dictionary<string, PartColumnType> TrackColumns = new(StringComparer.Ordinal)
    {
        ["track_id"] = PartColumnType.Int64,
        ["frame"] = PartColumnType.Int64,
        ["x1"] = PartColumnType.Float32,
        ["y1"] = PartColumnType.Float32,
        ["x2"] = PartColumnType.Float32,
        ["y2"] = PartColumnType.Float32,
        ["foot_x"] = PartColumnType.Float32,
        ["foot_y"] = PartColumnType.Float32,
        ["confidence"] = PartColumnType.Float32,
        ["source"] = PartColumnType.Utf8,
        ["in_pitch"] = PartColumnType.Bool,
    };

    private static readonly Dictionary<string, PartColumnType> TeamColumns = new(StringComparer.Ordinal)
    {
        ["track_id"] = PartColumnType.Int64,
        ["role"] = PartColumnType.Utf8,
        ["team"] = PartColumnType.Utf8,
        ["team_confidence"] = PartColumnType.Float32,
        ["team_source"] = PartColumnType.Utf8,
        ["colour_l"] = PartColumnType.Float32,
        ["colour_a"] = PartColumnType.Float32,
        ["colour_b"] = PartColumnType.Float32,
    };

    private static readonly Dictionary<string, PartColumnType> BallColumns = new(StringComparer.Ordinal)
    {
        ["frame"] = PartColumnType.Int64,
        ["state"] = PartColumnType.Utf8,
        ["x"] = PartColumnType.Float32,
        ["y"] = PartColumnType.Float32,
        ["confidence"] = PartColumnType.Float32,
        ["source"] = PartColumnType.Utf8,
    };

    /// <summary>
    /// Imports one CV result folder (<c>--out</c> of <c>sptb-cv run</c>). Everything is checked BEFORE anything is written; any failure refuses the whole run
    /// and leaves the project unchanged:
    /// <list type="number">
    /// <item>manifest: contract major 1; status completed or cancelled (failed/running refused).</item>
    /// <item><c>video_id</c>, <c>width</c>/<c>height</c>, <c>index_frame_count</c>, <c>pts_sha256</c> equal the verified video and the bound video.</item>
    /// <item>decoded frame count: the app's <see cref="VerifiedVideo.DecodedFrameCount"/>, or else the manifest's <c>decoded_frame_count</c>, must be known and
    /// equal <c>index_frame_count</c> (T06 item 5).</item>
    /// <item>every listed part exists and has the contract columns and values; every row is inside <c>frames_done</c>.</item>
    /// </list>
    /// Then, in ONE transaction: new run, old unpinned CV tracks replaced (all frames for a completed run, only <c>frames_done</c> for a cancelled one),
    /// pinned tracks and every <c>Source=Human</c> row untouched, identity proposals / review flags for pinned tracks, inferred event locations that
    /// pointed at removed tracks set to UNKNOWN(MissingData) and queued, one audit row.
    /// </summary>
    public async Task<CvImportResult> ImportCvRunAsync(VerifiedVideo video, string outDir, CvTeamMapping mapping, string actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(mapping);
        RequireActor(actor);
        if (string.IsNullOrWhiteSpace(outDir) || !Path.IsPathFullyQualified(outDir) || !Directory.Exists(outDir))
            throw new StorageException(StorageErrorCodes.CvManifestUnreadable, "The CV result folder must be an existing absolute folder.");
        var manifestPath = Path.Combine(outDir, "manifest.json");
        if (!File.Exists(manifestPath)) throw new StorageException(StorageErrorCodes.CvManifestUnreadable, "The CV result folder has no manifest.json.");
        var manifest = CvManifest.Parse(await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false));

        var status = CheckManifest(manifest, video);
        var bound = GetVideo(video.Id) ?? throw new StorageException(StorageErrorCodes.VideoNotBound, "The video of this CV run is not bound to the project.");
        RequireSameIndex(bound, video);
        var framesDone = new FrameSpan(manifest.FramesStart, manifest.FramesEnd);

        var tracks = await PartTable.ReadAllAsync(Path.Combine(outDir, "tracks"), manifest.TrackParts, TrackColumns, cancellationToken).ConfigureAwait(false);
        var teams = await PartTable.ReadAllAsync(Path.Combine(outDir, "teams"), manifest.TeamParts, TeamColumns, cancellationToken).ConfigureAwait(false);
        var ball = await PartTable.ReadAllAsync(Path.Combine(outDir, "ball"), manifest.BallParts, BallColumns, cancellationToken).ConfigureAwait(false);
        var newTracks = BuildTracks(tracks, teams, framesDone, video);
        var ballRows = BuildBall(ball, framesDone, video);
        cancellationToken.ThrowIfCancellationRequested();

        var replaced = status == CvRunStatus.Completed ? new FrameSpan(0, video.IndexFrameCount - 1) : framesDone;
        return _db.Write((c, t) => WriteImport(c, t, manifest, status, framesDone, replaced, video.Id, mapping, newTracks, ballRows, actor), afterCommit: () => BumpTrackDataRevision(video.Id.Hex));
    }

    /// <summary>CV runs imported for a video, oldest first.</summary>
    public IReadOnlyList<CvRun> ListCvRuns(VideoId videoId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from cv_runs where video_id = $p0 order by imported_at, id", videoId.Hex).Select(r => new CvRun
        {
            Id = r.Guid("id"),
            VideoId = VideoId.Parse(r.Str("video_id")),
            ManifestJson = r.Str("manifest_json"),
            ContractVersion = r.Str("contract_version"),
            ImportedAt = r.Time("imported_at"),
            Status = r.Enum<CvRunStatus>("status"),
            FramesDone = new FrameSpan(r.Long("frames_start"), r.Long("frames_end")),
            TeamA = r.Known("team_a", r.Guid),
            TeamB = r.Known("team_b", r.Guid),
        }).ToList());

    // ------------------------------------------------------------------ checks before writing

    private static CvRunStatus CheckManifest(CvManifest m, VerifiedVideo video)
    {
        if (m.ContractMajor != 1) throw new StorageException(StorageErrorCodes.CvContract, $"CV result contract '{m.Contract}' is not cv-io-v1; the whole run was refused.");
        var status = m.Status switch
        {
            "completed" => CvRunStatus.Completed,
            "cancelled" => CvRunStatus.Cancelled,
            _ => throw new StorageException(StorageErrorCodes.CvStatus, $"A CV run with status '{m.Status}' cannot be imported (only completed or cancelled)."),
        };
        if (!string.Equals(m.VideoId, video.Id.Hex, StringComparison.Ordinal))
            throw Mismatch("video_id differs from the verified video");
        if (m.Width != video.Width || m.Height != video.Height)
            throw Mismatch("width/height differ from the app's display size");
        if (m.IndexFrameCount != video.IndexFrameCount)
            throw Mismatch("index_frame_count differs from the app's frame index");
        if (!string.Equals(m.PtsSha256, video.PtsSha256, StringComparison.Ordinal))
            throw Mismatch("pts_sha256 differs from the app's frame index");

        // T06 item 5: frames really decoded end to end, by the app or by the CV run.
        if (video.DecodedFrameCount.TryGetValue(out var appDecoded))
        {
            if (appDecoded != video.IndexFrameCount) throw FrameCount("the app decoded a different number of frames than its index holds");
        }
        else if (m.DecodedFrameCount is null)
        {
            throw FrameCount("neither the app nor the CV run decoded the whole file (decoded_frame_count is null); run the app's decoded-frame check first");
        }

        if (m.DecodedFrameCount is { } cvDecoded && cvDecoded != m.IndexFrameCount)
            throw FrameCount("the CV run decoded a different number of frames than the index holds");
        if (m.FramesStart < 0 || m.FramesEnd < m.FramesStart || m.FramesEnd >= video.IndexFrameCount)
            throw PartTable.Invalid("frames_done is outside the video");
        // A completed run replaces every unpinned CV track of the video, so it must really cover the whole video (review S2).
        if (status == CvRunStatus.Completed && (m.FramesStart != 0 || m.FramesEnd != video.IndexFrameCount - 1))
            throw new StorageException(StorageErrorCodes.CvIncompleteRun,
                "A completed CV run must cover the whole video (frames_done = 0 .. index_frame_count - 1). The whole run was refused.");
        return status;
    }

    private static StorageException Mismatch(string what) =>
        new(StorageErrorCodes.CvVideoMismatch, $"The CV run does not belong to this video's frame index: {what}. The whole run was refused (frames are never shifted).");

    private static StorageException FrameCount(string what) => new(StorageErrorCodes.CvFrameCountUnverified, $"The decoded frame count is not verified: {what}. The whole run was refused.");

    private sealed record NewPoint(long Frame, ImageBox Box, ImagePoint Foot, Known<bool> InPitch, Source Source, double Confidence);

    private sealed record NewTrack(long CvTrackId, Known<TrackRole> Role, string? TeamLabel, Known<double> TeamConfidence, Known<LabColour> Kit, List<NewPoint> Points)
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    private sealed record NewBall(long Frame, Known<BallState> State, Known<ImagePoint> Image, Source Source, double Confidence);

    private static List<NewTrack> BuildTracks(PartTable tracks, PartTable teams, FrameSpan framesDone, VerifiedVideo video)
    {
        var info = new Dictionary<long, (Known<TrackRole> Role, string? Team, Known<double> Conf, Known<LabColour> Kit)>();
        var trackIds = teams.Int64("track_id");
        for (var i = 0; i < teams.RowCount; i++)
        {
            var id = trackIds[i] ?? throw PartTable.Invalid("teams.track_id is null");
            if (!string.Equals(teams.Utf8("team_source")[i], "cv", StringComparison.Ordinal)) throw PartTable.Invalid("teams.team_source is not 'cv'");
            var role = teams.Utf8("role")[i] switch
            {
                "player" => Known.Of(TrackRole.Player),
                "goalkeeper" => Known.Of(TrackRole.Goalkeeper),
                "referee" => Known.Of(TrackRole.Referee),
                "other" => Known.Of(TrackRole.Other),
                "unknown" => Known.Unknown<TrackRole>(UnknownReason.Ambiguous),
                var other => throw PartTable.Invalid($"teams.role '{other}' is not a contract value"),
            };
            var team = teams.Utf8("team")[i];
            if (team is not ("a" or "b" or "none" or "unknown")) throw PartTable.Invalid($"teams.team '{team}' is not a contract value");
            var conf = teams.Float32("team_confidence")[i];
            if (conf is < 0 or > 1) throw PartTable.Invalid("teams.team_confidence is outside 0..1");
            var (l, a, b) = (teams.Float32("colour_l")[i], teams.Float32("colour_a")[i], teams.Float32("colour_b")[i]);
            var kit = l is { } ll && a is { } aa && b is { } bb ? Known.Of(new LabColour(ll, aa, bb)) : Known.Unknown<LabColour>(UnknownReason.MissingData);
            if (!info.TryAdd(id, (role, team, conf is { } cc ? Known.Of((double)cc) : Known.Unknown<double>(UnknownReason.MissingData), kit)))
                throw PartTable.Invalid("teams has two rows for one track_id");
        }

        var byId = new Dictionary<long, NewTrack>();
        var ids = tracks.Int64("track_id");
        var frames = tracks.Int64("frame");
        for (var i = 0; i < tracks.RowCount; i++)
        {
            var id = ids[i] ?? throw PartTable.Invalid("tracks.track_id is null");
            var frame = frames[i] ?? throw PartTable.Invalid("tracks.frame is null");
            if (id < 0) throw PartTable.Invalid("tracks.track_id is negative");
            if (!framesDone.Contains(frame) || frame >= video.IndexFrameCount) throw PartTable.Invalid("a tracks row lies outside frames_done");
            var box = new ImageBox(Req(tracks, "x1", i), Req(tracks, "y1", i), Req(tracks, "x2", i), Req(tracks, "y2", i));
            var foot = new ImagePoint(Req(tracks, "foot_x", i), Req(tracks, "foot_y", i));
            var confidence = Req(tracks, "confidence", i);
            if (confidence is < 0 or > 1) throw PartTable.Invalid("tracks.confidence is outside 0..1");
            var source = tracks.Utf8("source")[i] switch
            {
                "cv" => Source.Cv,
                "interpolated" => Source.Interpolated,
                var other => throw PartTable.Invalid($"tracks.source '{other}' is not cv/interpolated"),
            };
            var inPitch = tracks.Bool("in_pitch")[i] is { } p ? Known.Of(p) : Known.Unknown<bool>(UnknownReason.MissingData);
            if (!byId.TryGetValue(id, out var track))
            {
                var (role, team, conf, kit) = info.TryGetValue(id, out var x)
                    ? x
                    : (Known.Unknown<TrackRole>(UnknownReason.MissingData), (string?)null, Known.Unknown<double>(UnknownReason.MissingData), Known.Unknown<LabColour>(UnknownReason.MissingData));
                track = new NewTrack(id, role, team, conf, kit, []);
                byId[id] = track;
            }

            track.Points.Add(new NewPoint(frame, box, foot, inPitch, source, confidence));
        }

        foreach (var track in byId.Values)
        {
            track.Points.Sort((x, y) => x.Frame.CompareTo(y.Frame));
            for (var i = 1; i < track.Points.Count; i++)
            {
                if (track.Points[i].Frame == track.Points[i - 1].Frame) throw PartTable.Invalid("tracks has two rows for one (track_id, frame)");
            }
        }

        return byId.Values.OrderBy(x => x.CvTrackId).ToList();
    }

    private static double Req(PartTable table, string column, int row)
    {
        var value = table.Float32(column)[row] ?? throw PartTable.Invalid($"{column} is null");
        if (!float.IsFinite(value)) throw PartTable.Invalid($"{column} is not a finite number");
        return value;
    }

    private static List<NewBall> BuildBall(PartTable ball, FrameSpan framesDone, VerifiedVideo video)
    {
        var rows = new List<NewBall>(ball.RowCount);
        var seen = new HashSet<long>();
        for (var i = 0; i < ball.RowCount; i++)
        {
            var frame = ball.Int64("frame")[i] ?? throw PartTable.Invalid("ball.frame is null");
            if (!framesDone.Contains(frame) || frame >= video.IndexFrameCount) throw PartTable.Invalid("a ball row lies outside frames_done");
            if (!seen.Add(frame)) throw PartTable.Invalid("ball has two rows for one frame");
            var (x, y) = (ball.Float32("x")[i], ball.Float32("y")[i]);
            var confidence = ball.Float32("confidence")[i] ?? throw PartTable.Invalid("ball.confidence is null");
            if (confidence is < 0 or > 1) throw PartTable.Invalid("ball.confidence is outside 0..1");
            var source = ball.Utf8("source")[i] switch
            {
                "cv" => Source.Cv,
                "interpolated" => Source.Interpolated,
                var other => throw PartTable.Invalid($"ball.source '{other}' is not cv/interpolated"),
            };
            var (state, image) = ball.Utf8("state")[i] switch
            {
                "visible" when x is { } xx && y is { } yy => (Known.Of(BallState.Visible), Known.Of(new ImagePoint(xx, yy))),
                "visible" => throw PartTable.Invalid("a visible ball row has no x/y"),
                "not_visible" when x is null && y is null => (Known.Of(BallState.NotVisible), Known.Unknown<ImagePoint>(UnknownReason.NotObserved)),
                "unknown" when x is null && y is null => (Known.Unknown<BallState>(UnknownReason.LowConfidence), Known.Unknown<ImagePoint>(UnknownReason.LowConfidence)),
                var other => throw PartTable.Invalid($"ball.state '{other}' with x/y is not a contract combination"),
            };
            rows.Add(new NewBall(frame, state, image, source, confidence));
        }

        return rows;
    }

    // ------------------------------------------------------------------ the write

    private CvImportResult WriteImport(SqliteConnection c, SqliteTransaction t, CvManifest manifest, CvRunStatus status, FrameSpan framesDone, FrameSpan replaced, VideoId videoId,
        CvTeamMapping mapping, List<NewTrack> newTracks, List<NewBall> ballRows, string actor)
    {
        var runId = Guid.NewGuid();
        var run = Sql.Id(runId);
        Sql.Exec(c, t,
            "insert into cv_runs(id, video_id, manifest_json, contract_version, imported_at, imported_by, status, frames_start, frames_end, team_a, team_a_unk, team_b, team_b_unk) "
            + "values ($p0, $p1, $p2, $p3, $p4, $p5, $p6, $p7, $p8, $p9, $p10, $p11, $p12)",
            run, videoId.Hex, manifest.Json, manifest.Contract, Sql.Time(Now), actor, status.ToString(), framesDone.Start, framesDone.End,
            Sql.Value(mapping.TeamA), Sql.Unk(mapping.TeamA), Sql.Value(mapping.TeamB), Sql.Unk(mapping.TeamB));

        // A person's track edits (T18b) were made on the tracks as they are now; this import replaces tracks, so undo/redo of those edits could not restore them. Their history ends here.
        Sql.Exec(c, t, "update audit_entries set undo_state = 'Discarded' where entity_kind = 'Track' and undo_state in ('Done', 'Undone')");

        // 0. The new points have no pitch position yet: a claim that the video's positions are complete (T16m) is void (and the revision moves after the commit, so a calculation that began earlier may not make it again).
        Sql.Exec(c, t, "delete from pitch_projection where video_id = $p0", videoId.Hex);

        // 1. Old CV tracks that no person touched are replaced (domain-v1 §6.1, §6.5). Pinned tracks and Human rows are never touched (§6.2).
        var oldTracks = Sql.Query(c, t, "select id from tracks where video_id = $p0 and is_pinned = 0 and cv_run_id is not null", videoId.Hex).Select(r => r.Str("id")).ToList();
        var removedWhole = new List<string>();
        var touched = new List<string>();
        foreach (var id in oldTracks)
        {
            if (Sql.ScalarLong(c, t, "select count(*) from track_points where track_id = $p0 and source = 'Human'", id) > 0)
                throw new StorageException(StorageErrorCodes.Corrupt, "An unpinned track holds a Source=Human point; the import was refused so that the human edit is not lost.");
            Sql.Exec(c, t, "delete from track_points where track_id = $p0 and frame between $p1 and $p2", id, replaced.Start, replaced.End);
            touched.Add(id);
            if (Sql.ScalarLong(c, t, "select count(*) from track_points where track_id = $p0", id) == 0)
            {
                Sql.Exec(c, t, "delete from track_identity_proposals where new_track_id = $p0 or pinned_track_id = $p0", id); // a track that a person replaced by an accepted proposal can be a pinned side of an old one (T18b)
                removedWhole.Add(id);
            }
        }

        // 2. Inferred event locations that pointed at a removed track, or at a replaced frame of it, become UNKNOWN(MissingData) and go to T19 (§6.4).
        var queued = new List<Guid>();
        var removedSet = removedWhole.ToHashSet(StringComparer.Ordinal);
        foreach (var id in touched)
        {
            var events = Sql.Query(c, t,
                "select id, location_frame from events where location_source = 'Inferred' and location_track_id = $p0", id);
            foreach (var e in events)
            {
                var frame = e.Long("location_frame");
                if (!removedSet.Contains(id) && !replaced.Contains(frame)) continue;
                var eventId = e.Str("id");
                var before = Snapshot(c, t, EventsTable, "id", eventId);
                Sql.Exec(c, t,
                    "update events set loc_x = null, loc_y = null, loc_unk = 'MissingData', location_source = null, location_source_unk = 'MissingData', "
                    + "location_track_id = null, location_track_id_unk = 'MissingData', location_frame = null, location_frame_unk = 'MissingData', "
                    + "location_confidence = null, location_confidence_unk = 'MissingData' where id = $p0", eventId);
                Sql.Exec(c, t, "insert into relocation_queue(event_id, reason, queued_at) values ($p0, $p1, $p2) on conflict(event_id) do nothing",
                    eventId, "track replaced by CV run " + run, Sql.Time(Now));
                Audit(c, t, actor, "InvalidateInferredLocation", Guid.NewGuid(), null, eventId, before, Snapshot(c, t, EventsTable, "id", eventId));
                queued.Add(Guid.Parse(eventId));
            }
        }

        foreach (var id in removedWhole) Sql.Exec(c, t, "delete from tracks where id = $p0", id);
        DiscardUndoHistory(c, t, queued.Select(Sql.Id));

        // 3. New tracks and points.
        long points = 0;
        using (var insertTrack = Sql.Command(c, t,
                   "insert into tracks(id, video_id, cv_run_id, cv_track_id, is_pinned, needs_review, role, role_unk, team_id, team_id_unk, team_confidence, team_confidence_unk, "
                   + "kit_l, kit_a, kit_b, kit_unk, player_id, player_id_unk, identity_source, source, confidence, confidence_unk, cv_team_label) "
                   + "values ($p0, $p1, $p2, $p3, 0, 0, $p4, $p5, $p6, $p7, $p8, $p9, $p10, $p11, $p12, $p13, null, 'NotTagged', 'Cv', 'Cv', null, 'NotApplicable', $p14)",
                   new object?[15]))
        using (var insertPoint = Sql.Command(c, t,
                   "insert into track_points(track_id, frame, x1, y1, x2, y2, foot_x, foot_y, pitch_x, pitch_y, pitch_unk, in_pitch, in_pitch_unk, source, confidence, confidence_unk) "
                   + "values ($p0, $p1, $p2, $p3, $p4, $p5, $p6, $p7, null, null, 'NoCalibration', $p8, $p9, $p10, $p11, null)",
                   new object?[12]))
        {
            foreach (var track in newTracks)
            {
                var team = TeamFor(track.TeamLabel, mapping);
                Bind(insertTrack, Sql.Id(track.Id), videoId.Hex, run, track.CvTrackId, Sql.Value(track.Role), Sql.Unk(track.Role), Sql.Value(team), Sql.Unk(team),
                    Sql.Value(track.TeamConfidence), Sql.Unk(track.TeamConfidence), Sql.Value(track.Kit, k => k.L), Sql.Value(track.Kit, k => k.A), Sql.Value(track.Kit, k => k.B),
                    Sql.Unk(track.Kit), track.TeamLabel);
                insertTrack.ExecuteNonQuery();
                foreach (var p in track.Points)
                {
                    Bind(insertPoint, Sql.Id(track.Id), p.Frame, p.Box.X1, p.Box.Y1, p.Box.X2, p.Box.Y2, p.Foot.X, p.Foot.Y, Sql.Value(p.InPitch), Sql.Unk(p.InPitch),
                        p.Source.ToString(), p.Confidence);
                    insertPoint.ExecuteNonQuery();
                    points++;
                }
            }
        }

        // 4. Ball: CV/interpolated rows in the replaced frames are replaced; a Source=Human ball point is never overwritten.
        // A run without ball parts (T17 not run) says nothing about the ball: earlier ball points stay.
        if (manifest.BallParts.Count > 0)
            Sql.Exec(c, t, "delete from ball_points where video_id = $p0 and source <> 'Human' and frame between $p1 and $p2", videoId.Hex, replaced.Start, replaced.End);
        long balls = 0;
        using (var insertBall = Sql.Command(c, t,
                   "insert into ball_points(video_id, frame, state, state_unk, img_x, img_y, img_unk, pitch_x, pitch_y, pitch_unk, source, confidence, confidence_unk, cv_run_id) "
                   + "values ($p0, $p1, $p2, $p3, $p4, $p5, $p6, null, null, 'NoCalibration', $p7, $p8, null, $p9) on conflict(video_id, frame) do nothing",
                   new object?[10]))
        {
            foreach (var b in ballRows)
            {
                Bind(insertBall, videoId.Hex, b.Frame, Sql.Value(b.State), Sql.Unk(b.State), Sql.Value(b.Image, i => i.X), Sql.Value(b.Image, i => i.Y), Sql.Unk(b.Image),
                    b.Source.ToString(), b.Confidence, run);
                balls += insertBall.ExecuteNonQuery();
            }
        }

        // 5. Identity transfer for pinned tracks (§6.3): one clear match = proposal for a person; none or several = "needs review".
        var (proposals, flagged, pinnedCount) = MatchPinnedTracks(c, t, videoId, runId, newTracks);

        var summary = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["status"] = status.ToString(),
            ["frames_done"] = new[] { framesDone.Start, framesDone.End },
            ["frames_replaced"] = new[] { replaced.Start, replaced.End },
            ["tracks_added"] = newTracks.Count,
            ["points_added"] = points,
            ["old_tracks_removed"] = removedWhole.Count,
            ["pinned_tracks_kept"] = pinnedCount,
            ["ball_points_added"] = balls,
            ["identity_proposals"] = proposals,
            ["tracks_flagged"] = flagged,
            ["events_relocation_queued"] = queued.Select(Sql.Id).ToArray(),
        };
        Audit(c, t, actor, "ImportCvRun", Guid.NewGuid(), null, run, null, Json(summary));
        return new CvImportResult
        {
            CvRunId = runId,
            Status = status,
            FramesReplaced = replaced,
            TracksAdded = newTracks.Count,
            PointsAdded = points,
            OldTracksRemoved = removedWhole.Count,
            PinnedTracksKept = pinnedCount,
            BallPointsAdded = balls,
            IdentityProposals = proposals,
            TracksFlaggedForReview = flagged,
            EventsRelocationQueued = queued,
        };
    }

    private static Known<Guid> TeamFor(string? label, CvTeamMapping mapping) => label switch
    {
        "a" => mapping.TeamA,
        "b" => mapping.TeamB,
        "none" => Known.Unknown<Guid>(UnknownReason.NotApplicable),
        "unknown" => Known.Unknown<Guid>(UnknownReason.Ambiguous),
        _ => Known.Unknown<Guid>(UnknownReason.MissingData),
    };

    private static (int Proposals, int Flagged, int Pinned) MatchPinnedTracks(SqliteConnection c, SqliteTransaction t, VideoId videoId, Guid runId, List<NewTrack> newTracks)
    {
        // A pinned track without points (one that was merged into another, T18b) has nothing to match: it is neither proposed nor flagged.
        // A track whose identity a person already moved to a newer track (an accepted proposal) stays pinned only to keep the person's boxes: it is out of the matching, or it and the track that took over
        // would both claim the next run's track and neither would get a clear proposal.
        var pinned = Sql.Query(c, t,
                "select id from tracks k where video_id = $p0 and is_pinned = 1 and exists (select 1 from track_points p where p.track_id = k.id) "
                + "and not exists (select 1 from track_identity_proposals q where q.pinned_track_id = k.id and q.status = 'Accepted') order by id", videoId.Hex)
            .Select(r => r.Str("id")).ToList();
        var deletedPinned = Sql.Query(c, t, "select id from tracks where video_id = $p0 and is_pinned = 1 and is_deleted = 1", videoId.Hex).Select(r => r.Str("id")).ToHashSet(StringComparer.Ordinal);
        if (pinned.Count == 0) return (0, 0, 0);

        var byFrame = new Dictionary<long, List<(int Track, ImageBox Box)>>();
        for (var i = 0; i < newTracks.Count; i++)
        {
            foreach (var p in newTracks[i].Points)
            {
                if (!byFrame.TryGetValue(p.Frame, out var list)) byFrame[p.Frame] = list = [];
                list.Add((i, p.Box));
            }
        }

        var candidates = new Dictionary<string, List<(int Track, double MeanIoU, long Overlap)>>(StringComparer.Ordinal);
        foreach (var id in pinned)
        {
            var points = Sql.Query(c, t, "select frame, x1, y1, x2, y2 from track_points where track_id = $p0", id);
            var sum = new Dictionary<int, (double IoU, long Count)>();
            foreach (var p in points)
            {
                if (!byFrame.TryGetValue(p.Long("frame"), out var boxes)) continue;
                var box = new ImageBox(p.Dbl("x1"), p.Dbl("y1"), p.Dbl("x2"), p.Dbl("y2"));
                foreach (var (track, other) in boxes)
                {
                    var current = sum.GetValueOrDefault(track);
                    sum[track] = (current.IoU + box.IoU(other), current.Count + 1);
                }
            }

            candidates[id] = sum
                .Where(kv => kv.Value.Count > 0 && kv.Value.IoU / kv.Value.Count >= MinMeanIoU
                             && kv.Value.Count >= MinOverlapShare * Math.Min(points.Count, newTracks[kv.Key].Points.Count))
                .Select(kv => (kv.Key, kv.Value.IoU / kv.Value.Count, kv.Value.Count))
                .ToList();
        }

        // A new track claimed by two pinned tracks is not "clear" for either of them.
        var claims = candidates.Values.SelectMany(list => list).GroupBy(x => x.Track).ToDictionary(g => g.Key, g => g.Count());
        int proposals = 0, flagged = 0;
        foreach (var id in pinned)
        {
            var list = candidates[id];
            if (list.Count == 1 && claims[list[0].Track] == 1)
            {
                var (track, iou, overlap) = list[0];
                Sql.Exec(c, t, "insert into track_identity_proposals(pinned_track_id, new_track_id, cv_run_id, mean_iou, overlap_frames, status) values ($p0, $p1, $p2, $p3, $p4, 'Proposed')",
                    id, Sql.Id(newTracks[track].Id), Sql.Id(runId), iou, overlap);
                Sql.Exec(c, t, "update tracks set needs_review = 0 where id = $p0", id);
                proposals++;
            }
            else if (deletedPinned.Contains(id) && list.Count == 0)
            {
                // A track a person deleted that the new run does not show again: nothing came back, so there is nothing to look at.
                Sql.Exec(c, t, "update tracks set needs_review = 0 where id = $p0", id);
            }
            else
            {
                // No clear match (none for a track a person edited; several, or one that another pinned track claims too): a person looks at it, a deleted track included (it may be back as several tracks).
                Sql.Exec(c, t, "update tracks set needs_review = 1 where id = $p0", id);
                flagged++;
            }
        }

        return (proposals, flagged, pinned.Count);
    }

    private static void Bind(SqliteCommand command, params object?[] values)
    {
        for (var i = 0; i < values.Length; i++) command.Parameters["$p" + i.ToString(CultureInfo.InvariantCulture)].Value = values[i] ?? DBNull.Value;
    }
}
