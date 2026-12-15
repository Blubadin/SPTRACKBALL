"""Red-first tests for sptb_cv.ball.tracker (Kalman + velocity gate + static FP suppression + short-gap interp)."""

from __future__ import annotations

import pickle

import numpy as np
import pytest

from sptb_cv.ball.tracker import BallFrame, BallTracker, BallTrackerParams


def _dets(*pts: tuple[float, float, float]) -> np.ndarray:
    if not pts:
        return np.empty((0, 3), dtype=np.float64)
    return np.asarray(pts, dtype=np.float64).reshape(-1, 3)


def _run_all(tracker: BallTracker, seq: list[np.ndarray]) -> list[BallFrame]:
    out: list[BallFrame] = []
    for f, d in enumerate(seq):
        out.extend(tracker.step(f, d))
    out.extend(tracker.flush())
    return out


def test_velocity_gate_rejects_impossible_jump() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, max_speed_px_s=1500.0, min_consec=2, max_interp_gap=6))
    seq = [
        _dets((100.0, 200.0, 0.9)),
        _dets((110.0, 200.0, 0.9)),
        _dets((120.0, 200.0, 0.9), (3000.0, 800.0, 0.99)),  # 2880 px jump in 1 frame (72000 px/s) -> must reject!
        _dets((130.0, 200.0, 0.9)),
    ]
    rows = _run_all(tracker, seq)
    assert len(rows) == 4
    assert rows[2].state == "visible"
    assert rows[2].x == pytest.approx(120.0, abs=5.0)


def test_static_fp_suppression_blocks_chronic_static_spot() -> None:
    params = BallTrackerParams(
        fps=25.0,
        max_speed_px_s=2000.0,
        min_consec=2,
        static_min_hits=5,
        static_radius_px=8.0,
    )
    tracker = BallTracker(params)
    # Static false positive at (500, 300) for 10 frames while real ball is absent
    seq = [_dets((500.0, 300.0, 0.7)) for _ in range(10)]
    rows = _run_all(tracker, seq)
    # Once static spot is suppressed, later frames at (500, 300) should become unknown
    assert tracker.static_spots_suppressed >= 1
    assert rows[-1].state == "unknown"
    assert rows[-1].x is None and rows[-1].y is None


def test_short_gap_interpolates_with_decayed_confidence_and_long_gap_is_unknown() -> None:
    params = BallTrackerParams(fps=25.0, max_speed_px_s=2000.0, min_consec=2, max_interp_gap=6)
    tracker = BallTracker(params)
    # Frames 0..1 visible, 2..4 missing (gap=3 <= 6 -> interpolate!), 5..6 visible,
    # 7..14 missing (gap=8 > 6 -> unknown!), 15..16 visible
    seq: list[np.ndarray] = []
    for f in range(17):
        if f in (0, 1, 5, 6, 15, 16):
            seq.append(_dets((100.0 + f * 10.0, 200.0, 0.8)))
        else:
            seq.append(_dets())
    rows = _run_all(tracker, seq)
    assert len(rows) == 17

    # Short gap frames 2, 3, 4 must be interpolated
    for f in (2, 3, 4):
        assert rows[f].state == "visible"
        assert rows[f].source == "interpolated"
        assert rows[f].x == pytest.approx(100.0 + f * 10.0, abs=1.0)
        dist = min(f - 1, 5 - f)
        assert rows[f].confidence <= 0.8 * (0.9 ** dist) + 1e-6

    # Long gap frames 7..14 must be unknown with x=None, y=None
    for f in range(7, 15):
        assert rows[f].state == "unknown"
        assert rows[f].x is None
        assert rows[f].y is None
        assert rows[f].confidence == 0.0
        assert rows[f].source == "cv"


def test_single_frame_blip_unconfirmed_emits_unknown() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2, max_interp_gap=6))
    seq = [
        _dets(),
        _dets((600.0, 400.0, 0.75)),  # single-frame unconfirmed blip
        _dets(),
        _dets(),
        _dets(),
    ]
    rows = _run_all(tracker, seq)
    assert len(rows) == 5
    for r in rows:
        assert r.state == "unknown"
        assert r.x is None
        assert r.y is None
        assert r.confidence == 0.0


def test_pickle_resume_is_bit_exact() -> None:
    seq = [
        _dets((100.0, 200.0, 0.85)),
        _dets((112.0, 202.0, 0.88)),
        _dets(),  # gap 1
        _dets(),  # gap 2
        _dets((148.0, 208.0, 0.82)),
        _dets((160.0, 210.0, 0.90)),
        _dets(),
        _dets((184.0, 214.0, 0.86)),
    ]
    t_full = BallTracker(BallTrackerParams(fps=25.0, min_consec=2, max_interp_gap=6))
    full_rows = _run_all(t_full, seq)

    t_resumed = BallTracker(BallTrackerParams(fps=25.0, min_consec=2, max_interp_gap=6))
    resumed_rows: list[BallFrame] = []
    for f in range(4):
        resumed_rows.extend(t_resumed.step(f, seq[f]))
    blob = pickle.dumps(t_resumed)
    t_resumed = pickle.loads(blob)
    for f in range(4, len(seq)):
        resumed_rows.extend(t_resumed.step(f, seq[f]))
    resumed_rows.extend(t_resumed.flush())

    assert resumed_rows == full_rows
