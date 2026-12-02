"""Red-first tests for the streaming GSR reader and the ball recall computation (T16b)."""

from __future__ import annotations

import json
import math
from pathlib import Path

import numpy as np
import pytest

from sptb_cv.ball.gsr import (
    BallPoint,
    GsrStream,
    ball_points_from_annotations,
    iter_json_array,
)
from sptb_cv.ball.metrics import (
    FrameResult,
    match_frame,
    recall_at,
    summarize,
)


def _write_gsr(tmp_path: Path) -> Path:
    doc = {
        "info": {"frame_rate": 25, "seq_length": 3, "name": "CLPD-TEST"},
        "images": [
            {"image_id": "100", "file_name": "000001.jpg", "width": 4096, "height": 1080},
            {"image_id": "101", "file_name": "000002.jpg", "width": 4096, "height": 1080},
            {"image_id": "102", "file_name": "000003.jpg", "width": 4096, "height": 1080},
        ],
        "annotations": [
            {"id": "100P", "image_id": "100", "category_id": 5, "lines": {"a": [{"x": 0.1, "y": 0.2}]}},
            {
                "id": "10001",
                "image_id": "100",
                "category_id": 4,
                "bbox_image": {"x": 10, "y": 20, "x_center": 14.5, "y_center": 24.0, "w": 9, "h": 8},
            },
            {
                "id": "10101",
                "image_id": "101",
                "category_id": 1,
                "bbox_image": {"x": 1, "y": 2, "x_center": 3.0, "y_center": 4.0, "w": 5, "h": 6},
            },
            {
                "id": "10201",
                "image_id": "102",
                "category_id": 4,
                "bbox_image": {"x": 100, "y": 50, "x_center": 104.5, "y_center": 54.0, "w": 9, "h": 8},
            },
        ],
        "categories": [{"id": 4, "name": "ball"}, {"id": 5, "name": "pitch"}],
    }
    path = tmp_path / "mini_gsr.json"
    path.write_text(json.dumps(doc, indent=4), encoding="utf-8")
    return path


@pytest.mark.parametrize("chunk", [1, 7, 64, 1 << 20])
def test_streaming_reader_matches_full_load_for_any_chunk_size(tmp_path: Path, chunk: int) -> None:
    path = _write_gsr(tmp_path)
    full = json.loads(path.read_text(encoding="utf-8"))
    stream = GsrStream(path, chunk_size=chunk)
    assert stream.read_info() == full["info"]
    assert list(stream.iter_array("images")) == full["images"]
    assert list(stream.iter_array("annotations")) == full["annotations"]
    assert list(stream.iter_array("categories")) == full["categories"]


def test_iter_json_array_handles_scalars_split_across_chunks() -> None:
    import io

    data = b"  12345 , 6 , \"ab\" , [1,2] , {\"k\": 7} ]  trailing"
    out = list(iter_json_array(io.BytesIO(data), chunk_size=3))
    assert out == [12345, 6, "ab", [1, 2], {"k": 7}]


def test_missing_key_raises_keyerror(tmp_path: Path) -> None:
    path = _write_gsr(tmp_path)
    with pytest.raises(KeyError):
        list(GsrStream(path).iter_array("nonexistent"))


def test_truncated_array_raises(tmp_path: Path) -> None:
    path = tmp_path / "trunc.json"
    path.write_text('{"annotations": [ {"a": 1}, {"b": ', encoding="utf-8")
    with pytest.raises(ValueError):
        list(GsrStream(path).iter_array("annotations"))


def test_ball_points_use_box_center_and_one_based_frame_conversion(tmp_path: Path) -> None:
    path = _write_gsr(tmp_path)
    stream = GsrStream(path)
    id_to_frame = {img["image_id"]: i for i, img in enumerate(stream.iter_array("images"))}
    assert id_to_frame == {"100": 0, "101": 1, "102": 2}
    balls = list(ball_points_from_annotations(stream.iter_array("annotations"), id_to_frame, ball_category_id=4))
    assert balls == [
        BallPoint(frame=0, x=14.5, y=24.0, w=9.0, h=8.0),
        BallPoint(frame=2, x=104.5, y=54.0, w=9.0, h=8.0),
    ]


# ---- recall computation, hand-computed -----------------------------------------------------


