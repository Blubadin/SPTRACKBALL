-- SPTRACKBALL project schema v9 (T28, domain-v1.9): per-video pitch boundary polygon for CV pitch_polygon filtering and Calibrate polygon editing.
-- Additive only: no existing table is touched.
-- Same conventions as 0001: ids are lower-case text, times are ISO-8601 UTC text, one transaction per step (the runner sets PRAGMA user_version).

create table video_pitch_masks (
    video_id      text primary key references videos (video_id),
    vertices_json text not null,
    source        text not null check (source in ('Human', 'Cv')),
    updated_by    text not null,
    updated_at    text not null
) strict;
