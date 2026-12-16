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
    """Exactly ONE detection per frame, so only the velocity gate can reject the jump at frame 2."""
    tracker = BallTracker(BallTrackerParams(fps=25.0, max_speed_px_s=1500.0, min_consec=2, max_interp_gap=6))
    seq = [
        _dets((100.0, 200.0, 0.9)),
        _dets((110.0, 200.0, 0.9)),
        _dets((3000.0, 800.0, 0.99)),  # 2880 px in 1 frame (72000 px/s): impossible -> must be rejected
        _dets((130.0, 200.0, 0.9)),
        _dets((140.0, 200.0, 0.9)),
    ]
    rows = _run_all(tracker, seq)
    assert [r.frame for r in rows] == [0, 1, 2, 3, 4]
    # Frame 2 was bridged from its neighbours (short gap) instead of jumping to x=3000.
    assert rows[2].source == "interpolated"
    assert rows[2].x == pytest.approx(120.0, abs=2.0)
    assert all(r.x is None or r.x < 1000.0 for r in rows)


def test_velocity_gate_test_would_fail_without_the_gate(monkeypatch: pytest.MonkeyPatch) -> None:
    """Meta-test: the gate test above must not be vacuous (it must fail if the gate is disabled)."""
    monkeypatch.setattr(BallTracker, "_within_velocity_gate", lambda self, *a, **k: True)
    with pytest.raises(AssertionError):
        test_velocity_gate_rejects_impossible_jump()


def test_static_fp_suppressed_only_while_real_ball_is_elsewhere() -> None:
    params = BallTrackerParams(fps=25.0, max_speed_px_s=2000.0, min_consec=2, static_min_hits=5, static_radius_px=8.0)
    tracker = BallTracker(params)
    seq = [_dets((100.0 + 10.0 * f, 200.0, 0.9), (500.0, 300.0, 0.6)) for f in range(40)]
    rows = _run_all(tracker, seq)
    assert tracker.static_spots_suppressed >= 1
    assert [r.frame for r in rows] == list(range(40))
    for r in rows:
        assert r.state == "visible" and r.source == "cv"
        assert r.x == pytest.approx(100.0 + 10.0 * r.frame, abs=1.0)  # never the fixed false positive


def test_still_real_ball_is_not_suppressed_and_is_visible_throughout() -> None:
    """Kick-off: ball sits still for 40 frames, then moves. It must never be treated as a static false positive."""
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2))
    seq = [_dets((500.0, 300.0, 0.9)) for _ in range(40)]
    seq += [_dets((500.0 + 12.0 * k, 300.0 + 3.0 * k, 0.9)) for k in range(1, 21)]
    rows = _run_all(tracker, seq)
    assert [r.frame for r in rows] == list(range(60))
    assert all(r.state == "visible" and r.source == "cv" for r in rows)
    assert tracker.static_spots_suppressed == 0


def test_slow_real_ball_under_one_px_per_frame_stays_visible() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2))
    rows = _run_all(tracker, [_dets((300.0 + 0.5 * f, 200.0, 0.8)) for f in range(80)])
    assert len(rows) == 80
    assert all(r.state == "visible" and r.source == "cv" for r in rows)
    assert tracker.static_spots_suppressed == 0


def test_second_kickoff_later_in_run_is_visible() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2))
    seq = [_dets((500.0, 300.0, 0.9)) for _ in range(40)]  # kick-off 1
    seq += [_dets((500.0 + 15.0 * k, 300.0, 0.9)) for k in range(1, 11)]  # ball in play
    seq += [_dets() for _ in range(40)]  # ball out of play, nothing detected
    seq += [_dets((800.0, 350.0, 0.9)) for _ in range(40)]  # kick-off 2 (different spot)
    seq += [_dets((500.0, 300.0, 0.9)) for _ in range(40)]  # kick-off 3 at the FIRST spot again
    rows = _run_all(tracker, seq)
    assert [r.frame for r in rows] == list(range(len(seq)))
    for lo, hi in ((0, 50), (90, 130), (130, 170)):
        assert all(r.state == "visible" for r in rows[lo:hi]), (lo, hi)
    assert tracker.static_spots_suppressed == 0


def test_suppressed_spot_expires_when_unseen_so_a_real_still_ball_there_is_visible() -> None:
    params = BallTrackerParams(fps=25.0, min_consec=2, static_min_hits=5, static_radius_px=8.0, static_expire_frames=20)
    tracker = BallTracker(params)
    seq = [_dets((100.0 + 10.0 * f, 200.0, 0.9), (500.0, 300.0, 0.6)) for f in range(30)]  # FP suppressed
    seq += [_dets() for _ in range(30)]  # FP unseen for > static_expire_frames
    seq += [_dets((500.0, 300.0, 0.9)) for _ in range(20)]  # a real ball now sits at that very spot
    rows = _run_all(tracker, seq)
    assert tracker.static_spots_suppressed >= 1
    assert all(r.state == "visible" for r in rows[60:80])


