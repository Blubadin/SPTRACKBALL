"""White-on-grass blob candidate assist for ball recovery and low-score confirmation (T17b).

Inspired by ``data/reports/T17a_blob/scripts/blob.py``: uses whiteness channel (min BGR) DoG
and green-grass surround, while explicitly allowing airborne balls above the pitch polygon.
This module is an *assist* only (tile ranking / low-score confirmation), never the primary detector.
"""

from __future__ import annotations

import math
from collections.abc import Sequence

import cv2
import numpy as np


def _expected_ball_diam(y: float) -> float:
    h = 0.135 * float(y) + 20.5
    return max(4.0, 0.126 * h)


def is_above_pitch_polygon(
    x: float,
    y: float,
    pitch_polygon: Sequence[Sequence[float]] | np.ndarray | None,
) -> bool:
    """True if (x, y) is above the top boundary of ``pitch_polygon`` (airborne ball)."""
    if pitch_polygon is None or len(pitch_polygon) < 3:
        return False
    poly = np.asarray(pitch_polygon, dtype=np.float64).reshape(-1, 2)
    # Find the minimum y of the polygon at or near x by checking polygon edges crossing x,
    # falling back to overall polygon min y if x is outside the horizontal span.
    ys_at_x: list[float] = []
    n = len(poly)
    for i in range(n):
        x1, y1 = poly[i]
        x2, y2 = poly[(i + 1) % n]
        if (x1 <= x <= x2) or (x2 <= x <= x1):
            if abs(x2 - x1) < 1e-6:
                ys_at_x.extend([y1, y2])
            else:
                t = (x - x1) / (x2 - x1)
                ys_at_x.append(y1 + t * (y2 - y1))
    top_y = min(ys_at_x) if ys_at_x else float(poly[:, 1].min())
    return float(y) < top_y


def _whiteness_dog(frame_bgr: np.ndarray, sigma_c: float = 1.6, sigma_s: float = 3.5) -> tuple[np.ndarray, np.ndarray]:
    wc = frame_bgr.min(axis=2).astype(np.float32)
    blur_c = cv2.GaussianBlur(wc, (0, 0), sigma_c, borderType=cv2.BORDER_REFLECT)
    blur_s = cv2.GaussianBlur(wc, (0, 0), sigma_s, borderType=cv2.BORDER_REFLECT)
    return blur_c - blur_s, wc


def _grass_surround_ratio(frame_bgr: np.ndarray, cx: int, cy: int, radius: int) -> float:
    h, w = frame_bgr.shape[:2]
    r_out = max(4, radius * 2)
    x0, x1 = max(0, cx - r_out), min(w, cx + r_out + 1)
    y0, y1 = max(0, cy - r_out), min(h, cy + r_out + 1)
    patch = frame_bgr[y0:y1, x0:x1]
    if patch.size == 0:
        return 0.0
    yy, xx = np.ogrid[y0:y1, x0:x1]
    dist2 = (xx - cx) ** 2 + (yy - cy) ** 2
    ring = (dist2 >= max(2, radius) ** 2) & (dist2 <= r_out ** 2)
    if not np.any(ring):
        return 0.0
    b = patch[..., 0].astype(np.float32)
    g = patch[..., 1].astype(np.float32)
    r = patch[..., 2].astype(np.float32)
    green = (g > r + 10.0) & (g > b + 10.0) & (g >= 50.0)
    return float(np.mean(green[ring]))


