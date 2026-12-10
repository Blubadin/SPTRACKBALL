// Playlists of events (T11a, domain-v1 §8). Same rules as events (ProjectStore.Events.cs): every command has a command id (a resend is a no-op), an undo
// group, and writes an audit row in the same transaction; Undo/Redo restore the "before"/"after" snapshot after checking the row still looks as the audit
// entry says. A playlist's snapshot covers the whole playlist (its row and its ordered items), so one entry can undo a reorder or a multi-item add.
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Common fields of every playlist command.</summary>
/// <param name="CommandId">Unique id; a resend with the same id is a no-op.</param>
/// <param name="UndoGroupId">Commands with the same group are undone/redone together.</param>
/// <param name="Actor">Who.</param>
/// <param name="PlaylistId">The playlist the command is about.</param>
public abstract record PlaylistCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PlaylistId);

/// <summary>CreatePlaylist: a new empty playlist with the id the caller chose.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="PlaylistId">Id of the new playlist.</param>
/// <param name="Name">Name (trimmed; 1 to <see cref="Playlist.MaxNameLength"/> characters).</param>
public sealed record CreatePlaylistCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PlaylistId, string Name) : PlaylistCommand(CommandId, UndoGroupId, Actor, PlaylistId);

/// <summary>RenamePlaylist.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="PlaylistId">The playlist.</param>
/// <param name="Name">New name.</param>
public sealed record RenamePlaylistCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PlaylistId, string Name) : PlaylistCommand(CommandId, UndoGroupId, Actor, PlaylistId);

/// <summary>DeletePlaylist (soft delete, so it can be undone).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="PlaylistId">The playlist.</param>
public sealed record DeletePlaylistCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PlaylistId) : PlaylistCommand(CommandId, UndoGroupId, Actor, PlaylistId);

/// <summary>AddPlaylistItems: adds one item per event, in the order given. The events must exist and not be deleted. The same event may be added more than once.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="PlaylistId">The playlist.</param>
/// <param name="EventIds">Events to add (at least one).</param>
/// <param name="Index">Where the first new item goes (0 to the current item count); null appends at the end.</param>
public sealed record AddPlaylistItemsCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PlaylistId, IReadOnlyList<Guid> EventIds, int? Index = null)
    : PlaylistCommand(CommandId, UndoGroupId, Actor, PlaylistId);

/// <summary>RemovePlaylistItems: removes the items with these ids (each must be in the playlist). The events themselves are not touched.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="PlaylistId">The playlist.</param>
/// <param name="ItemIds">Item ids (at least one, no repeats).</param>
public sealed record RemovePlaylistItemsCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PlaylistId, IReadOnlyList<Guid> ItemIds)
    : PlaylistCommand(CommandId, UndoGroupId, Actor, PlaylistId);

/// <summary>ReorderPlaylist: <paramref name="ItemIds"/> must be exactly the playlist's current items, in the new order.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="PlaylistId">The playlist.</param>
/// <param name="ItemIds">All item ids of the playlist in the new order.</param>
public sealed record ReorderPlaylistCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid PlaylistId, IReadOnlyList<Guid> ItemIds)
    : PlaylistCommand(CommandId, UndoGroupId, Actor, PlaylistId);

/// <summary>Playlist CRUD with command ids, audit rows and command-level undo/redo shared with events.</summary>
public sealed partial class ProjectStore
{
    private const string PlaylistsTable = "playlists";

    /// <summary>Creates an empty playlist.</summary>
    public CommandOutcome CreatePlaylist(CreatePlaylistCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var name = ValidatePlaylistName(command.Name);
        return RunPlaylistCommand(command, "CreatePlaylist", (c, t) =>
        {
            if (ReadPlaylistRow(c, t, command.PlaylistId) is not null)
                throw new StorageException(StorageErrorCodes.InvalidValue, "A playlist with this id already exists (a new command id cannot recreate it).");
            Upsert(c, t, PlaylistsTable, ["id"], new Cols
            {
                ["id"] = Sql.Id(command.PlaylistId),
                ["name"] = name,
                ["created_at"] = Sql.Time(Now),
                ["created_by"] = command.Actor,
                ["is_deleted"] = 0L,
            });
        });
    }

