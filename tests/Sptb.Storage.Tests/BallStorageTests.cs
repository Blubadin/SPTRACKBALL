using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T17b: <see cref="ProjectStore.ListBallPointsInRange"/> and <see cref="ProjectStore.UpdateBallPitchPositions"/>.</summary>
public sealed class BallStorageTests
{
    private static readonly CvTeamMapping Mapping = new(Known.Of(Kit.Home), Known.Of(Kit.Away));

    [Fact]
    public async Task List_in_range_and_update_ball_pitch_positions_guards_image_match()
    {
        using var temp = new TempFolder();
        var store = ProjectStore.Create(temp.File("ball.sptb"));
        Kit.Seed(store);
        var video = Kit.Verified();

        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 5, 100, 200)],
            Teams = [new TeamRow(1, "player", "a")],
            Ball =
            [
                new BallRow(0, "visible", 500f, 300f, 0.9f, "cv"),
                new BallRow(1, "visible", 510f, 305f, 0.8f, "interpolated"),
                new BallRow(2, "unknown", null, null, 0f, "cv"),
                new BallRow(3, "visible", 530f, 315f, 0.88f, "cv"),
            ],
        };

        await store.ImportCvRunAsync(video, await run.WriteAsync(temp.File("run-ball")), Mapping, Kit.Actor);

        var slice = store.ListBallPointsInRange(video.Id, 1, 3);
        Assert.Equal([1L, 2L, 3L], slice.Select(p => p.Frame).ToArray());

        // Guard: matching img_x/img_y updates, mismatched img_x/img_y (concurrent Source=Human edit) is skipped
        var updates = new List<BallPitchUpdate>
        {
            new(0, new ImagePoint(500, 300), Known.Of(new PitchPoint(12.5, 34.0))),
            new(1, new ImagePoint(999, 999), Known.Of(new PitchPoint(99.0, 99.0))), // mismatch -> must skip
        };

        var res = store.UpdateBallPitchPositions(video.Id, updates);
        Assert.Equal(1, res.Written);
        Assert.Equal(1, res.Skipped);

        var all = store.ListBallPoints(video.Id);
        Assert.True(all[0].Pitch.IsKnown);
        Assert.Equal(new PitchPoint(12.5, 34.0), all[0].Pitch.Value);
        Assert.False(all[1].Pitch.IsKnown);
        Assert.False(all[2].State.IsKnown);
        Assert.False(all[2].Image.IsKnown);
    }
}
