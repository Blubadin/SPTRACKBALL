-- SPTRACKBALL project schema v1 (T06). One table per entity of docs/contracts/domain-v1.md §4.
-- Conventions:
--   * Every Known<T> column x has a partner x_unk holding the UnknownReason name; exactly one of the two is NULL (CHECK).
--   * Ids are lower-case GUID text ("D" format); times are ISO-8601 UTC text ("O" format); enums are their C# names.
--   * Every value that is not from a person carries source (+ confidence or confidence_unk) (MASTER §3 invariant 1).
--   * Times are (video_id, frame) only; seconds are computed for display (invariant 2).
-- This script runs inside one transaction of the migration runner, which also sets PRAGMA user_version.

create table project (
    singleton   integer primary key check (singleton = 1),
    id          text not null,
    created_at  text not null,
    app_version text not null
) strict;

create table videos (
    video_id       text primary key check (length(video_id) = 64 and video_id not glob '*[^0-9a-f]*'),
    original_path  text not null,
    width          integer not null check (width > 0),
    height         integer not null check (height > 0),
    frame_count    integer not null check (frame_count > 0),
    frame_rate_num integer not null check (frame_rate_num > 0),
    frame_rate_den integer not null check (frame_rate_den > 0),
    is_cfr         integer not null check (is_cfr in (0, 1)),
    duration_ticks integer not null check (duration_ticks >= 0), -- 100 ns ticks (.NET TimeSpan.Ticks); display only
    time_base_num  integer not null check (time_base_num > 0),
    time_base_den  integer not null check (time_base_den > 0),
    pts_sha256     text not null check (length(pts_sha256) = 64 and pts_sha256 not glob '*[^0-9a-f]*'),
    bound_at       text not null
) strict;

create table teams (
    id                 text primary key,
    name               text not null,
    short_name         text not null,
    kit_primary        integer not null check (kit_primary between 0 and 16777215),
    kit_secondary      integer check (kit_secondary between 0 and 16777215),
    kit_secondary_unk  text,
    gk_kit             integer check (gk_kit between 0 and 16777215),
    gk_kit_unk         text,
    is_saved_for_reuse integer not null check (is_saved_for_reuse in (0, 1)),
    check ((kit_secondary is null) <> (kit_secondary_unk is null)),
    check ((gk_kit is null) <> (gk_kit_unk is null))
) strict;

create table matches (
    id               text primary key,
    title            text not null,
    match_date       text,
    match_date_unk   text,
    competition      text,
    competition_unk  text,
    venue            text,
    venue_unk        text,
    pitch_length     real check (pitch_length > 0),
    pitch_length_unk text,
    pitch_width      real check (pitch_width > 0),
    pitch_width_unk  text,
    home_team_id     text not null references teams (id),
    away_team_id     text not null references teams (id),
    check ((match_date is null) <> (match_date_unk is null)),
    check ((competition is null) <> (competition_unk is null)),
    check ((venue is null) <> (venue_unk is null)),
    check ((pitch_length is null) <> (pitch_length_unk is null)),
    check ((pitch_width is null) <> (pitch_width_unk is null))
) strict;

create table periods (
    match_id       text not null references matches (id),
    idx            integer not null check (idx >= 1),
    video_id       text not null references videos (video_id),
    span_start     integer check (span_start >= 0),
    span_start_unk text,
    span_end       integer check (span_end >= 0),
    span_end_unk   text,
    primary key (match_id, idx),
    check ((span_start is null) <> (span_start_unk is null)),
    check ((span_end is null) <> (span_end_unk is null)),
    check (span_start is null or span_end is null or span_end >= span_start)
) strict;

create table players (
    id               text primary key,
    team_id          text not null references teams (id),
    display_name     text not null,
    shirt_number     integer check (shirt_number >= 0),
    shirt_number_unk text,
    position         text,
    position_unk     text,
    check ((shirt_number is null) <> (shirt_number_unk is null)),
    check ((position is null) <> (position_unk is null))
) strict;

create table attacking_directions (
    match_id      text not null,
    period_index  integer not null,
    team_id       text not null references teams (id),
    direction     text check (direction in ('TowardG2', 'TowardG1')),
    direction_unk text,
    primary key (match_id, period_index, team_id),
    foreign key (match_id, period_index) references periods (match_id, idx),
    check ((direction is null) <> (direction_unk is null))
) strict;

create table code_templates (
    id      text primary key,
    name    text not null,
    level   text not null check (level in ('Basic', 'Standard', 'Research', 'Custom')),
    version integer not null check (version >= 1)
) strict;

