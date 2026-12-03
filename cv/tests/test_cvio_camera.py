"""cv-io-v1 section 10 (T30): config, camera/ part, track pitch columns, pitch-space tracker."""

from __future__ import annotations

import numpy as np
import pyarrow as pa
import pytest

from sptb_cv.cvio.config import parse_config
from sptb_cv.cvio.errors import CvError
from sptb_cv.cvio.outputs import (
    CAMERA_SCHEMA,
    TRACK_SCHEMA,
    TRACK_SCHEMA_MOVING,
    camera_table,
    tracks_table,
)
from sptb_cv.track.pitch import PitchOnlineTracker, pitch_boxes
from sptb_cv.track.runners import TrackerConfig

BASE = {"contract": "cv-io-v1"}


def test_camera_defaults_to_static_and_is_in_the_effective_config() -> None:
    cfg = parse_config(BASE)
    assert cfg.camera.mode == "static"
    d = cfg.as_dict()["camera"]
    assert d["mode"] == "static" and d["pitch"] == {"length_m": 105.0, "width_m": 68.0, "status": "assumed"}


def test_camera_config_moving_and_validation() -> None:
    cfg = parse_config({**BASE, "camera": {"mode": "moving", "anchors": None, "pitch": {"length_m": 100, "width_m": 64, "status": "confirmed"},
                                           "params": {"refine_every": 3}}})
    assert cfg.camera.mode == "moving" and cfg.camera.pitch_length_m == 100.0 and cfg.camera.pitch_status == "confirmed"
    assert cfg.camera.params == {"refine_every": 3}
    for bad in (
        {"mode": "orbit"},
        {"mode": "moving", "pitch": {"status": "guess"}},
        {"mode": "moving", "tracking": "magic"},
        {"mode": "moving", "params": {"nonsense": 1}},
        {"mode": "moving", "extra": 1},
        {"mode": "moving", "anchors": ""},
    ):
        with pytest.raises(CvError):
            parse_config({**BASE, "camera": bad})


def test_far_goal_rule_default_and_flip() -> None:
    assert parse_config({**BASE, "camera": {"mode": "moving"}}).camera.far_goal == "G2"
    assert parse_config({**BASE, "camera": {"mode": "moving", "far_goal": "G1"}}).camera.far_goal == "G1"
    with pytest.raises(CvError):
        parse_config({**BASE, "camera": {"mode": "moving", "far_goal": "left"}})


def test_botsort_cmc_needs_the_botsort_tracker() -> None:
    with pytest.raises(CvError):
        parse_config({**BASE, "camera": {"mode": "moving", "tracking": "botsort_cmc"}})
    cfg = parse_config({**BASE, "tracker": {"name": "botsort"}, "camera": {"mode": "moving", "tracking": "botsort_cmc"}})
    assert cfg.camera.tracking == "botsort_cmc"


def test_tracks_schema_moving_adds_exactly_the_contract_columns() -> None:
    assert [f.name for f in TRACK_SCHEMA_MOVING][: len(TRACK_SCHEMA)] == [f.name for f in TRACK_SCHEMA]
    extra = [(f.name, f.type, f.nullable) for f in TRACK_SCHEMA_MOVING][len(TRACK_SCHEMA):]
    assert extra == [("pitch_x", pa.float32(), True), ("pitch_y", pa.float32(), True), ("pitch_conf", pa.float32(), True)]


def test_tracks_table_pitch_nulls_for_unknown() -> None:
    boxes = np.array([[10, 10, 20, 40], [30, 10, 40, 40]], dtype=float)
    xy = np.array([[52.5, 34.0], [np.nan, np.nan]])
    conf = np.array([0.9, np.nan])
    t = tracks_table(np.array([1, 2]), np.array([5, 5]), boxes, np.array([0.8, 0.8]), ["cv", "cv"], None, pitch=(xy, conf))
    assert t.schema == TRACK_SCHEMA_MOVING
    assert t.column("pitch_x").to_pylist()[0] == pytest.approx(52.5)
    assert t.column("pitch_x").to_pylist()[1] is None and t.column("pitch_y").to_pylist()[1] is None
    assert t.column("pitch_conf").to_pylist()[1] is None
    # static runs keep the old schema
    assert tracks_table(np.array([1]), np.array([5]), boxes[:1], np.array([0.8]), ["cv"], None).schema == TRACK_SCHEMA


def test_camera_table_matches_contract() -> None:
    h = list(np.eye(3).ravel())
    t = camera_table([(7, None, "lost", None, "propagated", None), (3, h, "ok", 1.25, "human_anchor", 3)])
    assert t.schema == CAMERA_SCHEMA
    names = [f.name for f in t.schema]
    assert names == ["frame"] + [f"h{r}{c}" for r in range(3) for c in range(3)] + ["state", "residual_px", "source", "anchor_frame"]
    assert t.column("frame").to_pylist() == [3, 7]  # sorted by frame
    assert t.column("h22").to_pylist() == [1.0, None]
    assert t.column("state").to_pylist() == ["ok", "lost"]
    assert t.column("residual_px").to_pylist() == [1.25, None]
    assert t.column("anchor_frame").to_pylist() == [3, None]
    assert [f.type for f in t.schema][1:10] == [pa.float64()] * 9


