using System.Collections;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>A proposed identity transfer from a pinned track to a track of a newer CV run (domain-v1 §6.3). A person confirms it in T18.</summary>
/// <param name="PinnedTrackId">The pinned track.</param>
/// <param name="NewTrackId">The track of the new run.</param>
/// <param name="CvRunId">The new run.</param>
/// <param name="MeanIoU">Mean IoU over the frames both tracks have.</param>
/// <param name="OverlapFrames">Frames both tracks have.</param>
public sealed record TrackIdentityProposal(Guid PinnedTrackId, Guid NewTrackId, Guid CvRunId, double MeanIoU, long OverlapFrames);

/// <summary>Tracks, track points, ball points and the human edits that pin a track (domain-v1 §6.2).</summary>
public sealed partial class ProjectStore
{
    /// <summary>Tracks of a video (pinned and current CV tracks) that a person has not deleted.</summary>
    public IReadOnlyList<Track> ListTracks(VideoId videoId) => ListTracks(videoId, includeDeleted: false);

    /// <summary>Tracks of a video; the ones a person deleted (domain-v1.7) only when <paramref name="includeDeleted"/> is true.</summary>
    public IReadOnlyList<Track> ListTracks(VideoId videoId, bool includeDeleted) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from tracks where video_id = $p0 and (is_deleted = 0 or $p1 = 1) order by cv_run_id, cv_track_id, id", videoId.Hex, includeDeleted ? 1L : 0L).Select(ToTrack).ToList());

    /// <summary>One track, or null.</summary>
    public Track? GetTrack(Guid trackId) => _db.Read((c, t) => ReadTrack(c, t, trackId));

    /// <summary>Points of a track in frame order.</summary>
    public IReadOnlyList<TrackPoint> ListTrackPoints(Guid trackId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from track_points where track_id = $p0 order by frame", Sql.Id(trackId)).Select(ToTrackPoint).ToList());

    /// <summary>
    /// The SQL of <see cref="ListTrackPointsInRange"/>: the tracks of the video (index <c>tracks_by_video</c>), then each track's points in the frame range through the primary key
    /// <c>(track_id, frame)</c>. No table scan; a test checks the plan with EXPLAIN QUERY PLAN (T18a, S2-3).
    /// </summary>
    internal const string TrackPointsInRangeSql =
        "select p.* from tracks k join track_points p on p.track_id = k.id where k.video_id = $p0 and k.is_deleted = 0 and p.frame between $p1 and $p2 order by p.frame, p.track_id";

    /// <summary>
    /// Points of every track of a video in the frames <paramref name="startFrame"/>..<paramref name="endFrame"/> (both included), ordered by frame and then by track id.
    /// Only that window is read (never a whole track). A reversed range, or a range without points, is empty; a frame without a point is simply not in the list (UNKNOWN, not guessed).
    /// </summary>
    public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame) =>
        endFrame < startFrame
            ? []
            : _db.Read((c, t) => ReadTrackPointsInRange(c, t, videoId, startFrame, endFrame));

    /// <summary>
    /// Reads the rows of <see cref="TrackPointsInRangeSql"/> straight from the reader. A window is thousands of rows (22 tracks x 250 frames) and the Review Tracks page reads one on every cache
    /// miss, so this path avoids what <see cref="ToTrackPoint"/> costs per row (a boxed value per column, a name lookup per column, a Guid and an enum parsed from text every time): the
    /// ordinals are looked up once and the few distinct track ids / source names / reasons are parsed once each. The result is the same as <see cref="ToTrackPoint"/> (a test compares them),
    /// including the refusal of a row that breaks the schema rules (<see cref="StorageErrorCodes.Corrupt"/>).
    /// </summary>
    private static List<TrackPoint> ReadTrackPointsInRange(SqliteConnection c, SqliteTransaction t, VideoId videoId, long startFrame, long endFrame) =>
        ReadTrackPointRows(c, t, TrackPointsInRangeSql, null, 0, default, videoId.Hex, startFrame, endFrame);