create table code_buttons (
    template_id         text not null references code_templates (id),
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
    primary key (template_id, code),
    check ((spadl_type is null) <> (spadl_type_unk is null))
) strict;

create table events (
    id                      text primary key,
    command_id              text not null unique,
    match_id                text not null references matches (id),
    video_id                text not null references videos (video_id),
    template_id             text not null references code_templates (id),
    template_version        integer not null,
    code                    text not null,
    span_start              integer not null check (span_start >= 0),
    span_end                integer not null check (span_end >= span_start),
    team_id                 text references teams (id),
    team_id_unk             text,
    player_id               text references players (id),
    player_id_unk           text,
    loc_x                   real,
    loc_y                   real,
    loc_unk                 text,
    end_loc_x               real,
    end_loc_y               real,
    end_loc_unk             text,
    outcome                 text,
    outcome_unk             text,
    descriptors_json        text not null,
    time_quality            text check (time_quality in ('VideoTagged', 'FrameVerified')),
    time_quality_unk        text,
    location_source         text check (location_source in ('Human', 'Inferred')),
    location_source_unk     text,
    location_track_id       text,
    location_track_id_unk   text,
    location_frame          integer,
    location_frame_unk      text,
    location_confidence     real check (location_confidence between 0 and 1),
    location_confidence_unk text,
    source                  text not null check (source in ('Human', 'Cv', 'Interpolated', 'Inferred', 'Imported')),
    confidence              real check (confidence between 0 and 1),
    confidence_unk          text,
    created_by              text not null,
    created_at              text not null,
    is_deleted              integer not null default 0 check (is_deleted in (0, 1)),
    check ((team_id is null) <> (team_id_unk is null)),
    check ((player_id is null) <> (player_id_unk is null)),
    check ((loc_x is null) = (loc_y is null) and (loc_x is null) <> (loc_unk is null)),
    check ((end_loc_x is null) = (end_loc_y is null) and (end_loc_x is null) <> (end_loc_unk is null)),
    check ((outcome is null) <> (outcome_unk is null)),
    check ((time_quality is null) <> (time_quality_unk is null)),
    check ((location_source is null) <> (location_source_unk is null)),
    check ((location_track_id is null) <> (location_track_id_unk is null)),
    check ((location_frame is null) <> (location_frame_unk is null)),
    check ((location_confidence is null) <> (location_confidence_unk is null)),
    check ((confidence is null) <> (confidence_unk is null)),
    -- domain-v1 §4: a location filled by CV carries track, frame and confidence.
    check (location_source is not 'Inferred' or (location_track_id is not null and location_frame is not null and location_confidence is not null))
) strict;
create index events_by_match on events (match_id, span_start);
create index events_by_location_track on events (location_track_id) where location_track_id is not null;

create table cv_runs (
    id               text primary key,
    video_id         text not null references videos (video_id),
    manifest_json    text not null,
    contract_version text not null,
    imported_at      text not null,
    imported_by      text not null,
    status           text not null check (status in ('Completed', 'Cancelled')),
    frames_start     integer not null check (frames_start >= 0),
    frames_end       integer not null check (frames_end >= frames_start),
    team_a           text references teams (id),
    team_a_unk       text,
    team_b           text references teams (id),
    team_b_unk       text,
    check ((team_a is null) <> (team_a_unk is null)),
    check ((team_b is null) <> (team_b_unk is null))
) strict;

create table tracks (
    id                  text primary key,
    video_id            text not null references videos (video_id),
    cv_run_id           text references cv_runs (id),
    cv_track_id         integer check (cv_track_id >= 0),
    is_pinned           integer not null check (is_pinned in (0, 1)),
    needs_review        integer not null default 0 check (needs_review in (0, 1)),
    role                text check (role in ('Player', 'Goalkeeper', 'Referee', 'Other')),
    role_unk            text,
    team_id             text references teams (id),
    team_id_unk         text,
    team_confidence     real check (team_confidence between 0 and 1),
    team_confidence_unk text,
    kit_l               real,
    kit_a               real,
    kit_b               real,
    kit_unk             text,
    player_id           text references players (id),
    player_id_unk       text,
    identity_source     text not null check (identity_source in ('Human', 'Cv', 'Interpolated', 'Inferred', 'Imported')),
    source              text not null check (source in ('Human', 'Cv', 'Interpolated', 'Inferred', 'Imported')),
    confidence          real check (confidence between 0 and 1),
    confidence_unk      text,
    check ((cv_run_id is null) = (cv_track_id is null)),
    check ((role is null) <> (role_unk is null)),
    check ((team_id is null) <> (team_id_unk is null)),
    check ((team_confidence is null) <> (team_confidence_unk is null)),
    check ((kit_l is null) = (kit_a is null) and (kit_a is null) = (kit_b is null) and (kit_l is null) <> (kit_unk is null)),
    check ((player_id is null) <> (player_id_unk is null)),
    check ((confidence is null) <> (confidence_unk is null))
) strict;
create index tracks_by_video on tracks (video_id, is_pinned);
create index tracks_by_run on tracks (cv_run_id);

