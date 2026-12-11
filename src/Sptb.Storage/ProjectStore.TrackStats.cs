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
    /// <summary>
    /// Reads the input of the track statistics for a match in one read transaction (so the numbers rest on one moment of the data). Reads every point of every track that is not deleted: call it off the UI thread
    /// (a full match is about 1.8 million points). Throws <see cref="StorageErrorCodes.NotFound"/> when the match is not in the project.
    /// </summary>
    /// <param name="matchId">The match.</param>
    /// <returns>The source.</returns>
    public TrackStatsSource ReadTrackStatsSource(Guid matchId) => _db.Read((c, t) => ReadTrackStatsSource(c, t, matchId));

    private static TrackStatsSource ReadTrackStatsSource(SqliteConnection c, SqliteTransaction t, Guid matchId)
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
            var byTrack = new Dictionary<Guid, List<TrackPoint>>();
            foreach (var point in ReadTrackPointsInRange(c, t, video.Id, 0, long.MaxValue))
            {
                if (!byTrack.TryGetValue(point.TrackId, out var list)) byTrack[point.TrackId] = list = [];
                list.Add(point);
            }

            foreach (var track in videoTracks) tracks.Add(new StoredTrack(track, byTrack.TryGetValue(track.Id, out var points) ? points : []));
        }

        return new TrackStatsSource { Match = match, Teams = teams, Players = players, Periods = periods, AttackingDirections = directions, Videos = videos, Tracks = tracks };
    }
}
