from __future__ import annotations

from pathlib import Path

import numpy as np
import pytest

from sptb_cv.detect.cache import load_detections_parquet, save_detections_parquet
from sptb_cv.detect.onnx_detector import (
    decode_rfdetr,
    decode_yolox,
    preprocess_rfdetr,
    preprocess_yolox,
)
from sptb_cv.detect.tiling import compute_pitch_tiles, nms_xyxy
from sptb_cv.track.runners import TrackerConfig, track_from_detections


class TestTilingAndNMS:
    def test_compute_pitch_tiles_covers_width_and_respects_count(self) -> None:
        tiles = compute_pitch_tiles(
            frame_width=4096,
            frame_height=1080,
            rows=2,
            cols=7,
            y_min_frac=0.06,
            y_max_frac=0.78,
            overlap=0.18,
        )
        assert len(tiles) == 14
        assert min(t.x0 for t in tiles) == 0
        assert max(t.x1 for t in tiles) == 4096
        assert all(0 <= t.x0 < t.x1 <= 4096 for t in tiles)
        assert all(0 <= t.y0 < t.y1 <= 1080 for t in tiles)

    def test_nms_suppresses_overlapping_lower_score_boxes(self) -> None:
        boxes = np.array(
            [
                [10.0, 10.0, 50.0, 90.0],
                [12.0, 11.0, 51.0, 91.0],
                [200.0, 20.0, 230.0, 80.0],
            ],
            dtype=np.float64,
        )
        scores = np.array([0.85, 0.92, 0.70], dtype=np.float64)
        kept_boxes, kept_scores = nms_xyxy(boxes, scores, iou_threshold=0.5)
        assert len(kept_boxes) == 2
        assert kept_scores.tolist() == pytest.approx([0.92, 0.70])


class TestPreprocessAndDecode:
    def test_preprocess_and_decode_rfdetr_selects_person_class_1(self) -> None:
        img = np.zeros((1080, 4096, 3), dtype=np.uint8)
        tensor = preprocess_rfdetr(img, target_h=384, target_w=384)
        assert tensor.shape == (1, 3, 384, 384)
        assert tensor.dtype == np.float32

        # 2 queries x 91 classes: query 0 is person (class 1), query 1 is sports ball (class 37)
        boxes_cwh = np.array([[0.5, 0.5, 0.1, 0.2], [0.2, 0.2, 0.05, 0.05]], dtype=np.float32)
        logits = np.full((2, 91), -10.0, dtype=np.float32)
        logits[0, 1] = 4.0   # person ~0.982
        logits[1, 37] = 5.0  # sports ball ~0.993
        boxes, scores = decode_rfdetr(boxes_cwh, logits, orig_w=1000, orig_h=500, score_threshold=0.2)
        assert len(boxes) == 1
        assert boxes[0].tolist() == pytest.approx([450.0, 200.0, 550.0, 300.0], abs=1e-3)
        assert scores[0] > 0.95

    def test_preprocess_and_decode_yolox_selects_person_class_0(self) -> None:
        img = np.zeros((1080, 4096, 3), dtype=np.uint8)
        tensor, ratio = preprocess_yolox(img, target_h=640, target_w=640)
        assert tensor.shape == (1, 3, 640, 640)
        assert tensor.dtype == np.float32
        assert ratio == pytest.approx(640.0 / 4096.0)

        # Synthetic decoded YOLOX output (2 predictions, 85 cols)
        out = np.zeros((2, 85), dtype=np.float32)
        # Pred 0: person (class 0) in 640x640 input coords
        out[0, :4] = [320.0, 100.0, 20.0, 40.0]
        out[0, 4] = 0.9
        out[0, 5 + 0] = 0.8
        # Pred 1: bicycle (class 1)
        out[1, :4] = [100.0, 100.0, 20.0, 40.0]
        out[1, 4] = 0.9
        out[1, 5 + 1] = 0.95

        boxes, scores = decode_yolox(out, ratio=ratio, orig_w=4096, orig_h=1080, score_threshold=0.2)
        assert len(boxes) == 1
        assert scores[0] == pytest.approx(0.72, abs=1e-5)
        scale = 1.0 / ratio
        assert boxes[0].tolist() == pytest.approx(
            [310.0 * scale, 80.0 * scale, 330.0 * scale, 120.0 * scale],
            abs=1e-2,
        )


class TestParquetCacheAndDeterministicTracking:
    def test_parquet_cache_roundtrip_and_deterministic_tracking(self, tmp_path: Path) -> None:
        det_by_frame = {}
        for f in range(6):
            boxes = np.array(
                [
                    [100.0 + f * 4.0, 200.0, 122.0 + f * 4.0, 250.0],
                    [500.0 - f * 3.0, 220.0, 520.0 - f * 3.0, 270.0],
                ],
                dtype=np.float64,
            )
            scores = np.array([0.85, 0.78], dtype=np.float64)
            det_by_frame[f] = (boxes, scores)

        cache_path = tmp_path / "det_cache.parquet"
        save_detections_parquet(cache_path, det_by_frame, metadata={"model_name": "test"})
        loaded, meta = load_detections_parquet(cache_path)
        assert meta["model_name"] == "test"
        assert sorted(loaded.keys()) == list(range(6))

        for tracker_type in ("bytetrack", "botsort"):
            cfg = TrackerConfig(tracker_type=tracker_type, fps=25.0)
            res_a = track_from_detections(loaded, num_frames=6, config=cfg)
            res_b = track_from_detections(loaded, num_frames=6, config=cfg)
            assert sorted(res_a.keys()) == sorted(res_b.keys())
            for f in res_a:
                assert np.array_equal(res_a[f][0], res_b[f][0])
                assert np.allclose(res_a[f][1], res_b[f][1])
                assert np.allclose(res_a[f][2], res_b[f][2])
            assert len(res_a[5][0]) == 2
