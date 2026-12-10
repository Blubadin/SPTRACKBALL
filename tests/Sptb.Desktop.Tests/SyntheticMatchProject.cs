using System.Globalization;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T18a: a synthetic full-match project (22 tracks x 81,000 frames = 45 minutes at 30 fps, about 1.78 million track points) generated in a temp folder at test time and
/// deleted afterwards (never committed). The bulk insert writes the same rows the CV import writes, but through one raw connection in one transaction (test code only; production
/// code writes only through <see cref="ProjectStore"/>).
/// </summary>
internal sealed class SyntheticMatchProject : IDisposable
{
    public const int TrackCount = 22;
    public const long FrameCount = 81_000;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t18a-" + Guid.NewGuid().ToString("N"));

    private readonly double _footYOffset;
    private readonly int _imageWidth;
    private readonly int _imageHeight;
    private int _nextTrackOffset;

    /// <param name="trackCount">Tracks.</param>
    /// <param name="frameCount">Frames per track.</param>
    /// <param name="imageWidth">Picture width of the bound video.</param>
    /// <param name="imageHeight">Picture height of the bound video.</param>
    /// <param name="footYOffset">Added to the picture row of every box (T16m: keeps the feet below the horizon of a synthetic camera).</param>
    public SyntheticMatchProject(int trackCount = TrackCount, long frameCount = FrameCount, int imageWidth = 1920, int imageHeight = 1080, double footYOffset = 100)
    {
        _footYOffset = footYOffset;
        _imageWidth = imageWidth;
        _imageHeight = imageHeight;
        TrackCountUsed = trackCount;
        FrameCountUsed = frameCount;
        Directory.CreateDirectory(_dir);
        ProjectPath = Path.Combine(_dir, "full-match.sptb");
        VideoId = VideoId.Parse(new string('c', 64));
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using (var store = ProjectStore.Create(ProjectPath))
        {
            var verified = ReviewTracksConfigAndCacheTests.MakeVerified(VideoId.Hex, frameCount, cfr: true, decoded: frameCount, width: imageWidth, height: imageHeight);
            store.BindVideo(verified, @"C:\video\full-match.mp4", "test");
            store.SaveTeam(Team(TeamA, "Home Synthetic"), "test");
            store.SaveTeam(Team(TeamB, "Away Synthetic"), "test");
        }

        BulkInsert(VideoId, RunId, 0, trackCount, frameCount, checkpoint: true);
        GenerationTime = timer.Elapsed;
        Store = ProjectStore.Open(ProjectPath);
    }

    public Guid TeamA { get; } = Guid.NewGuid();

    public Guid TeamB { get; } = Guid.NewGuid();

    public Guid RunId { get; } = Guid.NewGuid();

    public string ProjectPath { get; }

    public VideoId VideoId { get; }

    public ProjectStore Store { get; }

    public int TrackCountUsed { get; }

    public long FrameCountUsed { get; }

    public TimeSpan GenerationTime { get; }

