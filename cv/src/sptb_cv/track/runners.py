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
    enable_cmc: bool = False  # BoT-SORT camera-motion compensation (needs the frame image in `update`)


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
            enable_cmc=config.enable_cmc,
            instant_first_frame_activation=config.instant_first_frame_activation,
        )
    raise ValueError(
        f"Unsupported tracker_type {config.tracker_type!r}; expected 'bytetrack' or 'botsort'."
    )


class OnlineTracker:
    """Frame-by-frame tracker used by `sptb_cv run` and by the T03 batch runner (same code path).

    Input ordering and filtering are deterministic (score >= low_conf_threshold, sorted by descending score then
    coordinates, capped at max_dets_per_frame). Output: tracks matched in this frame with a confirmed ID
    (1-based, tracker id + 1), their detection boxes and detection scores. The object holds the full tracker
    state (tracklets, Kalman filters, lost counters, next ID) and is picklable for checkpoints.

    `timestamp_mode=True` passes `timestamp` (seconds) to the tracker so the Kalman step and the lost-track budget
    follow real time; used when only every k-th frame is detected (detect_stride > 1).
    """

    def __init__(self, config: TrackerConfig, timestamp_mode: bool = False) -> None:
        self.config = config
        self.timestamp_mode = timestamp_mode
        self.tracker = build_tracker(config)

    def update(
        self,
        boxes_xyxy: np.ndarray,
        scores: np.ndarray,
        timestamp: float | None = None,
        frame: np.ndarray | None = None,
    ) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
        config = self.config
        if self.timestamp_mode and timestamp is None:
            raise ValueError("timestamp is required in timestamp mode")
        raw_boxes = np.asarray(boxes_xyxy, dtype=np.float64).reshape(-1, 4)
        raw_scores = np.asarray(scores, dtype=np.float64).reshape(-1)
        if len(raw_boxes) == 0:
            det = sv.Detections.empty()
        else:
            keep = raw_scores >= config.low_conf_threshold
            if not np.any(keep):
                det = sv.Detections.empty()
            else:
                kept_boxes = raw_boxes[keep]
                kept_scores = raw_scores[keep]
                # Deterministic input ordering: descending score then coordinates
                order = np.lexsort(
                    (kept_boxes[:, 3], kept_boxes[:, 2], kept_boxes[:, 1], kept_boxes[:, 0], -kept_scores)
                )
                if config.max_dets_per_frame > 0 and len(order) > config.max_dets_per_frame:
                    order = order[: config.max_dets_per_frame]
                det = sv.Detections(
                    xyxy=kept_boxes[order].astype(np.float32),
                    confidence=kept_scores[order].astype(np.float32),
                )

        if config.enable_cmc:
            if frame is None:
                raise ValueError("enable_cmc needs the frame image")
            tracked = self.tracker.update(det, frame=frame, timestamp=timestamp if self.timestamp_mode else None)
        else:
            tracked = self.tracker.update(det, timestamp=timestamp if self.timestamp_mode else None)
        empty = (
            np.empty((0,), dtype=np.int64),
            np.empty((0, 4), dtype=np.float64),
            np.empty((0,), dtype=np.float64),
        )
        if tracked.tracker_id is None or len(tracked) == 0:
            return empty
        tids = np.asarray(tracked.tracker_id, dtype=np.int64)
        valid = tids >= 0
        if not np.any(valid):
            return empty
        out_ids = tids[valid] + 1  # 1-based positive MOT track IDs
        out_boxes = np.asarray(tracked.xyxy[valid], dtype=np.float64)
        out_scores = (
            np.asarray(tracked.confidence[valid], dtype=np.float64)
            if tracked.confidence is not None
            else np.ones((len(out_ids),), dtype=np.float64)
        )
        return out_ids, out_boxes, out_scores


def track_from_detections(
    detections_by_frame: dict[int, tuple[np.ndarray, np.ndarray]],
    num_frames: int,
    config: TrackerConfig,
) -> dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]]:
    """Run deterministic tracking across frames `0..num_frames-1` from cached detections."""
    if num_frames <= 0:
        raise ValueError(f"num_frames must be positive, got {num_frames}")

    tracker = OnlineTracker(config)
    tracks_by_frame: dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]] = {}
    empty_boxes = np.empty((0, 4), dtype=np.float64)
    empty_scores = np.empty((0,), dtype=np.float64)
    for frame_idx in range(num_frames):
        boxes, scores = detections_by_frame.get(frame_idx, (empty_boxes, empty_scores))
        ids, out_boxes, out_scores = tracker.update(boxes, scores)
        if len(ids):
            tracks_by_frame[frame_idx] = (ids, out_boxes, out_scores)
    return tracks_by_frame
