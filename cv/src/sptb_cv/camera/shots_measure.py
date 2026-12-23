"""Thumbnail features and pairwise measures used by the transition detector (T37a).

Grey levels are 0..255, scores are correlations (-1..1).
"""

from __future__ import annotations

import math
from dataclasses import dataclass

import cv2
import numpy as np

THUMB_W, THUMB_H = 160, 90
_MIX_W, _MIX_H = 32, 18
_HUE_BINS = 18


@dataclass(frozen=True)
class DetectParams:
    """Detection thresholds. Grey levels are 0..255, scores are correlations (-1..1)."""

    flat_std: float = 6.0
    black_start_std: float = 2.0  # sensor noise on a thumbnail
    black_max_mean: float = 40.0
    white_min_mean: float = 215.0
    flat_colour_diff: float = 25.0
    struct_cut: float = 0.45  # 1 - compensated correlation
    hue_cut: float = 0.18  # total variation distance of hue histograms
    hue_min_struct: float = 0.07
    hue_alone: float = 0.5  # a hue change this large is a cut even when the structure stays
    same_structure: float = 0.30  # largest change still counted as "the picture came back"
    jump_struct: float = 0.035  # weaker change that still counts when it is far above its neighbours
    jump_hue: float = 0.07
    jump_residual: float = 12.0  # grey levels a gain/offset lighting change cannot explain
    neighbour_samples: int = 4
    other_camera_raw: float = 0.05  # 1 - correlation of one step that asks for the alignment test
    other_camera_align: float = 0.65  # best high-pass correlation after one global motion
    same_content_align: float = 0.75
    jolt_pixels: float = 4.0  # thumbnail pixels; a smaller, fully explained move is a camera jolt
    kept_blocks: float = 0.45  # share of blocks that must survive for a step to be a mere overlay
    cast_residual: float = 9.0  # grey levels left after a colour cast or lighting model
    isolated_raw: float = 0.06
    spike_residual: float = 2.0  # below this most of the picture did not change at all
    isolated_residual: float = 2.5
    isolated_static_align: float = 0.82  # high-pass correlation without any motion
    dim_match: float = 0.5  # a dark flat picture this like the recent one is dimmed, not black
    approximate_rms: float = 0.07
    fade_min_frames: int = 4
    fade_min_diff: float = 10.0
    clean_blend_residual: float = 0.18
    relit_blend_residual: float = 0.2  # a true dissolve of two similar views blends better than this
    clean_blend_hue: float = 0.05
    clean_blend_cast: float = 25.0  # grey levels; no colour cast or lighting model may come close
    blend_median_residual: float = 0.38
    blend_max_residual: float = 0.55


@dataclass
class Sample:
    grey: np.ndarray
    mix: np.ndarray
    hue: np.ndarray | None
    mean: float
    std: float
    flat: bool = False  # set by the detector: no visible picture
    structure: np.ndarray | None = None  # high-pass picture, made on first use


