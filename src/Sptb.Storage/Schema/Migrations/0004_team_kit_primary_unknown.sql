-- SPTRACKBALL project schema v4 (T33, F-33, domain-v1.4): the main kit colour of a team may be UNKNOWN (the user did not pick one).
-- teams.kit_primary was NOT NULL, and SQLite cannot drop a NOT NULL, so the table is rebuilt. Other tables point at teams (matches, players, events,
-- directions, tracks), so the rows are kept in teams_old while teams is dropped and re-created under the SAME name; the foreign keys are checked at
-- the end of the transaction (defer_foreign_keys), and the runner runs foreign_key_check after the step. Every existing colour stays Known with the same value.
pragma defer_foreign_keys = on;

create table teams_old as select * from teams;
drop table teams;

create table teams (
    id                 text primary key,
    name               text not null,
    short_name         text not null,
    kit_primary        integer check (kit_primary between 0 and 16777215),
    kit_primary_unk    text,
    kit_secondary      integer check (kit_secondary between 0 and 16777215),
    kit_secondary_unk  text,
    gk_kit             integer check (gk_kit between 0 and 16777215),
    gk_kit_unk         text,
    is_saved_for_reuse integer not null check (is_saved_for_reuse in (0, 1)),
    check ((kit_primary is null) <> (kit_primary_unk is null)),
    check ((kit_secondary is null) <> (kit_secondary_unk is null)),
    check ((gk_kit is null) <> (gk_kit_unk is null))
) strict;

insert into teams (id, name, short_name, kit_primary, kit_primary_unk, kit_secondary, kit_secondary_unk, gk_kit, gk_kit_unk, is_saved_for_reuse)
select id, name, short_name, kit_primary, null, kit_secondary, kit_secondary_unk, gk_kit, gk_kit_unk, is_saved_for_reuse from teams_old;

drop table teams_old;
