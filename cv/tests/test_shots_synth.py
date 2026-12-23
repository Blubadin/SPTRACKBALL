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


# -- perspective camera over one pitch, for "two cameras of the same stadium" ------------------------

_PX, _MX, _SX = 10, 180, 300  # pitch texture pixels per metre, side margin, stand half-width (m)
CAMERAS = {  # position (m), downward pitch and horizontal field of view (degrees)
    "main": ((52, -38, 20), -17.0, 42.0),
    "low": ((52, -28, 9), -9.0, 32.0),
    "end": ((20, -36, 18), -16.0, 38.0),
}


class Stadium:
    def __init__(self, seed):
        rng = np.random.default_rng(seed)

        def tex(h, w, cell, amp):
            return _noise_texture(rng, h, w, cell, amp)

        h, w = (68 + 20) * _PX, (105 + 2 * _MX) * _PX
        g = np.zeros((h, w, 3), np.float32)
        g[:] = (rng.uniform(30, 55), rng.uniform(105, 150), rng.uniform(40, 75))
        g += (((np.arange(w) // 55) % 2) * 2 - 1)[None, :, None] * rng.uniform(3, 9)
        g += tex(h, w, 6, 5) + tex(h, w, 60, 6)

        def at(x, y):
            return int((x + _MX) * _PX), int((y + 10) * _PX)

        white = (225, 235, 230)
        cv2.rectangle(g, at(0, 0), at(105, 68), white, 1, cv2.LINE_AA)
        cv2.line(g, at(52.5, 0), at(52.5, 68), white, 1, cv2.LINE_AA)
        cv2.circle(g, at(52.5, 34), int(9.15 * _PX), white, 1, cv2.LINE_AA)
        for x0, x1, x2 in ((0, 16.5, 5.5), (105, 88.5, 99.5)):
            cv2.rectangle(g, at(x0, 13.84), at(x1, 54.16), white, 1, cv2.LINE_AA)
            cv2.rectangle(g, at(x0, 24.84), at(x2, 43.16), white, 1, cv2.LINE_AA)
        h, w = 32 * 6, (105 + 2 * _SX) * 6
        stand = np.zeros((h, w, 3), np.float32) + rng.uniform(60, 110)
        for c in range(3):
            stand[:, :, c : c + 1] += tex(h, w, 3, 28)
        stand += tex(h, w, 3, 30) + tex(h, w, 70, 15)
        for x in range(0, w, int(rng.integers(60, 110))):
            cv2.line(stand, (x, 0), (x, h - 10), (120, 120, 120), 2)
        for y in (int(h * 0.35), int(h * 0.65)):
            cv2.rectangle(stand, (0, y), (w, y + 6), (70, 70, 75), -1)
        x = 0
        while x < w:  # advertising boards
            length = int(rng.integers(30, 70))
            colour = tuple(int(v) for v in rng.integers(0, 255, 3))
            cv2.rectangle(stand, (x, h - 9), (x + length, h), colour, -1)
            cv2.rectangle(stand, (x + 6, h - 6), (x + length - 8, h - 3), (240, 240, 240), -1)
            x += length
        self.pitch = np.clip(g, 0, 255).astype(np.uint8)
        self.stand = np.clip(stand, 0, 255).astype(np.uint8)
        hues = rng.choice(6, 2, replace=False)
        self.kits = [_hsv(int(k) * 30, 220, 210) for k in hues]
        self.start = np.c_[rng.uniform(5, 100, 22), rng.uniform(5, 63, 22)]
        self.speed = rng.normal(0, 3, (22, 2))


def _hsv(h, s, v):
    return tuple(int(c) for c in cv2.cvtColor(np.uint8([[[h, s, v]]]), cv2.COLOR_HSV2BGR)[0, 0])


class Camera:
    """A pinhole camera in a :class:`Stadium`. ``t0`` shifts the players to another moment."""

    def __init__(self, stadium, view="main", seed=0, size=SIZE, *, yaw=0.0, pan=0.0, t0=0, noise=3.0):
        self.st, self.size, self.noise = stadium, size, noise
        self.position, self.tilt, self.hfov = CAMERAS[view]
        self.yaw, self.pan, self.t0 = yaw, pan, t0
        self.rng = np.random.default_rng(seed + 999)

    def frame(self, k):
        w, h = self.size
        f = w / 2 / np.tan(np.radians(self.hfov / 2))
        ya, pi = np.radians(self.yaw + self.pan * k), np.radians(self.tilt)
        forward = np.array([np.sin(ya) * np.cos(pi), np.cos(ya) * np.cos(pi), np.sin(pi)])
        right = np.array([np.cos(ya), -np.sin(ya), 0.0])
        k_r = np.array([[f, 0, w / 2], [0, f, h / 2], [0, 0, 1]]) @ np.stack([right, np.cross(forward, right), forward])
        centre = np.array(self.position, float)

        def plane(origin, ex, ey):
            return np.c_[k_r @ ex, k_r @ ey, k_r @ (np.array(origin, float) - centre)]

        def project(x, y, z=0.0):
            return k_r @ (np.array([x, y, z]) - centre)

        stand = plane((-_SX, 80, 32), np.array([1 / 6, 0, 0]), np.array([0, 0, -1 / 6]))
        img = cv2.warpPerspective(self.st.stand, stand, (w, h), borderMode=cv2.BORDER_REPLICATE)
        ground = plane((-_MX, -10, 0), np.array([1 / _PX, 0, 0]), np.array([0, 1 / _PX, 0]))
        grass = cv2.warpPerspective(self.st.pitch, ground, (w, h), borderMode=cv2.BORDER_REPLICATE)
        foot = np.array([(q[0] / q[2], q[1] / q[2]) for q in (project(x, 80) for x in np.linspace(-300, 400, 8)) if q[2] > 1])
        line = np.polyfit(foot[:, 0], foot[:, 1], 1)
        below = np.arange(h)[:, None] >= np.clip(line[0] * np.arange(w) + line[1], 0, h)[None, :]
        img = np.ascontiguousarray(np.where(below[:, :, None], grass, img))
        t = (k + self.t0) / 25.0
        where = self.st.start + self.st.speed * t
        where = np.c_[np.abs(where[:, 0] % 210 - 105), np.abs(where[:, 1] % 136 - 68)]
        for i in np.argsort(-where[:, 1]):
            base, top = project(*where[i]), project(*where[i], 1.8)
            if base[2] < 2:
                continue
            x, y, height = base[0] / base[2], base[1] / base[2], base[1] / base[2] - top[1] / top[2]
            if -50 < x < w + 50:
                _figure(img, x, y, height, self.st.kits[i % 2], i + t * 8)
        noise = self.rng.normal(0, self.noise, (h, w, 1)) + self.rng.normal(0, self.noise * 0.6, img.shape)
        return np.clip(img + noise, 0, 255).astype(np.uint8)


def _figure(img, x, y, h, kit, phase):
    def at(dx, up):
        return int(round(x + dx)), int(round(y - h * up))

    thick, swing = max(1, int(h * 0.09)), np.sin(phase) * h * 0.17
    for q in (swing, -swing):
        cv2.line(img, at(0, 0.5), at(q, 0), (90, 120, 170), thick, cv2.LINE_AA)
    cv2.line(img, at(0, 0.55), at(0, 0.42), (235, 235, 235), max(1, int(h * 0.2)))
    axes = (max(1, int(round(h * 0.13))), max(1, int(round(h * 0.17))))
    cv2.ellipse(img, at(0, 0.68), axes, 0, 0, 360, kit, -1, cv2.LINE_AA)
    cv2.circle(img, at(0, 0.92), max(1, int(round(h * 0.075))), (110, 150, 205), -1, cv2.LINE_AA)


class CloseUp:
    """A moving close-up: a large player, the camera drifting over a blurred crowd and grass."""

    def __init__(self, stadium, seed=0, size=SIZE, *, kit=0):
        self.rng = np.random.default_rng(seed)
        rng, (w, h) = self.rng, size
        self.size, self.kit = size, stadium.kits[kit]
        back = np.zeros((h, w * 4, 3), np.float32) + 90
        for c in range(3):
            back[:, :, c : c + 1] += _noise_texture(rng, h, w * 4, h // 9, 35)
        back += _noise_texture(rng, h, w * 4, h // 9, 30)
        cut = int(h * 0.45)
        grass = stadium.pitch[300:320, 300:340].reshape(-1, 3).mean(axis=0)
        back[cut:] = grass + _noise_texture(rng, h, w * 4, h // 7, 6)[cut:]
        self.back = cv2.GaussianBlur(np.clip(back, 0, 255), (0, 0), h / 90).astype(np.uint8)
        self.x0, self.vx, self.ph = w * rng.uniform(0.4, 0.6), rng.uniform(-1, 1) * w * 0.15, rng.uniform(0, 6)

    def frame(self, k):
        (w, h), t = self.size, k / 25.0
        ox = int(w * 1.5 + self.vx * t * 2) % (3 * w)
        img = self.back[:, ox : ox + w].copy()
        x = self.x0 + np.sin(t * 2 + self.ph) * w * 0.04
        _figure(img, x, h * 1.4 + np.sin(t * 6) * h * 0.02, h * 1.6, self.kit, self.ph + t * 5)
        noise = self.rng.normal(0, 3.0, (h, w, 1)) + self.rng.normal(0, 1.8, img.shape)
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