create table track_points (
    track_id       text not null references tracks (id) on delete cascade,
    frame          integer not null check (frame >= 0),
    x1             real not null,
    y1             real not null,
    x2             real not null,
    y2             real not null,
    foot_x         real not null,
    foot_y         real not null,
    pitch_x        real,
    pitch_y        real,
    pitch_unk      text,
    in_pitch       integer check (in_pitch in (0, 1)),
    in_pitch_unk   text,
    source         text not null check (source in ('Human', 'Cv', 'Interpolated', 'Inferred', 'Imported')),
    confidence     real check (confidence between 0 and 1),
    confidence_unk text,
    primary key (track_id, frame),
    check ((pitch_x is null) = (pitch_y is null) and (pitch_x is null) <> (pitch_unk is null)),
    check ((in_pitch is null) <> (in_pitch_unk is null)),
    check ((confidence is null) <> (confidence_unk is null))
) strict, without rowid;

create table track_identity_proposals (
    pinned_track_id text not null references tracks (id),
    new_track_id    text not null references tracks (id) on delete cascade,
    cv_run_id       text not null references cv_runs (id),
    mean_iou        real not null,
    overlap_frames  integer not null,
    status          text not null check (status in ('Proposed', 'Accepted', 'Rejected')),
    primary key (pinned_track_id, new_track_id)
) strict;

create table ball_points (
    video_id       text not null references videos (video_id),
    frame          integer not null check (frame >= 0),
    state          text check (state in ('Visible', 'NotVisible')),
    state_unk      text,
    img_x          real,
    img_y          real,
    img_unk        text,
    pitch_x        real,
    pitch_y        real,
    pitch_unk      text,
    source         text not null check (source in ('Human', 'Cv', 'Interpolated', 'Inferred', 'Imported')),
    confidence     real check (confidence between 0 and 1),
    confidence_unk text,
    cv_run_id      text references cv_runs (id),
    primary key (video_id, frame),
    check ((state is null) <> (state_unk is null)),
    check ((img_x is null) = (img_y is null) and (img_x is null) <> (img_unk is null)),
    check ((pitch_x is null) = (pitch_y is null) and (pitch_x is null) <> (pitch_unk is null)),
    check ((confidence is null) <> (confidence_unk is null))
) strict, without rowid;

create table ball_in_play (
    id             text primary key,
    match_id       text not null references matches (id),
    video_id       text not null references videos (video_id),
    span_start     integer not null check (span_start >= 0),
    span_end       integer not null check (span_end >= span_start),
    source         text not null check (source in ('Human', 'Cv', 'Interpolated', 'Inferred', 'Imported')),
    confidence     real check (confidence between 0 and 1),
    confidence_unk text,
    check ((confidence is null) <> (confidence_unk is null))
) strict;

create table calibrations (
    id               text primary key,
    video_id         text not null references videos (video_id),
    valid_start      integer not null check (valid_start >= 0),
    valid_end        integer not null check (valid_end >= valid_start),
    g1_side          text check (g1_side in ('Left', 'Right')),
    g1_side_unk      text,
    pairs_json       text not null,
    homography_json  text not null,
    reproj_px        real,
    reproj_px_unk    text,
    check_m          real,
    check_m_unk      text,
    is_valid         integer not null check (is_valid in (0, 1)),
    confirmed_by     text,
    confirmed_by_unk text,
    check ((g1_side is null) <> (g1_side_unk is null)),
    check ((reproj_px is null) <> (reproj_px_unk is null)),
    check ((check_m is null) <> (check_m_unk is null)),
    check ((confirmed_by is null) <> (confirmed_by_unk is null))
) strict;

-- Audit log (domain-v1 §4) and command-level undo/redo (§5). undo_state: None = not undoable, Done = can be undone,
-- Undone = can be redone, Discarded = a later command cleared the redo stack.
create table audit_entries (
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
    check (undo_state = 'None' or undo_group_id is not null)
) strict;
create index audit_by_command on audit_entries (command_id);
create index audit_by_undo on audit_entries (undo_state, undo_group_id);

-- Events whose inferred location pointed at a replaced track (domain-v1 §6.4); T19 recomputes them.
create table relocation_queue (
    event_id  text primary key references events (id),
    reason    text not null,
    queued_at text not null
) strict;
