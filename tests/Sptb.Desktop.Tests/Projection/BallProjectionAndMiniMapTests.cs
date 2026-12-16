using Microsoft.Data.Sqlite;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Review;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T17b: <see cref="PitchProjectionService"/> projects visible known ball points and <see cref="MiniMapViewModel"/> exposes broken pitch trails.</summary>
public sealed class BallProjectionAndMiniMapTests
{
    [Fact]
    public async Task Pitch_projection_service_projects_imported_ball_rows_and_leaves_unknown_and_human_rows_intact()
    {
        using var project = new SyntheticMatchProject(2, 10, ProjectionKit.ImageWidth, ProjectionKit.ImageHeight, ProjectionKit.FootYOffset);
        ProjectionKit.SaveMatch(project, 105, 68);
        project.Store.SaveCalibration(ProjectionKit.Calibrate(project.VideoId, 0, 9), ProjectionKit.Actor);

        // Ball rows exactly as the CV import writes them (state/img/pitch columns), made from known pitch points through the synthetic camera.
        var truth = new Dictionary<long, PitchPoint>
        {
            [0] = new(30, 20),
            [1] = new(60, 40),
            [4] = new(80, 10),
        };
        var imageOf = truth.ToDictionary(kv => kv.Key, kv => ProjectionKit.ToImage(kv.Value));
        InsertBallRows(project, imageOf);

        using var svc = new PitchProjectionService(() => project.Store);
        svc.RequestRecompute();
        await svc.WaitIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(PitchProjectionPhase.UpToDate, svc.Phase);

        var rows = project.Store.ListBallPoints(project.VideoId).ToDictionary(r => r.Frame);
        Assert.Equal(5, rows.Count);

        // Visible rows with a known image point got the pitch position of that point (within a few centimetres).
        foreach (var frame in new long[] { 0, 1, 4 })
        {
            var row = rows[frame];
            Assert.True(row.Pitch.IsKnown, $"frame {frame} must have a pitch position");
            Assert.InRange(Math.Abs(row.Pitch.Value.X - truth[frame].X), 0, 0.1);
            Assert.InRange(Math.Abs(row.Pitch.Value.Y - truth[frame].Y), 0, 0.1);
            Assert.Equal(imageOf[frame], row.Image.Value); // the picture position is never touched
        }

        // UNKNOWN rows (CV did not find the ball) stay UNKNOWN: no position is invented.
        Assert.False(rows[2].State.IsKnown);
        Assert.False(rows[2].Image.IsKnown);
        Assert.False(rows[2].Pitch.IsKnown);

        // A Source=Human row keeps its source and picture position (and gets the pitch position of THAT picture point).
        Assert.Equal(Source.Human, rows[4].Source);
        Assert.Equal(Source.Interpolated, rows[1].Source);
        Assert.Equal(Source.Cv, rows[0].Source);
    }

    private static void InsertBallRows(SyntheticMatchProject project, IReadOnlyDictionary<long, ImagePoint> image)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = project.ProjectPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "pragma foreign_keys = on";
        command.ExecuteNonQuery();
        void Insert(long frame, string? state, string? stateUnk, ImagePoint? img, string source, double confidence)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "insert into ball_points(video_id, frame, state, state_unk, img_x, img_y, img_unk, pitch_x, pitch_y, pitch_unk, source, confidence, confidence_unk, cv_run_id) "
                + "values ($v, $f, $s, $su, $x, $y, $iu, null, null, 'NoCalibration', $src, $c, null, $run)";
            cmd.Parameters.AddWithValue("$v", project.VideoId.Hex);
            cmd.Parameters.AddWithValue("$f", frame);
            cmd.Parameters.AddWithValue("$s", (object?)state ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$su", (object?)stateUnk ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$x", img is { } i ? i.X : DBNull.Value);
            cmd.Parameters.AddWithValue("$y", img is { } j ? j.Y : DBNull.Value);
            cmd.Parameters.AddWithValue("$iu", img is null ? "NotObserved" : DBNull.Value);
            cmd.Parameters.AddWithValue("$src", source);
            cmd.Parameters.AddWithValue("$c", confidence);
            cmd.Parameters.AddWithValue("$run", source == "Human" ? DBNull.Value : project.RunId.ToString("D"));
            cmd.ExecuteNonQuery();
        }

        Insert(0, "Visible", null, image[0], "Cv", 0.9);
        Insert(1, "Visible", null, image[1], "Interpolated", 0.7);
        Insert(2, null, "NotObserved", null, "Cv", 0.0);
        Insert(3, "NotVisible", null, null, "Cv", 0.0);
        Insert(4, "Visible", null, image[4], "Human", 1.0);
    }

    [Fact]
    public void Minimap_receives_ball_overlay_and_breaks_trail_on_unknown()
    {
        var vm = new MiniMapViewModel();
        var videoId = VideoId.Parse(new string('d', 64));
        var pts = new List<BallPoint>
        {
            new() { VideoId = videoId, Frame = 0, State = Known.Of(BallState.Visible), Image = Known.Of(new ImagePoint(100, 100)), Pitch = Known.Of(new PitchPoint(10, 20)), Confidence = Known.Of(0.9), Source = Source.Cv },
            new() { VideoId = videoId, Frame = 1, State = Known.Of(BallState.Visible), Image = Known.Of(new ImagePoint(110, 105)), Pitch = Known.Of(new PitchPoint(12, 22)), Confidence = Known.Of(0.9), Source = Source.Cv },
            new() { VideoId = videoId, Frame = 2, State = Known.Unknown<BallState>(UnknownReason.NotObserved), Image = Known.Unknown<ImagePoint>(UnknownReason.NotObserved), Pitch = Known.Unknown<PitchPoint>(UnknownReason.NotObserved), Confidence = Known.Of(0.0), Source = Source.Cv },
            new() { VideoId = videoId, Frame = 3, State = Known.Of(BallState.Visible), Image = Known.Of(new ImagePoint(130, 115)), Pitch = Known.Of(new PitchPoint(20, 25)), Confidence = Known.Of(0.7), Source = Source.Interpolated },
            new() { VideoId = videoId, Frame = 4, State = Known.Of(BallState.Visible), Image = Known.Of(new ImagePoint(140, 120)), Pitch = Known.Of(new PitchPoint(22, 26)), Confidence = Known.Of(0.9), Source = Source.Cv },
        };

        var ballPitch = BallOverlay.FromPitchPoints(4, pts);
        var context = new MiniMapContext(Known.Of(105.0), Known.Of(68.0));
        vm.ShowFrame(new FrameOverlay([], [], context, BallOverlay.Empty, ballPitch));

        Assert.NotNull(vm.Ball.Current);
        Assert.Equal(22.0, vm.Ball.Current!.X);
        Assert.Equal(2, vm.Ball.Segments.Count);
        Assert.Equal([0L, 1L], vm.Ball.Segments[0].Points.Select(p => p.Frame).ToArray());
        Assert.Equal([3L, 4L], vm.Ball.Segments[1].Points.Select(p => p.Frame).ToArray());

        // UNKNOWN frame -> nothing drawn
        vm.ShowFrame(new FrameOverlay([], [], context, BallOverlay.Empty, BallOverlay.FromPitchPoints(2, pts)));
        Assert.Null(vm.Ball.Current);
    }
}
