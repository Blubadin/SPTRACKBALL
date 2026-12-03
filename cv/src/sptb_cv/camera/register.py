"""Frame-to-frame registration (Lucas-Kanade tracks + RANSAC homography) and keyframe relocalisation (ORB)."""

from __future__ import annotations

from dataclasses import dataclass

import cv2
import numpy as np

LK_CRITERIA = (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 20, 0.03)


@dataclass
class Registration:
    g: np.ndarray  # maps points of the previous image to the current image (x_t = G x_{t-1})
    inliers: int
    tracked: int


def feature_mask(region: np.ndarray, boxes_mask: np.ndarray | None, erode_px: int = 5) -> np.ndarray:
    """Pixels on the pitch plane suitable for features: the pitch region shrunk a little, players removed."""
    m = cv2.erode(region, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (erode_px, erode_px)))
    if boxes_mask is not None:
        m = m.copy()
        m[boxes_mask > 0] = 0
    return m


def _track_points(prev_gray: np.ndarray, gray: np.ndarray, pts: np.ndarray, fb_px: float) -> np.ndarray:
    """Forward-backward checked Lucas-Kanade; returns a boolean keep mask and the new positions (n, 2)."""
    p0 = pts.reshape(-1, 1, 2).astype(np.float32)
    p1, st, _ = cv2.calcOpticalFlowPyrLK(prev_gray, gray, p0, None, winSize=(21, 21), maxLevel=3, criteria=LK_CRITERIA)
    if p1 is None:
        return np.zeros(len(pts), bool), pts
    p0r, st2, _ = cv2.calcOpticalFlowPyrLK(gray, prev_gray, p1, None, winSize=(21, 21), maxLevel=3, criteria=LK_CRITERIA)
    if p0r is None:
        return np.zeros(len(pts), bool), pts
    h, w = gray.shape
    q = p1.reshape(-1, 2)
    good = (st.ravel() == 1) & (st2.ravel() == 1) & (np.linalg.norm((p0r - p0).reshape(-1, 2), axis=1) < fb_px)
    good &= (q[:, 0] >= 2) & (q[:, 0] < w - 2) & (q[:, 1] >= 2) & (q[:, 1] < h - 2)
    return good, q


