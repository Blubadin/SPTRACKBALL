"""Tests for ball label CSV storage, frame sampling and viewport maths (T16b)."""

from __future__ import annotations

from pathlib import Path

import pytest

from sptb_cv.ball.labels import (
    LabelStore,
    Viewport,
    clamp_viewport,
    read_labels_csv,
    sample_frames,
    visible_points,
)


def test_store_roundtrip_unknown_visible_invisible(tmp_path: Path) -> None:
    p = tmp_path / "labels" / "ball" / "clip.csv"
    s = LabelStore(p)
    assert len(s) == 0 and s.get(5) is None  # UNKNOWN
    s.set_visible(10, 1234.5, 321.25)
    s.set_invisible(3)
    s.set_visible(7, 1.0, 2.0)
    s.clear(7)
    s.save()
    assert p.read_text(encoding="utf-8").splitlines() == [
        "frame,x,y,visible",
        "3,,,0",
        "10,1234.50,321.25,1",
    ]
    again = LabelStore(p)
    assert again.counts() == {"labelled": 2, "visible": 1, "invisible": 1}
    assert visible_points(read_labels_csv(p)) == {10: (1234.5, 321.25)}
    assert again.get(3).visible is False and again.get(99) is None


def test_read_rejects_bad_header_duplicates_and_missing_xy(tmp_path: Path) -> None:
    bad = tmp_path / "a.csv"
    bad.write_text("f,x,y,v\n1,2,3,1\n", encoding="utf-8")
    with pytest.raises(ValueError):
        read_labels_csv(bad)
    dup = tmp_path / "b.csv"
    dup.write_text("frame,x,y,visible\n1,2,3,1\n1,,,0\n", encoding="utf-8")
    with pytest.raises(ValueError):
        read_labels_csv(dup)
    noxy = tmp_path / "c.csv"
    noxy.write_text("frame,x,y,visible\n1,,,1\n", encoding="utf-8")
    with pytest.raises(ValueError):
        read_labels_csv(noxy)


def test_sample_frames_is_deterministic_spread_and_in_range() -> None:
    a = sample_frames(67625, 1000, seed=7)
    assert a == sample_frames(67625, 1000, seed=7)
    assert a != sample_frames(67625, 1000, seed=8)
    assert len(a) == 1000 and a == sorted(set(a)) and 0 <= a[0] and a[-1] < 67625
    # one frame per stratum of width 67.625 -> consecutive picks are < 2 strata apart at most 135 frames
    assert max(y - x for x, y in zip(a, a[1:])) <= 136
    assert a[0] < 68 and a[-1] >= 67625 - 68


def test_sample_frames_small_and_empty() -> None:
    assert sample_frames(0, 10, 1) == []
    assert sample_frames(5, 100, 1) == [0, 1, 2, 3, 4]


def test_viewport_roundtrip_hand_values() -> None:
    v = Viewport(x0=1000, y0=200, width=1200, height=600, scale=2.0)
    assert v.to_frame(100, 50) == (1050.0, 225.0)
    assert v.to_canvas(1050.0, 225.0) == (100.0, 50.0)
    one = Viewport(x0=10, y0=20, width=100, height=100)
    assert one.to_frame(5, 5) == (15.0, 25.0)


def test_clamp_viewport() -> None:
    assert clamp_viewport(-5, -5, 1400, 600, 4096, 1080) == (0, 0)
    assert clamp_viewport(4000, 900, 1400, 600, 4096, 1080) == (2696, 480)
    assert clamp_viewport(100, 100, 5000, 2000, 4096, 1080) == (0, 0)


# ---- baseline wiring (stub detector, hand-computed) -----------------------------------------------

import numpy as np  # noqa: E402

from sptb_cv.ball.baseline import baseline_row, candidate_stats, run_detector  # noqa: E402
from sptb_cv.ball.detector import boxes_to_points, decode_yolox_class  # noqa: E402
from sptb_cv.ball.labels import BallLabel  # noqa: E402


