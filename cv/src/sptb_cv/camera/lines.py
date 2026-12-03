"""White line pixels, distance transform, pitch-model projection and chamfer refinement of a homography."""

from __future__ import annotations

from dataclasses import dataclass

import cv2
import numpy as np
from scipy.ndimage import map_coordinates
from scipy.optimize import least_squares

LINE_TOPHAT_PX = 11  # structuring element for the white top-hat at work resolution (lines are 2..6 px wide)


def pitch_region(grass: np.ndarray, close_px: int = 9, dilate_px: int = 5) -> np.ndarray:
    """Planar pitch area: grass closed over thin lines and small players, then grown a little so that the
    touchlines and goal lines on its border stay inside."""
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (close_px, close_px))
    closed = cv2.morphologyEx(grass, cv2.MORPH_CLOSE, k)
    if dilate_px > 0:
        closed = cv2.dilate(closed, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (dilate_px, dilate_px)))
    return closed


def boxes_mask(shape: tuple[int, int], boxes: np.ndarray | None, scale: float, pad: int = 3) -> np.ndarray | None:
    """255 inside the (padded) boxes, which are given in full-resolution pixels."""
    if boxes is None or len(boxes) == 0:
        return None
    m = np.zeros(shape, np.uint8)
    h, w = shape
    for x1, y1, x2, y2 in np.asarray(boxes, dtype=np.float64).reshape(-1, 4):
        a, b = int(max(0, np.floor(x1 * scale) - pad)), int(max(0, np.floor(y1 * scale) - pad))
        c, d = int(min(w, np.ceil(x2 * scale) + pad)), int(min(h, np.ceil(y2 * scale) + pad))
        if c > a and d > b:
            m[b:d, a:c] = 255
    return m


def line_mask(bgr: np.ndarray, region: np.ndarray, exclude: np.ndarray | None = None,
              tophat_thr: int = 22, sat_max: int = 110, min_area: int = 6) -> np.ndarray:
    """White, thin, bright structures inside the pitch region (255 = line pixel)."""
    gray = cv2.cvtColor(bgr, cv2.COLOR_BGR2GRAY)
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (LINE_TOPHAT_PX, LINE_TOPHAT_PX))
    top = cv2.morphologyEx(gray, cv2.MORPH_TOPHAT, k)
    hsv = cv2.cvtColor(bgr, cv2.COLOR_BGR2HSV)
    m = ((top > tophat_thr) & (hsv[:, :, 1] < sat_max) & (hsv[:, :, 2] > 110) & (region > 0)).astype(np.uint8) * 255
    if exclude is not None:
        m[exclude > 0] = 0
    # dense white areas are not lines: kit and goal nets (a line fills only a thin strip of any 25 x 25 window)
    dens = cv2.blur((m > 0).astype(np.float32), (25, 25))
    crowded = cv2.dilate((dens > 0.30).astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (9, 9)))
    m[crowded > 0] = 0
    n, lab, stats, _ = cv2.connectedComponentsWithStats(m, connectivity=8)
    if n > 1:
        small = np.flatnonzero(stats[1:, cv2.CC_STAT_AREA] < min_area) + 1
        if len(small):
            m[np.isin(lab, small)] = 0
    return m


def distance_to_lines(mask: np.ndarray, cap: float) -> np.ndarray:
    """float32 distance (px) from every pixel to the nearest line pixel, capped at `cap`."""
    inv = (mask == 0).astype(np.uint8)
    dt = cv2.distanceTransform(inv, cv2.DIST_L2, 3)
    return np.minimum(dt, np.float32(cap))


@dataclass
class ModelPoints:
    pts: np.ndarray  # (K, 2) pitch metres


