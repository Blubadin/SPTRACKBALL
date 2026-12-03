"""Automatic pitch registration from the lines alone (no anchors): synthetic raised-camera views."""

from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import pytest

from sptb_cv.camera.autoinit import Candidate, angle_diff_deg, heading_deg, pick_orientation, twin_of
from sptb_cv.camera.homography import apply_h
from sptb_cv.camera.pitch_model import PitchSpec
from sptb_cv.camera.synth import camera_h

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "benchmarks" / "T30"))

SPEC = PitchSpec()
SIZE = (640, 360)


def test_twin_is_a_half_turn_and_swaps_goals() -> None:
    h = np.linalg.inv(camera_h(78.0, 0.9, SIZE))
    t = twin_of(h, SPEC)
    p = apply_h(h, np.array([[320.0, 200.0]]))[0]
    q = apply_h(t, np.array([[320.0, 200.0]]))[0]
    assert q == pytest.approx([SPEC.length_m - p[0], SPEC.width_m - p[1]], abs=1e-6)
    assert np.allclose(twin_of(t, SPEC), h / h[2, 2], atol=1e-9)
    d = angle_diff_deg(heading_deg(h, SIZE), heading_deg(t, SIZE))
    assert d == pytest.approx(180.0, abs=1e-6)


def test_far_goal_rule_picks_the_half_turn_whose_up_vector_points_at_g2() -> None:
    # the rule works on the heading of the image 'up' vector (0 degrees = up points along +X = far goal is G2)
    h_true = np.linalg.inv(camera_h(75.0, 0.9, SIZE))
    hd = heading_deg(h_true, SIZE)
    c1 = Candidate(h_true, 1.0, 100, 1.0, 0.0)
    c2 = Candidate(twin_of(h_true, SPEC), 1.0, 100, 1.0, 0.0, twin=True)
    pick, why = pick_orientation([c1, c2], SIZE, hd)
    assert why == "ok" and pick is c1
    pick, why = pick_orientation([c1, c2], SIZE, hd + 180.0)
    assert pick is c2
    pick, why = pick_orientation([c1, c2], SIZE, None)
    assert pick is None and why == "orientation_unknown"
    # a view whose heading is 90 degrees away from the reference does not fit the rule: UNKNOWN, not a guess
    pick, why = pick_orientation([c1, c2], SIZE, hd + 90.0)
    assert pick is None and why == "orientation_ambiguous"


def test_random_synthetic_views_lock_without_any_wrong_fix() -> None:
    """Random pan/tilt/zoom raised-camera views with players, clutter and an occluder: no anchor, no pitch hint besides
    the half-turn reference. A grossly wrong fix (> 1 m) must never be accepted; most views with >= 3 lines per family lock."""
    from eval_autoinit_synth import evaluate

    res = evaluate(14, seed=5, min_per_family=3)
    assert all(e < 1.0 for e in res["wrong_locks"]), res  # a lock may be 0.5-1 m off, never grossly wrong
    assert res["within_0.5m_pct_of_views"] >= 60.0, res
    assert res["median_error_m_of_good"] < 0.3, res
