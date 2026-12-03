"""T30 pitch model, homography helpers and anchor JSON (pure geometry, no video)."""

from __future__ import annotations

import json

import numpy as np
import pytest

from sptb_cv.camera.anchors import Anchor, AnchorError, AnchorSet, load_anchors, save_anchors
from sptb_cv.camera.homography import (
    anchor_homography,
    apply_h,
    homography_from_points,
    mean_pitch_error_m,
)
from sptb_cv.camera.pitch_model import PitchSpec, landmarks, model_polylines, sample_model_points


def test_landmarks_follow_fifa_dimensions() -> None:
    lm = landmarks(PitchSpec(105.0, 68.0, "assumed"))
    assert lm["corner_g1_t1"] == (0.0, 0.0)
    assert lm["corner_g2_t2"] == (105.0, 68.0)
    assert lm["centre_spot"] == (52.5, 34.0)
    assert lm["halfway_t1"] == (52.5, 0.0)
    # penalty area 16.5 m deep, 40.32 m wide; goal area 5.5 m deep, 18.32 m wide; penalty spot 11 m
    assert lm["pen_g1_t1_outer"] == pytest.approx((16.5, 34.0 - 20.16))
    assert lm["pen_g2_t2_outer"] == pytest.approx((105.0 - 16.5, 34.0 + 20.16))
    assert lm["goalarea_g1_t1_outer"] == pytest.approx((5.5, 34.0 - 9.16))
    assert lm["penalty_spot_g2"] == pytest.approx((94.0, 34.0))
    # penalty arc meets the penalty-area line at 9.15 m from the spot
    x, y = lm["pen_arc_g1_t2"]
    assert x == pytest.approx(16.5)
    assert np.hypot(x - 11.0, y - 34.0) == pytest.approx(9.15, abs=1e-6)
    assert lm["centre_circle_t1"] == pytest.approx((52.5, 34.0 - 9.15))


def test_landmark_names_are_unique_and_inside_extended_pitch() -> None:
    lm = landmarks(PitchSpec())
    assert len(lm) == len(set(lm))
    for x, y in lm.values():
        assert -0.01 <= x <= 105.01 and -0.01 <= y <= 68.01


def test_model_lines_lie_on_the_markings() -> None:
    spec = PitchSpec(105.0, 68.0, "assumed")
    lines = model_polylines(spec, step_m=0.25)
    pts = sample_model_points(spec, step_m=0.5)
    assert pts.shape[1] == 2 and len(pts) > 1000
    cc = lines["centre_circle"]
    assert np.allclose(np.hypot(cc[:, 0] - 52.5, cc[:, 1] - 34.0), 9.15, atol=1e-6)
    arc = lines["penalty_arc_g1"]
    assert np.all(arc[:, 0] >= 16.5 - 1e-6)  # only the part outside the penalty area
    assert np.allclose(np.hypot(arc[:, 0] - 11.0, arc[:, 1] - 34.0), 9.15, atol=1e-6)
    assert pts[:, 0].min() == pytest.approx(0.0) and pts[:, 0].max() == pytest.approx(105.0)
    assert pts[:, 1].min() == pytest.approx(0.0) and pts[:, 1].max() == pytest.approx(68.0)


def test_other_pitch_size_scales_markings() -> None:
    lm = landmarks(PitchSpec(100.0, 64.0, "confirmed"))
    assert lm["corner_g2_t2"] == (100.0, 64.0)
    assert lm["centre_spot"] == (50.0, 32.0)
    assert lm["pen_g2_t1_outer"] == pytest.approx((100.0 - 16.5, 32.0 - 20.16))


def test_homography_from_points_recovers_known_h() -> None:
    h_true = np.array([[0.8, 0.1, 40.0], [0.02, 0.9, 20.0], [1e-4, 2e-4, 1.0]])
    pitch = np.array([[0, 0], [105, 0], [105, 68], [0, 68], [52.5, 34], [16.5, 14]], dtype=float)
    img = apply_h(np.linalg.inv(h_true), pitch)
    h, rms = homography_from_points(img, pitch)
    assert rms < 1e-4
    assert np.allclose(apply_h(h, img), pitch, atol=1e-4)


