"""Pitch-polygon / pitch-band acquisition tiles and 1-4 tile Kalman ROI for ball detection (T17b)."""

from __future__ import annotations

from collections.abc import Sequence

import cv2
import numpy as np

from sptb_cv.ball.tiling import TILE, grid_tiles
from sptb_cv.eval.pitch import point_in_polygon

DEFAULT_Y_MIN_FRAC = 0.06
DEFAULT_Y_MAX_FRAC = 0.78


def tile_intersects_polygon(
    x0: int,
    y0: int,
    tile: int,
    polygon: Sequence[Sequence[float]] | np.ndarray,
) -> bool:
    """True when the axis-aligned tile [x0, x0+tile] x [y0, y0+tile] intersects ``polygon``."""
    poly = np.asarray(polygon, dtype=np.float64).reshape(-1, 2)
    if len(poly) < 3:
        return False

    x1 = float(x0 + tile)
    y1 = float(y0 + tile)
    fx0 = float(x0)
    fy0 = float(y0)

    # 1. Any polygon vertex inside tile
    if np.any((poly[:, 0] >= fx0) & (poly[:, 0] <= x1) & (poly[:, 1] >= fy0) & (poly[:, 1] <= y1)):
        return True

    # 2. Any tile corner inside polygon
    corners = np.array([[fx0, fy0], [x1, fy0], [x1, y1], [fx0, y1]], dtype=np.float64)
    if np.any(point_in_polygon(corners, poly)):
        return True

    # 3. Any polygon edge intersects the tile rectangle
    rect = (int(x0), int(y0), int(tile), int(tile))
    n = len(poly)
    for i in range(n):
        p1 = (int(round(poly[i, 0])), int(round(poly[i, 1])))
        p2 = (int(round(poly[(i + 1) % n, 0])), int(round(poly[(i + 1) % n, 1])))
        clipped, _, _ = cv2.clipLine(rect, p1, p2)
        if clipped:
            return True

    return False


def acquisition_tiles(
    frame_w: int,
    frame_h: int,
    pitch_polygon: Sequence[Sequence[float]] | np.ndarray | None = None,
    tile: int = TILE,
    overlap: int = 64,
    y_min_frac: float = DEFAULT_Y_MIN_FRAC,
    y_max_frac: float = DEFAULT_Y_MAX_FRAC,
) -> list[tuple[int, int]]:
    """Tiles for full acquisition / recovery scan.

    When ``pitch_polygon`` is provided, keeps only tiles that intersect the polygon.
    Otherwise restricts to the panorama pitch band ``y in [y_min_frac, y_max_frac]``.
    """
    if pitch_polygon is not None and len(pitch_polygon) >= 3:
        poly = np.asarray(pitch_polygon, dtype=np.float64).reshape(-1, 2)
        y_min = max(0, int(np.floor(poly[:, 1].min())) - tile)
        y_max = min(frame_h, int(np.ceil(poly[:, 1].max())) + tile)
        candidates = grid_tiles(frame_w, frame_h, tile=tile, overlap=overlap, y_min=y_min, y_max=y_max)
        return [(x, y) for x, y in candidates if tile_intersects_polygon(x, y, tile, poly)]

    y_min = max(0, int(round(frame_h * y_min_frac)))
    y_max = min(frame_h, int(round(frame_h * y_max_frac)))
    return grid_tiles(frame_w, frame_h, tile=tile, overlap=overlap, y_min=y_min, y_max=y_max)


def kalman_roi_tiles(
    pred_x: float,
    pred_y: float,
    frame_w: int,
    frame_h: int,
    tile: int = TILE,
    overlap: int = 64,
    radius_px: float = 96.0,
    max_tiles: int = 4,
) -> list[tuple[int, int]]:
    """1 to 4 tile origins (384x384) covering the Kalman prediction + uncertainty radius."""
    max_x0 = max(0, frame_w - tile)
    max_y0 = max(0, frame_h - tile)

    def clamp_origin(x: float, y: float) -> tuple[int, int]:
        return (int(np.clip(round(x), 0, max_x0)), int(np.clip(round(y), 0, max_y0)))

    # If a single tile centred on (pred_x, pred_y) covers +/- radius_px with margin, use 1 tile
    half = tile * 0.5
    if radius_px <= half - 24.0:
        return [clamp_origin(pred_x - half, pred_y - half)]

    # Otherwise cover [pred_x - radius_px, pred_x + radius_px] x [pred_y - radius_px, pred_y + radius_px]
    # with up to 2x2 overlapping tiles.
    step = max(1, tile - overlap)
    need_x2 = radius_px > half - 16.0 and frame_w > tile
    need_y2 = radius_px > half - 16.0 and frame_h > tile

    xs = [clamp_origin(pred_x - half, 0)[0]]
    if need_x2:
        x_left = int(np.clip(round(pred_x - radius_px), 0, max_x0))
        x_right = int(np.clip(round(pred_x + radius_px - tile), 0, max_x0))
        if abs(x_right - x_left) < step // 2:
            x_right = int(np.clip(x_left + step, 0, max_x0))
        xs = sorted({x_left, x_right})

    ys = [clamp_origin(0, pred_y - half)[1]]
    if need_y2:
        y_top = int(np.clip(round(pred_y - radius_px), 0, max_y0))
        y_bot = int(np.clip(round(pred_y + radius_px - tile), 0, max_y0))
        if abs(y_bot - y_top) < step // 2:
            y_bot = int(np.clip(y_top + step, 0, max_y0))
        ys = sorted({y_top, y_bot})

    tiles: list[tuple[int, int]] = []
    for y0 in ys:
        for x0 in xs:
            if (x0, y0) not in tiles:
                tiles.append((x0, y0))
            if len(tiles) >= max_tiles:
                return tiles
    return tiles


def select_tiles(
    frame_w: int,
    frame_h: int,
    pitch_polygon: Sequence[Sequence[float]] | np.ndarray | None = None,
    pred_xy: tuple[float, float] | None = None,
    lost_frames: int = 0,
    roi_lost_frames: int = 3,
    tile: int = TILE,
    overlap: int = 64,
) -> list[tuple[int, int]]:
    """Choose 1-4 Kalman ROI tiles while locked (or lost <= roi_lost_frames), else pitch-restricted acquisition."""
    if pred_xy is not None and lost_frames <= roi_lost_frames:
        radius = 80.0 + float(max(0, lost_frames)) * 75.0
        return kalman_roi_tiles(
            pred_xy[0],
            pred_xy[1],
            frame_w,
            frame_h,
            tile=tile,
            overlap=overlap,
            radius_px=radius,
            max_tiles=4,
        )
    return acquisition_tiles(frame_w, frame_h, pitch_polygon=pitch_polygon, tile=tile, overlap=overlap)
