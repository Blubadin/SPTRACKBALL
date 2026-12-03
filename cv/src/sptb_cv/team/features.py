"""Per-box shirt colour: window of the box, grass removal in HSV, median colour (T14).

Known limit: pixels whose hue is green (H 35..90 with some saturation and brightness) are removed as pitch grass, so a
team or keeper in a GREEN kit loses most of its shirt pixels; such tracks end with too few pixels (no colour sample,
role/team `unknown`) or with the colour of what is left (socks, skin). Give those teams a human reference colour and
check the result by eye; the grass range is not adapted per clip."""

from __future__ import annotations

import cv2
import numpy as np

# Defaults chosen on the tuning clips (see the T14 section of docs/plan/handoffs/cv.md). OpenCV HSV: H 0..179, S/V 0..255.
# Region of the box that is read: rows 20%..80% of the box height (shirt and the top of the shorts; the head and the
# socks are left out), columns trimmed 20% on each side. The capsule's first idea (upper half, 15% trim) scored lower
# on all three labelled tuning clips.
Y_LO = 0.2
Y_HI = 0.8
X_TRIM = 0.2
GRASS_H = (35, 90)
GRASS_S_MIN = 45
GRASS_V_MIN = 35
MIN_PIXELS = 24
MIN_BOX_W = 6.0
MIN_BOX_H = 16.0


def torso_region(box: np.ndarray, width: int, height: int, y_lo: float = Y_LO, y_hi: float = Y_HI, x_trim: float = X_TRIM):
    """Integer pixel window (x0, y0, x1, y1) read from an xyxy box, or None when the box is too small."""
    x1, y1, x2, y2 = (float(v) for v in box)
    w, h = x2 - x1, y2 - y1
    if not (np.isfinite(w) and np.isfinite(h)) or w < MIN_BOX_W or h < MIN_BOX_H:
        return None
    x0 = max(int(round(x1 + w * x_trim)), 0)
    xe = min(int(round(x2 - w * x_trim)), width)
    y0 = max(int(round(y1 + h * y_lo)), 0)
    ye = min(int(round(y1 + h * y_hi)), height)
    if xe - x0 < 2 or ye - y0 < 2:
        return None
    return x0, y0, xe, ye


def non_grass_mask(bgr: np.ndarray) -> np.ndarray:
    """True for pixels that are not pitch grass (green hue with some saturation and brightness)."""
    hsv = cv2.cvtColor(bgr, cv2.COLOR_BGR2HSV)
    h, s, v = hsv[..., 0], hsv[..., 1], hsv[..., 2]
    grass = (h >= GRASS_H[0]) & (h <= GRASS_H[1]) & (s >= GRASS_S_MIN) & (v >= GRASS_V_MIN)
    return ~grass


def lab_pixels(bgr: np.ndarray) -> np.ndarray:
    """(N, 3) float64 CIELAB (L 0..100, a/b about -128..127) of an (h, w, 3) uint8 BGR patch."""
    f = bgr.astype(np.float32) / 255.0
    lab = cv2.cvtColor(f, cv2.COLOR_BGR2LAB)
    return lab.reshape(-1, 3).astype(np.float64)


# HSV colour feature (see T14 report section 2): (s cos h, s sin h, v) with s, v in 0..1, scaled so that distances are
# about the same size as CIELAB distances (white vs blue shirts: ~40 in both).
HSV_SCALE = 65.0


def hsv_pixels(bgr: np.ndarray) -> np.ndarray:
    """(N, 3) float64 hue-circle feature (s cos h, s sin h, v) * HSV_SCALE of an (h, w, 3) uint8 BGR patch."""
    hsv = cv2.cvtColor(bgr, cv2.COLOR_BGR2HSV).reshape(-1, 3).astype(np.float64)
    theta = hsv[:, 0] * (2.0 * np.pi / 180.0)
    s, v = hsv[:, 1] / 255.0, hsv[:, 2] / 255.0
    return np.column_stack([s * np.cos(theta), s * np.sin(theta), v]) * HSV_SCALE


def crop_features(bgr: np.ndarray, box: np.ndarray) -> tuple[np.ndarray, np.ndarray] | None:
    """(median CIELAB, median HSV feature) of the non-grass pixels of one box's window; None when not enough pixels."""
    hgt, wid = bgr.shape[:2]
    win = torso_region(box, wid, hgt)
    if win is None:
        return None
    x0, y0, x1, y1 = win
    patch = np.ascontiguousarray(bgr[y0:y1, x0:x1])
    keep = non_grass_mask(patch).reshape(-1)
    if int(keep.sum()) < MIN_PIXELS:
        return None
    return np.median(lab_pixels(patch)[keep], axis=0), np.median(hsv_pixels(patch)[keep], axis=0)


def crop_colour(bgr: np.ndarray, box: np.ndarray) -> np.ndarray | None:
    """Median CIELAB (L, a, b) of the non-grass pixels of one box's window; None when there is not enough to judge."""
    got = crop_features(bgr, box)
    return None if got is None else got[0]


def describe_colour_rule() -> str:
    """The colour rule as written to manifest.json, built from the constants above so it cannot go stale."""
    return (
        f"per box: window = rows {Y_LO:.0%}..{Y_HI:.0%} of the box height, columns trimmed {X_TRIM:.0%} on each side; "
        f"pixels with HSV hue {GRASS_H[0]}..{GRASS_H[1]} (OpenCV 0..179), S >= {GRASS_S_MIN}, V >= {GRASS_V_MIN} are removed as "
        f"grass (green kits are removed too); at least {MIN_PIXELS} pixels must remain; sample = per-channel median of the "
        f"remaining pixels in the HSV hue-circle feature (s cos h, s sin h, v) x {HSV_SCALE:g} (used for the team decision) "
        f"and in CIELAB (written to colour_l/a/b); per track: median over its samples"
    )