def test_anchor_homography_needs_four_non_collinear_points() -> None:
    img = np.array([[10, 10], [20, 20], [30, 30], [40, 40]], dtype=float)
    pitch = np.array([[0, 0], [10, 10], [20, 20], [30, 30]], dtype=float)
    with pytest.raises(AnchorError):
        anchor_homography(img, pitch)
    with pytest.raises(AnchorError):
        anchor_homography(img[:3], pitch[:3])


def test_mean_pitch_error_zero_for_equal_and_positive_for_shift() -> None:
    h = np.array([[0.1, 0.0, -5.0], [0.0, 0.1, -3.0], [0.0, 0.0, 1.0]])
    assert mean_pitch_error_m(h, h, (720, 1280)) == pytest.approx(0.0, abs=1e-9)
    h2 = h.copy()
    h2[0, 2] += 1.0  # one metre shift in X everywhere
    assert mean_pitch_error_m(h, h2, (720, 1280)) == pytest.approx(1.0, abs=1e-6)


def _anchor_set() -> AnchorSet:
    lm = landmarks(PitchSpec())
    names = ["corner_g1_t1", "halfway_t1", "centre_spot", "halfway_t2", "centre_circle_t1"]
    img = [(100.0, 50.0), (600.0, 60.0), (610.0, 300.0), (90.0, 310.0), (400.0, 150.0)]
    pts = [(n, p, lm[n]) for n, p in zip(names, img)]
    return AnchorSet(
        video="fra-usa_010.mp4", frame_width=1280, frame_height=720,
        pitch=PitchSpec(105.0, 68.0, "assumed"),
        anchors=[Anchor(frame=120, landmarks=[p[0] for p in pts], image=[p[1] for p in pts], pitch=[p[2] for p in pts])],
    )


def test_anchor_json_roundtrip_and_schema(tmp_path) -> None:
    s = _anchor_set()
    path = tmp_path / "a.json"
    save_anchors(path, s)
    raw = json.loads(path.read_text(encoding="utf-8"))
    assert raw["schema"] == "sptb-anchors-v1"
    assert raw["anchors"][0]["points"][0] == {"landmark": "corner_g1_t1", "image": [100.0, 50.0], "pitch": [0.0, 0.0]}
    s2 = load_anchors(path)
    assert s2.anchors[0].frame == 120 and s2.anchors[0].image[2] == (610.0, 300.0)
    assert s2.pitch.length_m == 105.0 and s2.pitch.status == "assumed"


def test_anchor_loader_rejects_bad_files(tmp_path) -> None:
    s = _anchor_set()
    path = tmp_path / "a.json"
    save_anchors(path, s)
    raw = json.loads(path.read_text(encoding="utf-8"))

    def write(obj) -> None:
        path.write_text(json.dumps(obj), encoding="utf-8")

    bad = json.loads(json.dumps(raw)); bad["schema"] = "other"; write(bad)
    with pytest.raises(AnchorError):
        load_anchors(path)
    bad = json.loads(json.dumps(raw)); bad["anchors"][0]["points"][0]["landmark"] = "nonsense"; write(bad)
    with pytest.raises(AnchorError):
        load_anchors(path)
    bad = json.loads(json.dumps(raw)); bad["anchors"][0]["points"] = bad["anchors"][0]["points"][:3]; write(bad)
    with pytest.raises(AnchorError):
        load_anchors(path)
    bad = json.loads(json.dumps(raw)); bad["anchors"][0]["points"][1]["image"] = [5000.0, 10.0]; write(bad)
    with pytest.raises(AnchorError):  # outside the frame
        load_anchors(path)
    bad = json.loads(json.dumps(raw)); bad["anchors"][0]["points"][1]["pitch"] = [1.0, 1.0]; write(bad)
    with pytest.raises(AnchorError):  # pitch coordinate does not match the named landmark
        load_anchors(path)
    bad = json.loads(json.dumps(raw)); bad["anchors"].append(json.loads(json.dumps(bad["anchors"][0]))); write(bad)
    with pytest.raises(AnchorError):  # same frame twice
        load_anchors(path)


def test_anchor_set_homography_per_frame() -> None:
    s = _anchor_set()
    h, rms_m, rms_px = s.anchors[0].homography()
    assert h.shape == (3, 3)
    assert rms_m >= 0.0