    /// <summary>Renames a playlist.</summary>
    public CommandOutcome RenamePlaylist(RenamePlaylistCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var name = ValidatePlaylistName(command.Name);
        return RunPlaylistCommand(command, "RenamePlaylist", (c, t) =>
        {
            RequireLivePlaylist(c, t, command.PlaylistId);
            Sql.Exec(c, t, "update playlists set name = $p1 where id = $p0", Sql.Id(command.PlaylistId), name);
        });
    }

    /// <summary>Soft-deletes a playlist (its items are kept so that undo restores it whole).</summary>
    public CommandOutcome DeletePlaylist(DeletePlaylistCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunPlaylistCommand(command, "DeletePlaylist", (c, t) =>
        {
            RequireLivePlaylist(c, t, command.PlaylistId);
            Sql.Exec(c, t, "update playlists set is_deleted = 1 where id = $p0", Sql.Id(command.PlaylistId));
        });
    }

    /// <summary>Adds events to a playlist (see <see cref="AddPlaylistItemsCommand"/>).</summary>
    public CommandOutcome AddPlaylistItems(AddPlaylistItemsCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.EventIds);
        if (command.EventIds.Count == 0) throw new StorageException(StorageErrorCodes.InvalidValue, "Add at least one event.");
        return RunPlaylistCommand(command, "AddPlaylistItems", (c, t) =>
        {
            RequireLivePlaylist(c, t, command.PlaylistId);
            var items = ReadPlaylistItems(c, t, command.PlaylistId).Select(i => (i.Id, i.EventId)).ToList();
            var index = command.Index ?? items.Count;
            if (index < 0 || index > items.Count)
                throw new StorageException(StorageErrorCodes.InvalidValue, "The insert position must be between 0 and the number of items in the playlist.");
            var added = new List<(Guid Id, Guid EventId)>();
            foreach (var eventId in command.EventIds)
            {
                var current = ReadEvent(c, t, eventId) ?? throw new StorageException(StorageErrorCodes.NotFound, "No event with that id.");
                if (current.IsDeleted) throw new StorageException(StorageErrorCodes.EventDeleted, "A deleted event cannot be added to a playlist; undo the delete first.");
                added.Add((Guid.NewGuid(), eventId));
            }

            items.InsertRange(index, added);
            WritePlaylistItems(c, t, command.PlaylistId, items);
        });
    }

    /// <summary>Removes items from a playlist (see <see cref="RemovePlaylistItemsCommand"/>).</summary>
    public CommandOutcome RemovePlaylistItems(RemovePlaylistItemsCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.ItemIds);
        if (command.ItemIds.Count == 0) throw new StorageException(StorageErrorCodes.InvalidValue, "Remove at least one item.");
        if (command.ItemIds.Distinct().Count() != command.ItemIds.Count) throw new StorageException(StorageErrorCodes.InvalidValue, "An item id is listed twice.");
        return RunPlaylistCommand(command, "RemovePlaylistItems", (c, t) =>
        {
            RequireLivePlaylist(c, t, command.PlaylistId);
            var items = ReadPlaylistItems(c, t, command.PlaylistId).Select(i => (i.Id, i.EventId)).ToList();
            var remove = command.ItemIds.ToHashSet();
            if (!remove.IsSubsetOf(items.Select(i => i.Id)))
                throw new StorageException(StorageErrorCodes.NotFound, "An item id is not in this playlist.");
            items.RemoveAll(i => remove.Contains(i.Id));
            WritePlaylistItems(c, t, command.PlaylistId, items);
        });
    }

    /// <summary>Puts the items of a playlist in a new order (see <see cref="ReorderPlaylistCommand"/>).</summary>
    public CommandOutcome ReorderPlaylist(ReorderPlaylistCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.ItemIds);
        return RunPlaylistCommand(command, "ReorderPlaylist", (c, t) =>
        {
            RequireLivePlaylist(c, t, command.PlaylistId);
            var items = ReadPlaylistItems(c, t, command.PlaylistId);
            var byId = items.ToDictionary(i => i.Id);
            if (command.ItemIds.Count != items.Count || command.ItemIds.Distinct().Count() != items.Count || !command.ItemIds.All(byId.ContainsKey))
                throw new StorageException(StorageErrorCodes.InvalidValue, "The new order must list every item of the playlist exactly once.");
            WritePlaylistItems(c, t, command.PlaylistId, command.ItemIds.Select(id => (id, byId[id].EventId)).ToList());
        });
    }

    /// <summary>One playlist (including a deleted one) with its entries in order, or null. An entry whose event was deleted is still listed: see <see cref="PlaylistEntry.IsEventDeleted"/>.</summary>
    public PlaylistDetail? GetPlaylist(Guid id) => _db.Read((c, t) =>
    {
        var playlist = ReadPlaylistRow(c, t, id);
        if (playlist is null) return null;
        var items = ReadPlaylistItems(c, t, id);
        var events = Sql.Query(c, t, "select * from events where id in (select event_id from playlist_items where playlist_id = $p0)", Sql.Id(id))
            .Select(ToEvent).ToDictionary(e => e.Id);
        var entries = items.Select(i => new PlaylistEntry(i, events.TryGetValue(i.EventId, out var e)
            ? e
            : throw new StorageException(StorageErrorCodes.Corrupt, "A playlist item points at an event that does not exist."))).ToList();
        return new PlaylistDetail(playlist, entries);
    });

    /// <summary>Playlists in creation order; deleted ones only on request.</summary>
    public IReadOnlyList<Playlist> ListPlaylists(bool includeDeleted = false) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from playlists where (is_deleted = 0 or $p0 = 1) order by rowid", includeDeleted ? 1L : 0L).Select(ToPlaylist).ToList());

    // ------------------------------------------------------------------ undo / redo (called from UndoRedo for entries about a playlist)

    private static void UndoRedoPlaylistStep(SqliteConnection c, SqliteTransaction t, string playlistId, string? before, string? after, bool undo, string commandName)
    {
        // The state this step expects to find. After undoing a CreatePlaylist the playlist is the created one, soft-deleted.
        var expected = undo ? after : before ?? DeletedVersionOfPlaylist(after);
        if (!SamePlaylist(PlaylistSnapshot(c, t, playlistId), expected))
        {
            throw new StorageException(StorageErrorCodes.UndoConflict,
                $"{commandName} refused: playlist {playlistId} was changed after this command, so restoring it would overwrite the later change. Nothing was changed.");
        }

        ApplyPlaylistSnapshot(c, t, playlistId, undo ? before : after);
    }

    // ------------------------------------------------------------------ internals

    private CommandOutcome RunPlaylistCommand(PlaylistCommand command, string name, Action<SqliteConnection, SqliteTransaction> apply)
    {
        RequireActor(command.Actor);
        return _db.Write((c, t) =>
        {
            if (Sql.ScalarLong(c, t, "select count(*) from audit_entries where command_id = $p0", Sql.Id(command.CommandId)) > 0) return CommandOutcome.Duplicate;
            var id = Sql.Id(command.PlaylistId);
            var before = PlaylistSnapshot(c, t, id);
            apply(c, t);
            var after = PlaylistSnapshot(c, t, id);
            // A new undoable command clears the redo stack.
            Sql.Exec(c, t, "update audit_entries set undo_state = 'Discarded' where undo_state = 'Undone' and entity_kind <> 'Track'");
            Audit(c, t, command.Actor, name, command.CommandId, command.UndoGroupId, id, before, after, "Done", AuditKindPlaylist);
            return CommandOutcome.Applied;
        });
    }

    private static string ValidatePlaylistName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed)) throw new StorageException(StorageErrorCodes.InvalidValue, "A playlist needs a name.");
        if (trimmed.Length > Playlist.MaxNameLength)
            throw new StorageException(StorageErrorCodes.InvalidValue, $"A playlist name is at most {Playlist.MaxNameLength} characters.");
        return trimmed;
    }

    private static void RequireLivePlaylist(SqliteConnection c, SqliteTransaction t, Guid id)
    {
        var playlist = ReadPlaylistRow(c, t, id) ?? throw new StorageException(StorageErrorCodes.NotFound, "No playlist with that id.");
        if (playlist.IsDeleted) throw new StorageException(StorageErrorCodes.NotFound, "The playlist is deleted; undo the delete before changing it.");
    }

    private static Playlist? ReadPlaylistRow(SqliteConnection c, SqliteTransaction t, Guid id) =>
        Sql.Query(c, t, "select * from playlists where id = $p0", Sql.Id(id)).Select(ToPlaylist).SingleOrDefault();

    private static Playlist ToPlaylist(Row r) => new()
    {
        Id = r.Guid("id"),
        Name = r.Str("name"),
        CreatedAt = r.Time("created_at"),
        CreatedBy = r.Str("created_by"),
        IsDeleted = r.Bool("is_deleted"),
    };

    private static List<PlaylistItem> ReadPlaylistItems(SqliteConnection c, SqliteTransaction t, Guid playlistId) =>
        Sql.Query(c, t, "select * from playlist_items where playlist_id = $p0 order by position", Sql.Id(playlistId))
            .Select(r => new PlaylistItem { Id = r.Guid("id"), PlaylistId = r.Guid("playlist_id"), EventId = r.Guid("event_id"), Position = (int)r.Long("position") })
            .ToList();

    /// <summary>Replaces the items of a playlist: positions become 0, 1, 2, ... in the order given.</summary>
    private static void WritePlaylistItems(SqliteConnection c, SqliteTransaction t, Guid playlistId, IReadOnlyList<(Guid Id, Guid EventId)> items)
    {
        Sql.Exec(c, t, "delete from playlist_items where playlist_id = $p0", Sql.Id(playlistId));
        for (var i = 0; i < items.Count; i++)
        {
            Sql.Exec(c, t, "insert into playlist_items(id, playlist_id, event_id, position) values ($p0, $p1, $p2, $p3)",
                Sql.Id(items[i].Id), Sql.Id(playlistId), Sql.Id(items[i].EventId), (long)i);
        }
    }

    // Snapshot of a whole playlist for the audit log: its row and its items in order.
    private sealed record PlaylistSnap(string Id, string Name, string CreatedAt, string CreatedBy, bool IsDeleted, IReadOnlyList<PlaylistItemSnap> Items);

    private sealed record PlaylistItemSnap(string Id, string EventId, long Position);

    private static string? PlaylistSnapshot(SqliteConnection c, SqliteTransaction t, string playlistId)
    {
        var rows = Sql.Query(c, t, "select * from playlists where id = $p0", playlistId);
        if (rows.Count == 0) return null;
        var items = Sql.Query(c, t, "select * from playlist_items where playlist_id = $p0 order by position", playlistId)
            .Select(r => new PlaylistItemSnap(r.Str("id"), r.Str("event_id"), r.Long("position"))).ToList();
        var row = rows[0];
        return JsonSerializer.Serialize(new PlaylistSnap(row.Str("id"), row.Str("name"), row.Str("created_at"), row.Str("created_by"), row.Bool("is_deleted"), items), SnapshotJson);
    }

    private static PlaylistSnap ParsePlaylistSnapshot(string json) =>
        JsonSerializer.Deserialize<PlaylistSnap>(json, SnapshotJson) ?? throw new StorageException(StorageErrorCodes.Corrupt, "An audit snapshot of a playlist is empty.");

    private static string? DeletedVersionOfPlaylist(string? snapshot) =>
        snapshot is null ? null : JsonSerializer.Serialize(ParsePlaylistSnapshot(snapshot) with { IsDeleted = true }, SnapshotJson);

    private static bool SamePlaylist(string? current, string? expected)
    {
        if (current is null || expected is null) return current is null && expected is null;
        var a = ParsePlaylistSnapshot(current);
        var b = ParsePlaylistSnapshot(expected);
        return a with { Items = [] } == b with { Items = [] } && a.Items.SequenceEqual(b.Items);
    }

    /// <summary>Writes a snapshot back. A null snapshot (the playlist did not exist before its CreatePlaylist) is a soft delete: playlists are never removed.</summary>
    private static void ApplyPlaylistSnapshot(SqliteConnection c, SqliteTransaction t, string playlistId, string? snapshot)
    {
        if (snapshot is null)
        {
            Sql.Exec(c, t, "update playlists set is_deleted = 1 where id = $p0", playlistId);
            return;
        }

        var snap = ParsePlaylistSnapshot(snapshot);
        UpdateRow(c, t, PlaylistsTable, ["id"], new Cols
        {
            ["id"] = snap.Id,
            ["name"] = snap.Name,
            ["created_at"] = snap.CreatedAt,
            ["created_by"] = snap.CreatedBy,
            ["is_deleted"] = snap.IsDeleted ? 1L : 0L,
        });
        WritePlaylistItems(c, t, Guid.Parse(playlistId), snap.Items.Select(i => (Guid.Parse(i.Id), Guid.Parse(i.EventId))).ToList());
    }
}
