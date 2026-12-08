-- SPTRACKBALL project schema v3 (T08): explicit button ordering (position) and copy-on-write template version history (F-14).
-- 1. Add position column to code_buttons and backfill from rowid order per template.
alter table code_buttons add column position integer not null default 0 check (position >= 0);

update code_buttons
set position = (
    select count(*)
    from code_buttons as earlier
    where earlier.template_id = code_buttons.template_id
      and earlier.rowid < code_buttons.rowid
);

create unique index code_buttons_by_position on code_buttons (template_id, position);

-- 2. Snapshot history per (template_id, version) so Events referencing older (template_id, template_version)
--    continue to resolve their exact button definition even after Custom templates are edited (F-14).
create table code_template_versions (
    template_id text not null references code_templates (id),
    version     integer not null check (version >= 1),
    name        text not null,
    level       text not null check (level in ('Basic', 'Standard', 'Research', 'Custom')),
    primary key (template_id, version)
) strict;

create table code_button_versions (
    template_id         text not null,
    template_version    integer not null,
    position            integer not null check (position >= 0),
    code                text not null check (length(code) > 0 and code not glob '*[^!-~]*'),
    label_th            text not null,
    label_en            text not null,
    kind                text not null check (kind in ('Instant', 'Duration')),
    lead_ms             integer not null check (lead_ms >= 0),
    lag_ms              integer not null check (lag_ms >= 0),
    requires_location   integer not null check (requires_location in (0, 1)),
    allows_end_location integer not null check (allows_end_location in (0, 1)),
    outcomes_json       text not null,
    descriptors_json    text not null,
    spadl_type          text,
    spadl_type_unk      text,
    hotkey              text,
    pad_binding         text,
    primary key (template_id, template_version, code),
    unique (template_id, template_version, position),
    foreign key (template_id, template_version) references code_template_versions (template_id, version),
    check ((spadl_type is null) <> (spadl_type_unk is null))
) strict;

insert into code_template_versions (template_id, version, name, level)
select id, version, name, level from code_templates;

insert into code_button_versions (
    template_id, template_version, position, code, label_th, label_en, kind, lead_ms, lag_ms,
    requires_location, allows_end_location, outcomes_json, descriptors_json,
    spadl_type, spadl_type_unk, hotkey, pad_binding
)
select
    b.template_id, t.version, b.position, b.code, b.label_th, b.label_en, b.kind, b.lead_ms, b.lag_ms,
    b.requires_location, b.allows_end_location, b.outcomes_json, b.descriptors_json,
    b.spadl_type, b.spadl_type_unk, b.hotkey, b.pad_binding
from code_buttons b
join code_templates t on t.id = b.template_id;
