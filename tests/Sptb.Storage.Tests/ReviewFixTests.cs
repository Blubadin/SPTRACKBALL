using Sptb.Domain;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>Findings of the independent T06 review (S1-S3 and nits), written red-first.</summary>
public sealed class ReviewFixTests
{
    private static readonly CvTeamMapping Mapping = new(Known.Of(Kit.Home), Known.Of(Kit.Away));

    private static ProjectStore NewStore(TempFolder temp)
    {
        var store = ProjectStore.Create(temp.File("r.sptb"));
        Kit.Seed(store);
        return store;
    }

    private static CvRunBuilder Run(float shift = 0, bool ball = true) => new()
    {
        Tracks = [.. CvRunBuilder.Walk(1, 0, 199, 100 + shift, 200), .. CvRunBuilder.Walk(2, 0, 199, 900 + shift, 400, dx: -1)],
        Teams = [new TeamRow(1, "player", "a"), new TeamRow(2, "player", "b")],
        Ball = ball ? [new BallRow(0, "visible", 10, 20), new BallRow(5, "visible", 15, 20)] : [],
    };

    private static Event Inferred(Guid trackId) => Kit.Event() with
    {
        Code = "PASS",
        Location = Known.Of(new PitchPoint(30, 20)),
        LocationSource = Known.Of(Source.Inferred),
        LocationTrackId = Known.Of(trackId),
        LocationFrame = Known.Of(100L),
        LocationConfidence = Known.Of(0.6),
    };

    private static void OutOfBand(ProjectStore store, string sql, params object?[] args) => store.Database.Write((c, t) => Sql.Exec(c, t, sql, args));

    // ------------------------------------------------------------------ S1