    /// <summary>
    /// The SQL of <see cref="ReadAllPointsOfTracks"/>: one track's points straight through the primary key <c>(track_id, frame)</c>, which is already in frame order, so SQLite sorts nothing. (The range
    /// query above has to sort by frame across tracks, which on a whole match of 1.8 million points took 34 s; this one reads the same points straight through the B-tree.)
    /// </summary>
    internal const string TrackPointsOfTrackSql =
        "select p.frame, p.x1, p.y1, p.x2, p.y2, p.foot_x, p.foot_y, p.pitch_x, p.pitch_y, p.pitch_unk, p.in_pitch, p.in_pitch_unk, p.source, p.confidence, p.confidence_unk from track_points p where p.track_id = $p0 order by p.frame";

    /// <summary>
    /// Reads every point of each track in <paramref name="tracks"/> at <paramref name="indices"/> in frame order using one prepared <see cref="SQLitePCL.raw"/> statement and stores them in chunked value-type arrays
    /// (<see cref="CompactTrackPointList"/>). This avoids: (1) a second full B-tree scan for <c>count(*)</c> on the WITHOUT ROWID table, (2) per-row managed string and <see cref="SqliteDataReader"/> allocations,
    /// and (3) keeping ~1.8 million managed <see cref="TrackPoint"/> objects alive on the GC heap (which caused 300–560 ms Gen2 stop-the-world pauses on the UI thread).
    /// </summary>
    private static void ReadAllPointsOfTracks(SqliteConnection c, List<Track> tracks, List<int> indices, IReadOnlyList<TrackPoint>[] destination, CancellationToken cancellationToken)
    {
        var db = c.Handle ?? throw new StorageException(StorageErrorCodes.Disposed, "The connection is closed.");
        var timeoutMs = Math.Clamp(c.DefaultTimeout, 1, 300) * 1000;
        SqliteException.ThrowExceptionForRC(raw.sqlite3_busy_timeout(db, timeoutMs), db);
        var rc = raw.sqlite3_prepare_v2(db, TrackPointsOfTrackSql, out var stmt);
        SqliteException.ThrowExceptionForRC(rc, db);

        using (stmt)
        {
            foreach (var index in indices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var trackId = tracks[index].Id;
                rc = raw.sqlite3_reset(stmt);
                SqliteException.ThrowExceptionForRC(rc, db);

                rc = raw.sqlite3_bind_text(stmt, 1, Sql.Id(trackId));
                SqliteException.ThrowExceptionForRC(rc, db);

                destination[index] = ReadTrackPointsFromStatement(db, stmt, trackId, cancellationToken);
            }
        }
    }

