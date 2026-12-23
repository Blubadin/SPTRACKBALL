"""Per-frame view features and the per-shot type decision (T37a).

A shot is labelled by what it looks like. A replay that looks like live play is labelled by its
view, so ``wide`` does not mean "live".
"""

from __future__ import annotations

from array import array

import cv2
import numpy as np

from sptb_cv.camera.grass import grass_mask

_FIELDS = 8  # grass, coverage, blob_height, flat_colours, change, mean, moved, std


def view_features(thumb_bgr: np.ndarray) -> tuple[float, float]:
    """(tallest non-grass blob inside the grass, share of the 4 commonest colours)."""
    grass = grass_mask(thumb_bgr, adaptive=True)
    kernel = np.ones((3, 3), np.uint8)
    cleaned = cv2.morphologyEx(grass, cv2.MORPH_OPEN, kernel)
    blob = 0.0
    if np.count_nonzero(cleaned) > 0.02 * grass.size:
        contours, _ = cv2.findContours(cleaned, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        points = np.vstack(contours)
        inside = np.zeros_like(grass)
        cv2.fillConvexPoly(inside, cv2.convexHull(points), 255)
        other = cv2.morphologyEx(cv2.bitwise_and(inside, cv2.bitwise_not(cleaned)), cv2.MORPH_OPEN, kernel)
        count, _, stats, _ = cv2.connectedComponentsWithStats(other, connectivity=8)
        # solid figures only: pitch lines make tall but nearly empty boxes
        for _, _, w, h, area in stats[1:count]:
            if w >= 4 and area > 0.4 * w * h:
                blob = max(blob, float(h) / grass.shape[0])
    q = thumb_bgr >> 6
    colours = np.bincount((q[:, :, 0] * 16 + q[:, :, 1] * 4 + q[:, :, 2]).ravel(), minlength=64)
    top = np.sort(colours)[::-1]
    flat = float(top[:4].sum()) / grass.size
    if top[0] > 0.97 * grass.size:
        flat = 0.0  # one single colour is a blank screen, not a graphic
    return blob, flat


class FeatureLog:
    """A few numbers per sample (no images)."""

    def __init__(self) -> None:
        self._data = array("f")

    def add(self, *values: float) -> None:
        self._data.extend(values)

    def slice(self, first: int, stop: int) -> np.ndarray:
        return np.array(self._data[first * _FIELDS : stop * _FIELDS], np.float32).reshape(-1, _FIELDS)


def classify_shot(
    rows: np.ndarray, *, wide_grass: float, wide_coverage: float, max_player_height: float
) -> tuple[str, float | None, str]:
    """(type, confidence, reason). ``confidence`` is a heuristic margin in 0..1, not a probability."""
    if len(rows) < 3:
        return "unknown", None, "too_few_samples"
    grass, coverage, blob, flat, change, mean, moved, std = rows.T
    if float(np.median(std)) < 2.0:
        return "unknown", None, "uniform_picture"

    graphic = (grass < 0.03) & (flat > 0.9) & (mean > 25) & (mean < 235)
    still = float(np.median(change[1:]))
    if graphic.mean() >= 0.8 and still < 2.0:
        return _result("replay_graphic", graphic.mean(), float(np.median(flat) - 0.9) / 0.08, "static_flat_graphic")

    # nothing moves and only a few colours: a board, table or frozen frame, not a camera view
    if float(np.median(moved)) < 0.0005 and float(np.median(flat)) > 0.8:
        return "unknown", None, "static_few_colours"

    # single frames can merge two players into one blob, so the height limit applies to the median
    wide = (grass >= wide_grass) & (coverage >= wide_coverage) & (blob < 0.30)
    if wide.mean() >= 0.8 and float(np.median(blob)) < max_player_height:
        return _result("wide", wide.mean(), float(np.median(grass) - wide_grass) / 0.25 + 0.3, "grass_no_large_figure")

    close = (grass >= 0.08) & (blob >= 0.30)
    if close.mean() >= 0.8:
        return _result("close", close.mean(), float(np.median(blob) - 0.30) / 0.3 + 0.3, "large_figure_on_grass")

    reason = "mixed_views" if max(wide.mean(), close.mean(), graphic.mean()) > 0.2 else "no_clear_evidence"
    return "unknown", None, reason


def _result(kind: str, agreement: float, margin: float, reason: str) -> tuple[str, float, str]:
    confidence = float(np.clip(agreement, 0.0, 1.0) * np.clip(margin, 0.1, 1.0))
    return kind, round(confidence, 3), reason
