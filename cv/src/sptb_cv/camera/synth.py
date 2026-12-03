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


def render_texture(spec: PitchSpec, ppm: int = 16, seed: int = 0, line_m: float = 0.22) -> tuple[np.ndarray, int]:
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