    private static CompactTrackPointList ReadTrackPointsFromStatement(sqlite3 db, sqlite3_stmt stmt, Guid trackId, CancellationToken cancellationToken)
    {
        const int ChunkSize = CompactTrackPointList.ChunkSize;
        const int ChunkMask = CompactTrackPointList.ChunkMask;
        var chunks = new List<CompactTrackPoint[]>(16);
        CompactTrackPoint[]? current = null;
        var count = 0;

        static StorageException Corrupt(string column) =>
            new(StorageErrorCodes.Corrupt, $"Column {column} holds no valid value (missing, or not a known name); the project data breaks the schema rules.");

        static double RequireDouble(sqlite3_stmt s, int col, string name) =>
            raw.sqlite3_column_type(s, col) == raw.SQLITE_NULL ? throw Corrupt(name) : raw.sqlite3_column_double(s, col);

        static byte RequireReason(sqlite3_stmt s, int col, string name)
        {
            if (raw.sqlite3_column_type(s, col) == raw.SQLITE_NULL) throw Corrupt(name);
            var utf8 = raw.sqlite3_column_blob(s, col);
            if (utf8.SequenceEqual("NoCalibration"u8)) return (byte)UnknownReason.NoCalibration;
            if (utf8.SequenceEqual("NotApplicable"u8)) return (byte)UnknownReason.NotApplicable;
            if (utf8.SequenceEqual("NotObserved"u8)) return (byte)UnknownReason.NotObserved;
            if (utf8.SequenceEqual("NotTagged"u8)) return (byte)UnknownReason.NotTagged;
            if (utf8.SequenceEqual("LowConfidence"u8)) return (byte)UnknownReason.LowConfidence;
            if (utf8.SequenceEqual("Ambiguous"u8)) return (byte)UnknownReason.Ambiguous;
            if (utf8.SequenceEqual("MissingData"u8)) return (byte)UnknownReason.MissingData;
            throw Corrupt(name);
        }

        static byte RequireSource(sqlite3_stmt s, int col)
        {
            if (raw.sqlite3_column_type(s, col) == raw.SQLITE_NULL) throw Corrupt("source");
            var utf8 = raw.sqlite3_column_blob(s, col);
            if (utf8.SequenceEqual("Cv"u8)) return (byte)Source.Cv;
            if (utf8.SequenceEqual("Human"u8)) return (byte)Source.Human;
            if (utf8.SequenceEqual("Interpolated"u8)) return (byte)Source.Interpolated;
            if (utf8.SequenceEqual("Inferred"u8)) return (byte)Source.Inferred;
            if (utf8.SequenceEqual("Imported"u8)) return (byte)Source.Imported;
            throw Corrupt("source");
        }

        int rc;
        while ((rc = raw.sqlite3_step(stmt)) == raw.SQLITE_ROW)
        {
            if ((count & 0x1FFF) == 0) cancellationToken.ThrowIfCancellationRequested(); // every 8192 rows: a read that nobody waits for any more stops

            if (raw.sqlite3_column_type(stmt, 0) == raw.SQLITE_NULL) throw Corrupt("frame");
            var frame = raw.sqlite3_column_int64(stmt, 0);
            var x1 = RequireDouble(stmt, 1, "x1");
            var y1 = RequireDouble(stmt, 2, "y1");
            var x2 = RequireDouble(stmt, 3, "x2");
            var y2 = RequireDouble(stmt, 4, "y2");
            var footX = RequireDouble(stmt, 5, "foot_x");
            var footY = RequireDouble(stmt, 6, "foot_y");

            double pitchX = 0, pitchY = 0;
            byte pitchUnk;
            if (raw.sqlite3_column_type(stmt, 7) == raw.SQLITE_NULL)
            {
                pitchUnk = RequireReason(stmt, 9, "pitch_unk");
            }
            else
            {
                pitchX = raw.sqlite3_column_double(stmt, 7);
                pitchY = RequireDouble(stmt, 8, "pitch_y");
                pitchUnk = 0;
            }

            byte inPitch = raw.sqlite3_column_type(stmt, 10) == raw.SQLITE_NULL
                ? (byte)(2 + RequireReason(stmt, 11, "in_pitch_unk"))
                : (raw.sqlite3_column_int64(stmt, 10) != 0 ? (byte)1 : (byte)0);

            var source = RequireSource(stmt, 12);

            double confidence = 0;
            byte confidenceUnk;
            if (raw.sqlite3_column_type(stmt, 13) == raw.SQLITE_NULL)
            {
                confidenceUnk = RequireReason(stmt, 14, "confidence_unk");
            }
            else
            {
                confidence = raw.sqlite3_column_double(stmt, 13);
                confidenceUnk = 0;
            }

            var slot = count & ChunkMask;
            if (slot == 0)
            {
                current = new CompactTrackPoint[ChunkSize];
                chunks.Add(current);
            }

            current![slot] = new CompactTrackPoint(frame, x1, y1, x2, y2, footX, footY, pitchX, pitchY, confidence, pitchUnk, inPitch, confidenceUnk, source);
            count++;
        }

        if (rc != raw.SQLITE_DONE)
        {
            SqliteException.ThrowExceptionForRC(rc, db);
        }

        return new CompactTrackPointList(trackId, [.. chunks], count);
    }

    /// <summary>Blittable value-type layout of one <see cref="TrackPoint"/> (minus <c>TrackId</c>, shared across the track): zero managed references so GC never scans inside point arrays.</summary>
    private readonly struct CompactTrackPoint(
        long frame,
        double x1,
        double y1,
        double x2,
        double y2,
        double footX,
        double footY,
        double pitchX,
        double pitchY,
        double confidence,
        byte pitchUnk,
        byte inPitch,
        byte confidenceUnk,
        byte source)
    {
        public readonly long Frame = frame;
        public readonly double X1 = x1;
        public readonly double Y1 = y1;
        public readonly double X2 = x2;
        public readonly double Y2 = y2;
        public readonly double FootX = footX;
        public readonly double FootY = footY;
        public readonly double PitchX = pitchX;
        public readonly double PitchY = pitchY;
        public readonly double Confidence = confidence;
        public readonly byte PitchUnk = pitchUnk;
        public readonly byte InPitch = inPitch;
        public readonly byte ConfidenceUnk = confidenceUnk;
        public readonly byte Source = source;
    }

