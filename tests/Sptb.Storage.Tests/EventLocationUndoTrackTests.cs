using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>Capsule T19b part A item 4 (F-55): undo and redo never write back a location that points at a track or point that is gone.</summary>
public sealed class EventLocationUndoTrackTests
{
    private static string Everything(EventLocationRig rig) =>
        rig.Dump() + rig.Query("select * from audit_entries order by seq") + rig.Query("select * from tracks order by id") + rig.Query("select * from relocation_queue order by event_id");

    private static void Refused(EventLocationRig rig, Action step)
    {
        var before = Everything(rig);
        var error = Assert.Throws<StorageException>(step);
        Assert.Equal(StorageErrorCodes.UndoConflict, error.Code);
        Assert.Equal(ProjectStore.UndoTrackGone, error.Data[ProjectStore.UndoTrackGone]);
        Assert.Equal(before, Everything(rig));
    }

    private static TrackEditResult Delete(EventLocationRig rig) =>
        rig.Store.DeleteTrack(new DeleteTrackCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, rig.Track1));

    [Fact]
    public async Task Fill_undo_delete_track_redo_is_refused_until_the_delete_is_undone()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        var other = rig.Add(frame: 140);
        rig.Store.ApplyEventLocations(rig.Command(e, other));
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        Delete(rig);

        Refused(rig, () => rig.Store.Redo(Guid.NewGuid(), Kit.Actor));

        rig.Store.UndoTrackEdit(Guid.NewGuid(), Kit.Actor);
        rig.Store.Redo(Guid.NewGuid(), Kit.Actor);
        Assert.Equal(Known.Of(rig.Track1), rig.Get(e).LocationTrackId);
        Assert.Equal(Known.Of(rig.Track1), rig.Get(other).LocationTrackId);
    }

    [Fact]
    public async Task Fill_recompute_clear_delete_track_undo_is_refused()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        var clear = new EventLocationItem { EventAsRead = rig.Get(e), UnknownReason = UnknownReason.Ambiguous, LocationTrackAsRead = rig.Store.ListTracks(Kit.VideoId).Single(t => t.Id == rig.Track1) };
        Assert.Equal(1, rig.Store.ApplyEventLocations(rig.Command([clear], recompute: true)).Written);
        Delete(rig);

        Refused(rig, () => rig.Store.Undo(Guid.NewGuid(), Kit.Actor));

        rig.Store.UndoTrackEdit(Guid.NewGuid(), Kit.Actor);
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        Assert.Equal(Known.Of(rig.Track1), rig.Get(e).LocationTrackId);
    }

    [Fact]
    public async Task A_delete_after_a_fill_gives_the_same_message_on_undo()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        Delete(rig);

        Refused(rig, () => rig.Store.Undo(Guid.NewGuid(), Kit.Actor));
    }

    private static Guid Split(EventLocationRig rig, long atFrame)
    {
        var created = Guid.NewGuid();
        rig.Store.SplitTrack(new SplitTrackCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, rig.Track1, atFrame, created));
        return created;
    }

    [Fact]
    public async Task Redo_after_a_split_that_moved_the_point_is_refused()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        Split(rig, 50);

        Refused(rig, () => rig.Store.Redo(Guid.NewGuid(), Kit.Actor));
    }

    [Fact]
    public async Task Redo_after_a_merge_that_absorbed_the_track_is_refused()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        var later = Split(rig, 150);
        rig.Store.MergeTracks(new MergeTracksCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, later, rig.Track1));

        Refused(rig, () => rig.Store.Redo(Guid.NewGuid(), Kit.Actor));
    }

    [Fact]
    public async Task Redo_after_accepting_an_identity_proposal_that_hid_the_track_is_refused()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        rig.Execute(
            "insert into track_identity_proposals(pinned_track_id, new_track_id, cv_run_id, mean_iou, overlap_frames, status) "
            + $"select '{rig.Track1:D}', '{rig.Track2:D}', cv_run_id, 0.9, 10, 'Proposed' from tracks where id = '{rig.Track1:D}'");
        rig.Store.ResolveIdentityProposal(new ResolveIdentityProposalCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, rig.Track1, rig.Track2, true));

        Refused(rig, () => rig.Store.Redo(Guid.NewGuid(), Kit.Actor));
    }

    [Fact]
    public async Task An_edit_that_does_not_write_the_location_is_undone_although_the_track_is_hidden()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        rig.Execute($"update tracks set is_deleted = 1 where id = '{rig.Track1:D}'"); // as an accepted identity proposal leaves it
        rig.Store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, rig.Get(e) with { Outcome = Known.Of("ok") }));

        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);

        Assert.Equal(e.Outcome, rig.Get(e).Outcome);
        Assert.Equal(Known.Of(rig.Track1), rig.Get(e).LocationTrackId);
    }

    private static async Task Import(EventLocationRig rig)
    {
        using var temp = new TempFolder();
        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 199, 300, 200), .. CvRunBuilder.Walk(2, 0, 199, 1100, 400)],
            Teams = [new TeamRow(1, "player", "a"), new TeamRow(2, "player", "b")],
            RowsPerPart = 500,
        };
        await rig.Store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run2")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Kit.Actor);
    }

    private static string Code(Action step) => Assert.Throws<StorageException>(step).Code;

    /// <summary>Undoes everything left and checks it was exactly the CreateEvent of <paramref name="unrelated"/>.</summary>
    private static void OnlyTheUnrelatedEventIsLeft(EventLocationRig rig, Event unrelated)
    {
        Assert.Equal([unrelated.Id], rig.Store.Undo(Guid.NewGuid(), Kit.Actor).EventIds);
        Assert.True(rig.Get(unrelated).IsDeleted);
        Assert.Equal(StorageErrorCodes.NothingToUndo, Code(() => rig.Store.Undo(Guid.NewGuid(), Kit.Actor)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_reimport_a_fill_on_a_deleted_track_leaves_no_stuck_undo(bool editedAfter)
    {
        using var rig = await EventLocationRig.CreateAsync();
        var unrelated = rig.Add(frame: 600); // no CV data there
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        if (editedAfter) rig.Store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, rig.Get(e) with { Outcome = Known.Of("ok") }));
        Delete(rig);
        await Import(rig);

        OnlyTheUnrelatedEventIsLeft(rig, unrelated);
    }

    /// <summary>Two events in one fill group, the second on track 2.</summary>
    private static async Task<(EventLocationRig Rig, Event Unrelated, Event First, Event Second)> TwoTracksFilled()
    {
        var rig = await EventLocationRig.CreateAsync();
        var unrelated = rig.Add(frame: 600);
        var first = rig.Add();
        var second = rig.Add(frame: 140);
        var items = EventLocationRig.ToItems(rig.Plan([first, second])).ToList();
        rig.Store.SetTrackIdentity(rig.Track2, Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Of(EventLocationRig.H2), Kit.Actor);
        var other = rig.Store.ListTracks(Kit.VideoId).Single(t => t.Id == rig.Track2);
        items[1] = items[1] with { Fill = items[1].Fill! with { TrackAsRead = other, TrackPosition = new PitchPoint(50, 20) } };
        Assert.Equal(2, rig.Store.ApplyEventLocations(rig.Command(items)).Written);
        return (rig, unrelated, first, second);
    }

    [Fact]
    public async Task A_group_with_one_gone_track_is_discarded_with_the_history_of_both_events()
    {
        var (rig, unrelated, _, second) = await TwoTracksFilled();
        using var owned = rig;
        Delete(rig); // only the first event's track
        var before = rig.Dump();

        await Import(rig);

        Assert.Equal(before, rig.Dump());
        Assert.Equal(Known.Of(rig.Track2), rig.Get(second).LocationTrackId);
        OnlyTheUnrelatedEventIsLeft(rig, unrelated);
    }

    [Fact]
    public async Task An_import_that_clears_one_event_of_a_fill_group_leaves_no_stuck_undo()
    {
        var (rig, unrelated, first, second) = await TwoTracksFilled();
        using var owned = rig;
        rig.Execute($"update tracks set is_pinned = 0 where id = '{rig.Track1:D}'"); // so that the import replaces it

        await Import(rig);

        Assert.False(rig.Get(first).Location.IsKnown);
        Assert.True(rig.Get(second).Location.IsKnown);
        OnlyTheUnrelatedEventIsLeft(rig, unrelated);
    }

    [Fact]
    public async Task After_a_reimport_an_undone_fill_on_a_deleted_track_cannot_be_redone()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        Delete(rig);
        await Import(rig);

        Assert.Equal(StorageErrorCodes.NothingToUndo, Code(() => rig.Store.Redo(Guid.NewGuid(), Kit.Actor)));
    }

    [Fact]
    public async Task Without_a_reimport_the_refused_undo_works_once_the_track_edit_is_undone()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        Delete(rig);
        Refused(rig, () => rig.Store.Undo(Guid.NewGuid(), Kit.Actor));

        rig.Store.UndoTrackEdit(Guid.NewGuid(), Kit.Actor);
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);

        Assert.False(rig.Get(e).LocationTrackId.IsKnown);
    }

    [Fact]
    public async Task A_group_that_fails_on_a_later_entry_leaves_the_earlier_one_unwritten()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var first = rig.Add();
        var second = rig.Add(frame: 140);
        var items = EventLocationRig.ToItems(rig.Plan([first, second])).ToList();
        rig.Store.SetTrackIdentity(rig.Track2, Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Of(EventLocationRig.H2), Kit.Actor);
        var other = rig.Store.ListTracks(Kit.VideoId).Single(t => t.Id == rig.Track2);
        items[1] = items[1] with { Fill = items[1].Fill! with { TrackAsRead = other, TrackPosition = new PitchPoint(50, 20) } };
        Assert.Equal(2, rig.Store.ApplyEventLocations(rig.Command(items)).Written);
        Delete(rig); // the track of the first item, which is undone last

        Refused(rig, () => rig.Store.Undo(Guid.NewGuid(), Kit.Actor));

        Assert.Equal(Known.Of(rig.Track2), rig.Get(second).LocationTrackId);
    }

    [Fact]
    public async Task Undo_after_a_split_that_moved_the_point_is_refused_until_the_split_is_undone()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        Split(rig, 50);

        Refused(rig, () => rig.Store.Undo(Guid.NewGuid(), Kit.Actor));

        rig.Store.UndoTrackEdit(Guid.NewGuid(), Kit.Actor);
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        Assert.False(rig.Get(e).LocationTrackId.IsKnown);
    }

    [Fact]
    public async Task Undo_after_a_merge_that_absorbed_the_track_is_refused_until_the_merge_is_undone()
    {
        using var rig = await EventLocationRig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        var later = Split(rig, 150);
        rig.Store.MergeTracks(new MergeTracksCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, later, rig.Track1));

        Refused(rig, () => rig.Store.Undo(Guid.NewGuid(), Kit.Actor));

        rig.Store.UndoTrackEdit(Guid.NewGuid(), Kit.Actor);
        rig.Store.UndoTrackEdit(Guid.NewGuid(), Kit.Actor);
        rig.Store.Undo(Guid.NewGuid(), Kit.Actor);
        Assert.False(rig.Get(e).LocationTrackId.IsKnown);
    }
}
