using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>A track that a person has not deleted and all its points, as the track statistics need them.</summary>
/// <param name="Track">The track.</param>
/// <param name="Points">Its points in frame order (every point, also the ones without a pitch position: the statistics count those as UNKNOWN, they are never dropped here).</param>
public sealed record StoredTrack(Track Track, IReadOnlyList<TrackPoint> Points);

/// <summary>
/// Everything the track statistics (T21a) read from a project for one match, in domain types, so that the screen (T21b) and the export (T23 v1.1) take the same input from the same code: the match,
/// its two teams, their players, the halves with their attacking directions, every video bound to the project, and every track that is not deleted with its points. Storage does not know the statistics library;
/// the caller turns this into the library's input.
/// </summary>
public sealed record TrackStatsSource
{
    /// <summary>The match.</summary>
    public required Match Match { get; init; }

    /// <summary>The home and away teams (home first; one team when both ids are the same).</summary>
    public required IReadOnlyList<Team> Teams { get; init; }

    /// <summary>Players of those teams, in the order of <see cref="Teams"/> then display name.</summary>
    public required IReadOnlyList<Player> Players { get; init; }

    /// <summary>Halves of the match.</summary>
    public required IReadOnlyList<Period> Periods { get; init; }

    /// <summary>Attacking direction per team and half.</summary>
    public required IReadOnlyList<AttackingDirection> AttackingDirections { get; init; }

    /// <summary>Every video bound to the project.</summary>
    public required IReadOnlyList<Video> Videos { get; init; }

    /// <summary>Tracks of every video bound to the project that are not deleted (the data model does not bind a track to a match; export-v1 section 2 says the same).</summary>
    public required IReadOnlyList<StoredTrack> Tracks { get; init; }
}

public sealed partial class ProjectStore
{
    /// <summary>How many connections read the points at once (each reads whole tracks). A full match is about 1.8 million points: one connection needs about 7 s for them, eight about a second.</summary>
    private const int MaxParallelPointReaders = 8;

    /// <summary>For tests: called after the first transaction of <see cref="ReadTrackStatsSource(Guid)"/> and before the points are read, with the number of the attempt (0, 1, 2): a test writes here to meet the check of the change token.</summary>
    internal Action<int>? BetweenTrackStatsReads { get; set; }