    /// <summary>
    /// Lossless <see cref="IReadOnlyList{T}"/> of <see cref="TrackPoint"/> backed by fixed-size chunks of <see cref="CompactTrackPoint"/> (512 points = ~45 KB per chunk, below the 85 KB LOH threshold,
    /// with zero managed object references). Materializes <see cref="TrackPoint"/> instances on demand so short-lived iterations stay in Gen0 instead of pinning 1.8 million live objects in Gen2.
    /// </summary>
    private sealed class CompactTrackPointList(Guid trackId, CompactTrackPoint[][] chunks, int count) : IReadOnlyList<TrackPoint>
    {
        public const int ChunkShift = 9;
        public const int ChunkSize = 1 << ChunkShift;
        public const int ChunkMask = ChunkSize - 1;

        public int Count => count;

        public TrackPoint this[int index]
        {
            get
            {
                if ((uint)index >= (uint)count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return Materialize(trackId, in chunks[index >> ChunkShift][index & ChunkMask]);
            }
        }

        public IEnumerator<TrackPoint> GetEnumerator()
        {
            for (var c = 0; c < chunks.Length; c++)
            {
                var chunk = chunks[c];
                var limit = c == chunks.Length - 1 ? ((count - 1) & ChunkMask) + 1 : ChunkSize;
                for (var i = 0; i < limit; i++)
                {
                    yield return Materialize(trackId, in chunk[i]);
                }
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private static TrackPoint Materialize(Guid trackId, in CompactTrackPoint p) => new()
        {
            TrackId = trackId,
            Frame = p.Frame,
            BBox = new ImageBox(p.X1, p.Y1, p.X2, p.Y2),
            Foot = new ImagePoint(p.FootX, p.FootY),
            Pitch = p.PitchUnk == 0 ? Known.Of(new PitchPoint(p.PitchX, p.PitchY)) : Known.Unknown<PitchPoint>((UnknownReason)p.PitchUnk),
            InPitch = p.InPitch switch
            {
                0 => Known.Of(false),
                1 => Known.Of(true),
                _ => Known.Unknown<bool>((UnknownReason)(p.InPitch - 2)),
            },
            Source = (Source)p.Source,
            Confidence = p.ConfidenceUnk == 0 ? Known.Of(p.Confidence) : Known.Unknown<double>((UnknownReason)p.ConfidenceUnk),
        };
    }

    private static List<TrackPoint> ReadTrackPointRows(SqliteConnection c, SqliteTransaction t, string sql, Guid? onlyTrack, int capacity, CancellationToken cancellationToken, params object?[] args)
    {
        using var command = Sql.Command(c, t, sql, args);
        using var reader = command.ExecuteReader();
        int Ordinal(string name) => reader.GetOrdinal(name);
        int trackCol = onlyTrack is null ? Ordinal("track_id") : -1, frameCol = Ordinal("frame");
        int x1 = Ordinal("x1"), y1 = Ordinal("y1"), x2 = Ordinal("x2"), y2 = Ordinal("y2"), footX = Ordinal("foot_x"), footY = Ordinal("foot_y");
        int pitchX = Ordinal("pitch_x"), pitchY = Ordinal("pitch_y"), pitchUnk = Ordinal("pitch_unk"), inPitch = Ordinal("in_pitch"), inPitchUnk = Ordinal("in_pitch_unk");
        int sourceCol = Ordinal("source"), confidence = Ordinal("confidence"), confidenceUnk = Ordinal("confidence_unk");

        var tracks = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var sources = new Dictionary<string, Source>(StringComparer.Ordinal);
        var reasons = new Dictionary<string, UnknownReason>(StringComparer.Ordinal);
        var points = new List<TrackPoint>(capacity);

        StorageException Corrupt(string column) =>
            new(StorageErrorCodes.Corrupt, $"Column {column} holds no valid value (missing, or not a known name); the project data breaks the schema rules.");

        double Number(int ordinal, string column) => reader.IsDBNull(ordinal) ? throw Corrupt(column) : reader.GetDouble(ordinal);

        UnknownReason Reason(int ordinal, string column)
        {
            if (reader.IsDBNull(ordinal)) throw Corrupt(column);
            var text = reader.GetString(ordinal);
            if (reasons.TryGetValue(text, out var cached)) return cached;
            if (!System.Enum.TryParse<UnknownReason>(text, ignoreCase: false, out var reason) || !System.Enum.IsDefined(reason) || text.Any(char.IsDigit)) throw Corrupt(column);
            reasons[text] = reason;
            return reason;
        }

        while (reader.Read())
        {
            if ((points.Count & 0x1FFF) == 0) cancellationToken.ThrowIfCancellationRequested(); // every 8192 rows: a read that nobody waits for any more stops
            Guid trackId;
            if (onlyTrack is { } known)
            {
                trackId = known;
            }
            else
            {
                var trackText = reader.IsDBNull(trackCol) ? throw Corrupt("track_id") : reader.GetString(trackCol);
                if (!tracks.TryGetValue(trackText, out trackId))
                {
                    trackId = Guid.Parse(trackText);
                    tracks[trackText] = trackId;
                }
            }

            var sourceText = reader.IsDBNull(sourceCol) ? throw Corrupt("source") : reader.GetString(sourceCol);
            if (!sources.TryGetValue(sourceText, out var source))
            {
                if (!System.Enum.TryParse<Source>(sourceText, ignoreCase: false, out source) || !System.Enum.IsDefined(source) || !string.Equals(sourceText, source.ToString(), StringComparison.Ordinal)) throw Corrupt("source");
                sources[sourceText] = source;
            }

            points.Add(new TrackPoint
            {
                TrackId = trackId,
                Frame = reader.IsDBNull(frameCol) ? throw Corrupt("frame") : reader.GetInt64(frameCol),
                BBox = new ImageBox(Number(x1, "x1"), Number(y1, "y1"), Number(x2, "x2"), Number(y2, "y2")),
                Foot = new ImagePoint(Number(footX, "foot_x"), Number(footY, "foot_y")),
                Pitch = reader.IsDBNull(pitchX) ? Known.Unknown<PitchPoint>(Reason(pitchUnk, "pitch_unk")) : Known.Of(new PitchPoint(Number(pitchX, "pitch_x"), Number(pitchY, "pitch_y"))),
                InPitch = reader.IsDBNull(inPitch) ? Known.Unknown<bool>(Reason(inPitchUnk, "in_pitch_unk")) : Known.Of(reader.GetInt64(inPitch) != 0),
                Source = source,
                Confidence = reader.IsDBNull(confidence) ? Known.Unknown<double>(Reason(confidenceUnk, "confidence_unk")) : Known.Of(reader.GetDouble(confidence)),
            });
        }

        return points;
    }

    /// <summary>Ball points of a video in frame order. A frame without a row is UNKNOWN.</summary>
    public IReadOnlyList<BallPoint> ListBallPoints(VideoId videoId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from ball_points where video_id = $p0 order by frame", videoId.Hex).Select(ToBallPoint).ToList());

    /// <summary>Identity proposals waiting for a person.</summary>
    public IReadOnlyList<TrackIdentityProposal> ListIdentityProposals(VideoId videoId) => _db.Read((c, t) =>
        Sql.Query(c, t,
            "select p.* from track_identity_proposals p join tracks k on k.id = p.pinned_track_id where k.video_id = $p0 and p.status = 'Proposed' order by p.pinned_track_id",
            videoId.Hex).Select(r => new TrackIdentityProposal(r.Guid("pinned_track_id"), r.Guid("new_track_id"), r.Guid("cv_run_id"), r.Dbl("mean_iou"), r.Long("overlap_frames"))).ToList());

    /// <summary>
    /// Events whose inferred location pointed at a replaced or deleted track and that still wait for a new one: not deleted and without a location. The queue rows themselves are never removed,
    /// so that undo of a fill or of a track deletion puts the event back in the list.
    /// </summary>
    public IReadOnlyList<Guid> ListRelocationQueue() => _db.Read((c, t) =>
        Sql.Query(c, t, "select q.event_id from relocation_queue q join events e on e.id = q.event_id where e.is_deleted = 0 and e.loc_x is null order by q.queued_at, q.event_id")
            .Select(r => r.Guid("event_id")).ToList());

    /// <summary>A person draws or moves the box of a track in one frame: the point becomes <c>Source=Human</c> and the whole track is pinned.</summary>
    public void SetTrackPoint(Guid trackId, long frame, ImageBox box, ImagePoint foot, string actor)
    {
        RequireActor(actor);
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        string? videoHex = null;
        _db.Write((c, t) =>
        {
            RequireTrack(c, t, trackId);
            var id = Sql.Id(trackId);
            var before = PointSnapshot(c, t, id, frame);
            videoHex = Sql.Query(c, t, "select video_id from tracks where id = $p0", id).Single().Str("video_id");
            Sql.Exec(c, t, "delete from pitch_projection where video_id = (select video_id from tracks where id = $p0)", id); // the edited point has no position now: the video's positions are no longer complete
            Upsert(c, t, "track_points", ["track_id", "frame"], new Cols
            {
                ["track_id"] = id,
                ["frame"] = frame,
                ["x1"] = box.X1,
                ["y1"] = box.Y1,
                ["x2"] = box.X2,
                ["y2"] = box.Y2,
                ["foot_x"] = foot.X,
                ["foot_y"] = foot.Y,
                ["pitch_x"] = null,
                ["pitch_y"] = null,
                ["pitch_unk"] = nameof(UnknownReason.NoCalibration),
                ["in_pitch"] = null,
                ["in_pitch_unk"] = nameof(UnknownReason.NotApplicable),
                ["source"] = nameof(Source.Human),
                ["confidence"] = null,
                ["confidence_unk"] = nameof(UnknownReason.NotApplicable),
            });
            Pin(c, t, id);
            Audit(c, t, actor, "SetTrackPoint", Guid.NewGuid(), null, id, before, PointSnapshot(c, t, id, frame));
            return 0;
        }, afterCommit: () => BumpTrackDataRevision(videoHex!)); // a calculation of pitch positions that began before this point was edited cannot claim to be complete (T16m)
    }

    /// <summary>A person sets role / team / player of a track: identity becomes <c>Source=Human</c> and the track is pinned.</summary>
    public void SetTrackIdentity(Guid trackId, Known<TrackRole> role, Known<Guid> teamId, Known<Guid> playerId, string actor)
    {
        RequireActor(actor);
        _db.Write((c, t) =>
        {
            RequireTrack(c, t, trackId);
            var id = Sql.Id(trackId);
            var before = Snapshot(c, t, "tracks", "id", id);
            Sql.Exec(c, t,
                "update tracks set role = $p1, role_unk = $p2, team_id = $p3, team_id_unk = $p4, player_id = $p5, player_id_unk = $p6, identity_source = 'Human', is_pinned = 1 where id = $p0",
                id, Sql.Value(role), Sql.Unk(role), Sql.Value(teamId), Sql.Unk(teamId), Sql.Value(playerId), Sql.Unk(playerId));
            Audit(c, t, actor, "SetTrackIdentity", Guid.NewGuid(), null, id, before, Snapshot(c, t, "tracks", "id", id));
            return 0;
        });
    }

    /// <summary>Pins a track without changing it (for example after merge/split in T18).</summary>
    public void PinTrack(Guid trackId, string actor)
    {
        RequireActor(actor);
        _db.Write((c, t) =>
        {
            RequireTrack(c, t, trackId);
            var id = Sql.Id(trackId);
            Pin(c, t, id);
            Audit(c, t, actor, "PinTrack", Guid.NewGuid(), null, id, null, null);
            return 0;
        });
    }

    private static void Pin(SqliteConnection c, SqliteTransaction t, string trackId) => Sql.Exec(c, t, "update tracks set is_pinned = 1 where id = $p0", trackId);

    private static void RequireTrack(SqliteConnection c, SqliteTransaction t, Guid trackId)
    {
        if (ReadTrack(c, t, trackId) is null) throw new StorageException(StorageErrorCodes.NotFound, "No track with that id.");
    }

    private static string? PointSnapshot(SqliteConnection c, SqliteTransaction t, string trackId, long frame)
    {
        var rows = Sql.Query(c, t, "select * from track_points where track_id = $p0 and frame = $p1", trackId, frame);
        return rows.Count == 0 ? null : Json(rows[0].Columns.ToDictionary(k => k, k => rows[0][k]));
    }

    private static Track? ReadTrack(SqliteConnection c, SqliteTransaction t, Guid id) =>
        Sql.Query(c, t, "select * from tracks where id = $p0", Sql.Id(id)).Select(ToTrack).SingleOrDefault();

    private static Track ToTrack(Row r) => new()
    {
        Id = r.Guid("id"),
        VideoId = VideoId.Parse(r.Str("video_id")),
        CvRunId = r.GuidOrNull("cv_run_id"),
        CvTrackId = r.LongOrNull("cv_track_id"),
        IsPinned = r.Bool("is_pinned"),
        NeedsReview = r.Bool("needs_review"),
        Role = r.Known("role", r.Enum<TrackRole>),
        TeamId = r.Known("team_id", r.Guid),
        TeamConfidence = r.Known("team_confidence", r.Dbl),
        KitColourLab = r.Known("kit_l", _ => new LabColour(r.Dbl("kit_l"), r.Dbl("kit_a"), r.Dbl("kit_b")), "kit_unk"),
        PlayerId = r.Known("player_id", r.Guid),
        IdentitySource = r.Enum<Source>("identity_source"),
        Source = r.Enum<Source>("source"),
        Confidence = r.Known("confidence", r.Dbl),
        CvTeamLabel = r.StrOrNull("cv_team_label") is { } label ? Known.Of(CvLabelFrom(label)) : Known.Unknown<CvTeamLabel>(UnknownReason.MissingData),
        IsDeleted = r.Bool("is_deleted"),
    };

    internal static string CvLabelToDb(CvTeamLabel label) => label switch
    {
        CvTeamLabel.A => "a",
        CvTeamLabel.B => "b",
        CvTeamLabel.None => "none",
        CvTeamLabel.Unclear => "unknown",
        _ => throw new ArgumentOutOfRangeException(nameof(label)),
    };

    private static CvTeamLabel CvLabelFrom(string text) => text switch
    {
        "a" => CvTeamLabel.A,
        "b" => CvTeamLabel.B,
        "none" => CvTeamLabel.None,
        "unknown" => CvTeamLabel.Unclear,
        _ => throw new StorageException(StorageErrorCodes.Corrupt, "Column cv_team_label holds no valid value."),
    };

    private static TrackPoint ToTrackPoint(Row r) => new()
    {
        TrackId = r.Guid("track_id"),
        Frame = r.Long("frame"),
        BBox = new ImageBox(r.Dbl("x1"), r.Dbl("y1"), r.Dbl("x2"), r.Dbl("y2")),
        Foot = new ImagePoint(r.Dbl("foot_x"), r.Dbl("foot_y")),
        Pitch = r.Known("pitch_x", _ => new PitchPoint(r.Dbl("pitch_x"), r.Dbl("pitch_y")), "pitch_unk"),
        InPitch = r.Known("in_pitch", r.Bool),
        Source = r.Enum<Source>("source"),
        Confidence = r.Known("confidence", r.Dbl),
    };

    private static BallPoint ToBallPoint(Row r) => new()
    {
        VideoId = VideoId.Parse(r.Str("video_id")),
        Frame = r.Long("frame"),
        State = r.Known("state", r.Enum<BallState>),
        Image = r.Known("img_x", _ => new ImagePoint(r.Dbl("img_x"), r.Dbl("img_y")), "img_unk"),
        Pitch = r.Known("pitch_x", _ => new PitchPoint(r.Dbl("pitch_x"), r.Dbl("pitch_y")), "pitch_unk"),
        Source = r.Enum<Source>("source"),
        Confidence = r.Known("confidence", r.Dbl),
    };
}
