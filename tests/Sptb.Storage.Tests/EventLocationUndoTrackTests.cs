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
}
