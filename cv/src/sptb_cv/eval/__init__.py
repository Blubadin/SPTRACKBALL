"""Evaluation metrics and MOT/pitch helpers for SPTRACKBALL CV.

Names are imported lazily: `sptb_cv.eval.tracking` pulls in trackeval, which prints to stdout on import, and the
`sptb_cv run` command must keep stdout for JSON Lines only (cv-io-v1 §4).
"""

from __future__ import annotations

import importlib
from typing import Any

_EXPORTS = {
    "DetectionMetrics": "sptb_cv.eval.detection",
    "compute_iou_matrix": "sptb_cv.eval.detection",
    "evaluate_detection": "sptb_cv.eval.detection",
    "VideoMetadata": "sptb_cv.eval.mot_io",
    "load_mot_gt": "sptb_cv.eval.mot_io",
    "read_video_metadata": "sptb_cv.eval.mot_io",
    "xywh_to_xyxy": "sptb_cv.eval.mot_io",
    "xyxy_to_xywh": "sptb_cv.eval.mot_io",
    "filter_boxes_by_pitch": "sptb_cv.eval.pitch",
    "filter_detections_by_pitch": "sptb_cv.eval.pitch",
    "filter_tracks_by_pitch": "sptb_cv.eval.pitch",
    "load_pitch_masks": "sptb_cv.eval.pitch",
    "point_in_polygon": "sptb_cv.eval.pitch",
    "TrackingMetrics": "sptb_cv.eval.tracking",
    "evaluate_tracking": "sptb_cv.eval.tracking",
}

__all__ = sorted(_EXPORTS)


def __getattr__(name: str) -> Any:
    module = _EXPORTS.get(name)
    if module is None:
        raise AttributeError(f"module 'sptb_cv.eval' has no attribute {name!r}")
    return getattr(importlib.import_module(module), name)
