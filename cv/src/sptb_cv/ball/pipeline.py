"""One ball step per detector frame: tile selection -> tiled detection -> blob assist -> tracker (T17b).

Shared by the CV runner (``cvio/runner.py``) and the T17b benchmark so both run exactly the same code path.
"""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass

import numpy as np

from sptb_cv.ball.blob_filter import confirm_low_score_detection
from sptb_cv.ball.roi import select_tiles
from sptb_cv.ball.tracker import BallFrame, BallTracker


@dataclass(frozen=True)
class BallStepParams:
    op_threshold: float = 0.55
    low_conf_threshold: float = 0.35
    roi_lost_frames: int = 3
    blob_assist: bool = True


@dataclass(frozen=True)
class BallStepInfo:
    n_tiles: int
    roi_mode: bool  # True when the Kalman ROI (<= 4 tiles around the prediction) was used, False for a pitch-strip scan
    n_dets: int  # detections handed to the tracker (after blob assist)


def ball_step(
    tracker: BallTracker,
    detector,
    frame_img: np.ndarray,
    frame: int,
    params: BallStepParams,
    pitch_polygon: Sequence[Sequence[float]] | np.ndarray | None = None,
) -> tuple[list[BallFrame], BallStepInfo]:
    """Detect the ball on ``frame`` and advance ``tracker``; returns the rows the tracker closed and what was done."""
    h, w = frame_img.shape[:2]
    pred_xy = tracker.predicted_position(frame)
    lost = tracker.lost_frames_at(frame)  # FRAMES since the last confirmed ball (== detector steps when stride is 1)
    tiles = select_tiles(
        w,
        h,
        pitch_polygon=pitch_polygon,
        pred_xy=pred_xy,
        lost_frames=lost,
        roi_lost_frames=params.roi_lost_frames,
    )
    dets = detector.detect_frame(frame_img, score_threshold=params.low_conf_threshold, tiles=tiles)
    if len(dets) and params.blob_assist:
        keep = np.ones(len(dets), dtype=bool)
        for i, (cx, cy, sc) in enumerate(dets):
            if sc < params.op_threshold:
                keep[i] = confirm_low_score_detection(
                    frame_img,
                    float(cx),
                    float(cy),
                    float(sc),
                    pitch_polygon=pitch_polygon,
                    min_score=params.low_conf_threshold,
                )
        dets = dets[keep]
    rows = tracker.step(frame, dets)
    info = BallStepInfo(n_tiles=len(tiles), roi_mode=pred_xy is not None and lost <= params.roi_lost_frames, n_dets=len(dets))
    return rows, info
