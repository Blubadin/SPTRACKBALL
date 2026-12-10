-- SPTRACKBALL project schema v5 (T16m, domain-v1.6): which inputs the derived pitch positions of a video were last computed completely for.
-- Same conventions as 0001: ids are lower-case text, times are ISO-8601 UTC text, one transaction per step (the runner sets PRAGMA user_version).
-- One row per video, written only AFTER every track point of the video was written (never row by row): a program that is closed half way leaves no row, so the next
-- open computes the whole video again and gets the same result. The fingerprint (SHA-256 hex of the calibrations, the pitch size and the method version) is made by the app;
-- Storage only keeps it. A CV import of the video deletes the row (its new points have no position yet).
create table pitch_projection (
    video_id     text primary key references videos (video_id),
    fingerprint  text not null check (length(fingerprint) = 64),
    row_count    integer not null check (row_count >= 0),
    completed_at text not null
) strict;