def test_ball_passing_through_a_suppressed_spot_is_still_a_cv_detection() -> None:
    """A chronic FP is suppressed while the ball is elsewhere; the ball then rolls right over the FP spot."""
    params = BallTrackerParams(fps=25.0, min_consec=2, static_min_hits=5, static_radius_px=10.0, max_speed_px_s=3000.0)
    tracker = BallTracker(params)
    seq = [_dets((500.0, 300.0, 0.6), (60.0 + 14.0 * f, 300.0, 0.9)) for f in range(60)]  # crosses x=500 at f~31
    rows = _run_all(tracker, seq)
    assert tracker.static_spots_suppressed >= 1
    assert len(rows) == 60
    # frames 28..36 straddle the crossing: must be real detections (not interpolated over a dropped gap)
    for r in rows[28:37]:
        assert r.state == "visible" and r.source == "cv", r
        assert r.x == pytest.approx(60.0 + 14.0 * r.frame, abs=1.0)


def test_slow_creeping_ball_alone_is_never_counted_as_a_static_spot() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2))
    rows = _run_all(tracker, [_dets((300.0 + 0.5 * f, 200.0, 0.8)) for f in range(120)])
    assert tracker.static_spots_suppressed == 0
    assert all(r.state == "visible" and r.source == "cv" for r in rows)


FP_XY = (500.0, 500.0)


def _on_fp(r: BallFrame) -> bool:
    return r.x is not None and abs(r.x - FP_XY[0]) < 5 and abs(r.y - FP_XY[1]) < 5


def test_static_fp_that_wins_the_lock_is_suppressed_when_a_moving_ball_competes() -> None:
    """(A) FP is stronger (0.8) than the real moving ball (0.7) and wins the first lock: the tracker must move to the ball."""
    tracker = BallTracker(BallTrackerParams())
    seq = [_dets((FP_XY[0], FP_XY[1], 0.8), (100.0 + 6.0 * f, 900.0 - f, 0.7)) for f in range(300)]
    rows = _run_all(tracker, seq)
    assert len(rows) == 300
    assert tracker.static_spots_suppressed >= 1
    assert sum(_on_fp(r) for r in rows) <= 15  # only the first frames, until the competitor run proves it is static
    assert all(r.state == "visible" and not _on_fp(r) for r in rows[30:])


def test_fresh_static_fp_near_the_path_before_an_occlusion_does_not_keep_the_lock() -> None:
    """(B3) an FP appears near the ball path just before a 6-frame occlusion; the lock must come back to the ball."""
    tracker = BallTracker(BallTrackerParams())

    def dets(f: int) -> np.ndarray:
        pts = []
        if f >= 60:
            pts.append((FP_XY[0], FP_XY[1], 0.6))
        if not 62 <= f < 68:
            pts.append((200.0 + 5.0 * f, 560.0, 0.9))
        return _dets(*pts)

    rows = _run_all(tracker, [dets(f) for f in range(300)])
    assert len(rows) == 300
    assert sum(_on_fp(r) for r in rows) <= 15
    assert all(r.state == "visible" and not _on_fp(r) for r in rows[90:])


def test_occlusion_right_after_crossing_a_suppressed_spot_does_not_hand_the_lock_to_the_fp() -> None:
    # large spot radius: during the occlusion the PREDICTION stays on the FP spot, which must not hand the lock back
    tracker = BallTracker(BallTrackerParams(static_radius_px=40.0))

    def dets(f: int) -> np.ndarray:
        pts = [(FP_XY[0], FP_XY[1], 0.6)]
        if not 64 <= f < 70:  # ball (y=500, 5 px/frame) crosses the FP at f=60 and is hidden for 6 frames right after
            pts.append((200.0 + 5.0 * f, 500.0, 0.9))
        return _dets(*pts)

    rows = _run_all(tracker, [dets(f) for f in range(150)])
    assert len(rows) == 150
    # the ball itself is within 5 px of the FP only around f=59..61; everywhere else a row on the FP would be the false positive
    assert not any(_on_fp(r) for r in rows[40:] if not 58 <= r.frame <= 62)
    assert all(r.state == "visible" for r in rows[40:])  # occluded frames are interpolated, not guessed on the FP
    for r in rows[64:70]:
        assert r.source == "interpolated" and r.x == pytest.approx(200.0 + 5.0 * r.frame, abs=8.0), r


def test_lone_static_candidate_is_never_suppressed_even_with_weak_noise_elsewhere() -> None:
    """A still ball with only sub-op_threshold noise around it (no real competitor) stays visible."""
    tracker = BallTracker(BallTrackerParams())
    rng = np.random.default_rng(3)
    seq = [_dets((800.0, 400.0, 0.7), (float(rng.uniform(0, 2000)), float(rng.uniform(0, 900)), 0.3)) for _ in range(100)]
    rows = _run_all(tracker, seq)
    assert tracker.static_spots_suppressed == 0
    assert all(r.state == "visible" and abs(r.x - 800.0) < 1 for r in rows)


def test_nan_and_inf_detections_are_ignored() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2))
    seq = [_dets((100.0, 200.0, 0.9), (float("nan"), 5.0, 0.9)), _dets((float("inf"), 2.0, 0.9), (110.0, 200.0, 0.9)), _dets((120.0, 200.0, 0.9))]
    rows = _run_all(tracker, seq)
    assert [r.state for r in rows] == ["visible"] * 3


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


