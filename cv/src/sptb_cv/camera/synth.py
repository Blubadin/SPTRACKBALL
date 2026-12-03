"""Synthetic planar pitch scene with a known panning/zooming camera (tests and debugging only).

`render_texture` paints a striped grass pitch with the marking lines at `ppm` pixels per metre; `camera_h` gives the
pitch -> image homography of a virtual camera (pan, zoom, small tilt); `render_view` warps the texture through that
homography and paints moving "players" on top. The ground truth is exact, so registration error can be measured in
metres.
"""

from __future__ import annotations

import cv2
import numpy as np

from sptb_cv.camera.pitch_model import PitchSpec, model_polylines

MARGIN_M = 6.0


def render_texture(spec: PitchSpec, ppm: int = 16, seed: int = 0, line_m: float = 0.14) -> tuple[np.ndarray, int]:
    """Texture of the pitch plus a MARGIN_M border; texture pixel = (pitch x + MARGIN_M, pitch y + MARGIN_M) * ppm."""
    rng = np.random.default_rng(seed)
    w = int(round((spec.length_m + 2 * MARGIN_M) * ppm))
    h = int(round((spec.width_m + 2 * MARGIN_M) * ppm))
    xs = (np.arange(w) / ppm - MARGIN_M)
    stripe = ((np.floor(xs / 7.0).astype(int) % 2) == 0)
    base = np.where(stripe[None, :, None], np.array([60, 140, 50], np.float32), np.array([48, 120, 40], np.float32))
    img = np.broadcast_to(base, (h, w, 3)).astype(np.float32).copy()
    noise = rng.normal(0, 1, (h // 8 + 1, w // 8 + 1)).astype(np.float32)
    noise = cv2.resize(noise, (w, h), interpolation=cv2.INTER_CUBIC) * 9.0
    fine = cv2.GaussianBlur(rng.normal(0, 1, (h, w)).astype(np.float32), (0, 0), 1.5) * 14.0
    img += (noise + fine)[:, :, None]
    img = np.clip(img, 0, 255).astype(np.uint8)
    thick = max(1, int(round(line_m * ppm)))
    for pl in model_polylines(spec, 0.1).values():
        pts = np.round((pl + MARGIN_M) * ppm).astype(np.int32).reshape(-1, 1, 2)
        cv2.polylines(img, [pts], False, (235, 235, 235), thick, cv2.LINE_AA)
    return img, ppm


def camera_h(cx: float, zoom: float, size: tuple[int, int] = (640, 360), cy: float = 34.0, tilt: float = 0.0) -> np.ndarray:
    """Pitch -> image homography: looks at (cx, cy); far (top) edge wider than the near (bottom) edge."""
    w, h = size
    far_y, near_y = cy - 26.0 + tilt, cy + 24.0 + tilt
    hw_far, hw_near = 31.0 / zoom, 17.0 / zoom
    src = np.array([[cx - hw_far, far_y], [cx + hw_far, far_y], [cx + hw_near, near_y], [cx - hw_near, near_y]], np.float32)
    dst = np.array([[0, 0], [w, 0], [w, h], [0, h]], np.float32)
    return cv2.getPerspectiveTransform(src, dst).astype(np.float64)


def trajectory(n: int, spec: PitchSpec | None = None, size: tuple[int, int] = (640, 360), start_cx: float = 40.0,
               pan_m: float = 35.0, zoom_to: float = 1.25) -> list[np.ndarray]:
    """`n` pitch -> image homographies: pan by `pan_m` metres in X, zoom to `zoom_to`, with a small tilt wobble."""
    out = []
    for i in range(n):
        t = i / max(1, n - 1)
        cx = start_cx + pan_m * (0.5 - 0.5 * np.cos(np.pi * t))
        zoom = 1.0 + (zoom_to - 1.0) * np.sin(np.pi * t)
        tilt = 2.0 * np.sin(2 * np.pi * t)
        out.append(camera_h(cx, zoom, size, tilt=tilt))
    return out


class Players:
    """A few random-walking players in pitch metres, painted as small coloured blobs (not part of the plane)."""

    def __init__(self, spec: PitchSpec, n: int = 14, seed: int = 1) -> None:
        self.rng = np.random.default_rng(seed)
        self.pos = np.column_stack((self.rng.uniform(25, spec.length_m - 25, n), self.rng.uniform(10, spec.width_m - 10, n)))
        self.vel = self.rng.normal(0, 0.05, (n, 2))
        self.colour = [(240, 240, 240) if i % 2 else (160, 40, 40) for i in range(n)]

    def step(self) -> None:
        self.vel += self.rng.normal(0, 0.01, self.vel.shape)
        self.vel = np.clip(self.vel, -0.12, 0.12)
        self.pos += self.vel

    def draw(self, img: np.ndarray, h_p2i: np.ndarray) -> np.ndarray:
        """Paint players; returns their (n, 4) image boxes."""
        pts = np.column_stack((self.pos, np.ones(len(self.pos)))) @ h_p2i.T
        xy = pts[:, :2] / pts[:, 2:3]
        boxes = []
        for (x, y), c in zip(xy, self.colour):
            bw, bh = 6, 17
            x1, y1, x2, y2 = int(x - bw / 2), int(y - bh), int(x + bw / 2), int(y)
            cv2.rectangle(img, (x1, y1), (x2, y2), c, -1)
            boxes.append((x1, y1, x2, y2))
        return np.asarray(boxes, dtype=np.float64).reshape(-1, 4)


def render_view(texture: np.ndarray, ppm: int, h_p2i: np.ndarray, size: tuple[int, int] = (640, 360), noise_seed: int | None = None) -> np.ndarray:
    """Image of the textured pitch through `h_p2i` (pitch metres -> image px); outside the texture is dark 'stands'."""
    t2i = h_p2i @ np.array([[1.0 / ppm, 0, -MARGIN_M], [0, 1.0 / ppm, -MARGIN_M], [0, 0, 1.0]])
    img = cv2.warpPerspective(texture, t2i, size, flags=cv2.INTER_AREA if False else cv2.INTER_LINEAR,
                              borderMode=cv2.BORDER_CONSTANT, borderValue=(70, 40, 30))
    if noise_seed is not None:
        rng = np.random.default_rng(noise_seed)
        img = np.clip(img.astype(np.float32) + rng.normal(0, 2.5, img.shape), 0, 255).astype(np.uint8)
    return img


def _camera_p2i(cam: np.ndarray, target: np.ndarray, focal: float, roll_deg: float, size: tuple[int, int]) -> np.ndarray:
    """Pitch (Z = 0 plane) -> image homography of a pinhole camera at `cam` (pitch metres, Z negative = above the
    ground) looking at the ground point `target`. World axes: X, Y as in the pitch plan, Z into the ground."""
    f = np.array([target[0] - cam[0], target[1] - cam[1], -cam[2]], dtype=np.float64)
    f /= np.linalg.norm(f)
    down = np.array([0.0, 0.0, 1.0])
    y_c = down - (down @ f) * f
    y_c /= np.linalg.norm(y_c)
    x_c = np.cross(y_c, f)
    r = np.radians(roll_deg)
    x_c, y_c = np.cos(r) * x_c + np.sin(r) * y_c, -np.sin(r) * x_c + np.cos(r) * y_c
    rot = np.vstack((x_c, y_c, f))
    k = np.array([[focal, 0, size[0] / 2.0], [0, focal, size[1] / 2.0], [0, 0, 1.0]])
    m = k @ rot @ np.column_stack(([1.0, 0, 0], [0, 1.0, 0], -np.asarray(cam, dtype=np.float64)))
    return m / m[2, 2]


def random_view(rng: np.random.Generator, spec: PitchSpec, size: tuple[int, int] = (640, 360),
                min_per_family: int = 2) -> np.ndarray | None:
    """Random pan / tilt / zoom view (pitch -> image) of a camera behind a goal or beside the pitch; None if the
    random draw is not a raised-camera view (depression angle < 22 degrees, horizon in the picture) or does not show
    enough pitch structure for an automatic initialisation (see `visible_structure`)."""
    L, W = spec.length_m, spec.width_m
    kind = rng.choice(["end", "end", "side", "side", "corner"])
    z = -rng.uniform(12.0, 32.0)
    if kind == "end":
        sign = rng.choice([-1.0, 1.0])
        cam = np.array([(-rng.uniform(6, 25)) if sign < 0 else L + rng.uniform(6, 25), W / 2 + rng.normal(0, 5), z])
        target = np.array([L / 2 + rng.uniform(-30, 30), W / 2 + rng.uniform(-12, 12)])
    elif kind == "side":
        sign = rng.choice([-1.0, 1.0])
        cam = np.array([L / 2 + rng.uniform(-25, 25), (-rng.uniform(10, 28)) if sign < 0 else W + rng.uniform(10, 28), z])
        target = np.array([cam[0] + rng.uniform(-25, 25), W / 2 + rng.uniform(-14, 14)])
    else:
        cam = np.array([rng.choice([-1, 1]) * rng.uniform(5, 20) + (L if rng.random() < 0.5 else 0.0),
                        rng.choice([-1, 1]) * rng.uniform(5, 20) + (W if rng.random() < 0.5 else 0.0), z])
        target = np.array([L / 2 + rng.uniform(-35, 35), W / 2 + rng.uniform(-14, 14)])
    if np.degrees(np.arctan2(-z, np.hypot(target[0] - cam[0], target[1] - cam[1]))) < 22.0:
        return None  # broadcast / tactical cameras look down at the pitch (>= 22 degrees), not along it
    fov = np.radians(rng.uniform(24, 62))
    focal = (size[0] / 2.0) / np.tan(fov / 2)
    h = _camera_p2i(cam, target, focal, rng.normal(0, 1.5), size)
    return h if (horizon_outside(h, size) and visible_structure(h, spec, size, min_per_family=min_per_family)) else None


def horizon_outside(h_p2i: np.ndarray, size: tuple[int, int], max_far_m: float = 250.0) -> bool:
    """True when every image pixel sees the ground plane (the horizon is above the picture), like a broadcast view
    from a raised camera; the top corners then map to finite pitch points not absurdly far away."""
    w, hh = size
    hi = np.linalg.inv(h_p2i)
    corners = np.array([[0, 0, 1], [w, 0, 1], [w, hh, 1], [0, hh, 1]], dtype=np.float64) @ hi.T
    if not (np.all(corners[:, 2] > 0) or np.all(corners[:, 2] < 0)):
        return False
    xy = corners[:, :2] / corners[:, 2:3]
    return bool(np.all(np.abs(xy) < max_far_m))


def visible_structure(h_p2i: np.ndarray, spec: PitchSpec, size: tuple[int, int], min_len_px: float = 70.0,
                      min_per_family: int = 2) -> bool:
    """True when the view shows >= `min_per_family` distinct lines of each family (each at least `min_len_px` long)."""
    from sptb_cv.camera.pitch_model import model_lines

    w, hh = size
    counts = {"x": 0, "y": 0}
    for fam, v, (lo, hi) in model_lines(spec).values():
        t = np.linspace(lo, hi, 80)
        pts = np.column_stack((t, np.full_like(t, v))) if fam == "x" else np.column_stack((np.full_like(t, v), t))
        q = np.column_stack((pts, np.ones(len(pts)))) @ h_p2i.T
        with np.errstate(divide="ignore", invalid="ignore"):
            xy = q[:, :2] / q[:, 2:3]
        ok = (q[:, 2] > 1e-6) & (xy[:, 0] >= 4) & (xy[:, 0] < w - 4) & (xy[:, 1] >= 4) & (xy[:, 1] < hh - 4)
        if ok.sum() >= 2 and np.linalg.norm(xy[ok][-1] - xy[ok][0]) >= min_len_px:
            counts[fam] += 1
    return counts["x"] >= min_per_family and counts["y"] >= min_per_family


def add_clutter(img: np.ndarray, rng: np.random.Generator, n_players: int = 14) -> np.ndarray:
    """Players (white / dark blobs), a few white clutter patches and one dark occluder, drawn in image space."""
    out = img.copy()
    h, w = out.shape[:2]
    for _ in range(n_players):
        x, y = int(rng.uniform(10, w - 10)), int(rng.uniform(h * 0.25, h - 10))
        c = (235, 235, 235) if rng.random() < 0.5 else (140, 50, 40)
        cv2.rectangle(out, (x - 3, y - 14), (x + 3, y), c, -1)
    for _ in range(3):  # white patches (ad board fragments, kit bags)
        x, y = int(rng.uniform(0, w - 30)), int(rng.uniform(h * 0.3, h - 10))
        cv2.rectangle(out, (x, y), (x + int(rng.uniform(6, 26)), y + int(rng.uniform(3, 9))), (230, 230, 230), -1)
    if rng.random() < 0.4:  # occluder (graphic / camera shadow) over a part of the picture
        x, y = int(rng.uniform(0, w * 0.6)), int(rng.uniform(0, h * 0.6))
        cv2.rectangle(out, (x, y), (x + int(rng.uniform(40, 120)), y + int(rng.uniform(25, 70))), (30, 30, 30), -1)
    return out
