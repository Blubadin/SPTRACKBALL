-- SPTRACKBALL project schema v7 (T16p, domain-v1.8): a calibration has a model kind and the numbers of that model next to its nine homography values.
-- Same conventions as 0001: one transaction per step (the runner sets PRAGMA user_version).

-- Which model the calibration was fitted with. Every calibration that exists before this step is a homography (T16), so the default keeps it exactly as it was.
alter table calibrations add column model_kind text not null default 'Homography' check (model_kind in ('Homography', 'Cylinder'));

-- The extra numbers of the model as a JSON array of numbers: '[]' for a homography, '[focal length px, axis row px]' for a cylinder.
-- For a cylinder the nine homography values are the homography from the straightened picture to the pitch.
alter table calibrations add column model_params_json text not null default '[]';
