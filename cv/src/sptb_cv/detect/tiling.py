"""Panoramic tiling and non-maximum suppression helpers."""

from __future__ import annotations

from dataclasses import dataclass

import numpy as np

from sptb_cv.eval.detection import compute_iou_matrix


@dataclass(frozen=True)
class TileBox:
    """Pixel crop region `(x0, y0, x1, y1)` within a video frame."""

    x0: int
    y0: int
    x1: int
    y1: int

    @property
    def width(self) -> int:
        return self.x1 - self.x0

    @property
    def height(self) -> int:
        return self.y1 - self.y0


def _compute_1d_windows(span: int, count: int, overlap: float) -> list[tuple[int, int]]:
    if count == 1:
        return [(0, span)]
    denom = count - (count - 1) * overlap
    tile_size = min(span, max(1, int(np.ceil(span / denom))))
    starts = np.linspace(0, span - tile_size, count).round().astype(int).tolist()
    windows = [(int(s), int(min(span, s + tile_size))) for s in starts]
    # Ensure exact coverage of the trailing edge
    if windows[-1][1] < span:
        x0 = max(0, span - tile_size)
        windows[-1] = (x0, span)
    return windows


def compute_pitch_tiles(
    frame_width: int,
    frame_height: int,
    rows: int = 1,
    cols: int = 8,
    y_min_frac: float = 0.06,
    y_max_frac: float = 0.78,
    overlap: float = 0.18,
) -> list[TileBox]:
    """Generate overlapping tiles covering the panoramic pitch band `[y_min_frac, y_max_frac]`."""
    if frame_width <= 0 or frame_height <= 0:
        raise ValueError(f"Invalid frame dimensions: {frame_width}x{frame_height}")
    if rows < 1 or cols < 1:
        raise ValueError(f"rows and cols must be >= 1, got rows={rows}, cols={cols}")
    if not (0.0 <= overlap < 0.5):
        raise ValueError(f"overlap must be in [0, 0.5), got {overlap}")
    if not (0.0 <= y_min_frac < y_max_frac <= 1.0):
        raise ValueError(f"Invalid y fractions: {y_min_frac}, {y_max_frac}")

    y_min = max(0, int(np.floor(y_min_frac * frame_height)))
    y_max = min(frame_height, int(np.ceil(y_max_frac * frame_height)))
    strip_h = max(1, y_max - y_min)

    x_windows = _compute_1d_windows(frame_width, cols, overlap=overlap)
    y_windows = _compute_1d_windows(strip_h, rows, overlap=overlap)

    tiles: list[TileBox] = []
    for wy0, wy1 in y_windows:
        for wx0, wx1 in x_windows:
            tiles.append(TileBox(x0=wx0, y0=y_min + wy0, x1=wx1, y1=y_min + wy1))
    return tiles


def nms_xyxy(
    boxes: np.ndarray,
    scores: np.ndarray,
    iou_threshold: float = 0.5,
) -> tuple[np.ndarray, np.ndarray]:
    """Run deterministic greedy NMS on `(N, 4)` `xyxy` boxes sorted by descending score.

    Same result as the T03 row-by-row loop (same order, same IoU formula); the IoU matrix is computed once so the
    loop only reads rows (T13 speed-up).
    """
    arr_boxes = np.asarray(boxes, dtype=np.float64)
    arr_scores = np.asarray(scores, dtype=np.float64)
    if arr_boxes.size == 0 or arr_scores.size == 0:
        return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64)

    order = np.argsort(-arr_scores, kind="mergesort")
    if order.size > 4000:  # keep memory bounded: fall back to the row-by-row loop
        keep: list[int] = []
        while order.size > 0:
            best = int(order[0])
            keep.append(best)
            if order.size == 1:
                break
            ious = compute_iou_matrix(arr_boxes[best : best + 1], arr_boxes[order[1:]])[0]
            order = order[1:][ious < iou_threshold]
        idx = np.asarray(keep, dtype=np.int64)
        return arr_boxes[idx], arr_scores[idx]

    sorted_boxes = arr_boxes[order]
    suppress = compute_iou_matrix(sorted_boxes, sorted_boxes) >= iou_threshold
    n = order.size
    removed = np.zeros(n, dtype=bool)
    kept_pos: list[int] = []
    for i in range(n):
        if removed[i]:
            continue
        kept_pos.append(i)
        removed[i + 1 :] |= suppress[i, i + 1 :]
    idx = order[np.asarray(kept_pos, dtype=np.int64)]
    return arr_boxes[idx], arr_scores[idx]