def make_sample(thumb_bgr: np.ndarray) -> Sample:
    """Features of one ``THUMB_W`` x ``THUMB_H`` BGR thumbnail."""
    grey = cv2.cvtColor(thumb_bgr, cv2.COLOR_BGR2GRAY)
    grey = cv2.GaussianBlur(grey, (3, 3), 0).astype(np.float32)
    mix = cv2.resize(thumb_bgr, (_MIX_W, _MIX_H), interpolation=cv2.INTER_AREA).astype(np.float32)
    hsv = cv2.cvtColor(thumb_bgr, cv2.COLOR_BGR2HSV)
    sat = (hsv[:, :, 1] > 40) & (hsv[:, :, 2] > 30)
    hue = None
    if np.count_nonzero(sat) > 0.2 * sat.size:
        hue = np.bincount((hsv[:, :, 0][sat] // (180 // _HUE_BINS)).ravel(), minlength=_HUE_BINS).astype(np.float32)
        # circular smoothing so a small colour cast does not jump between bins
        hue = 0.5 * hue + 0.25 * (np.roll(hue, 1) + np.roll(hue, -1))
        hue /= hue.sum()
    return Sample(grey, mix, hue, float(grey.mean()), float(grey.std()))


def _correlation(a: np.ndarray, b: np.ndarray) -> float:
    a = a - a.mean()
    b = b - b.mean()
    den = math.sqrt(float(np.vdot(a, a)) * float(np.vdot(b, b)))
    return float(np.vdot(a, b)) / den if den > 1e-6 else 0.0


def lighting_residual(a: np.ndarray, b: np.ndarray) -> float:
    """Mean colour error of the best per-channel ``b = gain * a + offset``, clipped pixels ignored."""
    total = 0.0
    for c in range(3):
        x, y = a[:, :, c].ravel(), b[:, :, c].ravel()
        keep = (x > 5) & (x < 250) & (y > 5) & (y < 250)
        if np.count_nonzero(keep) < 0.2 * x.size:
            return 0.0
        x, y = x[keep] - x[keep].mean(), y[keep] - y[keep].mean()
        gain = float(np.dot(x, y)) / max(float(np.dot(x, x)), 1e-6)
        total += float(np.abs(y - gain * x).mean())
    return total / 3.0


def _match(window: np.ndarray, template: np.ndarray) -> float:
    value = float(cv2.matchTemplate(window, template, cv2.TM_CCOEFF_NORMED).max())
    return value if math.isfinite(value) else 0.0


def compensated_score(a: np.ndarray, b: np.ndarray) -> float:
    """Best correlation between two thumbnails allowing camera pan, zoom and a moving object."""
    best = _correlation(a, b)
    if best > 0.93:
        return best
    centre = b[21:69, 40:120]
    for window, template_src in ((a, centre), (b, a[21:69, 40:120])):
        for scale in (1.0, 0.87, 1.15):
            template = template_src if scale == 1.0 else cv2.resize(template_src, None, fx=scale, fy=scale)
            if template.std() >= 3.0:
                best = max(best, _match(window, template))
            if best > 0.93:
                return best
    blocks = []
    for y in (3, 45):
        for x in (2, 56, 110):
            template = b[y : y + 42, x : x + 48]
            if template.std() >= 3.0:
                blocks.append(_match(a[max(0, y - 8) : y + 50, max(0, x - 36) : x + 84], template))
    if len(blocks) >= 3:
        # half of the picture explained by independently moving blocks
        best = max(best, sorted(blocks, reverse=True)[2])
    return best


def high_pass(sample: Sample) -> np.ndarray:
    """Band-passed, locally normalised grey: fine structure without layout, gain or offset."""
    if sample.structure is None:
        d = cv2.GaussianBlur(sample.grey, (0, 0), 0.8) - cv2.GaussianBlur(sample.grey, (0, 0), 3.0)
        sample.structure = d / (np.sqrt(cv2.GaussianBlur(d * d, (0, 0), 7.0)) + 4.0)
    return sample.structure


def static_score(a: Sample, b: Sample) -> float:
    """High-pass correlation as the two pictures lie, with no motion applied."""
    return _correlation(high_pass(a), high_pass(b))


def aligned_score(a: Sample, b: Sample) -> tuple[float, float, float]:
    """High-pass correlation over the whole overlap after ONE global motion (shift, scale, affine).

    A panning or zooming camera scores high; another camera on the same pitch does not. The second
    value is the share of textured blocks that carried over, high when only part of the picture
    changed (a caption or an inset appearing). The third is the largest corner movement in pixels.
    """
    ha, hb = high_pass(a), high_pass(b)
    centre = (THUMB_W / 2.0, THUMB_H / 2.0)
    best: tuple[float, np.ndarray] | None = None
    for scale in (1.0, 1.04, 0.96, 1.09, 0.92, 1.18, 0.85, 1.3, 0.77):
        matrix = np.float32([[scale, 0, centre[0] * (1 - scale)], [0, scale, centre[1] * (1 - scale)]])
        warped = hb if scale == 1.0 else cv2.warpAffine(hb, matrix, (THUMB_W, THUMB_H))
        _, value, _, (x, y) = cv2.minMaxLoc(cv2.matchTemplate(ha, warped[17:73, 30:130], cv2.TM_CCOEFF_NORMED))
        if best is None or value > best[0]:
            matrix[0, 2] += x - 30
            matrix[1, 2] += y - 17
            best = (value, matrix)
    matrix = best[1]
    try:
        inverse = cv2.invertAffineTransform(matrix).astype(np.float32)
        criteria = (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 15, 1e-3)
        _, inverse = cv2.findTransformECC(ha, hb, inverse, cv2.MOTION_AFFINE, criteria, None, 3)
        matrix = cv2.invertAffineTransform(inverse)
    except cv2.error:
        pass  # no convergence: keep the coarse motion
    warped = cv2.warpAffine(hb, matrix, (THUMB_W, THUMB_H))
    ones = np.ones((THUMB_H, THUMB_W), np.uint8)
    inside = cv2.warpAffine(ones, matrix, (THUMB_W, THUMB_H), flags=cv2.INTER_NEAREST) > 0
    if np.count_nonzero(inside) < 0.15 * inside.size:
        return 0.0, 0.0, math.inf
    corners = np.float32([[0, 0, 1], [THUMB_W, 0, 1], [0, THUMB_H, 1], [THUMB_W, THUMB_H, 1]])
    movement = float(np.abs(corners @ matrix.T - corners[:, :2]).max())
    kept = textured = 0
    for y in range(0, THUMB_H, 15):
        for x in range(0, THUMB_W, 20):
            block = slice(y, y + 15), slice(x, x + 20)
            if inside[block].mean() < 0.9 or a.grey[block].std() < 4.0:
                continue
            textured += 1
            kept += _correlation(ha[block], warped[block]) > 0.7
    return _correlation(ha[inside], warped[inside]), kept / textured if textured >= 6 else 0.0, movement


def is_colour_cast(a: np.ndarray, b: np.ndarray) -> bool:
    """Do the colour distributions of ``a`` and ``b`` differ by a cast only (even if things moved)?

    The sorted values of each channel must map onto each other by one gain per channel, and the
    gains must differ from each other: equal gains are left to the other tests.
    """
    x = np.percentile(a.reshape(-1, 3), np.arange(5, 96, 3), axis=0)
    y = np.percentile(b.reshape(-1, 3), np.arange(5, 96, 3), axis=0)
    gains = (x * y).sum(axis=0) / np.maximum((x * x).sum(axis=0), 1e-6)
    ratio = gains.max() / max(gains.min(), 1e-6)
    if gains.min() <= 0.05 or not 1.07 <= ratio <= 2.0:
        return False
    # a stronger cast is better evidence, so it may fit a little worse (moving things)
    return float(np.abs(y - gains * x).mean()) < (5.0 if ratio >= 1.15 else 2.3)


def is_brightness_change(a: np.ndarray, b: np.ndarray) -> bool:
    """Do the colour distributions differ by one common gain, clearly not 1 (even if things moved)?

    A gain near 1 is left alone: two similar views of one pitch fit that just as well.
    """
    x = np.percentile(a.reshape(-1, 3), np.arange(5, 96, 3), axis=0)
    y = np.percentile(b.reshape(-1, 3), np.arange(5, 96, 3), axis=0)
    gain = float((x * y).sum() / max(float((x * x).sum()), 1e-6))
    return abs(gain - 1.0) > 0.08 and float(np.abs(y - gain * x).mean()) < 0.09 * max(float(y.mean()), 1.0)


def has_large_change(a: np.ndarray, b: np.ndarray) -> bool:
    """Did a large area change strongly (as when a caption, panel or inset appears)?"""
    return np.count_nonzero(np.abs(a - b).max(axis=2) > 30.0) >= 0.06 * a.shape[0] * a.shape[1]


def cast_residual(a: np.ndarray, b: np.ndarray) -> float:
    """Error left when ``b`` is ``a`` under a colour cast or lighting change.

    Model: one gain per channel (within a believable ratio of each other) plus one common offset.
    The worst-fitting fifth of the values (moving things) is left out. ``inf`` when it cannot apply.
    """
    x, y = a.reshape(-1, 3), b.reshape(-1, 3)
    use = (x > 4) & (x < 250) & (y > 4) & (y < 250)
    if np.count_nonzero(use) < 0.3 * use.size:
        return math.inf
    keep = use
    gains, offset = np.ones(3), 0.0
    for _ in range(4):
        count = np.maximum(keep.sum(axis=0), 1)
        mx, my = (x * keep).sum(axis=0) / count, (y * keep).sum(axis=0) / count
        dx, dy = (x - mx) * keep, (y - my) * keep
        gains = (dx * dy).sum(axis=0) / np.maximum((dx * dx).sum(axis=0), 1e-6)
        offset = float(np.mean(my - gains * mx))
        error = np.abs(y - gains * x - offset)
        keep = use & (error <= np.percentile(error[use], 80))
    if gains.min() <= 0.05 or gains.max() > 2.0 * gains.min():
        return math.inf
    return float(error[keep].mean())