    public void Dispose()
    {
        Store.Dispose();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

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

    /// <summary>
    /// Binds a second video to the project and gives it tracks (test code only: raw rows next to the open store). The track ids continue after the first video's, so they stay unique.
    /// </summary>
    /// <param name="idDigit">The hex digit the video id is made of (64 times).</param>
    /// <param name="trackCount">Tracks.</param>
    /// <param name="frameCount">Frames per track.</param>
    /// <returns>The new video's id.</returns>
    public VideoId AddVideo(char idDigit, int trackCount, long frameCount)
    {
        var id = VideoId.Parse(new string(idDigit, 64));
        var verified = ReviewTracksConfigAndCacheTests.MakeVerified(id.Hex, frameCount, cfr: true, decoded: frameCount, width: _imageWidth, height: _imageHeight);
        Store.BindVideo(verified, @"C:\video\second-" + idDigit + ".mp4", "test");
        BulkInsert(id, Guid.NewGuid(), _nextTrackOffset, trackCount, frameCount, checkpoint: false);
        return id;
    }

    private void BulkInsert(VideoId video, Guid runId, int trackOffset, int trackCount, long frameCount, bool checkpoint)
    {
        _nextTrackOffset = trackOffset + trackCount;
        var connectionString = new SqliteConnectionStringBuilder { DataSource = ProjectPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        Exec(connection, null, "pragma foreign_keys = on");
        Exec(connection, null, "pragma synchronous = off");
        using (var transaction = connection.BeginTransaction())
        {
            using (var run = connection.CreateCommand())
            {
                run.Transaction = transaction;
                run.CommandText = "insert into cv_runs(id, video_id, manifest_json, contract_version, imported_at, imported_by, status, frames_start, frames_end, team_a, team_a_unk, team_b, team_b_unk) "
                    + "values ($id, $video, '{}', 'cv-io-v1', $at, 'test', 'Completed', 0, $end, $a, null, $b, null)";
                run.Parameters.AddWithValue("$id", runId.ToString("D"));
                run.Parameters.AddWithValue("$video", video.Hex);
                run.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                run.Parameters.AddWithValue("$end", frameCount - 1);
                run.Parameters.AddWithValue("$a", TeamA.ToString("D"));
                run.Parameters.AddWithValue("$b", TeamB.ToString("D"));
                run.ExecuteNonQuery();
            }

            using var insertTrack = connection.CreateCommand();
            insertTrack.Transaction = transaction;
            insertTrack.CommandText = "insert into tracks(id, video_id, cv_run_id, cv_track_id, is_pinned, needs_review, role, role_unk, team_id, team_id_unk, team_confidence, team_confidence_unk, "
                + "kit_l, kit_a, kit_b, kit_unk, player_id, player_id_unk, identity_source, source, confidence, confidence_unk) "
                + "values ($id, $video, $run, $cv, 0, 0, 'Player', null, $team, null, 0.9, null, null, null, null, 'NotTagged', null, 'NotTagged', 'Cv', 'Cv', null, 'NotApplicable')";
            var tId = insertTrack.Parameters.Add("$id", SqliteType.Text);
            insertTrack.Parameters.AddWithValue("$video", video.Hex);
            insertTrack.Parameters.AddWithValue("$run", runId.ToString("D"));
            var tCv = insertTrack.Parameters.Add("$cv", SqliteType.Integer);
            var tTeam = insertTrack.Parameters.Add("$team", SqliteType.Text);

            using var insertPoint = connection.CreateCommand();
            insertPoint.Transaction = transaction;
            insertPoint.CommandText = "insert into track_points(track_id, frame, x1, y1, x2, y2, foot_x, foot_y, pitch_x, pitch_y, pitch_unk, in_pitch, in_pitch_unk, source, confidence, confidence_unk) "
                + "values ($track, $frame, $x1, $y1, $x2, $y2, $fx, $fy, null, null, 'NoCalibration', null, 'NotApplicable', 'Cv', 0.9, null)";
            var pTrack = insertPoint.Parameters.Add("$track", SqliteType.Text);
            var pFrame = insertPoint.Parameters.Add("$frame", SqliteType.Integer);
            var pX1 = insertPoint.Parameters.Add("$x1", SqliteType.Real);
            var pY1 = insertPoint.Parameters.Add("$y1", SqliteType.Real);
            var pX2 = insertPoint.Parameters.Add("$x2", SqliteType.Real);
            var pY2 = insertPoint.Parameters.Add("$y2", SqliteType.Real);
            var pFx = insertPoint.Parameters.Add("$fx", SqliteType.Real);
            var pFy = insertPoint.Parameters.Add("$fy", SqliteType.Real);

            for (var i = 0; i < trackCount; i++)
            {
                var id = TrackId(trackOffset + i).ToString("D");
                tId.Value = id;
                tCv.Value = i + 1;
                tTeam.Value = (i % 2 == 0 ? TeamA : TeamB).ToString("D");
                insertTrack.ExecuteNonQuery();
                pTrack.Value = id;
                for (long f = 0; f < frameCount; f++)
                {
                    var x = 60.0 + (i * 80) + (20.0 * Math.Sin(f / 50.0));
                    var y = _footYOffset + ((i % 11) * 40) + (10.0 * Math.Cos(f / 70.0));
                    pFrame.Value = f;
                    pX1.Value = x;
                    pY1.Value = y;
                    pX2.Value = x + 30;
                    pY2.Value = y + 80;
                    pFx.Value = x + 15;
                    pFy.Value = y + 80;
                    insertPoint.ExecuteNonQuery();
                }
            }

            transaction.Commit();
        }

        if (checkpoint)
        {
            Exec(connection, null, "pragma wal_checkpoint(truncate)");
        }
    }

    /// <summary>The id of synthetic track <paramref name="index"/> (stable across the project).</summary>
    public static Guid TrackId(int index) => new(index + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);

    private static void Exec(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // test code: the SQL is a constant of this file
        command.CommandText = sql;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }
}
