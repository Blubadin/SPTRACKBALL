"""Logic of tools/calib_anchor.py: sessions, check sampling, scoring (no GUI)."""

from __future__ import annotations

import json

import numpy as np
import pytest

from sptb_cv.camera.anchor_session import AnchorSession, CheckSession, sample_check_frames, score_checks
from sptb_cv.camera.anchors import AnchorError, load_anchors
from sptb_cv.camera.homography import apply_h
from sptb_cv.camera.pitch_model import PitchSpec, landmarks
from sptb_cv.camera.synth import camera_h

SPEC = PitchSpec()
LM = landmarks(SPEC)
H_P2I = camera_h(80.0, 0.85, (1280, 720))


def _visible() -> list[str]:
    out = []
    for n, p in LM.items():
        q = apply_h(H_P2I, np.array([p]))[0]
        if 5 < q[0] < 1275 and 5 < q[1] < 715:
            out.append(n)
    return out


def test_session_needs_four_points_and_roundtrips(tmp_path) -> None:
    path = tmp_path / "a" / "clip.json"
    s = AnchorSession(path, "clip.mp4", (1280, 720), SPEC, orientation_note="G1 on the left of the picture")
    vis = _visible()
    assert len(vis) >= 6
    for n in vis[:3]:
        s.add_click(10, n, tuple(apply_h(H_P2I, np.array([LM[n]]))[0]))
    assert s.homography(10) is None and s.valid_frames() == []
    assert not load_anchors(path).anchors  # a frame with < 4 points is not written as an anchor
    for n in vis[3:6]:
        s.add_click(10, n, tuple(apply_h(H_P2I, np.array([LM[n]]))[0]))
    h, rms_m, rms_px = s.homography(10)
    assert rms_m < 1e-4 and rms_px < 1e-2
    again = AnchorSession(path, "clip.mp4", (1280, 720), SPEC)
    assert again.valid_frames() == [10]
    assert json.loads(path.read_text(encoding="utf-8"))["orientation_note"] == "G1 on the left of the picture"
    assert s.remove_nearest(10, s.points(10)[vis[0]]) == vis[0]
    assert vis[0] not in s.points(10)


def test_session_rejects_clicks_outside_frame_and_unknown_landmarks(tmp_path) -> None:
    s = AnchorSession(tmp_path / "a.json", "c.mp4", (1280, 720), SPEC)
    with pytest.raises(AnchorError):
        s.add_click(0, "centre_spot", (2000.0, 10.0))
    with pytest.raises(AnchorError):
        s.add_click(0, "nope", (10.0, 10.0))


def test_collinear_points_do_not_make_an_anchor(tmp_path) -> None:
    s = AnchorSession(tmp_path / "a.json", "c.mp4", (1280, 720), SPEC)
    names = ["corner_g1_t1", "halfway_t1", "corner_g2_t1", "centre_circle_t1"]  # touchline + halfway: 3 on one line
    for i, n in enumerate(names[:3]):
        s.add_click(0, n, (100.0 + 100 * i, 50.0))
    s.add_click(0, "pen_g1_t1_goalline", (700.0, 50.0))
    assert s.homography(0) is None
    assert "collinear" in s.frame_status(0)


def test_check_candidates_are_fixed_by_seed_and_skip_works(tmp_path) -> None:
    a = sample_check_frames(100, 9000, 20, seed=7, exclude={500})
    assert a == sample_check_frames(100, 9000, 20, seed=7, exclude={500})
    assert a != sample_check_frames(100, 9000, 20, seed=8, exclude={500})
    assert len(a) == 40 and 500 not in a
    c = CheckSession(tmp_path / "c.json", "c.mp4", (1280, 720), SPEC, 7, a, 20)
    first = c.active_candidates()
    assert first == a[:20]
    c.skip(a[0])
    assert c.active_candidates() == a[1:21]  # the next candidate takes the place of a skipped frame
    again = CheckSession(tmp_path / "c.json", "c.mp4", (1280, 720), SPEC, 7, a, 20)
    assert a[0] in again.skipped


def test_score_checks_metres_unknown_and_anchor_exclusion(tmp_path) -> None:
    c = CheckSession(tmp_path / "c.json", "c.mp4", (1280, 720), SPEC, 7, [5, 6, 7], 3)
    vis = _visible()[:5]
    for f in (5, 6, 7):
        for n in vis:
            c.add_click(f, n, tuple(apply_h(H_P2I, np.array([LM[n]]))[0]))
    raw = json.loads(c.path.read_text(encoding="utf-8"))
    h = np.linalg.inv(H_P2I)
    shifted = h.copy()
    shifted[0, 2] += 0.5  # shifts every pitch X by about half a metre
    res = score_checks(raw, {5: h, 6: shifted, 7: None}, anchor_frames=None)
    assert res["frames_scored"] == 2 and res["frames_unknown"] == 1
    assert res["error_m"]["median"] == pytest.approx(0.25, abs=0.2)  # mean of ~0 and ~0.5
    res2 = score_checks(raw, {5: h, 6: h, 7: h}, anchor_frames={5})
    assert res2["frames_skipped_anchor"] == 1 and res2["frames_scored"] == 2
    assert res2["error_m"]["max"] < 1e-6
    with pytest.raises(AnchorError):
        score_checks({"schema": "x"}, {})