def project(p_pitch2img: np.ndarray, pts: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Project pitch points; returns (image xy (K, 2), in_front (K,) bool)."""
    q = np.column_stack((pts, np.ones(len(pts)))) @ p_pitch2img.T
    w = q[:, 2]
    with np.errstate(divide="ignore", invalid="ignore"):
        xy = q[:, :2] / w[:, None]
    ok = (w > 1e-9) & np.isfinite(xy).all(axis=1)
    return xy, ok


def visible_points(xy: np.ndarray, front: np.ndarray, region: np.ndarray, exclude: np.ndarray | None, border: int = 3) -> np.ndarray:
    """Boolean selection of projected model points that are inside the image, on the pitch region, not under a player."""
    h, w = region.shape
    inside = front & (xy[:, 0] >= border) & (xy[:, 0] < w - border) & (xy[:, 1] >= border) & (xy[:, 1] < h - border)
    sel = np.zeros(len(xy), dtype=bool)
    idx = np.flatnonzero(inside)
    if len(idx):
        xi = np.clip(np.round(xy[idx, 0]).astype(int), 0, w - 1)
        yi = np.clip(np.round(xy[idx, 1]).astype(int), 0, h - 1)
        good = region[yi, xi] > 0
        if exclude is not None:
            good &= exclude[yi, xi] == 0
        sel[idx[good]] = True
    return sel


def sample_dt(dt: np.ndarray, xy: np.ndarray, cap: float) -> np.ndarray:
    return map_coordinates(dt, [xy[:, 1], xy[:, 0]], order=1, mode="constant", cval=cap)


def median_residual(dt: np.ndarray, xy: np.ndarray, cap: float) -> float:
    return float(np.median(sample_dt(dt, xy, cap)))


def _norm_matrix(size_wh: tuple[int, int]) -> np.ndarray:
    w, h = size_wh
    return np.array([[1.0 / w, 0, -0.5], [0, 1.0 / w, -0.5 * h / w], [0, 0, 1.0]])


def _correction(theta: np.ndarray) -> np.ndarray:
    return np.array([[1.0 + theta[0], theta[1], theta[2]], [theta[3], 1.0 + theta[4], theta[5]], [theta[6], theta[7], 1.0]])


def refine_chamfer(
    h_img2pitch: np.ndarray,
    dt: np.ndarray,
    model_pts: np.ndarray,
    region: np.ndarray,
    exclude: np.ndarray | None,
    cap: float = 12.0,
    f_scale: float = 2.0,
    prior_sigma: float = 0.03,
    prior_weight: float = 0.08,
    max_shift_px: float = 40.0,
    max_nfev: int = 40,
) -> tuple[np.ndarray, dict]:
    """Move the homography so that the projected pitch lines fall on the detected line pixels.

    The unknown is an image-space correction `x' = N^-1 M(theta) N x` (8 parameters, `N` normalises pixels), robust
    soft-L1 loss on the distance-transform value under each projected model point, with a weak prior on `theta`
    (the propagated homography is already close). Returns (H_refined, info); `info["applied"]` is False when the
    optimiser did not improve the fit or wanted to move the view by more than `max_shift_px`.
    """
    h, w = dt.shape
    n_mat = _norm_matrix((w, h))
    n_inv = np.linalg.inv(n_mat)
    try:
        p0 = np.linalg.inv(h_img2pitch)
    except np.linalg.LinAlgError:
        return h_img2pitch, {"applied": False, "reason": "singular"}
    xy0, front = project(p0, model_pts)
    sel = visible_points(xy0, front, region, exclude)
    info: dict = {"applied": False, "n_used": int(sel.sum())}
    if sel.sum() < 12:
        info["reason"] = "too few visible model points"
        return h_img2pitch, info
    pts = model_pts[sel]
    qn = (np.column_stack((pts, np.ones(len(pts)))) @ p0.T) @ n_mat.T  # normalised homogeneous image coords
    scale_xy = np.array([w, w], dtype=np.float64)
    centre = np.array([0.5 * w, 0.5 * h])

    def to_px(theta: np.ndarray) -> np.ndarray:
        q = qn @ _correction(theta).T
        with np.errstate(divide="ignore", invalid="ignore"):
            xyn = q[:, :2] / q[:, 2:3]
        xy = xyn * scale_xy + centre
        xy[~np.isfinite(xy).all(axis=1) | (q[:, 2] <= 1e-9)] = -1e6
        return xy

    n = len(pts)
    prior = prior_weight * np.sqrt(n) / prior_sigma

    def resid(theta: np.ndarray) -> np.ndarray:
        d = sample_dt(dt, to_px(theta), cap)
        return np.concatenate((d, prior * theta))

    def sim_theta(q: np.ndarray) -> np.ndarray:
        return np.array([q[0], q[1], q[2], -q[1], q[0], q[3], 0.0, 0.0])

    def resid_sim(q: np.ndarray) -> np.ndarray:
        return resid(sim_theta(q))

    r0 = resid(np.zeros(8))
    info["residual_before"] = float(np.median(r0[:n]))
    # stage 1: similarity in the image (scale, rotation, two shifts) - always well posed
    s1 = least_squares(resid_sim, np.zeros(4), loss="soft_l1", f_scale=f_scale, diff_step=2e-3, max_nfev=max_nfev, x_scale=0.01)
    theta1 = sim_theta(s1.x)
    c1 = float(np.sum(resid(theta1)[:n] ** 2))
    # stage 2: full 8-parameter correction from there, kept only if clearly better
    s2 = least_squares(resid, theta1, loss="soft_l1", f_scale=f_scale, diff_step=2e-3, max_nfev=max_nfev, x_scale=0.01)
    c2 = float(np.sum(resid(s2.x)[:n] ** 2))
    theta = s2.x if c2 < 0.9 * c1 else theta1
    info["stage"] = 2 if c2 < 0.9 * c1 else 1
    r1 = resid(theta)
    info["residual_after"] = float(np.median(r1[:n]))
    m = _correction(theta)
    # how far the fit moves the places where there is evidence (the projected model points), not the far corners
    q0 = qn[:, :2] / qn[:, 2:3]
    q1 = qn @ m.T
    q1 = q1[:, :2] / q1[:, 2:3]
    shift = float(np.max(np.linalg.norm((q1 - q0) * w, axis=1))) if np.isfinite(q1).all() else float("inf")
    info["max_corner_shift_px"] = shift
    if not np.isfinite(shift) or shift > max_shift_px:
        info["reason"] = "shift too large"
        return h_img2pitch, info
    if not (info["residual_after"] <= info["residual_before"] + 1e-9):
        info["reason"] = "no improvement"
        return h_img2pitch, info
    # corrected pitch->image is N^-1 M N P0, so image->pitch is its inverse
    p1 = n_inv @ m @ n_mat @ p0
    try:
        h_new = np.linalg.inv(p1)
    except np.linalg.LinAlgError:
        info["reason"] = "singular result"
        return h_img2pitch, info
    h_new = h_new / h_new[2, 2]
    info["applied"] = True
    return h_new, info
