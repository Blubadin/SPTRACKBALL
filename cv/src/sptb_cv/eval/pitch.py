"""Pitch polygon mask filtering using player foot-point coordinates."""

from __future__ import annotations

import json
from collections.abc import Sequence
from pathlib import Path

import numpy as np


def point_in_polygon(
    points_xy: np.ndarray,
    polygon: Sequence[Sequence[float]],
    eps: float = 1e-9,
) -> np.ndarray:
    """Return boolean mask of shape `(N,)` indicating points inside or on the boundary of `polygon`."""
    pts = np.asarray(points_xy, dtype=np.float64)
    if pts.size == 0:
        return np.zeros((0,), dtype=bool)
    if pts.ndim != 2 or pts.shape[1] != 2:
        raise ValueError(f"points_xy must have shape (N, 2), got {pts.shape}")

    poly = np.asarray(polygon, dtype=np.float64)
    if poly.ndim != 2 or poly.shape[0] < 3 or poly.shape[1] != 2:
        raise ValueError(f"polygon must have shape (M>=3, 2), got {poly.shape}")

    x1 = poly[:, 0]
    y1 = poly[:, 1]
    x2 = np.roll(x1, -1)
    y2 = np.roll(y1, -1)

    dx = x2 - x1
    dy = y2 - y1
    seg_len = np.hypot(dx, dy)
    min_x = np.minimum(x1, x2) - eps
    max_x = np.maximum(x1, x2) + eps
    min_y = np.minimum(y1, y2) - eps
    max_y = np.maximum(y1, y2) + eps
    non_horiz = y1 != y2
    inv_dy = np.where(non_horiz, 1.0 / np.where(non_horiz, dy, 1.0), 0.0)

    n_pts = pts.shape[0]
    out = np.zeros((n_pts,), dtype=bool)

    # Bounding-box pre-filter skips points clearly outside the polygon envelope
    bbox_mask = (
        (pts[:, 0] >= float(x1.min()) - eps)
        & (pts[:, 0] <= float(x1.max()) + eps)
        & (pts[:, 1] >= float(y1.min()) - eps)
        & (pts[:, 1] <= float(y1.max()) + eps)
    )
    active_idx = np.flatnonzero(bbox_mask)
    if active_idx.size == 0:
        return out

    chunk_size = 8192
    for start in range(0, active_idx.size, chunk_size):
        idx = active_idx[start : start + chunk_size]
        px = pts[idx, 0:1]
        py = pts[idx, 1:2]

        cross = (px - x1[None, :]) * dy[None, :] - (py - y1[None, :]) * dx[None, :]
        collinear = np.where(
            seg_len[None, :] > 0.0,
            np.abs(cross) <= eps * seg_len[None, :],
            (np.abs(px - x1[None, :]) <= eps) & (np.abs(py - y1[None, :]) <= eps),
        )
        within_seg = (
            (px >= min_x[None, :])
            & (px <= max_x[None, :])
            & (py >= min_y[None, :])
            & (py <= max_y[None, :])
        )
        on_edge = np.any(collinear & within_seg, axis=1)

        cond = ((y1[None, :] > py) != (y2[None, :] > py)) & non_horiz[None, :]
        x_intersect = dx[None, :] * (py - y1[None, :]) * inv_dy[None, :] + x1[None, :]
        crossings = np.sum(cond & (px < x_intersect), axis=1)
        inside = (crossings & 1) == 1

        out[idx] = inside | on_edge

    return out


def filter_boxes_by_pitch(
    boxes_xyxy: np.ndarray,
    polygon: Sequence[Sequence[float]],
) -> np.ndarray:
    """Return boolean mask keeping boxes whose foot point `((x1 + x2) / 2, y2)` falls inside `polygon`."""
    boxes = np.asarray(boxes_xyxy, dtype=np.float64)
    if boxes.size == 0:
        return np.zeros((0,), dtype=bool)
    foot_points = np.column_stack(((boxes[:, 0] + boxes[:, 2]) * 0.5, boxes[:, 3]))
    return point_in_polygon(foot_points, polygon)


def filter_detections_by_pitch(
    det_by_frame: dict[int, tuple[np.ndarray, np.ndarray]],
    polygon: Sequence[Sequence[float]],
) -> dict[int, tuple[np.ndarray, np.ndarray]]:
    """Filter per-frame `(boxes_xyxy, scores)` detections to those inside the pitch polygon."""
    frames: list[int] = []
    counts: list[int] = []
    boxes_list: list[np.ndarray] = []
    for frame_idx, (boxes, _) in det_by_frame.items():
        if len(boxes) > 0:
            frames.append(frame_idx)
            counts.append(len(boxes))
            boxes_list.append(np.asarray(boxes, dtype=np.float64))
    if not boxes_list:
        return {}

    all_mask = filter_boxes_by_pitch(np.vstack(boxes_list), polygon)
    filtered: dict[int, tuple[np.ndarray, np.ndarray]] = {}
    offset = 0
    for frame_idx, n in zip(frames, counts):
        frame_mask = all_mask[offset : offset + n]
        offset += n
        if np.any(frame_mask):
            boxes, scores = det_by_frame[frame_idx]
            filtered[frame_idx] = (boxes[frame_mask], scores[frame_mask])
    return filtered


def filter_tracks_by_pitch(
    tracks_by_frame: dict[int, tuple[np.ndarray, ...]],
    polygon: Sequence[Sequence[float]],
) -> dict[int, tuple[np.ndarray, ...]]:
    """Filter per-frame `(ids, boxes_xyxy[, scores])` tracks to those inside the pitch polygon."""
    frames: list[int] = []
    counts: list[int] = []
    boxes_list: list[np.ndarray] = []
    for frame_idx, entry in tracks_by_frame.items():
        boxes = entry[1]
        if len(boxes) > 0:
            frames.append(frame_idx)
            counts.append(len(boxes))
            boxes_list.append(np.asarray(boxes, dtype=np.float64))
    if not boxes_list:
        return {}

    all_mask = filter_boxes_by_pitch(np.vstack(boxes_list), polygon)
    filtered: dict[int, tuple[np.ndarray, ...]] = {}
    offset = 0
    for frame_idx, n in zip(frames, counts):
        frame_mask = all_mask[offset : offset + n]
        offset += n
        if np.any(frame_mask):
            entry = tracks_by_frame[frame_idx]
            if len(entry) == 2:
                filtered[frame_idx] = (entry[0][frame_mask], entry[1][frame_mask])
            else:
                filtered[frame_idx] = (
                    entry[0][frame_mask],
                    entry[1][frame_mask],
                    entry[2][frame_mask],
                )
    return filtered


def load_pitch_masks(mask_path: Path) -> dict[str, list[list[float]]]:
    """Load clip-keyed pitch polygons from a JSON file."""
    path = Path(mask_path).resolve()
    data = json.loads(path.read_text(encoding="utf-8"))
    masks_raw = data.get("clips", data)
    out: dict[str, list[list[float]]] = {}
    for clip_id, entry in masks_raw.items():
        poly = entry["polygon"] if isinstance(entry, dict) else entry
        out[str(clip_id)] = [[float(x), float(y)] for x, y in poly]
    return out
