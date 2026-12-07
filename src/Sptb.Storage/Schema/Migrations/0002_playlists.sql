-- SPTRACKBALL project schema v2 (T11a): playlists of events (domain-v1 §8).
-- Same conventions as 0001: ids are lower-case GUID text, times are ISO-8601 UTC text, one transaction per step (the runner sets PRAGMA user_version).

-- A playlist is soft-deleted (is_deleted) so that a delete can be undone, like events.
create table playlists (
    id         text primary key,
    name       text not null check (length(name) > 0),
    created_at text not null,
    created_by text not null,
    is_deleted integer not null default 0 check (is_deleted in (0, 1))
) strict;

-- An item points at an event by id. Events are only ever soft-deleted, so the foreign key always holds and a deleted event is still readable.
-- position is 0, 1, 2, ... without gaps; the store rewrites the whole list on every change.
create table playlist_items (
    id          text primary key,
    playlist_id text not null references playlists (id),
    event_id    text not null references events (id),
    position    integer not null check (position >= 0),
    unique (playlist_id, position)
) strict;
create index playlist_items_by_event on playlist_items (event_id);

-- Note: Microsoft.Data.Sqlite's ExecuteNonQuery does not report the error of a statement that comes AFTER a statement that returned rows (select, pragma,
-- RETURNING) in the same batch. The migration runner therefore runs steps with Sql.ExecScript (reads every result set), so a failure is never silent.
-- The audit log now says what kind of row an entry is about, so undo/redo knows how to restore it. Every older entry is about an event.
alter table audit_entries add column entity_kind text not null default 'Event' check (entity_kind in ('Event', 'Playlist'));
