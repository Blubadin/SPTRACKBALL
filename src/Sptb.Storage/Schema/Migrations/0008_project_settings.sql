-- SPTRACKBALL project schema v8 (T21b): a small key/value store for settings that belong to the project (the speed zones and the coverage threshold of the track statistics).
-- Additive only: no existing table is touched. A project made before this step has no row, which means "use the default" (the reader never writes a default back).
-- Same conventions as 0001: times are ISO-8601 UTC text, one transaction per step (the runner sets PRAGMA user_version).

create table project_settings (
    key        text primary key check (length(key) > 0),
    value      text not null,
    updated_at text not null,
    updated_by text not null
) strict;
