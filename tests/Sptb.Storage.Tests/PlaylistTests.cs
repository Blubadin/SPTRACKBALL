using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Schema;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T11a acceptance 3: playlists (add, order, remove, rename, delete) with command ids and undo/redo like events; migration from an older project.</summary>
public sealed class PlaylistTests
{
    private static ProjectStore NewStore(TempFolder temp)
    {
        var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        return store;
    }

    private static Event AddEvent(ProjectStore store, long frame)
    {
        var e = Kit.Event(frame: frame);
        store.CreateEvent(Kit.Create(e));
        return e;
    }

    private static Guid NewPlaylist(ProjectStore store, string name = "Goals")
    {
        var id = Guid.NewGuid();
        Assert.Equal(CommandOutcome.Applied, store.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, id, name)));
        return id;
    }

    private static CommandOutcome Add(ProjectStore store, Guid playlist, IReadOnlyList<Guid> events, int? index = null, Guid? group = null) =>
        store.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), group ?? Guid.NewGuid(), Kit.Actor, playlist, events, index));

    private static IReadOnlyList<Guid> EventOrder(ProjectStore store, Guid playlist) => store.GetPlaylist(playlist)!.Entries.Select(e => e.Event.Id).ToList();

    private static IReadOnlyList<Guid> ItemOrder(ProjectStore store, Guid playlist) => store.GetPlaylist(playlist)!.Entries.Select(e => e.Item.Id).ToList();

    private static void Undo(ProjectStore store) => store.Undo(Guid.NewGuid(), Kit.Actor);

    private static void Redo(ProjectStore store) => store.Redo(Guid.NewGuid(), Kit.Actor);

    [Fact]
    public void A_new_project_has_the_playlist_tables_and_no_playlists()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        Assert.Empty(store.ListPlaylists());
        Assert.Null(store.GetPlaylist(Guid.NewGuid()));
        Assert.True(store.GetProjectInfo().SchemaVersion >= 2);
    }

    [Fact]
    public void Create_add_and_read_back_in_order()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = AddEvent(store, 10);
        var b = AddEvent(store, 20);
        var c = AddEvent(store, 30);
        var playlist = NewPlaylist(store, "  Highlights  ");

        Assert.Equal(CommandOutcome.Applied, Add(store, playlist, [c.Id, a.Id]));
        Assert.Equal(CommandOutcome.Applied, Add(store, playlist, [b.Id]));

        var detail = store.GetPlaylist(playlist)!;
        Assert.Equal("Highlights", detail.Playlist.Name);
        Assert.False(detail.Playlist.IsDeleted);
        Assert.Equal([c.Id, a.Id, b.Id], detail.Entries.Select(e => e.Event.Id));
        Assert.Equal([0, 1, 2], detail.Entries.Select(e => e.Item.Position));
        Assert.All(detail.Entries, e => Assert.Equal(playlist, e.Item.PlaylistId));
        Assert.All(detail.Entries, e => Assert.False(e.IsEventDeleted));
        Assert.Equal(Kit.Actor, detail.Playlist.CreatedBy);
        Assert.Single(store.ListPlaylists());
    }

    [Fact]
    public void Add_at_an_index_inserts_there()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = AddEvent(store, 10);
        var b = AddEvent(store, 20);
        var c = AddEvent(store, 30);
        var playlist = NewPlaylist(store);
        Add(store, playlist, [a.Id, b.Id]);
        Add(store, playlist, [c.Id], index: 1);
        Assert.Equal([a.Id, c.Id, b.Id], EventOrder(store, playlist));
        Add(store, playlist, [a.Id], index: 0); // the same event twice is allowed: items have their own ids
        Assert.Equal([a.Id, a.Id, c.Id, b.Id], EventOrder(store, playlist));
        Assert.Equal(4, ItemOrder(store, playlist).Distinct().Count());
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => Add(store, playlist, [a.Id], index: 5)).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => Add(store, playlist, [a.Id], index: -1)).Code);
    }

    [Fact]
    public void Remove_and_reorder_keep_positions_dense_and_item_ids_stable()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var events = Enumerable.Range(1, 4).Select(i => AddEvent(store, i * 10)).ToList();
        var playlist = NewPlaylist(store);
        Add(store, playlist, events.Select(e => e.Id).ToList());
        var items = ItemOrder(store, playlist);

        store.ReorderPlaylist(new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [items[3], items[0], items[2], items[1]]));
        Assert.Equal([items[3], items[0], items[2], items[1]], ItemOrder(store, playlist));
        Assert.Equal([events[3].Id, events[0].Id, events[2].Id, events[1].Id], EventOrder(store, playlist));

        store.RemovePlaylistItems(new RemovePlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [items[0], items[1]]));
        Assert.Equal([items[3], items[2]], ItemOrder(store, playlist));
        Assert.Equal([0, 1], store.GetPlaylist(playlist)!.Entries.Select(e => e.Item.Position));
    }

    [Fact]
    public void Rename_and_delete_change_the_list()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var spare = AddEvent(store, 1);
        var keep = NewPlaylist(store, "Keep");
        var drop = NewPlaylist(store, "Drop");
        store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, drop, "Dropped"));
        Assert.Equal("Dropped", store.GetPlaylist(drop)!.Playlist.Name);

        store.DeletePlaylist(new DeletePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, drop));
        Assert.Equal([keep], store.ListPlaylists().Select(p => p.Id));
        Assert.Equal(2, store.ListPlaylists(includeDeleted: true).Count);
        Assert.True(store.GetPlaylist(drop)!.Playlist.IsDeleted); // still readable (soft delete, like events)

        // A deleted playlist cannot be changed until the delete is undone.
        Assert.Equal(StorageErrorCodes.NotFound, Assert.Throws<StorageException>(() =>
            store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, drop, "x"))).Code);
        Assert.Equal(StorageErrorCodes.NotFound, Assert.Throws<StorageException>(() => Add(store, drop, [spare.Id])).Code);

        Undo(store); // the delete
        Assert.False(store.GetPlaylist(drop)!.Playlist.IsDeleted);
        Assert.Equal(2, store.ListPlaylists().Count);
        Assert.Equal(CommandOutcome.Applied, Add(store, drop, [spare.Id]));
    }

    [Fact]
    public void Bad_input_is_refused_and_nothing_changes()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = AddEvent(store, 10);
        var playlist = NewPlaylist(store);
        Add(store, playlist, [a.Id]);
        var before = store.ListAudit().Count;

        static StorageException Fail(Action action) => Assert.Throws<StorageException>(action);

        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => NewPlaylist(store, "   ")).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => NewPlaylist(store, new string('x', Playlist.MaxNameLength + 1))).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => store.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, "again"))).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, ""))).Code);
        Assert.Equal(StorageErrorCodes.NotFound, Fail(() => Add(store, Guid.NewGuid(), [a.Id])).Code);
        Assert.Equal(StorageErrorCodes.NotFound, Fail(() => Add(store, playlist, [Guid.NewGuid()])).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => Add(store, playlist, [])).Code);

        var item = ItemOrder(store, playlist)[0];
        Assert.Equal(StorageErrorCodes.NotFound, Fail(() => store.RemovePlaylistItems(new RemovePlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [Guid.NewGuid()]))).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => store.RemovePlaylistItems(new RemovePlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, []))).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => store.RemovePlaylistItems(new RemovePlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [item, item]))).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => store.ReorderPlaylist(new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, []))).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => store.ReorderPlaylist(new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [item, item]))).Code);
        Assert.Equal(StorageErrorCodes.InvalidValue, Fail(() => store.ReorderPlaylist(new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [Guid.NewGuid()]))).Code);

        Assert.Equal(before, store.ListAudit().Count);
        Assert.Equal([item], ItemOrder(store, playlist));
        Assert.Single(store.ListPlaylists());
    }

    [Fact]
    public void An_event_that_is_deleted_stays_in_the_playlist_and_is_reported_as_deleted()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = AddEvent(store, 10);
        var b = AddEvent(store, 20);
        var playlist = NewPlaylist(store);
        Add(store, playlist, [a.Id, b.Id]);

        store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, a.Id));
        var detail = store.GetPlaylist(playlist)!;
        Assert.Equal(2, detail.Entries.Count);
        Assert.Equal([a.Id, b.Id], detail.Entries.Select(e => e.Event.Id));
        Assert.True(detail.Entries[0].IsEventDeleted);
        Assert.False(detail.Entries[1].IsEventDeleted);
        Assert.Equal(a.Span, detail.Entries[0].Event.Span); // the data is still readable

        // A deleted event cannot be newly added; the playlist can still be reordered and the entry removed.
        Assert.Equal(StorageErrorCodes.EventDeleted, Assert.Throws<StorageException>(() => Add(store, playlist, [a.Id])).Code);
        var items = ItemOrder(store, playlist);
        store.ReorderPlaylist(new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [items[1], items[0]]));
        Assert.True(store.GetPlaylist(playlist)!.Entries[1].IsEventDeleted);

        // Undoing the delete of the event (not the reorder) brings the event back live. Undo the reorder first (stack order), then the delete.
        Undo(store);
        Undo(store);
        Assert.False(store.GetPlaylist(playlist)!.Entries[0].IsEventDeleted);
        Assert.Equal([a.Id, b.Id], EventOrder(store, playlist));
    }

    [Fact]
    public void Undo_and_redo_walk_back_and_forward_through_every_playlist_command()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var events = Enumerable.Range(1, 3).Select(i => AddEvent(store, i * 10)).ToList();
        var playlist = NewPlaylist(store, "One"); // 1 create
        Add(store, playlist, events.Select(e => e.Id).ToList()); // 2 add three
        var items = ItemOrder(store, playlist);
        store.ReorderPlaylist(new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [items[2], items[1], items[0]])); // 3 reorder
        store.RemovePlaylistItems(new RemovePlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, [items[1]])); // 4 remove
        store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, "Two")); // 5 rename
        store.DeletePlaylist(new DeletePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist)); // 6 delete

        PlaylistDetail Read() => store.GetPlaylist(playlist)!;
        Assert.True(Read().Playlist.IsDeleted);

        Undo(store); // 6
        Assert.False(Read().Playlist.IsDeleted);
        Assert.Equal("Two", Read().Playlist.Name);
        Undo(store); // 5
        Assert.Equal("One", Read().Playlist.Name);
        Assert.Equal([items[2], items[0]], ItemOrder(store, playlist));
        Undo(store); // 4
        Assert.Equal([items[2], items[1], items[0]], ItemOrder(store, playlist));
        Undo(store); // 3
        Assert.Equal(items, ItemOrder(store, playlist)); // same item ids, original order
        Undo(store); // 2
        Assert.Empty(Read().Entries);
        Assert.False(Read().Playlist.IsDeleted);
        Undo(store); // 1: the playlist is gone from the list (soft delete)
        Assert.Empty(store.ListPlaylists());
        Assert.True(Read().Playlist.IsDeleted);

        // Redo all the way forward, checking each step.
        Redo(store); // 1
        Assert.Single(store.ListPlaylists());
        Assert.Empty(Read().Entries);
        Redo(store); // 2
        Assert.Equal(items, ItemOrder(store, playlist));
        Redo(store); // 3
        Assert.Equal([items[2], items[1], items[0]], ItemOrder(store, playlist));
        Redo(store); // 4
        Assert.Equal([items[2], items[0]], ItemOrder(store, playlist));
        Redo(store); // 5
        Assert.Equal("Two", Read().Playlist.Name);
        Redo(store); // 6
        Assert.True(Read().Playlist.IsDeleted);
        Assert.Equal(StorageErrorCodes.NothingToUndo, Assert.Throws<StorageException>(() => Redo(store)).Code);
        Assert.Equal([events[2].Id, events[0].Id], Read().Entries.Select(e => e.Event.Id));
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Fact]
    public void Commands_with_the_same_undo_group_are_undone_and_redone_together()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = AddEvent(store, 10);
        var b = AddEvent(store, 20);
        var group = Guid.NewGuid();
        var playlist = Guid.NewGuid();
        store.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), group, Kit.Actor, playlist, "Quick"));
        Add(store, playlist, [a.Id, b.Id], group: group);

        Undo(store); // one undo removes both the items and the playlist
        Assert.Empty(store.ListPlaylists());
        Assert.Empty(store.GetPlaylist(playlist)!.Entries);
        Redo(store);
        Assert.Equal([a.Id, b.Id], EventOrder(store, playlist));
        Assert.Single(store.ListPlaylists());
    }

    [Fact]
    public void A_new_command_clears_the_redo_stack()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var playlist = NewPlaylist(store, "A");
        store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, "B"));
        Undo(store);
        Assert.Equal("A", store.GetPlaylist(playlist)!.Playlist.Name);
        store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, "C"));
        Assert.Equal(StorageErrorCodes.NothingToUndo, Assert.Throws<StorageException>(() => Redo(store)).Code);
        Undo(store);
        Assert.Equal("A", store.GetPlaylist(playlist)!.Playlist.Name);
    }

    [Fact]
    public void Playlist_and_event_commands_share_one_undo_stack()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = AddEvent(store, 10); // done 1
        var playlist = NewPlaylist(store); // done 2
        Add(store, playlist, [a.Id]); // done 3
        var b = AddEvent(store, 20); // done 4

        Undo(store); // event b created -> soft-deleted
        Assert.True(store.GetEvent(b.Id)!.IsDeleted);
        Undo(store); // the item
        Assert.Empty(store.GetPlaylist(playlist)!.Entries);
        Undo(store); // the playlist
        Assert.Empty(store.ListPlaylists());
        Undo(store); // event a
        Assert.True(store.GetEvent(a.Id)!.IsDeleted);
        Redo(store);
        Redo(store);
        Redo(store);
        Assert.Equal([a.Id], EventOrder(store, playlist));
        Assert.True(store.GetEvent(b.Id)!.IsDeleted);
        Redo(store);
        Assert.False(store.GetEvent(b.Id)!.IsDeleted);
    }

    [Fact]
    public void Every_command_is_idempotent_by_command_id()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var a = AddEvent(store, 10);
        var playlistId = Guid.NewGuid();
        var create = new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlistId, "P");
        Assert.Equal(CommandOutcome.Applied, store.CreatePlaylist(create));
        Assert.Equal(CommandOutcome.Duplicate, store.CreatePlaylist(create));

        var add = new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlistId, [a.Id], null);
        Assert.Equal(CommandOutcome.Applied, store.AddPlaylistItems(add));
        Assert.Equal(CommandOutcome.Duplicate, store.AddPlaylistItems(add));
        Assert.Single(store.GetPlaylist(playlistId)!.Entries);

        var item = ItemOrder(store, playlistId)[0];
        var rename = new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlistId, "Q");
        Assert.Equal(CommandOutcome.Applied, store.RenamePlaylist(rename));
        Assert.Equal(CommandOutcome.Duplicate, store.RenamePlaylist(rename));
        var reorder = new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlistId, [item]);
        Assert.Equal(CommandOutcome.Applied, store.ReorderPlaylist(reorder));
        Assert.Equal(CommandOutcome.Duplicate, store.ReorderPlaylist(reorder));
        var remove = new RemovePlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlistId, [item]);
        Assert.Equal(CommandOutcome.Applied, store.RemovePlaylistItems(remove));
        Assert.Equal(CommandOutcome.Duplicate, store.RemovePlaylistItems(remove)); // not NotFound: the resend is a no-op
        var delete = new DeletePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlistId);
        Assert.Equal(CommandOutcome.Applied, store.DeletePlaylist(delete));
        Assert.Equal(CommandOutcome.Duplicate, store.DeletePlaylist(delete));

        Assert.Equal(6, store.ListAudit().Count(x => x.EntityId == Sql(playlistId)));
    }

    [Fact]
    public void Every_playlist_change_writes_an_audit_row_with_before_and_after()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var playlist = NewPlaylist(store, "A");
        store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, "B"));
        var rows = store.ListAudit().Where(a => a.EntityId == Sql(playlist)).ToList();
        Assert.Equal(["CreatePlaylist", "RenamePlaylist"], rows.Select(r => r.Command));
        Assert.Null(rows[0].Before);
        Assert.Contains("\"A\"", rows[1].Before, StringComparison.Ordinal);
        Assert.Contains("\"B\"", rows[1].After, StringComparison.Ordinal);
    }

    [Fact]
    public void Undo_refuses_when_the_playlist_was_changed_behind_the_audit_log()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        Guid playlist;
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            playlist = NewPlaylist(store, "A");
            store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, playlist, "B"));
        }

        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "update playlists set name = 'tampered'";
            command.ExecuteNonQuery();
        }

        using var again = ProjectStore.Open(path);
        Assert.Equal(StorageErrorCodes.UndoConflict, Assert.Throws<StorageException>(() => Undo(again)).Code);
        Assert.Equal("tampered", again.GetPlaylist(playlist)!.Playlist.Name);
    }

    [Fact]
    public void Undo_of_an_audit_row_with_an_unknown_entity_kind_is_refused_as_corrupt()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        Guid eventId;
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            eventId = AddEvent(store, 10).Id;
        }

        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "pragma ignore_check_constraints = 1; update audit_entries set entity_kind = 'Widget' where command = 'CreateEvent';";
            command.ExecuteNonQuery();
        }

        using var again = ProjectStore.Open(path);
        Assert.Equal(StorageErrorCodes.Corrupt, Assert.Throws<StorageException>(() => Undo(again)).Code);
        Assert.False(again.GetEvent(eventId)!.IsDeleted); // it did not fall through to the event path
        Assert.DoesNotContain(again.ListAudit(), a => a.Command == "Undo");
    }

    [Fact]
    public void Playlists_survive_closing_and_reopening_with_their_order()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        Guid playlist;
        List<Guid> expected;
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            var events = Enumerable.Range(1, 3).Select(i => AddEvent(store, i * 10)).ToList();
            playlist = NewPlaylist(store);
            expected = [events[2].Id, events[0].Id, events[1].Id];
            Add(store, playlist, expected);
        }

        using var reopened = ProjectStore.Open(path);
        Assert.Equal(expected, EventOrder(reopened, playlist));
        Assert.True(reopened.CheckIntegrity().IsOk);
    }

    private static string Sql(Guid id) => id.ToString("D");

    // ---------------------------------------------------------------- migration from an older project

    /// <summary>
    /// A project file exactly as schema v1 (before playlists) left it: the data and audit/undo history are written by the real store, then the v2 additions
    /// (playlist tables and audit_entries.entity_kind) are taken away and user_version is set back to 1. (This build cannot write a v1 file through the store:
    /// its audit rows already carry entity_kind.)
    /// </summary>
    private static List<Guid> MakeVersion1Project(string path, int eventCount)
    {
        var ids = new List<Guid>();
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            for (var i = 0; i < eventCount; i++) ids.Add(AddEvent(store, i * 10).Id);
        }

        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "drop table if exists video_pitch_masks; alter table calibrations drop column model_kind; alter table calibrations drop column model_params_json; drop table if exists project_settings; drop table if exists pitch_projection; alter table tracks drop column is_deleted; alter table tracks drop column cv_team_label; drop table if exists code_button_versions; drop table if exists code_template_versions; drop index if exists code_buttons_by_position; alter table code_buttons drop column position; drop table playlist_items; drop table playlists; alter table audit_entries drop column entity_kind; pragma user_version = 1;";
            command.ExecuteNonQuery();
            command.CommandText = "select count(*) from pragma_table_info('audit_entries') where name = 'entity_kind'";
            Assert.Equal(0L, command.ExecuteScalar());
        }

        using var old = ProjectStore.Open(path, new ProjectStoreOptions { SchemaPlan = [SchemaSteps.Embedded[0]] });
        Assert.Equal(1, old.GetProjectInfo().SchemaVersion);
        Assert.Equal(eventCount, old.ListEvents(Kit.MatchId).Count);
        return ids;
    }

    [Fact]
    public void An_older_project_without_playlists_upgrades_with_a_backup_and_keeps_its_data_and_undo_history()
    {
        using var temp = new TempFolder();
        var path = temp.File("old.sptb");
        var eventIds = MakeVersion1Project(path, eventCount: 3);

        using (var upgraded = ProjectStore.Open(path))
        {
            Assert.True(upgraded.GetProjectInfo().SchemaVersion >= 2);
            Assert.Equal(path + ".bak-1", upgraded.MigrationBackupPath);
            Assert.Equal(eventIds.Order(), upgraded.ListEvents(Kit.MatchId).Select(e => e.Id).Order());
            Assert.Equal(2, upgraded.ListTeams().Count);
            Assert.True(upgraded.CheckIntegrity().IsOk);
            Assert.Empty(upgraded.ListPlaylists());

            // Every audit row written before the upgrade now says it is about an event (read straight from the file).
            using (var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False"))
            {
                raw.Open();
                using var count = raw.CreateCommand();
                count.CommandText = "select count(*) from audit_entries where entity_kind = 'Event'";
                var events = (long)count.ExecuteScalar()!;
                count.CommandText = "select count(*) from audit_entries";
                Assert.Equal((long)count.ExecuteScalar()!, events);
                Assert.True(events > 0);
                using var old = new SqliteConnection($"Data Source={path}.bak-1;Mode=ReadOnly;Pooling=False");
                old.Open();
                using var oldCount = old.CreateCommand();
                oldCount.CommandText = "select count(*) from audit_entries";
                Assert.Equal((long)oldCount.ExecuteScalar()!, events);
            }

            // The old undo history still works (the migration marked old audit rows as event rows) ...
            Undo(upgraded);
            Assert.Equal(2, upgraded.ListEvents(Kit.MatchId).Count);
            Redo(upgraded);
            Assert.Equal(3, upgraded.ListEvents(Kit.MatchId).Count);

            // ... and playlists work on the upgraded file.
            var playlist = NewPlaylist(upgraded);
            Add(upgraded, playlist, eventIds);
            Assert.Equal(eventIds, EventOrder(upgraded, playlist));
        }

        // The backup is the old file: schema 1, no playlist tables, all events, integrity ok, and one file (no -wal).
        Assert.True(File.Exists(path + ".bak-1"));
        Assert.False(File.Exists(path + ".bak-1-wal"));
        using var backup = new SqliteConnection($"Data Source={path}.bak-1;Mode=ReadOnly;Pooling=False");
        backup.Open();
        using var command = backup.CreateCommand();
        command.CommandText = "pragma user_version";
        Assert.Equal(1L, command.ExecuteScalar());
        command.CommandText = "select count(*) from sqlite_master where name in ('playlists', 'playlist_items')";
        Assert.Equal(0L, command.ExecuteScalar());
        command.CommandText = "select count(*) from events";
        Assert.Equal(3L, command.ExecuteScalar());
        command.CommandText = "pragma integrity_check";
        Assert.Equal("ok", command.ExecuteScalar());

        // Opening the upgraded file again does not migrate or back up again.
        using var again = ProjectStore.Open(path);
        Assert.Null(again.MigrationBackupPath);
    }

    [Fact]
    public void A_failing_playlist_migration_leaves_the_old_project_untouched()
    {
        using var temp = new TempFolder();
        var path = temp.File("old.sptb");
        MakeVersion1Project(path, eventCount: 0);
        var v1 = new ProjectStoreOptions { SchemaPlan = [SchemaSteps.Embedded[0]] };
        var broken = new ProjectStoreOptions { SchemaPlan = [SchemaSteps.Embedded[0], new SchemaStep(2, "0002_broken_playlists", "create table playlists_probe (x integer);" + Environment.NewLine + "select * from no_such_table;" + Environment.NewLine + SchemaSteps.Embedded[1].Sql)] };
        Assert.Equal(StorageErrorCodes.MigrationFailed, Assert.Throws<StorageException>(() => ProjectStore.Open(path, broken)).Code);
        Assert.True(File.Exists(path + ".bak-1"));
        using var store = ProjectStore.Open(path, v1);
        Assert.Equal(1, store.GetProjectInfo().SchemaVersion);
        Assert.Equal(2, store.ListTeams().Count);
        Assert.True(store.CheckIntegrity().IsOk);

        // The half-done step left nothing behind: no probe table and no playlist tables.
        using var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = "select count(*) from sqlite_master where name in ('playlists_probe', 'playlists', 'playlist_items')";
        Assert.Equal(0L, command.ExecuteScalar());
    }
}