def test_baseline_row_with_stub_detector_hand_computed() -> None:
    # frame -> detections the stub returns (cx, cy, score)
    table = {
        0: np.array([[100.0, 100.0, 0.9]]),  # GT (103,104): d=5 -> hit@10, hit@20
        1: np.array([[300.0, 300.0, 0.4], [10.0, 10.0, 0.4]]),  # GT (310,300): d=10 hit@10 (inclusive); 1 FP
        2: np.array([[50.0, 50.0, 0.9]]),  # not visible -> FP
        3: np.array([[1.0, 1.0, 0.9]]),  # UNKNOWN frame -> dropped entirely
    }
    labels = {0: BallLabel(True, 103.0, 104.0), 1: BallLabel(True, 310.0, 300.0), 2: BallLabel(False)}
    imgs = [(i, np.full((2, 2, 3), i, dtype=np.uint8)) for i in range(4)]
    run = run_detector(imgs, lambda img: table[int(img[0, 0, 0])])
    row = baseline_row(run, labels, thresholds=(0.3, 0.5))
    t03, t05 = row["table"]
    assert t03["n_frames"] == 3 and t03["n_gt_frames"] == 2
    assert t03["hits@10px"] == 2 and t03["recall@10px"] == 1.0
    # thr 0.3: FP = frame1 one unmatched + frame2 one = 2 over 3 frames
    assert abs(t03["fp_per_frame@10px"] - 2 / 3) < 1e-12
    # thr 0.5: frame1 dets (0.4) removed -> miss; recall 1/2; FP = frame2 only = 1/3
    assert t05["hits@10px"] == 1 and t05["recall@10px"] == 0.5
    assert abs(t05["fp_per_frame@10px"] - 1 / 3) < 1e-12
    cs = candidate_stats(run, thresholds=(0.5,))
    assert cs[0]["dets_per_frame"] == 0.75  # 3 detections >=0.5 over 4 frames
    assert cs[0]["frames_with_detection_pct"] == 75.0


def test_decode_yolox_class_uses_class_score_not_argmax() -> None:
    out = np.zeros((2, 85), dtype=np.float32)
    # anchor 0: ball prob 0.4 but person prob 0.9 (arg-max would reject it); objectness 0.9 -> 0.36
    out[0, :5] = [100, 100, 10, 10, 0.9]
    out[0, 5 + 0] = 0.9
    out[0, 5 + 32] = 0.4
    out[1, :5] = [300, 300, 10, 10, 0.1]
    out[1, 5 + 32] = 0.5  # 0.05 -> below 0.1 threshold
    b, s = decode_yolox_class(out, ratio=0.5, orig_w=4096, orig_h=1080, class_id=32, score_threshold=0.1)
    assert len(s) == 1 and abs(s[0] - 0.36) < 1e-6
    # ratio 0.5: centre (100,100)/0.5 = (200,200), box 10/0.5 = 20 wide
    assert np.allclose(boxes_to_points(b, s)[0, :2], [200.0, 200.0])


# ---- seek vs sequential decode self-check ------------------------------------------------------------

from sptb_cv.ball.seekcheck import check_seek, pick_frames  # noqa: E402


def test_pick_frames_deterministic_distinct_in_range() -> None:
    a = pick_frames(1000, 10, seed=3)
    assert a == pick_frames(1000, 10, seed=3) and len(set(a)) == 10 and a == sorted(a)
    assert all(0 <= f < 1000 for f in a)
    assert all(f < 50 for f in pick_frames(1000, 10, seed=3, max_frame=50))
    assert len(pick_frames(5, 10, seed=1)) == 5


def test_check_seek_matches_sequential_on_synthetic_gop_video(tmp_path: Path) -> None:
    import cv2

    path = tmp_path / "t.mp4"
    w = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"mp4v"), 25.0, (64, 48))
    if not w.isOpened():
        pytest.skip("mp4v writer not available in this OpenCV build")
    for i in range(60):
        img = np.zeros((48, 64, 3), dtype=np.uint8)
        img[:, :, 0] = (i * 4) % 256
        cv2.putText(img, str(i), (2, 30), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (255, 255, 255), 2)
        w.write(img)
    w.release()
    res = check_seek(path, [0, 7, 31, 59])
    assert [r["frame"] for r in res] == [0, 7, 31, 59]
    assert all(r["match"] and r["fresh_match"] and r["reused_capture_match"] for r in res)
    assert len({r["sequential_sha256"] for r in res}) == 4  # different frames -> different hashes
