-- SPTRACKBALL project schema v6 (T18b, domain-v1.7): people edit tracks (merge, split, delete, identity, CV colour-group mapping) with undo/redo kept apart from tagging.
-- Same conventions as 0001: ids are lower-case GUID text, times are ISO-8601 UTC text, one transaction per step (the runner sets PRAGMA user_version).

-- A person deleted the track (soft delete: the rows stay, so that undo and the identity proposals of a later CV import still work).
alter table tracks add column is_deleted integer not null default 0 check (is_deleted in (0, 1));

-- The colour group the CV gave the track (cv-io-v1 teams.team). NULL = the file was imported before this column existed (Unknown(MissingData)): the group is never worked out from team_id.
alter table tracks add column cv_team_label text check (cv_team_label in ('a', 'b', 'none', 'unknown'));

-- The audit log now also holds track commands (entity_kind 'Track'), whose undo/redo history is kept apart from the history of events and playlists.
-- A CHECK constraint cannot be changed in place, so the table is rebuilt with the same columns; every row (and its seq, undo state and undone_by_seq) is copied as it is.
create table audit_entries_v6 (
    seq           integer primary key autoincrement,
    at            text not null,
    actor         text not null,
    command       text not null,
    command_id    text not null,
    undo_group_id text,
    entity_id     text not null,
    before_json   text,
    after_json    text,
    undo_state    text not null check (undo_state in ('None', 'Done', 'Undone', 'Discarded')),
    undone_by_seq integer,
    entity_kind   text not null default 'Event' check (entity_kind in ('Event', 'Playlist', 'Track')),
    check (undo_state = 'None' or undo_group_id is not null)
) strict;
insert into audit_entries_v6 (seq, at, actor, command, command_id, undo_group_id, entity_id, before_json, after_json, undo_state, undone_by_seq, entity_kind)
    select seq, at, actor, command, command_id, undo_group_id, entity_id, before_json, after_json, undo_state, undone_by_seq, entity_kind from audit_entries;
drop table audit_entries;
alter table audit_entries_v6 rename to audit_entries;
create index audit_by_command on audit_entries (command_id);
create index audit_by_undo on audit_entries (undo_state, undo_group_id);
