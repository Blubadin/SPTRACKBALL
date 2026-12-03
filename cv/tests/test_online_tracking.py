"""Stateful tracker used by `sptb_cv run`: parity with the T03 batch runner, full-state pickling, stride fill-in."""

from __future__ import annotations

import pickle

import numpy as np
import pytest

from sptb_cv.track.interpolate import INTERPOLATION_DECAY, interpolate_between
from sptb_cv.track.runners import OnlineTracker, TrackerConfig, track_from_detections


def _synthetic_detections(num_frames: int = 60, seed: int = 3) -> dict[int, tuple[np.ndarray, np.ndarray]]:
    rng = np.random.default_rng(seed)
    starts = np.array([[100.0, 100.0], [300.0, 120.0], [500.0, 90.0], [700.0, 140.0]])
    vel = np.array([[2.0, 0.5], [-1.5, 0.2], [1.0, -0.3], [0.0, 1.0]])
    out: dict[int, tuple[np.ndarray, np.ndarray]] = {}
    for f in range(num_frames):
        boxes = []
        scores = []
        for i in range(len(starts)):
            if (f + i) % 17 == 0:  # occasional miss
                continue
            x, y = starts[i] + vel[i] * f + rng.normal(0, 0.3, 2)
            boxes.append([x, y, x + 20.0, y + 50.0])
            scores.append(0.6 + 0.35 * rng.random())
        if f % 5 == 0:  # low-confidence clutter
            boxes.append([900.0, 400.0, 915.0, 440.0])
            scores.append(0.4)
        out[f] = (np.asarray(boxes, dtype=np.float64), np.asarray(scores, dtype=np.float64))
    return out


CFG = TrackerConfig(
    tracker_type="bytetrack",
    fps=25.0,
    low_conf_threshold=0.35,
    operating_score_threshold=0.75,
    lost_track_buffer=60,
    track_activation_threshold=0.75,
    high_conf_det_threshold=0.75,
    minimum_consecutive_frames=2,
)


def _run_online(dets, frames, tracker=None):
    trk = tracker or OnlineTracker(CFG)
    out = {}
    for f in frames:
        ids, boxes, scores = trk.update(*dets.get(f, (np.empty((0, 4)), np.empty((0,)))))
        if len(ids):
            out[f] = (ids, boxes, scores)
    return out, trk


def _assert_same(a, b) -> None:
    assert sorted(a) == sorted(b)
    for f in a:
        for x, y in zip(a[f], b[f]):
            np.testing.assert_array_equal(x, y)


@pytest.mark.parametrize("tracker_type", ["bytetrack", "botsort"])
def test_online_tracker_equals_t03_batch_runner(tracker_type: str) -> None:
    dets = _synthetic_detections()
    cfg = TrackerConfig(**{**CFG.__dict__, "tracker_type": tracker_type})
    batch = track_from_detections(dets, num_frames=60, config=cfg)
    trk = OnlineTracker(cfg)
    online = {}
    for f in range(60):
        ids, boxes, scores = trk.update(*dets[f])
        if len(ids):
            online[f] = (ids, boxes, scores)
    _assert_same(batch, online)


def test_pickled_tracker_continues_identically() -> None:
    dets = _synthetic_detections()
    full, _ = _run_online(dets, range(60))
    first, trk = _run_online(dets, range(31))
    restored = pickle.loads(pickle.dumps(trk))
    second, _ = _run_online(dets, range(31, 60), tracker=restored)
    _assert_same(full, {**first, **second})


def test_track_ids_are_positive_and_unique_per_frame() -> None:
    full, _ = _run_online(_synthetic_detections(), range(60))
    for ids, _, _ in full.values():
        assert (ids >= 0).all()
        assert len(set(ids.tolist())) == len(ids)


def test_timestamp_mode_for_detect_stride() -> None:
    """With detect_stride k the tracker sees every k-th frame; Kalman steps k frames and IDs still persist."""
    dets = _synthetic_detections()
    trk = OnlineTracker(CFG, timestamp_mode=True)
    seen = {}
    for f in range(0, 60, 3):
        ids, _, _ = trk.update(*dets[f], timestamp=f / 25.0)
        seen[f] = set(ids.tolist())
    assert len(set().union(*seen.values())) <= 6


class TestInterpolation:
    def test_linear_boxes_and_decaying_confidence(self) -> None:
        prev = {7: (np.array([0.0, 0.0, 10.0, 20.0]), 0.9), 8: (np.array([50.0, 0.0, 60.0, 20.0]), 0.8)}
        cur_ids = np.array([7, 9], dtype=np.int64)
        cur_boxes = np.array([[30.0, 0.0, 40.0, 20.0], [5.0, 5.0, 6.0, 6.0]])
        cur_conf = np.array([0.6, 0.99])
        frames, ids, boxes, conf = interpolate_between(10, prev, 13, cur_ids, cur_boxes, cur_conf)
        # only track 7 is seen at both ends; frames 11 and 12 are filled
        assert frames.tolist() == [11, 12]
        assert ids.tolist() == [7, 7]
        np.testing.assert_allclose(boxes[0], [10.0, 0.0, 20.0, 20.0])
        np.testing.assert_allclose(boxes[1], [20.0, 0.0, 30.0, 20.0])
        # contract: conf <= min(two real frames) * 0.9 ** distance to nearest real frame
        np.testing.assert_allclose(conf, [0.6 * 0.9, 0.6 * 0.9])

    def test_adjacent_frames_need_no_fill(self) -> None:
        prev = {1: (np.array([0.0, 0.0, 1.0, 1.0]), 0.9)}
        frames, ids, boxes, conf = interpolate_between(
            4, prev, 5, np.array([1]), np.array([[1.0, 1.0, 2.0, 2.0]]), np.array([0.9])
        )
        assert len(frames) == 0 and len(ids) == 0 and boxes.shape == (0, 4) and len(conf) == 0

    def test_confidence_never_exceeds_contract_bound_after_float32_storage(self) -> None:
        """Stored float32 value <= min(stored float32 ends) * 0.9 ** d, compared exactly (review T13 #1)."""
        rng = np.random.default_rng(7)
        bad = 0
        for _ in range(300):
            c0, c1 = rng.uniform(0.3, 1.0, 2)
            gap = int(rng.integers(2, 6))
            prev = {1: (np.array([0.0, 0.0, 1.0, 1.0]), c0)}
            frames, _, _, conf = interpolate_between(0, prev, gap, np.array([1]), np.array([[1.0, 1.0, 2.0, 2.0]]),
                                                     np.array([c1]))
            ends = min(float(np.float32(c0)), float(np.float32(c1)))
            for f, c in zip(frames, conf):
                d = min(f, gap - f)
                stored = float(np.float32(c))
                bad += stored > ends * INTERPOLATION_DECAY ** int(d)
        assert bad == 0
