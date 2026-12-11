"""Tile sampling and tile <-> full-frame helpers for the single-class ball detector (T17a).

Pure NumPy/OpenCV (no torch), so the maths is testable in the runtime venv.

Frames are 4096x1080 panorama pixels; the ball is ~14 px across. The detector sees ``tile`` x ``tile`` windows at (about)
native scale. Conventions are those of ``sptb_cv.ball.review``: tile coordinates are tile pixels with the origin at the
top-left corner of the window, ``full = window_origin + tile_xy / scale``.

A label is a ball *centre* only (no size), so the training box is a fixed ``BALL_BOX_PX`` square around the centre; the
detector is only judged on the centre it reports.
"""

from __future__ import annotations

import cv2
import numpy as np

TILE = 384  # RF-DETR-N native resolution: one tile = one network input, no resizing
BALL_BOX_PX = 14.0  # assumed ball diameter in panorama pixels (a label has no size)


def _uniform(rng: np.random.Generator, lo: int, hi: int) -> int:
    return int(rng.integers(lo, hi + 1)) if hi >= lo else int(lo)


def window_with_point(
    rng: np.random.Generator, px: float, py: float, ctx_w: int, ctx_h: int, tile: int = TILE, margin: int = 24
) -> tuple[int, int]:
    """Random tile window origin inside the context image that contains ``(px, py)`` (at least ``margin`` from the edges if possible)."""
    out = []
    for p, size in ((px, ctx_w), (py, ctx_h)):
        hi_max = max(0, size - tile)
        lo = max(0, int(np.ceil(p + margin - tile)))
        hi = min(hi_max, int(np.floor(p - margin)))
        if hi < lo:  # point too close to the context edge for the margin: only require it to be inside
            lo, hi = max(0, int(np.ceil(p - tile + 1))), min(hi_max, int(np.floor(p)))
        if hi < lo:
            lo = hi = min(max(0, int(round(p - tile / 2))), hi_max)
        out.append(_uniform(rng, lo, hi))
    return out[0], out[1]


def window_without_point(
    rng: np.random.Generator, px: float, py: float, ctx_w: int, ctx_h: int, tile: int = TILE, clearance: int = 24
) -> tuple[int, int] | None:
    """Random tile window origin whose area (grown by ``clearance``) does not contain ``(px, py)``; ``None`` if impossible."""
    mx, my = max(0, ctx_w - tile), max(0, ctx_h - tile)
    x_left = (0, min(mx, int(np.ceil(px - clearance - tile)) - 1))
    x_right = (max(0, int(np.floor(px + clearance)) + 1), mx)
    y_top = (0, min(my, int(np.ceil(py - clearance - tile)) - 1))
    y_bot = (max(0, int(np.floor(py + clearance)) + 1), my)
    options = []
    for xr in (x_left, x_right):  # x-separated: any y
        if xr[1] >= xr[0]:
            options.append((xr, (0, my)))
    for yr in (y_top, y_bot):  # y-separated: any x
        if yr[1] >= yr[0]:
            options.append(((0, mx), yr))
    if not options:
        return None
    areas = np.array([(xr[1] - xr[0] + 1) * (yr[1] - yr[0] + 1) for xr, yr in options], dtype=np.float64)
    xr, yr = options[int(rng.choice(len(options), p=areas / areas.sum()))]
    return _uniform(rng, *xr), _uniform(rng, *yr)


def window_covering_box(
    rng: np.random.Generator, x0: float, y0: float, x1: float, y1: float, ctx_w: int, ctx_h: int, tile: int = TILE
) -> tuple[int, int]:
    """Random tile window origin that fully contains the region ``[x0, x1] x [y0, y1]`` (context coordinates)."""
    if x1 - x0 > tile or y1 - y0 > tile:
        raise ValueError("region larger than the tile")
    out = []
    for lo_p, hi_p, size in ((x0, x1, ctx_w), (y0, y1, ctx_h)):
        hi_max = max(0, size - tile)
        lo = max(0, int(np.ceil(hi_p - tile)))
        hi = min(hi_max, int(np.floor(lo_p)))
        if hi < lo:
            lo = hi = min(max(0, int(round((lo_p + hi_p) / 2 - tile / 2))), hi_max)
        out.append(_uniform(rng, lo, hi))
    return out[0], out[1]


def extract_tile(ctx: np.ndarray, wx: int, wy: int, ws: int, tile: int = TILE) -> tuple[np.ndarray, float]:
    """Crop a ``ws`` x ``ws`` window at ``(wx, wy)`` and resize it to ``tile`` x ``tile``; returns ``(tile_img, scale)``."""
    crop = ctx[wy : wy + ws, wx : wx + ws]
    if crop.shape[0] != ws or crop.shape[1] != ws:
        raise ValueError("window leaves the context image")
    if ws == tile:
        return crop.copy(), 1.0
    interp = cv2.INTER_AREA if ws > tile else cv2.INTER_LINEAR
    return cv2.resize(crop, (tile, tile), interpolation=interp), tile / float(ws)


def ball_box_norm(cx: float, cy: float, tile: int = TILE, box: float = BALL_BOX_PX) -> tuple[float, float, float, float]:
    """Fixed-size ball box around a tile-pixel centre, clipped to the tile, as normalised ``(cx, cy, w, h)``."""
    x0, x1 = max(0.0, cx - box / 2), min(float(tile), cx + box / 2)
    y0, y1 = max(0.0, cy - box / 2), min(float(tile), cy + box / 2)
    return ((x0 + x1) / 2 / tile, (y0 + y1) / 2 / tile, (x1 - x0) / tile, (y1 - y0) / tile)


def hflip(img: np.ndarray, cx: float) -> tuple[np.ndarray, float]:
    """Mirror left-right; the ball x becomes ``width - cx``."""
    return np.ascontiguousarray(img[:, ::-1]), img.shape[1] - cx


def jitter_colour(rng: np.random.Generator, img: np.ndarray) -> np.ndarray:
    """Brightness / contrast / gamma / per-channel gain jitter (uint8 in, uint8 out)."""
    x = img.astype(np.float32) / 255.0
    gamma = float(rng.uniform(0.8, 1.25))
    gain = float(rng.uniform(0.8, 1.2))
    contrast = float(rng.uniform(0.85, 1.15))
    chan = rng.uniform(0.95, 1.05, size=3).astype(np.float32)
    x = np.clip(x, 0, 1) ** gamma
    x = (x - 0.5) * contrast + 0.5
    x = x * gain * chan
    return (np.clip(x, 0, 1) * 255.0 + 0.5).astype(np.uint8)


def grid_tiles(
    frame_w: int, frame_h: int, tile: int = TILE, overlap: int = 64, y_min: int = 0, y_max: int | None = None
) -> list[tuple[int, int]]:
    """Window origins covering the frame (rows restricted to ``[y_min, y_max)``) with ``overlap`` px between neighbours."""
    y_max = frame_h if y_max is None else y_max
    step = tile - overlap

    def axis(start: int, stop: int, size: int) -> list[int]:
        pos: list[int] = []
        p = max(0, start)
        while True:
            q = min(p, size - tile)
            if q not in pos:
                pos.append(q)
            if q + tile >= stop:
                break
            p += step
        return pos

    return [(x, y) for y in axis(y_min, y_max, frame_h) for x in axis(0, frame_w, frame_w)]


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
