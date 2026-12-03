"""Planar homography helpers shared by the camera registration code and the anchor tool."""

from __future__ import annotations

import cv2
import numpy as np


class HomographyError(ValueError):
    """Points that cannot define a homography (too few, collinear, degenerate)."""


def apply_h(h: np.ndarray, pts: np.ndarray, front_only: bool = False) -> np.ndarray:
    """Map `(n, 2)` points through the 3x3 homography `h`. Points at infinity become NaN; with `front_only` so do
    points with w <= 0 (beyond the horizon: the plane point would be mirrored)."""
    p = np.asarray(pts, dtype=np.float64).reshape(-1, 2)
    q = np.column_stack((p, np.ones(len(p)))) @ np.asarray(h, dtype=np.float64).T
    w = q[:, 2:3]
    with np.errstate(divide="ignore", invalid="ignore"):
        out = q[:, :2] / w
    bad = ~np.isfinite(out).all(axis=1)
    if front_only:  # homographies here are normalised with H[2,2] = 1, so w > 0 for every pixel of a plane view
        bad |= w[:, 0] <= 0.0
    out[bad] = np.nan
    return out


def apply_h_checked(h: np.ndarray, pts: np.ndarray, length_m: float, width_m: float, margin_m: float = 15.0) -> np.ndarray:
    """Pitch metres of image points; NaN (UNKNOWN) where w <= 0 or the point is outside the pitch +- `margin_m`."""
    out = apply_h(h, pts, front_only=True)
    x, y = out[:, 0], out[:, 1]
    with np.errstate(invalid="ignore"):
        outside = (x < -margin_m) | (x > length_m + margin_m) | (y < -margin_m) | (y > width_m + margin_m)
    out[outside] = np.nan
    return out


def _max_collinearity(pts: np.ndarray) -> float:
    """Smallest singular value ratio of the centred points: ~0 when all points lie on one line."""
    c = pts - pts.mean(axis=0)
    s = np.linalg.svd(c, compute_uv=False)
    return float(s[1] / s[0]) if s[0] > 0 else 0.0


def homography_from_points(src: np.ndarray, dst: np.ndarray, ransac_px: float | None = None) -> tuple[np.ndarray, float]:
    """Least-squares homography `src -> dst` (>= 4 non-collinear pairs). Returns (H, rms in dst units)."""
    s = np.asarray(src, dtype=np.float64).reshape(-1, 2)
    d = np.asarray(dst, dtype=np.float64).reshape(-1, 2)
    if len(s) != len(d):
        raise HomographyError("src and dst differ in length")
    if len(s) < 4:
        raise HomographyError(f"need at least 4 point pairs, got {len(s)}")
    if _max_collinearity(s) < 0.02 or _max_collinearity(d) < 0.02:
        raise HomographyError("points are (nearly) collinear")
    if ransac_px is None:
        h, _ = cv2.findHomography(s, d, 0)
    else:
        h, _ = cv2.findHomography(s, d, cv2.RANSAC, ransac_px)
    if h is None or not np.isfinite(h).all():
        raise HomographyError("homography estimation failed")
    h = h / h[2, 2] if abs(h[2, 2]) > 1e-12 else h
    err = np.linalg.norm(apply_h(h, s) - d, axis=1)
    return h, float(np.sqrt(np.mean(err**2)))


def anchor_homography(image_pts: np.ndarray, pitch_pts: np.ndarray) -> tuple[np.ndarray, float, float]:
    """Image -> pitch homography from human clicks. Returns (H, rms error in metres, rms back-projection error in px)."""
    from sptb_cv.camera.anchors import AnchorError

    try:
        h, rms_m = homography_from_points(image_pts, pitch_pts)
        hinv = np.linalg.inv(h)
    except (HomographyError, np.linalg.LinAlgError) as exc:
        raise AnchorError(str(exc)) from exc
    back = apply_h(hinv, pitch_pts)
    rms_px = float(np.sqrt(np.mean(np.sum((back - np.asarray(image_pts, dtype=np.float64)) ** 2, axis=1))))
    return h, rms_m, rms_px


def mean_pitch_error_m(h_est: np.ndarray, h_true: np.ndarray, image_shape: tuple[int, int], grid: int = 9) -> float:
    """Mean distance (metres) between the pitch points that `h_est` and `h_true` give for a grid of image pixels."""
    hh, ww = image_shape[:2]
    xs = np.linspace(0.05 * ww, 0.95 * ww, grid)
    ys = np.linspace(0.25 * hh, 0.95 * hh, grid)
    gx, gy = np.meshgrid(xs, ys)
    pts = np.column_stack((gx.ravel(), gy.ravel()))
    d = np.linalg.norm(apply_h(h_est, pts) - apply_h(h_true, pts), axis=1)
    return float(np.nanmean(d))


def normalise(h: np.ndarray) -> np.ndarray:
    h = np.asarray(h, dtype=np.float64)
    return h / h[2, 2] if abs(h[2, 2]) > 1e-12 else h


def scale_to_work(h_orig: np.ndarray, scale: float) -> np.ndarray:
    """Image -> pitch homography for an image downscaled by `scale` (work = orig * scale)."""
    return np.asarray(h_orig, dtype=np.float64) @ np.diag([1.0 / scale, 1.0 / scale, 1.0])


def scale_to_orig(h_work: np.ndarray, scale: float) -> np.ndarray:
    return np.asarray(h_work, dtype=np.float64) @ np.diag([scale, scale, 1.0])