    [Fact]
    public async Task S1_undo_cannot_bring_back_a_location_on_a_track_that_a_CV_import_replaced()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        var track = store.ListTracks(Kit.VideoId).Single(t => t.CvTrackId == 1);
        var e = Inferred(track.Id);
        store.CreateEvent(Kit.Create(e));
        store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, e with { Outcome = Known.Of("complete") }));

        await store.ImportCvRunAsync(Kit.Verified(), await Run(shift: 1).WriteAsync(temp.File("run2")), Mapping, Kit.Actor);
        Assert.Equal(UnknownReason.MissingData, store.GetEvent(e.Id)!.Location.Reason);

        // The import discarded the undo groups of the event: nothing can put the dead track reference back.
        Assert.Equal(StorageErrorCodes.NothingToUndo, Assert.Throws<StorageException>(() => store.Undo(Guid.NewGuid(), Kit.Actor)).Code);
        var after = store.GetEvent(e.Id)!;
        Assert.Equal(UnknownReason.MissingData, after.Location.Reason);
        Assert.Equal(UnknownReason.MissingData, after.LocationTrackId.Reason);
    }

    [Fact]
    public async Task S1_redo_cannot_bring_back_a_location_on_a_track_that_a_CV_import_replaced()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        var track = store.ListTracks(Kit.VideoId).Single(t => t.CvTrackId == 1);
        var e = Inferred(track.Id);
        store.CreateEvent(Kit.Create(e));
        store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, e with { Outcome = Known.Of("complete") }));
        store.Undo(Guid.NewGuid(), Kit.Actor); // the edit is undone; it could be redone

        await store.ImportCvRunAsync(Kit.Verified(), await Run(shift: 1).WriteAsync(temp.File("run2")), Mapping, Kit.Actor);

        Assert.Equal(StorageErrorCodes.NothingToUndo, Assert.Throws<StorageException>(() => store.Redo(Guid.NewGuid(), Kit.Actor)).Code);
        Assert.Equal(UnknownReason.MissingData, store.GetEvent(e.Id)!.Location.Reason);
    }

    [Fact]
    public void S1_undo_refuses_when_the_event_changed_since_the_audit_entry_and_changes_nothing()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var e = Kit.Event();
        store.CreateEvent(Kit.Create(e));
        store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, e with { Outcome = Known.Of("saved") }));
        OutOfBand(store, "update events set outcome = 'post' where id = $p0", e.Id.ToString("D"));

        Assert.Equal(StorageErrorCodes.UndoConflict, Assert.Throws<StorageException>(() => store.Undo(Guid.NewGuid(), Kit.Actor)).Code);
        Assert.Equal("post", store.GetEvent(e.Id)!.Outcome.Value);
        Assert.DoesNotContain(store.ListAudit(), a => a.Command == "Undo");
    }

    [Fact]
    public void S1_redo_refuses_when_the_event_changed_since_the_undo_and_changes_nothing()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var e = Kit.Event();
        store.CreateEvent(Kit.Create(e));
        store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, e with { Outcome = Known.Of("saved") }));
        store.Undo(Guid.NewGuid(), Kit.Actor);
        OutOfBand(store, "update events set outcome = 'post' where id = $p0", e.Id.ToString("D"));

        Assert.Equal(StorageErrorCodes.UndoConflict, Assert.Throws<StorageException>(() => store.Redo(Guid.NewGuid(), Kit.Actor)).Code);
        Assert.Equal("post", store.GetEvent(e.Id)!.Outcome.Value);
    }

    // ------------------------------------------------------------------ S2

    [Fact]
    public async Task S2_a_completed_run_that_does_not_cover_the_whole_video_is_refused()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var partial = Run() with { FramesEnd = 499 }; // status stays "completed"
        var error = await Assert.ThrowsAsync<StorageException>(async () =>
            await store.ImportCvRunAsync(Kit.Verified(), await partial.WriteAsync(temp.File("run")), Mapping, Kit.Actor));
        Assert.Equal(StorageErrorCodes.CvIncompleteRun, error.Code);
        Assert.Empty(store.ListCvRuns(Kit.VideoId));

        var late = Run() with { FramesStart = 1 };
        Assert.Equal(StorageErrorCodes.CvIncompleteRun, (await Assert.ThrowsAsync<StorageException>(async () =>
            await store.ImportCvRunAsync(Kit.Verified(), await late.WriteAsync(temp.File("late")), Mapping, Kit.Actor))).Code);
    }

    // ------------------------------------------------------------------ S3

    [Fact]
    public void S3_a_resent_undo_or_redo_command_is_a_duplicate_and_changes_nothing()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = Kit.Event(frame: 10);
        var b = Kit.Event(frame: 20);
        store.CreateEvent(Kit.Create(a));
        store.CreateEvent(Kit.Create(b));

        var undo = Guid.NewGuid();
        Assert.Equal(CommandOutcome.Applied, store.Undo(undo, Kit.Actor).Outcome);
        var again = store.Undo(undo, Kit.Actor); // retry after ST-OUTCOME-UNKNOWN
        Assert.Equal(CommandOutcome.Duplicate, again.Outcome);
        Assert.True(store.GetEvent(b.Id)!.IsDeleted);
        Assert.False(store.GetEvent(a.Id)!.IsDeleted); // only ONE group was undone

        var redo = Guid.NewGuid();
        Assert.Equal(CommandOutcome.Applied, store.Redo(redo, Kit.Actor).Outcome);
        store.Undo(Guid.NewGuid(), Kit.Actor);
        Assert.Equal(CommandOutcome.Duplicate, store.Redo(redo, Kit.Actor).Outcome);
        Assert.True(store.GetEvent(b.Id)!.IsDeleted);
    }

    // ------------------------------------------------------------------ nits

    [Fact]
    public async Task Nit_null_in_pitch_is_unknown_missing_data()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var run = Run() with { Tracks = [.. CvRunBuilder.Walk(1, 0, 9, 100, 200).Select(r => r with { InPitch = null })] };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run")), Mapping, Kit.Actor);
        var point = store.ListTrackPoints(store.ListTracks(Kit.VideoId).Single().Id)[0];
        Assert.Equal(UnknownReason.MissingData, point.InPitch.Reason);
    }

    [Fact]
    public async Task Nit_a_run_without_ball_parts_keeps_the_previous_ball_points()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        Assert.Equal(2, store.ListBallPoints(Kit.VideoId).Count);
        await store.ImportCvRunAsync(Kit.Verified(), await Run(shift: 1, ball: false).WriteAsync(temp.File("run2")), Mapping, Kit.Actor);
        Assert.Equal(2, store.ListBallPoints(Kit.VideoId).Count);
    }

    [Fact]
    public void Nit_a_bad_unknown_reason_in_the_file_is_ST_CORRUPT()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        OutOfBand(store, "update teams set kit_secondary_unk = 'Bogus' where id = $p0", Kit.Home.ToString("D"));
        Assert.Equal(StorageErrorCodes.Corrupt, Assert.Throws<StorageException>(() => store.ListTeams()).Code);
    }
}
