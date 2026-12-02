from __future__ import annotations

import math

import numpy as np
import pytest

from sptb_cv.eval.detection import evaluate_detection
from sptb_cv.eval.pitch import filter_boxes_by_pitch, point_in_polygon
from sptb_cv.eval.tracking import evaluate_tracking


def _make_perfect_fixture() -> tuple[
    dict[int, tuple[np.ndarray, np.ndarray]],
    dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]],
]:
    gt_tracks: dict[int, tuple[np.ndarray, np.ndarray]] = {}
    pred_tracks: dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]] = {}
    for f in range(4):
        ids = np.array([1, 2], dtype=np.int64)
        boxes = np.array(
            [
                [100.0 + f * 5.0, 200.0, 130.0 + f * 5.0, 260.0],
                [400.0 + f * 3.0, 220.0, 425.0 + f * 3.0, 280.0],
            ],
            dtype=np.float64,
        )
        scores = np.array([1.0, 1.0], dtype=np.float64)
        gt_tracks[f] = (ids, boxes)
        pred_tracks[f] = (ids.copy(), boxes.copy(), scores)
    return gt_tracks, pred_tracks


def _make_hand_fixture() -> tuple[
    dict[int, tuple[np.ndarray, np.ndarray]],
    dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]],
]:
    box1 = np.array([100.0, 100.0, 200.0, 200.0], dtype=np.float64)
    box2 = np.array([500.0, 100.0, 600.0, 200.0], dtype=np.float64)
    fp_box_1 = np.array([800.0, 300.0, 900.0, 400.0], dtype=np.float64)

    gt_tracks = {
        0: (np.array([1, 2], dtype=np.int64), np.stack([box1, box2])),
        1: (np.array([1, 2], dtype=np.int64), np.stack([box1, box2])),
        2: (np.array([1, 2], dtype=np.int64), np.stack([box1, box2])),
    }
    pred_tracks = {
        0: (
            np.array([10, 20], dtype=np.int64),
            np.stack([box1, box2]),
            np.array([0.90, 0.80], dtype=np.float64),
        ),
        1: (
            np.array([10, 99], dtype=np.int64),
            np.stack([box1, fp_box_1]),
            np.array([0.85, 0.70], dtype=np.float64),
        ),
        2: (
            np.array([10, 21], dtype=np.int64),
            np.stack([box1, box2]),
            np.array([0.75, 0.60], dtype=np.float64),
        ),
    }
    return gt_tracks, pred_tracks


class TestDetectionEval:
    def test_gt_as_predictions_gives_perfect_scores(self) -> None:
        gt_tracks, pred_tracks = _make_perfect_fixture()
        gt_det = {f: boxes for f, (_, boxes) in gt_tracks.items()}
        pred_det = {f: (boxes, scores) for f, (_, boxes, scores) in pred_tracks.items()}

        res = evaluate_detection(gt_det, pred_det, iou_threshold=0.5, score_threshold=0.5)
        assert res.ap50 == pytest.approx(1.0)
        assert res.precision == pytest.approx(1.0)
        assert res.recall == pytest.approx(1.0)
        assert res.tp == 8
        assert res.fp == 0
        assert res.fn == 0

    def test_empty_predictions_gives_zero_recall_and_ap(self) -> None:
        gt_tracks, _ = _make_perfect_fixture()
        gt_det = {f: boxes for f, (_, boxes) in gt_tracks.items()}
        pred_det: dict[int, tuple[np.ndarray, np.ndarray]] = {}

        res = evaluate_detection(gt_det, pred_det, iou_threshold=0.5, score_threshold=0.5)
        assert res.recall == pytest.approx(0.0)
        assert res.ap50 == pytest.approx(0.0)
        assert res.precision == pytest.approx(0.0)
        assert res.tp == 0
        assert res.fp == 0
        assert res.fn == 8

    def test_hand_calculated_3frame_2object_fixture(self) -> None:
        gt_tracks, pred_tracks = _make_hand_fixture()
        gt_det = {f: boxes for f, (_, boxes) in gt_tracks.items()}
        pred_det = {f: (boxes, scores) for f, (_, boxes, scores) in pred_tracks.items()}

        res = evaluate_detection(gt_det, pred_det, iou_threshold=0.5, score_threshold=0.5)
        expected_ap50 = 487.0 / 606.0
        assert res.ap50 == pytest.approx(expected_ap50, abs=1e-9)
        assert res.precision == pytest.approx(5.0 / 6.0, abs=1e-9)
        assert res.recall == pytest.approx(5.0 / 6.0, abs=1e-9)
        assert res.tp == 5
        assert res.fp == 1
        assert res.fn == 1

    def test_operating_threshold_separates_ap_from_operating_pr(self) -> None:
        gt_tracks, pred_tracks = _make_hand_fixture()
        gt_det = {f: boxes for f, (_, boxes) in gt_tracks.items()}
        pred_det = {f: (boxes, scores) for f, (_, boxes, scores) in pred_tracks.items()}
        # Add one low-confidence FP in frame 2 (below operating threshold 0.5)
        boxes2, scores2 = pred_det[2]
        pred_det[2] = (
            np.vstack([boxes2, np.array([[800.0, 100.0, 900.0, 200.0]])]),
            np.concatenate([scores2, np.array([0.20])]),
        )

        res = evaluate_detection(gt_det, pred_det, iou_threshold=0.5, score_threshold=0.5)
        assert res.ap50 == pytest.approx(487.0 / 606.0, abs=1e-9)
        assert res.precision == pytest.approx(5.0 / 6.0, abs=1e-9)
        assert res.recall == pytest.approx(5.0 / 6.0, abs=1e-9)


