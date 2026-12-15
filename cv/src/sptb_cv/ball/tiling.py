"""Runtime tile grid and tile <-> full-frame coordinate helpers for the single-class ball detector (T17a).

Pure NumPy (no torch or ``sptb_cv.train`` imports), safe for runtime packaging without training modules.
"""

from __future__ import annotations

import numpy as np

TILE = 384  # RF-DETR-N native resolution: one tile = one network input, no resizing


def grid_tiles(
    frame_w: int, frame_h: int, tile: int = TILE, overlap: int = 64, y_min: int = 0, y_max: int | None = None
) -> list[tuple[int, int]]:
    """Window origins covering the frame (rows restricted to ``[y_min, y_max)``) with ``overlap`` px between neighbours."""
    if tile <= 0:
        raise ValueError(f"tile must be > 0, got {tile}")
    if overlap < 0 or overlap >= tile:
        raise ValueError(f"overlap must satisfy 0 <= overlap < tile, got overlap={overlap}, tile={tile}")
    if frame_w <= 0 or frame_h <= 0:
        raise ValueError(f"frame dimensions must be > 0, got ({frame_w}, {frame_h})")

    y0 = max(0, int(y_min))
    y1 = frame_h if y_max is None else min(frame_h, int(y_max))
    if y1 <= y0:
        return []
    step = tile - overlap

    def axis(start: int, stop: int, size: int) -> list[int]:
        if stop <= start:
            return []
        max_origin = max(0, size - tile)
        pos: list[int] = []
        p = max(0, start)
        while True:
            q = min(p, max_origin)
            if not pos or pos[-1] != q:
                pos.append(q)
            if q + tile >= stop:
                break
            p += step
        return pos

    return [(x, y) for y in axis(y0, y1, frame_h) for x in axis(0, frame_w, frame_w)]


def tile_dets_to_full(dets: np.ndarray, x0: float, y0: float, scale: float = 1.0) -> np.ndarray:
    """``(N, 3)`` ``(cx, cy, score)`` in tile pixels -> full-frame pixels (origin ``(x0, y0)``, tile shown at ``scale``)."""
    d = np.asarray(dets, dtype=np.float64).reshape(-1, 3).copy()
    d[:, 0] = x0 + d[:, 0] / scale
    d[:, 1] = y0 + d[:, 1] / scale
    return d


def merge_detections(dets: np.ndarray, radius_px: float) -> np.ndarray:
    """Greedy centre-distance NMS over full-frame ``(cx, cy, score)`` rows (the same ball seen by overlapping tiles)."""
    d = np.asarray(dets, dtype=np.float64).reshape(-1, 3)
    if len(d) == 0:
        return d
    d = d[np.argsort(-d[:, 2], kind="stable")]
    keep: list[int] = []
    for i in range(len(d)):
        if all(np.hypot(d[i, 0] - d[j, 0], d[i, 1] - d[j, 1]) > radius_px for j in keep):
            keep.append(i)
    return d[keep]