def white_on_grass_candidates(
    frame_bgr: np.ndarray,
    pitch_polygon: Sequence[Sequence[float]] | np.ndarray | None = None,
    max_candidates: int = 20,
    min_dog: float = 6.0,
    min_white: float = 80.0,
    min_grass_surround: float = 0.15,
) -> np.ndarray:
    """Return ``(N, 3)`` ``(cx, cy, response)`` white-blob candidates.

    Airborne candidates above ``pitch_polygon`` are NOT rejected for lacking green-grass surround.
    """
    if frame_bgr.size == 0:
        return np.empty((0, 3), dtype=np.float64)
    dog, wc = _whiteness_dog(frame_bgr)
    max_filt = cv2.dilate(dog, np.ones((9, 9), np.uint8))
    ys, xs = np.nonzero((dog >= max_filt) & (dog > min_dog) & (wc >= min_white))
    if len(xs) == 0:
        return np.empty((0, 3), dtype=np.float64)

    vals = dog[ys, xs]
    order = np.argsort(-vals)[: max_candidates * 4]
    kept: list[tuple[float, float, float]] = []
    for idx in order:
        cx, cy, val = int(xs[idx]), int(ys[idx]), float(vals[idx])
        d = _expected_ball_diam(cy)
        if any((cx - kx) ** 2 + (cy - ky) ** 2 < (1.5 * d + 3.0) ** 2 for kx, ky, _ in kept):
            continue
        airborne = is_above_pitch_polygon(cx, cy, pitch_polygon)
        if not airborne and pitch_polygon is not None:
            if _grass_surround_ratio(frame_bgr, cx, cy, max(3, int(round(d * 0.6)))) < min_grass_surround:
                continue
        kept.append((float(cx), float(cy), val))
        if len(kept) >= max_candidates:
            break
    if not kept:
        return np.empty((0, 3), dtype=np.float64)
    return np.asarray(kept, dtype=np.float64)


def confirm_low_score_detection(
    frame_bgr: np.ndarray,
    cx: float,
    cy: float,
    score: float,
    pitch_polygon: Sequence[Sequence[float]] | np.ndarray | None = None,
    min_score: float = 0.20,
    min_dog: float = 5.0,
    min_white: float = 80.0,
    min_grass_surround: float = 0.15,
) -> bool:
    """True when a low-score detection is backed by a white-on-grass blob (or airborne white blob)."""
    if not (math.isfinite(cx) and math.isfinite(cy) and math.isfinite(score)) or score < min_score:
        return False
    h, w = frame_bgr.shape[:2]
    ix, iy = int(round(cx)), int(round(cy))
    if not (0 <= ix < w and 0 <= iy < h):
        return False
    pad = 24
    x0, x1 = max(0, ix - pad), min(w, ix + pad + 1)
    y0, y1 = max(0, iy - pad), min(h, iy + pad + 1)
    patch = frame_bgr[y0:y1, x0:x1]
    dog, wc = _whiteness_dog(patch)
    lx, ly = ix - x0, iy - y0
    r = 4
    sub_dog = dog[max(0, ly - r) : ly + r + 1, max(0, lx - r) : lx + r + 1]
    sub_wc = wc[max(0, ly - r) : ly + r + 1, max(0, lx - r) : lx + r + 1]
    if sub_dog.size == 0 or float(sub_dog.max()) < min_dog or float(sub_wc.max()) < min_white:
        return False
    if pitch_polygon is None or is_above_pitch_polygon(cx, cy, pitch_polygon):
        return True  # no polygon: no grass-surround requirement (same rule as white_on_grass_candidates)
    d = _expected_ball_diam(cy)
    return _grass_surround_ratio(frame_bgr, ix, iy, max(3, int(round(d * 0.6)))) >= min_grass_surround


def propose_recovery_tiles(
    frame_bgr: np.ndarray,
    candidate_tiles: Sequence[tuple[int, int]],
    tile: int = 384,
    top_k: int = 4,
    pitch_polygon: Sequence[Sequence[float]] | np.ndarray | None = None,
) -> list[tuple[int, int]]:
    """Rank ``candidate_tiles`` by strongest white-on-grass blob response for fast recovery.

    NOTE (T17b R1): currently NOT called by the runner. Restricting the recovery scan to the top-k blob tiles would
    trade recall for speed and has not been benchmarked, so the runner scans every acquisition tile instead.
    """
    if not candidate_tiles or top_k <= 0:
        return []
    cands = white_on_grass_candidates(frame_bgr, pitch_polygon=pitch_polygon, max_candidates=40)
    if len(cands) == 0:
        return list(candidate_tiles[:top_k])

    scored: list[tuple[float, int, tuple[int, int]]] = []
    for idx, (x0, y0) in enumerate(candidate_tiles):
        in_tile = cands[
            (cands[:, 0] >= x0) & (cands[:, 0] < x0 + tile) & (cands[:, 1] >= y0) & (cands[:, 1] < y0 + tile)
        ]
        best = float(in_tile[:, 2].max()) if len(in_tile) else 0.0
        scored.append((best, -idx, (x0, y0)))
    scored.sort(reverse=True)
    return [t for _, _, t in scored[:top_k]]