class TestTrackingEval:
    def test_gt_as_predictions_gives_perfect_tracking(self) -> None:
        gt_tracks, pred_tracks = _make_perfect_fixture()
        res = evaluate_tracking(
            gt_tracks=gt_tracks,
            pred_tracks=pred_tracks,
            num_frames=4,
            width=1000,
            height=500,
            fps=25.0,
            seq_name="perfect_seq",
        )
        assert res.hota == pytest.approx(1.0)
        assert res.deta == pytest.approx(1.0)
        assert res.assa == pytest.approx(1.0)
        assert res.idf1 == pytest.approx(1.0)
        assert res.idsw == 0

    def test_empty_predictions_gives_zero_hota(self) -> None:
        gt_tracks, _ = _make_perfect_fixture()
        res = evaluate_tracking(
            gt_tracks=gt_tracks,
            pred_tracks={},
            num_frames=4,
            width=1000,
            height=500,
            fps=25.0,
            seq_name="empty_seq",
        )
        assert res.hota == pytest.approx(0.0)
        assert res.deta == pytest.approx(0.0)
        assert res.assa == pytest.approx(0.0)
        assert res.idf1 == pytest.approx(0.0)
        assert res.idsw == 0

    def test_hand_calculated_3frame_2object_fixture(self) -> None:
        gt_tracks, pred_tracks = _make_hand_fixture()
        res = evaluate_tracking(
            gt_tracks=gt_tracks,
            pred_tracks=pred_tracks,
            num_frames=3,
            width=1000,
            height=500,
            fps=25.0,
            seq_name="hand_seq",
        )
        expected_deta = 5.0 / 7.0
        expected_assa = 11.0 / 15.0
        expected_hota = math.sqrt(expected_deta * expected_assa)
        expected_idf1 = 2.0 / 3.0

        assert res.deta == pytest.approx(expected_deta, abs=1e-6)
        assert res.assa == pytest.approx(expected_assa, abs=1e-6)
        assert res.hota == pytest.approx(expected_hota, abs=1e-6)
        assert res.idf1 == pytest.approx(expected_idf1, abs=1e-6)
        assert res.idsw == 1


class TestPitchMask:
    def test_point_in_polygon_and_foot_point_filtering(self) -> None:
        poly = [(100.0, 100.0), (500.0, 100.0), (550.0, 300.0), (50.0, 300.0)]
        pts = np.array(
            [
                [300.0, 200.0],  # inside
                [100.0, 100.0],  # vertex (boundary)
                [300.0, 100.0],  # top edge (boundary)
                [20.0, 200.0],   # outside left
                [300.0, 320.0],  # outside below
            ],
            dtype=np.float64,
        )
        inside = point_in_polygon(pts, poly)
        assert inside.tolist() == [True, True, True, False, False]

        boxes = np.array(
            [
                [290.0, 70.0, 310.0, 110.0],   # top outside (y1=70), foot (300,110) inside -> KEEP
                [290.0, 250.0, 310.0, 310.0],  # overlaps pitch, foot (300,310) outside -> DROP
                [10.0, 150.0, 30.0, 200.0],    # foot (20,200) outside -> DROP
            ],
            dtype=np.float64,
        )
        mask = filter_boxes_by_pitch(boxes, poly)
        assert mask.tolist() == [True, False, False]