def _tcfg() -> TrackerConfig:
    return TrackerConfig(tracker_type="bytetrack", fps=30.0, low_conf_threshold=0.3, operating_score_threshold=0.5,
                         lost_track_buffer=30, track_activation_threshold=0.5, high_conf_det_threshold=0.5,
                         minimum_consecutive_frames=1)


def test_pitch_tracker_follows_a_player_while_the_camera_pans() -> None:
    """A player standing still on the pitch while the picture shifts 6 px per frame keeps one id (pixel-space IoU
    would lose it); the returned boxes are the original detection boxes."""
    tr = PitchOnlineTracker(_tcfg(), box_m=2.0)
    ids_seen = set()
    for t in range(40):
        shift = 6.0 * t
        h_img2pitch = np.array([[0.1, 0, -shift * 0.1], [0, 0.1, 0], [0, 0, 1.0]])  # metres = 0.1 * (x - shift)
        box = np.array([[200 + shift, 100, 215 + shift, 140]])
        ids, out, conf = tr.update(box, np.array([0.9]), h_img2pitch=h_img2pitch)
        if t < 3:  # the tracker confirms a new track after a frame or two
            continue
        assert len(ids) == 1, t
        assert np.allclose(out[0], box[0])
        ids_seen.add(int(ids[0]))
    assert len(ids_seen) == 1


def test_pitch_tracker_unknown_camera_writes_no_rows_and_ages_tracks() -> None:
    tr = PitchOnlineTracker(_tcfg())
    h = np.array([[0.1, 0, 0], [0, 0.1, 0], [0, 0, 1.0]])
    box = np.array([[200.0, 100, 215, 140]])
    for _ in range(3):
        ids, _, _ = tr.update(box, np.array([0.9]), h_img2pitch=h)
    assert len(ids) == 1
    ids, out, conf = tr.update(box, np.array([0.9]), h_img2pitch=None)  # lost / not_pitch_view frame
    assert len(ids) == 0 and out.shape == (0, 4) and len(conf) == 0


def test_pitch_boxes_square_around_the_foot_point() -> None:
    h = np.array([[0.1, 0, 0], [0, 0.1, 0], [0, 0, 1.0]])
    sq, p = pitch_boxes(np.array([[100.0, 10, 120, 50]]), h, 2.0)
    assert p[0] == pytest.approx([11.0, 5.0])
    assert sq[0] == pytest.approx([10.0, 4.0, 12.0, 6.0])


def test_match_back_is_one_to_one() -> None:
    from sptb_cv.track.pitch import match_back

    ins = np.array([[0.0, 0, 2, 2], [0.0, 0, 2, 2.0001], [10, 10, 12, 12]])
    outs = np.array([[0.0, 0, 2, 2], [0.0, 0, 2, 2]])  # two tracks whose box is (nearly) the same detection
    src = match_back(outs, ins)
    assert len(set(src.tolist())) == 2  # argmin alone would have given both the first box


def test_apply_h_checked_unknown_behind_horizon_and_outside_pitch() -> None:
    from sptb_cv.camera.homography import apply_h_checked

    # y' = 10 y / (1 - y/100): w = 1 - y/100 <= 0 for y >= 100 (beyond the horizon)
    h = np.array([[0.1, 0, 0], [0, 0.1, 0], [0, -0.01, 1.0]])
    pts = np.array([[500.0, 50.0], [500.0, 150.0], [900.0, 50.0], [-900.0, 50.0]])
    out = apply_h_checked(h, pts, 105.0, 68.0, 15.0)
    assert np.isfinite(out[0]).all()  # (50, 10): on the pitch
    assert np.isnan(out[1]).all()  # w = -0.5: mirrored point -> UNKNOWN
    assert np.isnan(out[2]).all() and np.isnan(out[3]).all()  # x far outside the pitch +- 15 m


def test_runner_pitch_columns_null_outside_pitch_and_behind_horizon() -> None:
    from types import SimpleNamespace

    from sptb_cv.camera.pitch_model import PitchSpec
    from sptb_cv.camera.tracker import CameraParams
    from sptb_cv.cvio.runner import Run

    h = np.array([[0.1, 0, 0], [0, 0.1, 0], [0, -0.01, 1.0]])
    fake = SimpleNamespace(state=SimpleNamespace(cam_recent={7: (h, "ok", 1.0), 8: (None, "lost", None)}),
                           cam_params=CameraParams(), pitch_spec=PitchSpec())
    boxes = np.array([[490.0, 10, 510, 50], [490.0, 10, 510, 150], [880.0, 10, 920, 50], [490.0, 10, 510, 50]])
    xy, conf = Run._pitch_columns(fake, np.array([7, 7, 7, 8]), boxes)
    assert np.isfinite(xy[0]).all() and 0.0 < conf[0] <= 1.0
    assert np.isnan(xy[1]).all() and np.isnan(xy[2]).all()  # behind the horizon / outside the pitch +- 15 m
    assert np.isnan(xy[3]).all() and np.isnan(conf[3])  # frame without a homography
