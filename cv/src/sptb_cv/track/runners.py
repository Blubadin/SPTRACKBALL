"""Deterministic ByteTrack and BoT-SORT runners over per-frame detections."""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any, Literal

import numpy as np
import supervision as sv
from trackers import BoTSORTTracker, ByteTrackTracker


@dataclass(frozen=True)
class TrackerConfig:
    """Configuration for ByteTrack or BoT-SORT over cached detections."""

    tracker_type: Literal["bytetrack", "botsort"]
    fps: float = 25.0
    low_conf_threshold: float = 0.15
    max_dets_per_frame: int = 100
    operating_score_threshold: float = 0.35
    lost_track_buffer: int = 30
    track_activation_threshold: float = 0.35
    high_conf_det_threshold: float = 0.35
    minimum_consecutive_frames: int = 2
    minimum_iou_threshold: float = 0.1
    minimum_iou_threshold_first_assoc: float = 0.2
    minimum_iou_threshold_second_assoc: float = 0.5
    minimum_iou_threshold_unconfirmed_assoc: float = 0.3
    instant_first_frame_activation: bool = True


def build_tracker(config: TrackerConfig) -> Any:
    """Instantiate a configured `trackers==2.7.0` tracker."""
    if config.tracker_type == "bytetrack":
        return ByteTrackTracker(
            lost_track_buffer=config.lost_track_buffer,
            frame_rate=config.fps,
            track_activation_threshold=config.track_activation_threshold,
            minimum_consecutive_frames=config.minimum_consecutive_frames,
            minimum_iou_threshold=config.minimum_iou_threshold,
            high_conf_det_threshold=config.high_conf_det_threshold,
        )
    if config.tracker_type == "botsort":
        return BoTSORTTracker(
            lost_track_buffer=config.lost_track_buffer,
            frame_rate=config.fps,
            track_activation_threshold=config.track_activation_threshold,
            minimum_consecutive_frames=config.minimum_consecutive_frames,
            minimum_iou_threshold_first_assoc=config.minimum_iou_threshold_first_assoc,
            minimum_iou_threshold_second_assoc=config.minimum_iou_threshold_second_assoc,
            minimum_iou_threshold_unconfirmed_assoc=config.minimum_iou_threshold_unconfirmed_assoc,
            high_conf_det_threshold=config.high_conf_det_threshold,
            enable_cmc=False,
            instant_first_frame_activation=config.instant_first_frame_activation,
        )
    raise ValueError(
        f"Unsupported tracker_type {config.tracker_type!r}; expected 'bytetrack' or 'botsort'."
    )


def track_from_detections(
    detections_by_frame: dict[int, tuple[np.ndarray, np.ndarray]],
    num_frames: int,
    config: TrackerConfig,
) -> dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]]:
    """Run deterministic tracking across frames `0..num_frames-1` from cached detections."""
    if num_frames <= 0:
        raise ValueError(f"num_frames must be positive, got {num_frames}")

    tracker = build_tracker(config)
    tracks_by_frame: dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]] = {}

    for frame_idx in range(num_frames):
        entry = detections_by_frame.get(frame_idx)
        if entry is None or len(entry[0]) == 0:
            det = sv.Detections.empty()
        else:
            raw_boxes = np.asarray(entry[0], dtype=np.float64)
            raw_scores = np.asarray(entry[1], dtype=np.float64)
            keep = raw_scores >= config.low_conf_threshold
            if not np.any(keep):
                det = sv.Detections.empty()
            else:
                boxes = raw_boxes[keep]
                scores = raw_scores[keep]
                # Deterministic input ordering: descending score then coordinates
                order = np.lexsort(
                    (boxes[:, 3], boxes[:, 2], boxes[:, 1], boxes[:, 0], -scores)
                )
                if config.max_dets_per_frame > 0 and len(order) > config.max_dets_per_frame:
                    order = order[: config.max_dets_per_frame]
                det = sv.Detections(
                    xyxy=boxes[order].astype(np.float32),
                    confidence=scores[order].astype(np.float32),
                )

        tracked = tracker.update(det)
        if tracked.tracker_id is None or len(tracked) == 0:
            continue
        tids = np.asarray(tracked.tracker_id, dtype=np.int64)
        valid = tids >= 0
        if not np.any(valid):
            continue

        out_ids = tids[valid] + 1  # 1-based positive MOT track IDs
        out_boxes = np.asarray(tracked.xyxy[valid], dtype=np.float64)
        out_scores = (
            np.asarray(tracked.confidence[valid], dtype=np.float64)
            if tracked.confidence is not None
            else np.ones((len(out_ids),), dtype=np.float64)
        )
        tracks_by_frame[frame_idx] = (out_ids, out_boxes, out_scores)

    return tracks_by_frame
