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

    /// <summary>What <see cref="ProjectStore.ReadTrackStatsChangeToken"/> gave in the transaction that read the match, the teams and the tracks: when the token is the same later, nothing that the statistics read was written in between (a pitch projection that is running writes without changing it, see there). Null when not recorded.</summary>
    public string? ChangeToken { get; init; }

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
    /// <see cref="StorageErrorCodes.NotFound"/> when the match is not in the project, and <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> is cancelled (the read stops between rows).
    /// <para>
    /// <b>Consistency.</b> With <paramref name="singleTransaction"/> true everything is read in one read transaction on one connection: one moment of the data, always (the export uses this). By default the points
    /// are read by up to eight connections at once (one transaction each) because one connection needs about 7 s for a whole match; SQLite cannot share a snapshot between connections, so every one of them first
    /// checks <see cref="ReadTrackStatsChangeToken"/> against the one of the first transaction, and the read starts again (up to three times, then in one transaction) when it changed. That catches edits, imports
    /// and a finished pitch projection. It does <b>not</b> catch a pitch projection that is running: it commits batches of 50,000 rows without changing the token, so a parallel read made while positions
    /// are being recalculated can hold old and new positions of different tracks. A caller that can know that a projection is running must not read then (the desktop tab waits for it to finish).
    /// </para>
    /// </summary>
    /// <param name="matchId">The match.</param>
    /// <param name="singleTransaction">True to read everything in one transaction (slower, always one moment).</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The source.</returns>
    public TrackStatsSource ReadTrackStatsSource(Guid matchId, bool singleTransaction = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        for (var attempt = 0; attempt < 3 && !singleTransaction; attempt++)
        {
            var (head, token) = _db.Read((c, t) => (ReadTrackStatsHead(c, t, matchId), ChangeToken(c, t)));
            BetweenTrackStatsReads?.Invoke(attempt);
            var tracks = head.Tracks.Select(x => x.Track).ToList();
            var points = new IReadOnlyList<TrackPoint>[tracks.Count];
            var readers = Math.Min(MaxParallelPointReaders, Math.Max(1, Environment.ProcessorCount));
            var chunks = Enumerable.Range(0, readers)
                .Select(i => Enumerable.Range(0, tracks.Count).Where(n => n % readers == i).ToList())
                .Where(list => list.Count > 0)
                .ToList();
            var stale = 0;
            try
            {
                Parallel.ForEach(chunks, new ParallelOptions { MaxDegreeOfParallelism = chunks.Count, CancellationToken = cancellationToken }, chunk =>
                {
                    _db.Read((c, t) =>
                    {
                        if (!string.Equals(ChangeToken(c, t), token, StringComparison.Ordinal))
                        {
                            Interlocked.Exchange(ref stale, 1);
                            return 0;
                        }

                        ReadAllPointsOfTracks(c, tracks, chunk, points, cancellationToken);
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
                return head with { ChangeToken = token, Tracks = [.. tracks.Select((track, n) => new StoredTrack(track, points[n]))] };
            }
        }

        return _db.Read((c, t) => ReadTrackStatsSource(c, t, matchId, cancellationToken));
    }

    /// <summary>
    /// A cheap token (a few small queries, no points) that changes whenever something the track statistics read is written by an audited edit, an import, or a finished pitch projection: the last audit entry, the number
    /// of tracks (and not deleted ones), and the pitch projection rows. When it is the same as the <see cref="TrackStatsSource.ChangeToken"/> of a source that was read earlier, that source is still current. A pitch
    /// projection that is running does not change it until it writes its row at the end.
    /// </summary>
    /// <returns>The token (opaque text).</returns>
    public string ReadTrackStatsChangeToken() => _db.Read((c, t) => ChangeToken(c, t));

    /// <summary>What changes whenever something that the statistics read is written: the last audit entry (every edit), the tracks and the pitch projection rows (a CV import and a projection).</summary>
    private static string ChangeToken(SqliteConnection c, SqliteTransaction t) =>
        Convert.ToString(Sql.Scalar(c, t, "select (select coalesce(max(seq), 0) from audit_entries) || '|' || (select count(*) from tracks) || '|' || (select count(*) from tracks where is_deleted = 0) || '|' || "
            + "(select coalesce(group_concat(video_id || fingerprint || completed_at, ','), '') from pitch_projection)"), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>The whole read in one transaction on one connection (the fallback when the parallel read keeps meeting writes, and the read of the export).</summary>
    private static TrackStatsSource ReadTrackStatsSource(SqliteConnection c, SqliteTransaction t, Guid matchId, CancellationToken cancellationToken = default)
    {
        var token = ChangeToken(c, t);
        var head = ReadTrackStatsHead(c, t, matchId);
        var tracks = head.Tracks.Select(x => x.Track).ToList();
        var points = new IReadOnlyList<TrackPoint>[tracks.Count];
        var indices = Enumerable.Range(0, tracks.Count).ToList();
        ReadAllPointsOfTracks(c, tracks, indices, points, cancellationToken);
        return head with { ChangeToken = token, Tracks = [.. tracks.Select((track, n) => new StoredTrack(track, points[n]))] };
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
