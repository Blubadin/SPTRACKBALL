"""Evaluation metrics and MOT/pitch helpers for SPTRACKBALL CV."""

from sptb_cv.eval.detection import DetectionMetrics, compute_iou_matrix, evaluate_detection
from sptb_cv.eval.mot_io import (
    VideoMetadata,
    load_mot_gt,
    read_video_metadata,
    xywh_to_xyxy,
    xyxy_to_xywh,
)
from sptb_cv.eval.pitch import (
    filter_boxes_by_pitch,
    filter_detections_by_pitch,
    filter_tracks_by_pitch,
    load_pitch_masks,
    point_in_polygon,
)
from sptb_cv.eval.tracking import TrackingMetrics, evaluate_tracking

__all__ = [
    "DetectionMetrics",
    "TrackingMetrics",
    "VideoMetadata",
    "compute_iou_matrix",
    "evaluate_detection",
    "evaluate_tracking",
    "filter_boxes_by_pitch",
    "filter_detections_by_pitch",
    "filter_tracks_by_pitch",
    "load_mot_gt",
    "load_pitch_masks",
    "point_in_polygon",
    "read_video_metadata",
    "xywh_to_xyxy",
    "xyxy_to_xywh",
]