    /// <summary>
    /// Reads the input of the track statistics for a match. Reads every point of every track that is not deleted: call it off the UI thread (a full match is about 1.8 million points). Throws
    /// <see cref="StorageErrorCodes.NotFound"/> when the match is not in the project.
    /// The numbers must rest on one moment of the data. The small tables and the list of tracks are read in one read transaction; the points are then read by several connections at once (one transaction each).
    /// SQLite cannot share one snapshot between connections, so every one of those transactions first checks a change token (the last audit entry, the tracks, the pitch projection rows of the videos) against the
    /// token of the first one: when anything was written in between, the whole read starts again (up to three times), and after that it is done in one transaction on one connection, which is slower but always consistent.
    /// </summary>
    /// <param name="matchId">The match.</param>
    /// <returns>The source.</returns>
    public TrackStatsSource ReadTrackStatsSource(Guid matchId)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var (head, token) = _db.Read((c, t) => (ReadTrackStatsHead(c, t, matchId), ChangeToken(c, t)));
            BetweenTrackStatsReads?.Invoke(attempt);
            var tracks = head.Tracks.Select(x => x.Track).ToList();
            var points = new IReadOnlyList<TrackPoint>[tracks.Count];
            var chunks = Enumerable.Range(0, Math.Min(MaxParallelPointReaders, Math.Max(1, Environment.ProcessorCount)))
                .Select(i => Enumerable.Range(0, tracks.Count).Where(n => n % Math.Min(MaxParallelPointReaders, Math.Max(1, Environment.ProcessorCount)) == i).ToList())
                .Where(list => list.Count > 0)
                .ToList();
            var stale = 0;
            try
            {
                Parallel.ForEach(chunks, new ParallelOptions { MaxDegreeOfParallelism = chunks.Count }, chunk =>
                {
                    _db.Read((c, t) =>
                    {
                        if (!string.Equals(ChangeToken(c, t), token, StringComparison.Ordinal))
                        {
                            Interlocked.Exchange(ref stale, 1);
                            return 0;
                        }

                        foreach (var n in chunk) points[n] = ReadAllPointsOfTrack(c, t, tracks[n].Id);
                        return 0;
                    });
                });
            }
            catch (AggregateException error) when (error.InnerExceptions.Count > 0)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerExceptions[0]).Throw();
            }

            if (Volatile.Read(ref stale) == 0)
            {
                return head with { Tracks = [.. tracks.Select((track, n) => new StoredTrack(track, points[n]))] };
            }
        }

        return _db.Read((c, t) => ReadTrackStatsSource(c, t, matchId));
    }

    /// <summary>What changes whenever something that the statistics read is written: the last audit entry (every edit), the tracks and the pitch projection rows (a CV import and a projection).</summary>
    private static string ChangeToken(SqliteConnection c, SqliteTransaction t) =>
        Convert.ToString(Sql.Scalar(c, t, "select (select coalesce(max(seq), 0) from audit_entries) || '|' || (select count(*) from tracks) || '|' || (select count(*) from tracks where is_deleted = 0) || '|' || "
            + "(select coalesce(group_concat(video_id || fingerprint || completed_at, ','), '') from pitch_projection)"), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>The whole read in one transaction on one connection (the fallback when the parallel read keeps meeting writes).</summary>
    private static TrackStatsSource ReadTrackStatsSource(SqliteConnection c, SqliteTransaction t, Guid matchId)
    {
        var head = ReadTrackStatsHead(c, t, matchId);
        return head with { Tracks = [.. head.Tracks.Select(x => new StoredTrack(x.Track, ReadAllPointsOfTrack(c, t, x.Track.Id)))] };
    }

    /// <summary>Everything but the points: the tracks are in the result with no points.</summary>
    private static TrackStatsSource ReadTrackStatsHead(SqliteConnection c, SqliteTransaction t, Guid matchId)
    {
        var id = Sql.Id(matchId);
        var match = Sql.Query(c, t, "select * from matches where id = $p0", id).Select(ToMatch).SingleOrDefault()
            ?? throw new StorageException(StorageErrorCodes.NotFound, "The match is not in the project.");

        var teams = new List<Team>();
        var players = new List<Player>();
        foreach (var teamId in new[] { match.HomeTeamId, match.AwayTeamId }.Distinct())
        {
            var team = Sql.Query(c, t, "select * from teams where id = $p0", Sql.Id(teamId)).Select(ToTeam).SingleOrDefault();
            if (team is null) continue;
            teams.Add(team);
            players.AddRange(Sql.Query(c, t, "select * from players where team_id = $p0 order by display_name, id", Sql.Id(teamId)).Select(r => new Player
            {
                Id = r.Guid("id"),
                TeamId = r.Guid("team_id"),
                DisplayName = r.Str("display_name"),
                ShirtNumber = r.Known("shirt_number", col => (int)r.Long(col)),
                Position = r.Known("position", r.Str),
            }));
        }

        var periods = Sql.Query(c, t, "select * from periods where match_id = $p0 order by idx, video_id", id).Select(r => new Period
        {
            MatchId = r.Guid("match_id"),
            Index = (int)r.Long("idx"),
            VideoId = VideoId.Parse(r.Str("video_id")),
            Span = new KnownFrameSpan(r.Known("span_start", r.Long), r.Known("span_end", r.Long)),
        }).ToList();

        var directions = Sql.Query(c, t, "select * from attacking_directions where match_id = $p0 order by period_index, team_id", id).Select(r => new AttackingDirection
        {
            MatchId = r.Guid("match_id"),
            PeriodIndex = (int)r.Long("period_index"),
            TeamId = r.Guid("team_id"),
            Direction = r.Known("direction", r.Enum<PlayDirection>),
        }).ToList();

        var videoIds = Sql.Query(c, t, "select video_id from videos order by video_id").Select(r => r.Str("video_id")).ToList();
        var videos = videoIds.Select(v => ReadVideo(c, t, VideoId.Parse(v))!).ToList();

        var tracks = new List<StoredTrack>();
        foreach (var video in videos)
        {
            var videoTracks = Sql.Query(c, t, "select * from tracks where video_id = $p0 and is_deleted = 0 order by cv_run_id, cv_track_id, id", video.Id.Hex).Select(ToTrack).ToList();
            if (videoTracks.Count == 0) continue;
            foreach (var track in videoTracks) tracks.Add(new StoredTrack(track, []));
        }

        return new TrackStatsSource { Match = match, Teams = teams, Players = players, Periods = periods, AttackingDirections = directions, Videos = videos, Tracks = tracks };
    }
}