class PlaneTracker:
    """Follows the pitch plane from a reference frame: feature points are tracked frame to frame (KLT), and the
    homography reference -> current is fitted to the (reference position, current position) pairs with RANSAC.
    Because every estimate uses the same reference positions, errors average out instead of compounding the way a
    product of frame-to-frame homographies does; the reference is only renewed when too many points are lost.
    State is plain arrays (picklable)."""

    def __init__(self, min_inliers: int = 25, ransac_px: float = 1.0, fb_px: float = 0.8, max_corners: int = 500) -> None:
        self.min_inliers = min_inliers
        self.ransac_px = ransac_px
        self.fb_px = fb_px
        self.max_corners = max_corners
        self.active = False
        self.ref_h: np.ndarray | None = None  # image(ref) -> pitch
        self.pts_ref = np.zeros((0, 2), np.float32)
        self.pts_cur = np.zeros((0, 2), np.float32)
        self.n0 = 0
        self._g: np.ndarray | None = None
        self._need_new = False
        self.last_inliers = 0

    def reset(self) -> None:
        self.active = False
        self.ref_h = None
        self.pts_ref = np.zeros((0, 2), np.float32)
        self.pts_cur = np.zeros((0, 2), np.float32)
        self.n0 = 0
        self._g = None

    def start(self, gray: np.ndarray, mask: np.ndarray, h_img2pitch: np.ndarray) -> bool:
        """New reference at this frame with homography `h_img2pitch`."""
        p = cv2.goodFeaturesToTrack(gray, maxCorners=self.max_corners, qualityLevel=0.01, minDistance=7, mask=mask, blockSize=7)
        if p is None or len(p) < self.min_inliers:
            self.reset()
            return False
        pts = p.reshape(-1, 2).astype(np.float32)
        self.ref_h = np.asarray(h_img2pitch, dtype=np.float64).copy()
        self.pts_ref, self.pts_cur = pts.copy(), pts.copy()
        self.n0 = len(pts)
        self._g = np.eye(3)
        self.active = True
        return True

    def step(self, prev_gray: np.ndarray, gray: np.ndarray) -> np.ndarray | None:
        """Unrefined image -> pitch homography of the new frame, or None when the plane is lost."""
        if not self.active or self.ref_h is None or len(self.pts_cur) < self.min_inliers:
            return None
        good, q = _track_points(prev_gray, gray, self.pts_cur, self.fb_px)
        ref, cur = self.pts_ref[good], q[good].astype(np.float32)
        if len(ref) < self.min_inliers:
            return None
        g, inl = cv2.findHomography(ref, cur, cv2.RANSAC, self.ransac_px, maxIters=1000, confidence=0.995)
        if g is None or inl is None or not np.isfinite(g).all():
            return None
        keep = inl.ravel().astype(bool)
        n_in = int(keep.sum())
        if n_in < self.min_inliers:
            return None
        self.pts_ref, self.pts_cur = ref[keep], cur[keep]
        self.last_inliers = n_in
        self._g = g / g[2, 2]
        self._need_new = n_in < max(2 * self.min_inliers, int(0.5 * self.n0))
        try:
            h = self.ref_h @ np.linalg.inv(self._g)
        except np.linalg.LinAlgError:
            return None
        return h / h[2, 2]

    def commit(self, gray: np.ndarray, mask: np.ndarray, h_final: np.ndarray) -> None:
        """Continue from `h_final` (the propagated H, possibly corrected by the line fit)."""
        if not self.active or self._g is None:
            return
        if self._need_new:
            self.start(gray, mask, h_final)
            return
        self.ref_h = np.asarray(h_final, dtype=np.float64) @ self._g
        self.ref_h = self.ref_h / self.ref_h[2, 2]


@dataclass
class Keyframe:
    frame: int
    h_work: np.ndarray  # image -> pitch at work resolution
    anchor_frame: int | None
    kp: np.ndarray  # (n, 2) float32
    desc: np.ndarray  # (n, 32) uint8
    kind: str  # "anchor" | "auto"
    orient_ok: bool = True


def describe(gray: np.ndarray, mask: np.ndarray, n_features: int = 1000) -> tuple[np.ndarray, np.ndarray]:
    orb = cv2.ORB_create(nfeatures=n_features, fastThreshold=8, edgeThreshold=15)
    kps, desc = orb.detectAndCompute(gray, mask)
    if desc is None or not len(kps):
        return np.zeros((0, 2), np.float32), np.zeros((0, 32), np.uint8)
    return np.array([k.pt for k in kps], dtype=np.float32), desc


def relocalise(kf: Keyframe, gray: np.ndarray, mask: np.ndarray, min_inliers: int = 20,
               ransac_px: float = 3.0) -> tuple[np.ndarray, int] | None:
    """Image -> pitch homography of the current frame from ORB matches against a keyframe, or None."""
    if len(kf.desc) < min_inliers:
        return None
    kp, desc = describe(gray, mask)
    if len(desc) < min_inliers:
        return None
    matcher = cv2.BFMatcher(cv2.NORM_HAMMING, crossCheck=True)
    matches = matcher.match(desc, kf.desc)
    if len(matches) < min_inliers:
        return None
    matches = sorted(matches, key=lambda m: m.distance)[:300]
    src = kp[[m.queryIdx for m in matches]]
    dst = kf.kp[[m.trainIdx for m in matches]]
    g, inl = cv2.findHomography(src, dst, cv2.RANSAC, ransac_px, maxIters=2000, confidence=0.995)
    if g is None or inl is None or not np.isfinite(g).all():
        return None
    n_in = int(inl.sum())
    if n_in < min_inliers or n_in < 0.3 * len(matches):
        return None
    h = kf.h_work @ g
    return h / h[2, 2], n_in
