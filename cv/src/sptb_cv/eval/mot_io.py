"""MOTChallenge file loading, box format conversion, and dynamic video metadata."""

from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np


@dataclass(frozen=True)
class VideoMetadata:
    """Properties read dynamically from a video file."""

    path: Path
    width: int
    height: int
    fps: float
    frame_count: int


def xywh_to_xyxy(boxes: np.ndarray) -> np.ndarray:
    """Convert `(N, 4)` `[x, y, w, h]` boxes to `[x1, y1, x2, y2]`."""
    arr = np.asarray(boxes, dtype=np.float64)
    if arr.size == 0:
        return np.empty((0, 4), dtype=np.float64)
    out = arr.copy()
    out[:, 2] = arr[:, 0] + arr[:, 2]
    out[:, 3] = arr[:, 1] + arr[:, 3]
    return out


def xyxy_to_xywh(boxes: np.ndarray) -> np.ndarray:
    """Convert `(N, 4)` `[x1, y1, x2, y2]` boxes to `[x, y, w, h]`."""
    arr = np.asarray(boxes, dtype=np.float64)
    if arr.size == 0:
        return np.empty((0, 4), dtype=np.float64)
    out = arr.copy()
    out[:, 2] = arr[:, 2] - arr[:, 0]
    out[:, 3] = arr[:, 3] - arr[:, 1]
    return out


def load_mot_gt(gt_path: Path) -> dict[int, tuple[np.ndarray, np.ndarray]]:
    """Load a 0-based MOT `.txt` ground-truth file into `{frame_idx: (ids, boxes_xyxy)}`."""
    path = Path(gt_path)
    if not path.is_file():
        raise FileNotFoundError(f"MOT GT file not found: {path}")

    per_frame_ids: dict[int, list[int]] = {}
    per_frame_boxes: dict[int, list[list[float]]] = {}
    with path.open("r", encoding="utf-8") as fh:
        for line_num, raw in enumerate(fh, start=1):
            stripped = raw.strip()
            if not stripped:
                continue
            parts = stripped.split(",")
            if len(parts) < 6:
                raise ValueError(f"Invalid MOT row at {path}:{line_num}: {stripped!r}")
            frame_idx = int(float(parts[0]))
            track_id = int(float(parts[1]))
            x, y, w, h = (float(parts[2]), float(parts[3]), float(parts[4]), float(parts[5]))
            per_frame_ids.setdefault(frame_idx, []).append(track_id)
            per_frame_boxes.setdefault(frame_idx, []).append([x, y, x + w, y + h])

    out: dict[int, tuple[np.ndarray, np.ndarray]] = {}
    for frame_idx in sorted(per_frame_ids):
        out[frame_idx] = (
            np.asarray(per_frame_ids[frame_idx], dtype=np.int64),
            np.asarray(per_frame_boxes[frame_idx], dtype=np.float64),
        )
    return out


def read_video_metadata(video_path: Path) -> VideoMetadata:
    """Read resolution, FPS, and frame count directly from a video file via OpenCV."""
    path = Path(video_path).resolve()
    if not path.is_file():
        raise FileNotFoundError(f"Video file not found: {path}")

    cap = cv2.VideoCapture(str(path))
    if not cap.isOpened():
        raise RuntimeError(f"Failed to open video file: {path}")
    try:
        width = int(round(cap.get(cv2.CAP_PROP_FRAME_WIDTH)))
        height = int(round(cap.get(cv2.CAP_PROP_FRAME_HEIGHT)))
        fps = float(cap.get(cv2.CAP_PROP_FPS))
        frame_count = int(round(cap.get(cv2.CAP_PROP_FRAME_COUNT)))
    finally:
        cap.release()

    if width <= 0 or height <= 0 or frame_count <= 0:
        raise RuntimeError(
            f"Invalid video metadata for {path}: width={width}, height={height}, frame_count={frame_count}"
        )
    if fps <= 0.0:
        fps = 25.0
    return VideoMetadata(
        path=path,
        width=width,
        height=height,
        fps=fps,
        frame_count=frame_count,
    )