def test_each_frame_is_emitted_exactly_once_with_sparse_detections_and_min_consec_3() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=3, max_interp_gap=6))
    seq = [_dets() for _ in range(30)]
    for f in (0, 7, 14):
        seq[f] = _dets((100.0 + 5.0 * f, 200.0, 0.9))
    rows = _run_all(tracker, seq)
    frames = [r.frame for r in rows]
    assert frames == list(range(30))  # 30 rows, unique, sorted
    assert [r.state for r in rows if r.frame in (0, 7, 14)] == ["visible"] * 3


@pytest.mark.parametrize("stride", [1, 3, 10])
@pytest.mark.parametrize("min_consec", [1, 2, 3, 4])
@pytest.mark.parametrize("max_gap", [0, 1, 3, 6, 9])
def test_rows_are_unique_sorted_and_contiguous_for_random_detections(stride: int, min_consec: int, max_gap: int) -> None:
    rng = np.random.default_rng(1000 * stride + 100 * min_consec + max_gap)
    params = BallTrackerParams(fps=25.0, min_consec=min_consec, max_interp_gap=max_gap, detect_stride=stride)
    tracker = BallTracker(params)
    n = 150
    out: list[BallFrame] = []
    steps = list(range(0, n, stride))
    for f in steps:
        pts = []
        if rng.random() < 0.6:
            pts.append((100.0 + 2.0 * f + float(rng.normal(0, 1)), 200.0 + float(rng.normal(0, 1)), float(rng.uniform(0.3, 0.95))))
        if rng.random() < 0.3:
            pts.append((float(rng.uniform(0, 3000)), float(rng.uniform(0, 900)), float(rng.uniform(0.25, 0.9))))
        d = _dets(*pts)
        got = tracker.step(f, d)
        out.extend(got)
        assert all(r.frame <= f for r in got)
    out.extend(tracker.flush())
    frames = [r.frame for r in out]
    assert frames == list(range(steps[-1] + 1))
    for r in out:
        if r.state == "visible":
            assert r.x is not None and r.y is not None
        else:
            assert r.x is None and r.y is None and r.confidence == 0.0


def _stride_seq(stride: int, n_steps: int, last_hit_step: int | None = None) -> list[tuple[int, np.ndarray]]:
    seq = []
    for k in range(n_steps):
        f = k * stride
        hit = last_hit_step is None or k <= last_hit_step
        seq.append((f, _dets((100.0 + 3.0 * f, 200.0, 0.9)) if hit else _dets()))
    return seq


def test_stride_3_emits_one_row_per_frame_and_labels_stride_gaps_interpolated() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2, max_interp_gap=6, detect_stride=3))
    rows: list[BallFrame] = []
    for f, d in _stride_seq(3, 10):
        rows.extend(tracker.step(f, d))
    rows.extend(tracker.flush())
    assert [r.frame for r in rows] == list(range(0, 28))
    for r in rows:
        assert r.state == "visible"
        assert r.source == ("cv" if r.frame % 3 == 0 else "interpolated")
        assert r.x == pytest.approx(100.0 + 3.0 * r.frame, abs=0.5)


def test_stride_10_does_not_guess_between_detect_frames_beyond_max_interp_gap() -> None:
    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2, max_interp_gap=6, detect_stride=10))
    rows: list[BallFrame] = []
    for f, d in _stride_seq(10, 6):
        rows.extend(tracker.step(f, d))
    rows.extend(tracker.flush())
    assert [r.frame for r in rows] == list(range(0, 51))
    for r in rows:
        if r.frame % 10 == 0:
            assert r.state == "visible" and r.source == "cv"
        else:  # 9-frame gap > max_interp_gap: honest UNKNOWN, no guessing
            assert r.state == "unknown" and r.x is None and r.confidence == 0.0


@pytest.mark.parametrize("stride", [3, 10])
def test_loss_counters_and_lock_drop_count_frames_not_steps(stride: int) -> None:
    p = BallTrackerParams(fps=25.0, min_consec=2, max_interp_gap=6, detect_stride=stride)
    tracker = BallTracker(p)
    last_hit_step = 4
    locked_after: dict[int, bool] = {}
    for f, d in _stride_seq(stride, 10, last_hit_step=last_hit_step):
        tracker.step(f, d)
        locked_after[f] = tracker.predicted_position(f) is not None
    last_hit_frame = last_hit_step * stride
    for f, locked in locked_after.items():
        if f == 0:
            continue  # first detection only opens the acquisition chain (min_consec=2)
        if f <= last_hit_frame:
            assert locked
        else:
            # lock is dropped once more than max_interp_gap FRAMES passed since the last confirmed detection
            assert locked == (f - last_hit_frame <= p.max_interp_gap), (f, last_hit_frame)
    t2 = BallTracker(p)
    for f, d in _stride_seq(stride, 5):
        t2.step(f, d)
    assert t2.lost_frames_at(4 * stride + stride) == stride - 1  # frames between the last hit and the next step
