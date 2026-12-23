"""Synthetic broadcast-like videos with known transitions, shared by the T37a tests and benchmark.

Every scene is a textured "world" seen through a moving window, with sensor noise and moving
"players". Nothing here comes from a real match.
"""

from __future__ import annotations

from pathlib import Path

import cv2
import numpy as np

SIZE = (320, 180)


def _noise_texture(rng, h, w, cell, amp):
    small = rng.normal(0.0, amp, (max(2, h // cell), max(2, w // cell))).astype(np.float32)
    return cv2.resize(small, (w, h), interpolation=cv2.INTER_CUBIC)[:, :, None]


class Scene:
    """One camera view. ``frame(k)`` renders the k-th frame of this camera."""

    def __init__(self, kind, seed, size=SIZE, *, pan=None, zoom=None, players=True, noise=2.0):
        self.kind, self.size, self.noise = kind, size, noise
        self.rng = np.random.default_rng(seed)
        self.pan = pan or (lambda k: (0.0, 0.0))
        self.zoom = zoom or (lambda k: 1.0)
        w, h = size
        s = w / 320.0
        rng = self.rng
        self.margin = int(1400 * s)
        ww, wh = w + 2 * self.margin, h + int(120 * s)
        self.oy = int(60 * s)
        self.players = []
        if kind == "wide":
            world = np.full((wh, ww, 3), (42, 138, 48), np.float32)
            world += _noise_texture(rng, wh, ww, max(1, int(6 * s)), 9)
            top = self.oy + int(rng.integers(30, 55) * s)
            stands = _noise_texture(rng, top, ww, max(1, int(5 * s)), 45) + 80
            world[:top] = stands + rng.uniform(-10, 10, 3)
            for _ in range(int(ww / (45 * s))):
                x = int(rng.integers(0, ww))
                p2 = (x + int(rng.integers(-60, 60) * s), int(rng.integers(top, wh)))
                cv2.line(world, (x, int(rng.integers(top, wh))), p2, (225, 225, 225), max(1, int(2 * s)))
            for _ in range(int(ww / (400 * s))):
                c = (int(rng.integers(0, ww)), int(rng.integers(top + int(30 * s), wh)))
                cv2.ellipse(world, c, (int(50 * s), int(22 * s)), 0, 0, 360, (225, 225, 225), max(1, int(2 * s)))
            if players:
                for _ in range(10):
                    self.players.append(
                        [rng.uniform(0, w), rng.uniform(top - self.oy + 10 * s, h - 25 * s),
                         rng.uniform(-1.5, 1.5) * s, 6 * s, 18 * s, tuple(int(v) for v in rng.integers(0, 255, 3))]
                    )
        elif kind == "close":
            world = np.full((wh, ww, 3), (45, 130, 50), np.float32)
            world += _noise_texture(rng, wh, ww, max(1, int(14 * s)), 14)
            # kit colours spread round the hue circle, so two seeds are usually two different kits
            hsv = np.uint8([[[(120 + seed * 47) % 180, int(rng.integers(180, 255)), int(rng.integers(150, 255))]]])
            shirt = tuple(int(v) for v in cv2.cvtColor(hsv, cv2.COLOR_HSV2BGR)[0, 0])
            self.big = (w * rng.uniform(0.35, 0.65), shirt)
        elif kind == "crowd":
            world = _noise_texture(rng, wh, ww, max(1, int(5 * s)), 55) + 100
            world = np.repeat(world, 3, axis=2) + _noise_texture(rng, wh, ww, max(1, int(11 * s)), 25) * np.array(
                [1.0, -0.3, -1.0], np.float32
            )
        elif kind == "graphic":
            world = np.full((wh, ww, 3), (170, 60, 25), np.float32)
            x0 = self.margin + int(rng.integers(20, 60) * s)
            cv2.rectangle(world, (x0, self.oy + int(25 * s)), (x0 + int(220 * s), self.oy + int(75 * s)), (240, 240, 240), -1)
            cv2.rectangle(world, (x0, self.oy + int(95 * s)), (x0 + int(150 * s), self.oy + int(150 * s)), (30, 200, 240), -1)
        elif kind in ("black", "white"):
            world = np.full((wh, ww, 3), 0 if kind == "black" else 255, np.float32)
            self.noise = 0.7
        else:
            raise ValueError(kind)
        self.world = np.clip(world, 0, 255).astype(np.uint8)

    def frame(self, k):
        w, h = self.size
        s = w / 320.0
        dx, dy = self.pan(k)
        z = self.zoom(k)
        cx, cy = self.margin + w / 2 + dx * s, self.oy + h / 2 + dy * s
        m = np.float32([[z, 0, w / 2 - z * cx], [0, z, h / 2 - z * cy]])
        img = cv2.warpAffine(self.world, m, (w, h), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REFLECT)
        for p in self.players:
            x = (p[0] + p[2] * k - dx * s) % w
            cv2.rectangle(img, (int(x), int(p[1])), (int(x + p[3]), int(p[1] + p[4])), p[5], -1)
        if self.kind == "close":
            x = int(self.big[0] + 6 * s * np.sin(k / 7.0))
            cv2.ellipse(img, (x, int(h * 0.72)), (int(48 * s), int(75 * s)), 0, 0, 360, self.big[1], -1)
            cv2.circle(img, (x, int(h * 0.27)), int(27 * s), (110, 150, 205), -1)
            for i in range(-3, 4):
                cv2.line(img, (x + int(i * 12 * s), int(h * 0.45)), (x + int(i * 9 * s), h), (240, 240, 240), max(1, int(3 * s)))
        noise = self.rng.normal(0.0, self.noise, img.shape)
        return np.clip(img + noise, 0, 255).astype(np.uint8)


def shot(scene, n, start=0):
    return [scene.frame(start + k) for k in range(n)]


def cuts(*parts):
    """Join shots with hard cuts; returns (frames, [first frame of each new shot])."""
    frames, marks = [], []
    for part in parts:
        if frames:
            marks.append(len(frames))
        frames += part
    return frames, marks


def blend(a, b, alpha):
    return cv2.addWeighted(a, 1.0 - alpha, b, alpha, 0.0)


def dissolve(sa, sb, na, length, nb):
    """na pure A frames, ``length`` blended frames, nb pure B frames. Returns (frames, (start, end))."""
    frames = shot(sa, na)
    for k in range(1, length + 1):
        frames.append(blend(sa.frame(na + k - 1), sb.frame(k - 1), k / (length + 1)))
    frames += shot(sb, nb, length)
    return frames, (na, na + length - 1)


def through(sa, sb, na, n_out, hold, n_in, nb, colour=0):
    """A fades to a flat colour, holds, then B fades in. Returns (frames, (start, end))."""
    flat = np.full_like(sa.frame(0), colour)
    frames = shot(sa, na)
    frames += [blend(sa.frame(na + k - 1), flat, k / (n_out + 1)) for k in range(1, n_out + 1)]
    frames += [flat.copy() for _ in range(hold)]
    frames += [blend(flat, sb.frame(k - 1), k / (n_in + 1)) for k in range(1, n_in + 1)]
    frames += shot(sb, nb, n_in)
    return frames, (na, na + n_out + hold + n_in - 1)


def write_video(path: Path, frames, fps=25.0) -> Path:
    h, w = frames[0].shape[:2]
    writer = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"MJPG"), fps, (w, h))
    assert writer.isOpened()
    for frame in frames:
        writer.write(frame)
    writer.release()
    return path
