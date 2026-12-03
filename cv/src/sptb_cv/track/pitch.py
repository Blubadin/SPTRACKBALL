"""Tracking on pitch coordinates (T30): a panning / zooming camera moves every pixel, so players are associated by where
their feet are on the pitch (metres), not where they are in the picture.

`PitchOnlineTracker` wraps `OnlineTracker`: each detection becomes a small square box (`box_m`) centred on the
projected foot point (bottom-centre of the detection box) and the existing ByteTrack / BoT-SORT code associates those
boxes (IoU of equal squares = distance in metres). The tracker output is mapped back to the original image boxes.
Frames without a homography (UNKNOWN camera) update the tracker with no detections: tracks age and die as usual, and
no row is produced for that frame (no pitch position, so nothing to track).
"""

from __future__ import annotations

import numpy as np
from scipy.optimize import linear_sum_assignment

from sptb_cv.camera.homography import apply_h
from sptb_cv.track.runners import OnlineTracker, TrackerConfig


def pitch_boxes(boxes_xyxy: np.ndarray, h_img2pitch: np.ndarray, box_m: float) -> tuple[np.ndarray, np.ndarray]:
    """(square boxes in pitch metres (n, 4), foot points in pitch metres (n, 2)); NaN rows for unprojectable feet."""
    b = np.asarray(boxes_xyxy, dtype=np.float64).reshape(-1, 4)
    feet = np.column_stack(((b[:, 0] + b[:, 2]) * 0.5, b[:, 3]))
    p = apply_h(h_img2pitch, feet, front_only=True)
    half = box_m / 2.0
    sq = np.column_stack((p[:, 0] - half, p[:, 1] - half, p[:, 0] + half, p[:, 1] + half))
    return sq, p


def match_back(out_boxes: np.ndarray, in_boxes: np.ndarray) -> np.ndarray:
    """For every tracker output box the index of the input box it came from (the tracker returns the input boxes
    unchanged up to float32 rounding): an optimal one-to-one assignment, so two tracks can never claim the same box."""
    d = np.abs(out_boxes[:, None, :] - in_boxes[None, :, :]).sum(axis=2)
    rows, cols = linear_sum_assignment(d)
    src = np.empty(len(out_boxes), dtype=np.int64)
    src[rows] = cols
    return src


class PitchOnlineTracker:
    """Same `update` contract as `OnlineTracker` plus the homography of the frame."""

    def __init__(self, config: TrackerConfig, timestamp_mode: bool = False, box_m: float = 2.0) -> None:
        self.inner = OnlineTracker(config, timestamp_mode=timestamp_mode)
        self.box_m = box_m

    @property
    def timestamp_mode(self) -> bool:
        return self.inner.timestamp_mode

    def update(self, boxes_xyxy: np.ndarray, scores: np.ndarray, timestamp: float | None = None,
               h_img2pitch: np.ndarray | None = None) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
        boxes = np.asarray(boxes_xyxy, dtype=np.float64).reshape(-1, 4)
        sc = np.asarray(scores, dtype=np.float64).reshape(-1)
        if h_img2pitch is None or len(boxes) == 0:
            self.inner.update(np.empty((0, 4)), np.empty((0,)), timestamp=timestamp)
            return (np.empty((0,), np.int64), np.empty((0, 4)), np.empty((0,)))
        sq, p = pitch_boxes(boxes, h_img2pitch, self.box_m)
        ok = np.isfinite(sq).all(axis=1)
        idx = np.flatnonzero(ok)
        ids, out_sq, conf = self.inner.update(sq[idx], sc[idx], timestamp=timestamp)
        if len(ids) == 0:
            return ids, np.empty((0, 4)), conf
        src = idx[match_back(out_sq, sq[idx])]
        return ids, boxes[src], conf
