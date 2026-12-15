using System.Globalization;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Export;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    /// <summary>
    /// One export run (T23) inside ONE read transaction of the project, so every file shows the same moment of the data. It reads the project, writes the tables to <c>temp</c> (a folder next to the destination),
    /// writes the dictionary, Sportscode and the manifest, and returns what it wrote. It never touches the destination: <see cref="ExportData"/> renames the finished temp folder at the end.
    /// Nested in <see cref="ProjectStore"/> so that it uses the same row readers as every other read of the store (an exported value is exactly the value the program shows).
    /// </summary>
    private sealed partial class ExportJob
    {
        private const int TickRows = 4096;

        private readonly SqliteConnection _c;
        private readonly SqliteTransaction _t;
        private readonly ExportRequest _request;
        private readonly ExportProgressSink _progress;
        private readonly CancellationToken _ct;
        private readonly string _temp;
        private readonly List<ExportFile> _files = [];

        private ProjectInfo _info = null!;
        private Match _match = null!;
        private List<(Team Team, string Side)> _teams = [];
        private Dictionary<Guid, string> _sideOf = [];
        private List<Player> _players = [];
        private List<Period> _periods = [];
        private Dictionary<VideoId, List<Period>> _periodsByVideo = [];
        private Dictionary<(int Period, Guid Team), Known<PlayDirection>> _directions = [];
        private List<Video> _videos = [];
        private Dictionary<VideoId, Video> _videoById = [];
        private List<Event> _events = [];
        private int _deletedEventsLeftOut;
        private int _deletedTracksLeftOut;
        private List<TrackRow> _tracks = [];
        private Dictionary<VideoId, long> _ballCounts = [];
        private List<Calibration> _calibrations = [];
        private List<CvRun> _cvRuns = [];
        private Dictionary<Guid, List<string>> _playlistsOfEvent = [];
        private Dictionary<VideoId, PitchProjectionState?> _projections = [];
        private readonly Dictionary<(Guid Template, int Version, string Code), CodeButton?> _buttons = [];
        private Dictionary<Guid, Player> _playerById = [];
        private Dictionary<Guid, Team> _teamById = [];
        private int _sportscodeSkipped;

        public ExportJob(SqliteConnection c, SqliteTransaction t, ExportRequest request, DateTimeOffset now, ExportProgressSink progress, string temp, CancellationToken ct)
        {
            _c = c;
            _t = t;
            _request = request;
            Now = now;
            _progress = progress;
            _temp = temp;
            _ct = ct;
        }

        public DateTimeOffset Now { get; }

        private sealed record TrackRow(Track Track, long PointCount, long? FirstFrame, long? LastFrame);

        public ExportResult Run()
        {
            ReadProject();
            _progress.SetTotal(TotalRows());
            _progress.Report("tables", null);

            WriteMatch();
            WriteTeams();
            WritePlayers();
            WriteVideos();
            WriteHalves();
            WriteEvents();
            WriteTracks();
            WriteTrackPoints();
            WriteBallPoints();
            WriteCalibrations();
            WriteCalibrationPairs();
            WriteCvRuns();
            WriteTrackStats();

            _ct.ThrowIfCancellationRequested();
            _progress.Report("dictionary", null);
            WriteDictionary();
            if (_request.Sportscode)
            {
                _ct.ThrowIfCancellationRequested();
                _progress.Report("sportscode", null);
                WriteSportscode();
            }

            _ct.ThrowIfCancellationRequested();
            _progress.Report("manifest", null);
            var manifestSha = WriteManifest();
            return new ExportResult(string.Empty, _files, manifestSha, _sportscodeSkipped);
        }

        // ------------------------------------------------------------------ reading

        private void ReadProject()
        {
            var info = Sql.Query(_c, _t, "select id, created_at, app_version from project where singleton = 1").Single();
            _info = new ProjectInfo
            {
                Id = info.Guid("id"),
                CreatedAt = info.Time("created_at"),
                AppVersion = info.Str("app_version"),
                SchemaVersion = (int)Sql.ScalarLong(_c, _t, "pragma user_version"),
            };

            var matchId = Sql.Id(_request.MatchId);
            _match = Sql.Query(_c, _t, "select * from matches where id = $p0", matchId).Select(ToMatch).SingleOrDefault()
                ?? throw new StorageException(ExportErrorCodes.MatchNotFound, "The match to export is not in the project.");

            var wanted = new List<(Guid Id, string Side)> { (_match.HomeTeamId, "home") };
            if (_match.AwayTeamId != _match.HomeTeamId) wanted.Add((_match.AwayTeamId, "away"));
            _teams = [];
            foreach (var (id, side) in wanted)
            {
                _teams.Add((Sql.Query(_c, _t, "select * from teams where id = $p0", Sql.Id(id)).Select(ToTeam).Single(), side));
            }

            _sideOf = _teams.ToDictionary(x => x.Team.Id, x => x.Side);
            _teamById = _teams.ToDictionary(x => x.Team.Id, x => x.Team);

            var players = new List<Player>();
            foreach (var (team, _) in _teams)
            {
                players.AddRange(Sql.Query(_c, _t, "select * from players where team_id = $p0", Sql.Id(team.Id)).Select(r => new Player
                {
                    Id = r.Guid("id"),
                    TeamId = r.Guid("team_id"),
                    DisplayName = r.Str("display_name"),
                    ShirtNumber = r.Known("shirt_number", col => (int)r.Long(col)),
                    Position = r.Known("position", r.Str),
                }));
            }

            _players = [.. players
                .OrderBy(p => _sideOf[p.TeamId] == "home" ? 0 : 1)
                .ThenBy(p => p.ShirtNumber.IsKnown ? 0 : 1)
                .ThenBy(p => p.ShirtNumber.IsKnown ? p.ShirtNumber.Value : 0)
                .ThenBy(p => p.DisplayName, StringComparer.Ordinal)
                .ThenBy(p => Sql.Id(p.Id), StringComparer.Ordinal)];
            _playerById = _players.ToDictionary(p => p.Id);

            _periods = [.. Sql.Query(_c, _t, "select * from periods where match_id = $p0 order by idx, video_id", matchId).Select(r => new Period
            {
                MatchId = r.Guid("match_id"),
                Index = (int)r.Long("idx"),
                VideoId = VideoId.Parse(r.Str("video_id")),
                Span = new KnownFrameSpan(r.Known("span_start", r.Long), r.Known("span_end", r.Long)),
            })];
            _periodsByVideo = [];
            foreach (var p in _periods)
            {
                if (!_periodsByVideo.TryGetValue(p.VideoId, out var list)) _periodsByVideo[p.VideoId] = list = [];
                list.Add(p);
            }

            _directions = [];
            foreach (var r in Sql.Query(_c, _t, "select * from attacking_directions where match_id = $p0", matchId))
            {
                _directions[((int)r.Long("period_index"), r.Guid("team_id"))] = r.Known("direction", r.Enum<PlayDirection>);
            }

            var videoIds = Sql.Query(_c, _t, "select video_id from videos order by video_id").Select(r => r.Str("video_id")).ToList();
            _videos = [.. videoIds.Select(id => ReadVideo(_c, _t, VideoId.Parse(id))!)];
            _videoById = _videos.ToDictionary(v => v.Id);

            _events = [.. Sql.Query(_c, _t, "select * from events where match_id = $p0 and is_deleted = 0", matchId).Select(ToEvent)];
            _events.Sort(CompareEvents);
            _deletedEventsLeftOut = (int)Sql.ScalarLong(_c, _t, "select count(*) from events where match_id = $p0 and is_deleted = 1", matchId);

            _tracks = [.. Sql.Query(_c, _t,
                "select k.*, (select count(*) from track_points p where p.track_id = k.id) as point_count, (select min(frame) from track_points p where p.track_id = k.id) as first_frame, "
                + "(select max(frame) from track_points p where p.track_id = k.id) as last_frame from tracks k where (k.is_deleted = 0 or $p0 = 1) order by k.video_id, k.cv_run_id, k.cv_track_id, k.id",
                _request.IncludeDeletedTracks ? 1L : 0L).Select(r => new TrackRow(ToTrack(r), r.Long("point_count"), r.LongOrNull("first_frame"), r.LongOrNull("last_frame")))];
            _deletedTracksLeftOut = _request.IncludeDeletedTracks ? 0 : (int)Sql.ScalarLong(_c, _t, "select count(*) from tracks where is_deleted = 1");

            _ballCounts = [];
            foreach (var video in _videos)
            {
                _ballCounts[video.Id] = Sql.ScalarLong(_c, _t, "select count(*) from ball_points where video_id = $p0", video.Id.Hex);
            }

            _calibrations = [];
            foreach (var video in _videos)
            {
                _calibrations.AddRange(Sql.Query(_c, _t, "select * from calibrations where video_id = $p0 order by valid_start, id", video.Id.Hex).Select(ToCalibration));
            }

            _cvRuns = [];
            foreach (var video in _videos)
            {
                _cvRuns.AddRange(Sql.Query(_c, _t, "select * from cv_runs where video_id = $p0 order by imported_at, id", video.Id.Hex).Select(r => new CvRun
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
                }));
            }

            _playlistsOfEvent = [];
            foreach (var row in Sql.Query(_c, _t,
                "select p.name as name, i.event_id as event_id from playlist_items i join playlists p on p.id = i.playlist_id where p.is_deleted = 0 order by p.name, p.id, i.position"))
            {
                var eventId = row.Guid("event_id");
                if (!_playlistsOfEvent.TryGetValue(eventId, out var names)) _playlistsOfEvent[eventId] = names = [];
                var name = row.Str("name");
                if (!names.Contains(name, StringComparer.Ordinal)) names.Add(name);
            }

            _projections = [];
            foreach (var video in _videos)
            {
                _projections[video.Id] = Sql.Query(_c, _t, "select fingerprint, row_count, completed_at from pitch_projection where video_id = $p0", video.Id.Hex)
                    .Select(r => new PitchProjectionState(r.Str("fingerprint"), r.Long("row_count"), r.Time("completed_at"))).SingleOrDefault();
            }

            ReadTrackStats();
        }

        private static Calibration ToCalibration(Row r) => new()
        {
            Id = r.Guid("id"),
            VideoId = VideoId.Parse(r.Str("video_id")),
            ValidSpan = new FrameSpan(r.Long("valid_start"), r.Long("valid_end")),
            G1Side = r.Known("g1_side", r.Enum<ImageSide>),
            Pairs = [.. (System.Text.Json.JsonSerializer.Deserialize<double[][]>(r.Str("pairs_json")) ?? [])
                .Select(p => new CalibrationPair(new ImagePoint(p[0], p[1]), new PitchPoint(p[2], p[3]), p.Length > 4 && p[4] != 0))],
            Homography = System.Text.Json.JsonSerializer.Deserialize<double[]>(r.Str("homography_json")) ?? [],
            ReprojectionErrorPx = r.Known("reproj_px", r.Dbl),
            CheckErrorM = r.Known("check_m", r.Dbl),
            IsValid = r.Bool("is_valid"),
            ConfirmedBy = r.Known("confirmed_by", r.Str),
            ModelKind = r.Enum<CalibrationModelKind>("model_kind"),
            ModelParams = System.Text.Json.JsonSerializer.Deserialize<double[]>(r.Str("model_params_json")) ?? [],
        };

        private long TotalRows() =>
            1 + _teams.Count + _players.Count + _videos.Count + _periods.Count + _events.Count + _tracks.Count + _tracks.Sum(t => t.PointCount) + _ballCounts.Values.Sum() + _calibrations.Count
            + _calibrations.Sum(c => (long)c.Pairs.Count) + _cvRuns.Count + TrackStatsRows();

        private static int CompareEvents(Event a, Event b)
        {
            var c = string.CompareOrdinal(a.VideoId.Hex, b.VideoId.Hex);
            if (c != 0) return c;
            c = a.Span.Start.CompareTo(b.Span.Start);
            if (c != 0) return c;
            c = a.Span.End.CompareTo(b.Span.End);
            return c != 0 ? c : string.CompareOrdinal(Sql.Id(a.Id), Sql.Id(b.Id));
        }

        // ------------------------------------------------------------------ helpers shared by the writers

        private TableOutput Open(TableSpec spec) =>
            new(spec, _request.Csv ? Path.Combine(_temp, spec.Name + ".csv") : null, _request.Parquet ? Path.Combine(_temp, spec.Name + ".parquet") : null);

        /// <summary>Closes a table and lists its files.</summary>
        private void Finish(TableSpec spec, TableOutput output)
        {
            output.Complete();
            if (_request.Csv) AddFile(spec.Name + ".csv", "table", "csv", spec.Name, output.RowCount);
            if (_request.Parquet) AddFile(spec.Name + ".parquet", "table", "parquet", spec.Name, output.RowCount);
        }

        private void AddFile(string name, string kind, string format, string? table, long? rows, string? videoId = null)
        {
            var path = Path.Combine(_temp, name);
            var info = new FileInfo(path);
            using var stream = File.OpenRead(path);
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
            _files.Add(new ExportFile(name, kind, format, table, rows, info.Length, hash, videoId));
        }

        private void RowDone(string table)
        {
            if (_progress.RowDone(table, TickRows)) _ct.ThrowIfCancellationRequested();
        }

        private static Known<TOut> Map<TIn, TOut>(Known<TIn> value, Func<TIn, TOut> convert)
            where TOut : notnull => value.TryGetValue(out var v) ? Domain.Known.Of(convert(v)) : Domain.Known.Unknown<TOut>(value.Reason!.Value);

        private static Known<string> Name<TEnum>(Known<TEnum> value)
            where TEnum : struct, Enum => Map(value, v => v.ToString());

        /// <summary>Free text a person typed: a known value that is empty or only white space is "not entered", that is UNKNOWN(NotTagged), never the empty string.</summary>
        private static Known<string> Free(Known<string> value) =>
            value.TryGetValue(out var text) && string.IsNullOrWhiteSpace(text) ? Known.Unknown<string>(UnknownReason.NotTagged) : value;

        private static Known<string> TextOf(Known<Guid> id) => Map(id, Sql.Id);

        private static Known<double> TimeSeconds(long frame, Video? video) =>
            video is { IsConstantFrameRate: true, FrameRateNum: > 0, FrameRateDen: > 0 }
                ? Domain.Known.Of(frame * (double)video.FrameRateDen / video.FrameRateNum)
                : Domain.Known.Unknown<double>(video is null ? UnknownReason.MissingData : UnknownReason.NotApplicable);

        private string SideText(Guid team) => _sideOf.TryGetValue(team, out var side) ? side : "other";

        private static string Hex(Rgb rgb) => string.Create(CultureInfo.InvariantCulture, $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}");

        private static string Iso(DateTimeOffset at) => Sql.Time(at);
    }
}