def test_match_frame_hand_case() -> None:
    gt = (100.0, 100.0)
    # detections: (x, y, score)
    dets = np.array([[103.0, 104.0, 0.9], [110.0, 100.0, 0.8], [300.0, 300.0, 0.7]])
    # distances: 5.0 , 10.0 , far.  tol 10 -> nearest (5.0) matches, others FP (2)
    hit, fp = match_frame(gt, dets, tol_px=10.0, score_thr=0.5)
    assert hit is True and fp == 2
    # tol 4: no match; all 3 are FP
    hit, fp = match_frame(gt, dets, tol_px=4.0, score_thr=0.5)
    assert hit is False and fp == 3
    # score threshold removes the near det -> the 10.0 one matches at tol 10 (<=), far one FP
    hit, fp = match_frame(gt, dets, tol_px=10.0, score_thr=0.75)
    assert hit is True and fp == 1


def test_match_frame_no_gt_all_dets_are_false_positives() -> None:
    dets = np.array([[1.0, 1.0, 0.9], [2.0, 2.0, 0.2]])
    hit, fp = match_frame(None, dets, tol_px=10.0, score_thr=0.5)
    assert hit is False and fp == 1


def test_match_frame_empty_dets() -> None:
    hit, fp = match_frame((5.0, 5.0), np.empty((0, 3)), tol_px=10.0, score_thr=0.1)
    assert hit is False and fp == 0


def test_recall_and_fp_per_frame_hand_case() -> None:
    # 4 frames: 3 with visible GT ball, 1 without (UNKNOWN/invisible -> excluded from recall).
    frames = [
        FrameResult(gt=(100.0, 100.0), dets=np.array([[105.0, 100.0, 0.9]])),  # d=5   hit@10 hit@20
        FrameResult(gt=(200.0, 200.0), dets=np.array([[215.0, 200.0, 0.8], [0.0, 0.0, 0.6]])),  # d=15 hit@20 only, +1 FP@10... see below
        FrameResult(gt=(300.0, 300.0), dets=np.empty((0, 3))),  # miss
        FrameResult(gt=None, dets=np.array([[50.0, 50.0, 0.9]])),  # no GT: 1 FP
    ]
    s10 = summarize(frames, tol_px=10.0, score_thr=0.5)
    s20 = summarize(frames, tol_px=20.0, score_thr=0.5)
    assert s10["n_gt_frames"] == 3 and s10["n_frames"] == 4
    assert s10["hits"] == 1 and math.isclose(s10["recall"], 1 / 3)
    assert s20["hits"] == 2 and math.isclose(s20["recall"], 2 / 3)
    # FP@10: frame1 has 2 unmatched (15px and far) + frame3 none + frame4 1 = 3 ; frame0 0
    assert s10["false_positives"] == 3 and math.isclose(s10["fp_per_frame"], 3 / 4)
    # FP@20: frame1 matched the 15px det, 1 unmatched (far); frame4 1 -> 2
    assert s20["false_positives"] == 2 and math.isclose(s20["fp_per_frame"], 2 / 4)


def test_recall_at_returns_nan_without_gt_frames() -> None:
    assert math.isnan(recall_at([FrameResult(gt=None, dets=np.empty((0, 3)))], 10.0, 0.1))


@pytest.mark.parametrize("chunk", [1, 2, 3, 4, 5])
def test_iter_json_array_numbers_split_across_chunks(chunk: int) -> None:
    import io

    data = b" 1.5, 2 , -3.25e-2, 1e5, 1E+3 , -0, 0.125 , 7 ]"
    out = list(iter_json_array(io.BytesIO(data), chunk_size=chunk))
    assert out == [1.5, 2, -3.25e-2, 1e5, 1e3, 0, 0.125, 7]
    assert [type(x) for x in out[:2]] == [float, int]


@pytest.mark.parametrize("chunk", [1, 2, 3])
def test_iter_json_array_number_directly_before_bracket_and_comma(chunk: int) -> None:
    import io

    assert list(iter_json_array(io.BytesIO(b"1.5,2]"), chunk_size=chunk)) == [1.5, 2]
    assert list(iter_json_array(io.BytesIO(b"[1.5,2]"[1:]), chunk_size=chunk)) == [1.5, 2]
    assert list(iter_json_array(io.BytesIO(b"12345]"), chunk_size=chunk)) == [12345]
