"""Render a viewer-format tracking JSON to plain files Blue can open: a multi-angle 3D replay MP4 and PNG diagrams.

Usage (needs numpy, opencv, PyAV, matplotlib, Pillow; e.g. the cv/.venv python):
    python render_replay_video.py --data <gsr_117093_5min.json> --out-dir <dir>
        [--size 1920x1080] [--fps 25] [--speed 0] [--max-seconds 90] [--start-s 0] [--smooth-s 0.6]
        [--stills 5,20,35] [--skip-video] [--skip-png]

Input: the data format of tools/viewer3d/README.md (a T30 tracks_pitch export can be converted to it).
Outputs: replay_3d.mp4 (H.264, yuv420p), heatmap_team_a.png, heatmap_team_b.png, team_shape.png.
--stills writes PNG previews of the given video times instead of the MP4.

The MP4 is a showcase of seven ~10-15 s segments: top-down tactical, broadcast side view, behind each goal, a low
orbiting 3/4 camera (with the team heatmap fading in), a 2x2 grid of four angles, and a top-down average-position /
team-shape segment. Tools (trails, hull + centroid, live team metrics, distance leaderboard, heatmap, average
positions) switch on one by one with a badge and a Thai/English caption. Cameras are interpolated (no jumps).
Frames are streamed straight to the encoder (memory-light).

LOCAL report files only: libx264 inside the PyAV wheel is GPL, so never distribute this encoding path or the MP4s
with the product (AGENTS.md rules 8 and 12). Missing x/y are UNKNOWN: the entity is not drawn for that frame
(never at 0). Ball / passes / possession are only drawn if the data has a ball; otherwise a "needs ball data"
badge is shown. Distances and shape numbers are estimates from the positions.
"""

from __future__ import annotations

import argparse
import json
import math
import os
from pathlib import Path
from typing import Any

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

FONT_REG = Path(r"C:\Windows\Fonts\tahoma.ttf")
FONT_BOLD = Path(r"C:\Windows\Fonts\tahomabd.ttf")
# BGR colours for cv2; RGB for matplotlib/PIL below
COL_RGB = {"a": (255, 255, 255), "b": (47, 111, 228), "gk": (224, 64, 251), "ref": (255, 212, 0), "other": (138, 143, 152)}
HULL_RGB = {"a": (242, 242, 242), "b": (77, 141, 255)}
SIGMA_M = 2.5


def bgr(rgb: tuple[int, int, int]) -> tuple[int, int, int]:
    return (rgb[2], rgb[1], rgb[0])


# ------------------------------------------------------------------ data
class Model:
    def __init__(self, data: dict[str, Any]) -> None:
        self.fps = float(data["fps"])
        self.L = float(data["pitch"]["length"])
        self.W = float(data["pitch"]["width"])
        self.pitch_status = data["pitch"].get("status", "assumed")
        self.source = str(data.get("source", ""))
        self.team_names = {k: (data.get("teams", {}).get(k, {}) or {}).get("name", "") for k in ("a", "b")}
        frames = data["frames"]
        self.f0 = min(fr["f"] for fr in frames)
        n_total = max(fr["f"] for fr in frames) - self.f0 + 1
        self.N = n_total
        self.players: dict[str, dict[str, Any]] = {}
        for fr in frames:
            n = fr["f"] - self.f0
            for p in fr["players"]:
                team = p.get("team") if p.get("team") in ("a", "b") else None
                key = f"{team or '?'}:{p['id']}"
                rec = self.players.get(key)
                if rec is None:
                    rec = self.players[key] = {
                        "key": key, "id": p["id"], "team": team, "role": p.get("role", "other"),
                        "label": str(p.get("label", p["id"])),
                        "x": np.full(n_total, np.nan, np.float64), "y": np.full(n_total, np.nan, np.float64),
                    }
                if "x" in p and "y" in p:
                    rec["x"][n] = p["x"]
                    rec["y"][n] = p["y"]
        self.ball: np.ndarray | None = None   # (N, 3) x, y, z with NaN = UNKNOWN; None when the file has no ball
        if any("ball" in fr for fr in frames):
            self.ball = np.full((n_total, 3), np.nan)
            for fr in frames:
                b = fr.get("ball")
                if isinstance(b, dict) and "x" in b and "y" in b:
                    self.ball[fr["f"] - self.f0] = (b["x"], b["y"], b.get("z", 0.0))

    def ball_at(self, pos: float) -> tuple[float, float, float] | None:
        if self.ball is None:
            return None
        n = int(round(pos))
        if n < 0 or n >= self.N or np.isnan(self.ball[n, 0]):
            return None
        return (float(self.ball[n, 0]), float(self.ball[n, 1]), float(self.ball[n, 2]))

    @staticmethod
    def smooth(a: np.ndarray, win: int) -> np.ndarray:
        """NaN-aware centred moving average; keeps NaN where the raw value is NaN."""
        if win <= 1:
            return a.copy()
        ok = ~np.isnan(a)
        v = np.where(ok, a, 0.0)
        cs = np.concatenate([[0.0], np.cumsum(v)])
        cc = np.concatenate([[0], np.cumsum(ok.astype(np.int64))])
        n = len(a)
        idx = np.arange(n)
        lo = np.maximum(0, idx - win // 2)
        hi = np.minimum(n, idx + win // 2 + 1)
        cnt = cc[hi] - cc[lo]
        out = (cs[hi] - cs[lo]) / np.maximum(cnt, 1)
        out[~ok] = np.nan
        return out

    def apply_smoothing(self, seconds: float) -> None:
        win = int(round(seconds * self.fps)) | 1 if seconds > 0 else 1
        for rec in self.players.values():
            rec["sx"] = self.smooth(rec["x"], win)
            rec["sy"] = self.smooth(rec["y"], win)

    def at(self, rec: dict[str, Any], pos: float) -> tuple[float, float] | None:
        n0 = int(math.floor(pos))
        fr = pos - n0
        n1 = min(self.N - 1, n0 + 1)
        if n0 < 0 or n0 >= self.N:
            return None
        x0, y0, x1, y1 = rec["sx"][n0], rec["sy"][n0], rec["sx"][n1], rec["sy"][n1]
        o0, o1 = not np.isnan(x0), not np.isnan(x1)
        if o0 and o1:
            return (x0 + (x1 - x0) * fr, y0 + (y1 - y0) * fr)
        if o0 and fr < 0.5:
            return (x0, y0)
        if o1 and fr >= 0.5:
            return (x1, y1)
        return None


def colour_key(rec: dict[str, Any]) -> str:
    if rec["role"] == "goalkeeper":
        return "gk"
    if rec["role"] == "referee":
        return "ref"
    if rec["role"] == "player" and rec["team"] in ("a", "b"):
        return rec["team"]
    return "other"


# ------------------------------------------------------------------ pitch geometry (domain coordinates, metres)
def arc(cx: float, cy: float, r: float, a0: float, a1: float, steps: int = 48) -> list[tuple[float, float]]:
    return [(cx + r * math.cos(a0 + (a1 - a0) * i / steps), cy + r * math.sin(a0 + (a1 - a0) * i / steps)) for i in range(steps + 1)]


def pitch_polylines(L: float, W: float) -> list[list[tuple[float, float]]]:
    cy = W / 2
    out: list[list[tuple[float, float]]] = [
        [(0, 0), (L, 0), (L, W), (0, W), (0, 0)],
        [(L / 2, 0), (L / 2, W)],
        arc(L / 2, cy, 9.15, 0, 2 * math.pi, 72),
    ]
    th = math.acos((16.5 - 11) / 9.15)
    for x0, d in ((0.0, 1), (L, -1)):
        out.append([(x0, cy - 20.16), (x0 + d * 16.5, cy - 20.16), (x0 + d * 16.5, cy + 20.16), (x0, cy + 20.16)])
        out.append([(x0, cy - 9.16), (x0 + d * 5.5, cy - 9.16), (x0 + d * 5.5, cy + 9.16), (x0, cy + 9.16)])
        a0, a1 = (-th, th) if d > 0 else (math.pi - th, math.pi + th)
        out.append(arc(x0 + d * 11, cy, 9.15, a0, a1, 24))
    out += [arc(0, 0, 1, 0, math.pi / 2, 8), arc(L, 0, 1, math.pi / 2, math.pi, 8),
            arc(L, W, 1, math.pi, 1.5 * math.pi, 8), arc(0, W, 1, 1.5 * math.pi, 2 * math.pi, 8)]
    return out


def densify(pts: list[tuple[float, float]], step: float = 1.5) -> np.ndarray:
    out: list[tuple[float, float]] = []
    for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
        n = max(1, int(math.hypot(x1 - x0, y1 - y0) / step))
        out += [(x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * i / n) for i in range(n)]
    out.append(pts[-1])
    return np.array(out)


def convex_hull(pts: np.ndarray) -> np.ndarray:
    p = sorted(map(tuple, pts.tolist()))
    if len(p) < 3:
        return np.array(p)

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lo: list = []
    for q in p:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], q) <= 0:
            lo.pop()
        lo.append(q)
    up: list = []
    for q in reversed(p):
        while len(up) >= 2 and cross(up[-2], up[-1], q) <= 0:
            up.pop()
        up.append(q)
    return np.array(lo[:-1] + up[:-1])


# ------------------------------------------------------------------ perspective camera
class Camera:
    def __init__(self, pos, target, fov_deg: float, w: int, h: int) -> None:
        self.pos = np.array(pos, float)
        fwd = np.array(target, float) - self.pos
        self.fwd = fwd / np.linalg.norm(fwd)
        right = np.cross(self.fwd, [0, 1, 0])
        self.right = right / np.linalg.norm(right)
        self.up = np.cross(self.right, self.fwd)
        self.f = (w / 2) / math.tan(math.radians(fov_deg) / 2)
        self.w, self.h = w, h

    def project(self, P: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        d = np.atleast_2d(P) - self.pos
        xc, yc, zc = d @ self.right, d @ self.up, d @ self.fwd
        zs = np.maximum(zc, 0.05)
        return np.stack([self.w / 2 + self.f * xc / zs, self.h / 2 - self.f * yc / zs], axis=1), zc


def world(x: float, y: float, up: float, L: float, W: float) -> np.ndarray:
    return np.array([x - L / 2, up, y - W / 2])


# ------------------------------------------------------------------ derived numbers (distance, running averages, team metrics)
def compute_distance(m: Model) -> None:
    """Cumulative distance per player in metres (estimate): 1 s smoothing, gaps and steps above 12 m/s skipped."""
    win = int(round(m.fps)) | 1
    max_step = 12.0 / m.fps
    for rec in m.players.values():
        sx, sy = m.smooth(rec["x"], win), m.smooth(rec["y"], win)
        step = np.hypot(np.diff(sx), np.diff(sy))
        step = np.where(np.isnan(step) | (step > max_step), 0.0, step)
        rec["cum"] = np.concatenate([[0.0], np.cumsum(step)])
        ok = ~np.isnan(rec["x"])
        rec["cs_x"] = np.concatenate([[0.0], np.cumsum(np.where(ok, rec["x"], 0.0))])
        rec["cs_y"] = np.concatenate([[0.0], np.cumsum(np.where(ok, rec["y"], 0.0))])
        rec["cs_n"] = np.concatenate([[0], np.cumsum(ok.astype(np.int64))])


def hull_area(hp: np.ndarray) -> float:
    if len(hp) < 3:
        return float("nan")
    x, y = hp[:, 0], hp[:, 1]
    return 0.5 * abs(float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))))


def team_metrics(pts: list[tuple[float, float]]) -> dict[str, float] | None:
    if len(pts) < 3:
        return None
    a = np.array(pts)
    cen = a.mean(axis=0)
    hp = convex_hull(a)
    return {"cx": float(cen[0]), "cy": float(cen[1]), "w": float(a[:, 1].max() - a[:, 1].min()), "l": float(a[:, 0].max() - a[:, 0].min()),
            "compact": float(np.hypot(a[:, 0] - cen[0], a[:, 1] - cen[1]).mean()), "area": hull_area(hp), "n": len(pts), "hull": hp}


# ------------------------------------------------------------------ cameras and the showcase timeline
FOV_H = 55.0
TRANS = 1.4          # seconds of smooth camera blending at the start of each segment
SEGMENTS = [         # key, weight(s at 90 s), EN label, TH label
    ("top", 12, "Top-down tactical", "มุมบน (แทคติก)"),
    ("broadcast", 15, "Broadcast side view (main stand)", "มุมข้างสนาม (อัฒจันทร์หลัก)"),
    ("goal1", 11, "Behind goal G1", "หลังประตู G1"),
    ("goal2", 11, "Behind goal G2", "หลังประตู G2"),
    ("orbit", 15, "Low 3/4 orbit camera + heatmap", "กล้องวนมุมต่ำ + ฮีตแมป"),
    ("grid", 13, "Four angles at once", "สี่มุมพร้อมกัน"),
    ("shape", 13, "Top-down: average positions and team shape", "มุมบน: ตำแหน่งเฉลี่ยและรูปทรงทีม"),
]
# tool toggles (seconds at a 90 s video): key, time on, EN, TH, EN caption, TH caption
TOOLS = [
    ("trails", 3.0, "Player trails", "เส้นทางผู้เล่น", "Trails: each player's path over the last 4 s of play", "เส้นทาง: ทางเดินของผู้เล่นแต่ละคนใน 4 วินาทีล่าสุด"),
    ("hull", 14.0, "Team hull + centroid", "รูปทรงทีม + จุดศูนย์กลาง", "Convex hull of the outfield players; dot = team centroid", "เปลือกนูนของผู้เล่นในสนาม จุด = จุดศูนย์กลางทีม"),
    ("metrics", 17.0, "Live team metrics", "สถิติทีมแบบสด", "Width, length, compactness and hull area, updated every frame", "ความกว้าง ความยาว ความกระชับ และพื้นที่ อัปเดตทุกเฟรม"),
    ("dist", 29.0, "Distance leaderboard (estimated)", "ระยะวิ่ง (ประมาณการ)", "Top 5 distance covered so far, estimated from smoothed positions", "5 อันดับระยะวิ่งสะสม ประมาณการจากตำแหน่งที่เฉลี่ยแล้ว"),
    ("heat", 51.0, "Team heatmap", "ฮีตแมปทีม", "Where each team spent its time (KDE, 1 m grid, all frames)", "ทีมใช้เวลาอยู่ตรงไหนของสนาม (KDE กริด 1 ม. ทุกเฟรม)"),
    ("avg", 78.0, "Average positions", "ตำแหน่งเฉลี่ย", "Running average position of every player and the resulting team shape", "ตำแหน่งเฉลี่ยสะสมของผู้เล่นทุกคน และรูปทรงทีมที่ได้"),
]


def wrap_angle(a: float) -> float:
    return (a + math.pi) % (2 * math.pi) - math.pi


def smooth01(u: float) -> float:
    u = min(1.0, max(0.0, u))
    return u * u * (3 - 2 * u)


def cam_params(key: str, u: float, L: float, W: float) -> dict[str, Any]:
    """Spherical camera parameters at local progress u (0..1) of a segment."""
    if key == "top":
        return dict(theta=0.0, phi=0.012, r=L * 1.2, target=np.array([0.0, 0.0, 0.0]))
    if key == "broadcast":
        return dict(theta=0.0, phi=0.95, r=L * 1.25, target=np.array([0.0, 0.0, 0.0]))
    if key == "goal1":
        return dict(theta=-math.pi / 2, phi=1.28, r=L * 0.62, target=np.array([-L * 0.2, 0.0, 0.0]))
    if key == "goal2":
        return dict(theta=math.pi / 2, phi=1.28, r=L * 0.62, target=np.array([L * 0.2, 0.0, 0.0]))
    if key == "orbit":
        return dict(theta=math.radians(300) * u, phi=1.17, r=L * 1.2, target=np.array([0.0, 0.0, 0.0]))
    return cam_params("top", u, L, W)   # "shape"


def blend_params(p0: dict[str, Any], p1: dict[str, Any], e: float) -> dict[str, Any]:
    return dict(theta=p0["theta"] + wrap_angle(p1["theta"] - p0["theta"]) * e, phi=p0["phi"] + (p1["phi"] - p0["phi"]) * e,
                r=p0["r"] + (p1["r"] - p0["r"]) * e, target=p0["target"] + (p1["target"] - p0["target"]) * e)


def make_camera(p: dict[str, Any], w: int, h: int) -> Camera:
    sp = math.sin(p["phi"])
    pos = p["target"] + p["r"] * np.array([sp * math.sin(p["theta"]), math.cos(p["phi"]), sp * math.cos(p["theta"])])
    return Camera(pos, p["target"], FOV_H, w, h)


def heat_texture(m: Model, team: str) -> tuple[np.ndarray, np.ndarray]:
    """Premultiplied BGR float32 texture (4 px per metre, pitch y = row) and alpha, same colour ramp as the viewer."""
    g = kde_grid(m, team)
    g = g / g.max()
    tw, th = int(m.L * 4), int(m.W * 4)
    g = np.clip(cv2.resize(g.astype(np.float32), (int(math.ceil(m.L)) * 4, int(math.ceil(m.W)) * 4), interpolation=cv2.INTER_CUBIC), 0, 1)[:th, :tw]
    stops = ([(0, (255, 240, 120)), (0.5, (255, 150, 30)), (1, (220, 20, 20))] if team == "a"
             else [(0, (120, 240, 255)), (0.5, (60, 130, 255)), (1, (120, 30, 220))])
    xs = [s[0] for s in stops]
    rgb = np.stack([np.interp(g, xs, [s[1][c] for s in stops]) for c in range(3)], axis=-1).astype(np.float32)
    alpha = np.where(g < 0.02, 0.0, np.minimum(0.78, 0.15 + g * 0.75)).astype(np.float32)
    return (rgb[..., ::-1] * alpha[..., None]).astype(np.float32), alpha


class FrameData:
    """Everything that depends only on the data time (shared by all viewports of a frame)."""

    def __init__(self, m: Model, pos: float, trail_s: float, n_trail: int = 14) -> None:
        self.pos = pos
        self.idx = int(min(m.N - 1, max(0, round(pos))))
        self.located: list[tuple[dict[str, Any], tuple[float, float]]] = []
        self.cur: dict[str, list[tuple[float, float]]] = {"a": [], "b": []}
        for rec in m.players.values():
            p = m.at(rec, pos)
            if p is None:
                continue
            self.located.append((rec, p))
            if rec["team"] in ("a", "b") and rec["role"] == "player":
                self.cur[rec["team"]].append(p)
        self.metrics = {tm: team_metrics(self.cur[tm]) for tm in ("a", "b")}
        self.trails: dict[str, list[tuple[float, float] | None]] = {}
        for rec, _ in self.located:
            self.trails[rec["key"]] = [m.at(rec, pos - i * trail_s * m.fps / n_trail) if pos - i * trail_s * m.fps / n_trail >= 0 else None for i in range(n_trail + 1)]
        self.avg: dict[str, tuple[float, float] | None] = {}
        for rec in m.players.values():
            n = rec["cs_n"][self.idx + 1]
            self.avg[rec["key"]] = (rec["cs_x"][self.idx + 1] / n, rec["cs_y"][self.idx + 1] / n) if n >= 5 else None
        self.ball = None
        if m.ball is not None:
            b = m.ball_at(pos)
            self.ball = b


def draw_polyline(img: np.ndarray, px: np.ndarray, ok: np.ndarray, colour, thick: int) -> None:
    run: list[np.ndarray] = []
    for p, o in zip(px, ok):
        if o:
            run.append(p)
        else:
            if len(run) > 1:
                cv2.polylines(img, [np.array(run).astype(np.int32)], False, colour, thick, cv2.LINE_AA)
            run = []
    if len(run) > 1:
        cv2.polylines(img, [np.array(run).astype(np.int32)], False, colour, thick, cv2.LINE_AA)


GRASS = ((52, 139, 64), (47, 125, 58))   # BGR


def draw_scene(m: Model, fd: FrameData, cam: Camera, st: dict[str, Any], texts: list, ox: int, oy: int, small: bool, cache: dict) -> np.ndarray:
    """Render one viewport into its own contiguous BGR buffer. Text goes to ``texts`` (drawn later with PIL)."""
    w, h, L, W = cam.w, cam.h, m.L, m.W
    sc = 0.62 if small else 1.0
    img = np.empty((h, w, 3), np.uint8)
    img[:] = (30, 44, 22)
    for s in range(14):
        x0, x1 = L * s / 14, L * (s + 1) / 14
        quad = np.stack([world(x0, 0, 0, L, W), world(x1, 0, 0, L, W), world(x1, W, 0, L, W), world(x0, W, 0, L, W)])
        poly, zc = cam.project(quad)
        if (zc > 0.5).all():
            cv2.fillConvexPoly(img, poly.astype(np.int32), GRASS[s % 2], cv2.LINE_AA)
    # heatmap (warped onto the pitch plane)
    if st.get("heat_alpha", 0) > 0.01 and st.get("heat_team"):
        tex, alpha = cache["heat"][st["heat_team"]]
        th, tw = alpha.shape
        corners, zc = cam.project(np.stack([world(0, 0, 0.0, L, W), world(L, 0, 0.0, L, W), world(L, W, 0.0, L, W), world(0, W, 0.0, L, W)]))
        if (zc > 0.5).all():
            Hm = cv2.getPerspectiveTransform(np.float32([[0, 0], [tw, 0], [tw, th], [0, th]]), corners.astype(np.float32))
            rgba = np.dstack([tex, alpha])
            wr = cv2.warpPerspective(rgba, Hm, (w, h), flags=cv2.INTER_LINEAR, borderValue=(0, 0, 0, 0))
            a = wr[..., 3:4] * st["heat_alpha"]
            img[:] = np.clip(img.astype(np.float32) * (1 - a) + wr[..., :3] * st["heat_alpha"], 0, 255).astype(np.uint8)
    # markings and goals
    for pl in cache["lines"]:
        px, zc = cam.project(np.stack([world(x, y, 0.0, L, W) for x, y in pl]))
        draw_polyline(img, px, zc > 0.5, (255, 255, 255), max(1, int(2 * sc)))
    for gx in (0.0, L):
        pts = [(gx, W / 2 - 3.66, 0), (gx, W / 2 - 3.66, 2.44), (gx, W / 2 + 3.66, 2.44), (gx, W / 2 + 3.66, 0)]
        px, zc = cam.project(np.stack([world(x, y, z, L, W) for x, y, z in pts]))
        draw_polyline(img, px, zc > 0.5, (245, 245, 245), max(1, int(3 * sc)))
    # trails
    if st.get("trails", 0) > 0:
        fade = st["trails"]
        for rec, _ in fd.located:
            col = np.array(bgr(COL_RGB[colour_key(rec)]), float)
            pts = fd.trails[rec["key"]]
            for i in range(len(pts) - 1):
                if pts[i] is None or pts[i + 1] is None:
                    continue
                pa = cam.project(world(pts[i][0], pts[i][1], 0.05, L, W))[0][0]
                pb = cam.project(world(pts[i + 1][0], pts[i + 1][1], 0.05, L, W))[0][0]
                f = (1 - i / (len(pts) - 1)) * fade
                c = tuple(int(v) for v in (np.array(GRASS[0]) * (1 - 0.85 * f) + col * 0.85 * f))
                cv2.line(img, tuple(pa.astype(int)), tuple(pb.astype(int)), c, max(1, int(2.2 * sc)), cv2.LINE_AA)
    # hulls + centroids
    if st.get("hull", 0) > 0:
        ov = img.copy()
        for tm in ("a", "b"):
            mt = fd.metrics[tm]
            if mt is None:
                continue
            poly = cam.project(np.stack([world(x, y, 0.06, L, W) for x, y in mt["hull"]]))[0].astype(np.int32)
            cv2.fillConvexPoly(ov, poly, bgr(HULL_RGB[tm]), cv2.LINE_AA)
        img = cv2.addWeighted(ov, 0.24 * st["hull"], img, 1 - 0.24 * st["hull"], 0)
        for tm in ("a", "b"):
            mt = fd.metrics[tm]
            if mt is None:
                continue
            poly = cam.project(np.stack([world(x, y, 0.07, L, W) for x, y in mt["hull"]]))[0].astype(np.int32)
            cv2.polylines(img, [poly], True, bgr(HULL_RGB[tm]), max(1, int(2.5 * sc)), cv2.LINE_AA)
            c = cam.project(world(mt["cx"], mt["cy"], 0.1, L, W))[0][0].astype(int)
            cv2.circle(img, tuple(c), int(9 * sc), bgr(HULL_RGB[tm]), -1, cv2.LINE_AA)
            cv2.circle(img, tuple(c), int(9 * sc), (0, 0, 0), max(1, int(2 * sc)), cv2.LINE_AA)
    # players, far to near
    labels = []
    order = sorted(fd.located, key=lambda rp: -cam.project(world(rp[1][0], rp[1][1], 0, L, W))[1][0])
    for rec, p in order:
        ck = colour_key(rec)
        foot, zc = cam.project(world(p[0], p[1], 0.0, L, W))
        head, _ = cam.project(world(p[0], p[1], 1.8, L, W))
        foot, head = foot[0], head[0]
        if zc[0] < 0.5:
            continue
        rpx = max(3.0 * sc + 1, 0.3 * cam.f / zc[0])
        if rec["role"] != "referee":
            rc = bgr(COL_RGB[rec["team"]]) if rec["team"] in ("a", "b") else bgr(COL_RGB["other"])
            cv2.ellipse(img, tuple(foot.astype(int)), (int(rpx * 1.7), max(1, int(rpx * 0.6))), 0, 0, 360, rc, max(1, int(2 * sc)), cv2.LINE_AA)
        dist = max(1.0, float(np.linalg.norm(foot - head)))
        top = head + (foot - head) * (rpx / dist)
        bot = foot + (head - foot) * (rpx / dist)
        cv2.line(img, tuple(bot.astype(int)), tuple(top.astype(int)), (15, 15, 15), int(rpx * 2 + 3), cv2.LINE_AA)
        cv2.line(img, tuple(bot.astype(int)), tuple(top.astype(int)), bgr(COL_RGB[ck]), int(rpx * 2), cv2.LINE_AA)
        labels.append((rec["label"], float(head[0]), float(head[1] - rpx * 1.4 - 8 * sc)))
    if fd.ball is not None:
        bp, bz = cam.project(world(fd.ball[0], fd.ball[1], max(0.0, fd.ball[2]), L, W))
        cv2.circle(img, tuple(bp[0].astype(int)), max(3, int(0.3 * cam.f / max(bz[0], 1))), (255, 255, 255), -1, cv2.LINE_AA)
    # average positions overlay (running mean over data so far)
    if st.get("avg", 0) > 0:
        ov = img.copy()
        for tm in ("a", "b"):
            pts = [fd.avg[r["key"]] for r in m.players.values() if r["team"] == tm and r["role"] == "player" and fd.avg[r["key"]] is not None]
            if len(pts) >= 3:
                hp = convex_hull(np.array(pts))
                poly = cam.project(np.stack([world(x, y, 0.09, L, W) for x, y in hp]))[0].astype(np.int32)
                cv2.fillConvexPoly(ov, poly, bgr(HULL_RGB[tm]), cv2.LINE_AA)
        img = cv2.addWeighted(ov, 0.2 * st["avg"], img, 1 - 0.2 * st["avg"], 0)
        for rec in m.players.values():
            a = fd.avg[rec["key"]]
            if a is None or rec["team"] not in ("a", "b"):
                continue
            px, zc = cam.project(world(a[0], a[1], 0.12, L, W))
            c = tuple(px[0].astype(int))
            rr = int(15 * sc)
            cv2.circle(img, c, rr, bgr(COL_RGB[colour_key(rec)]), -1, cv2.LINE_AA)
            cv2.circle(img, c, rr, (0, 0, 0), max(1, int(2 * sc)), cv2.LINE_AA)
            labels.append((rec["label"], float(c[0]), float(c[1])))
    if st.get("labels", True):
        for text, lx, ly in labels:
            texts.append(("lab", ox + lx, oy + ly, text, (255, 255, 255)))
    return img


def fmt_tc(sec: float) -> str:
    return f"{int(sec // 60)}:{sec % 60:04.1f}"


def render_video(m: Model, out: Path, size: tuple[int, int], speed: float, max_seconds: float, start_s: float, trail_s: float, fps_out: int,
                 stills: list[float] | None = None) -> dict[str, Any]:
    import av

    W_, H_ = size
    k = W_ / 1920
    S = lambda v: int(round(v * k))   # noqa: E731  scale 1080p design units
    top_h, panel_w = S(104), S(470)
    vw, vh = W_ - panel_w, H_ - top_h
    L, Wd = m.L, m.W
    compute_distance(m)
    cache: dict[str, Any] = {"lines": [densify(p) for p in pitch_polylines(L, Wd)], "heat": {tm: heat_texture(m, tm) for tm in ("a", "b")}}
    fonts = {
        "title": ImageFont.truetype(str(FONT_BOLD), S(30)), "seg": ImageFont.truetype(str(FONT_BOLD), S(26)), "time": ImageFont.truetype(str(FONT_BOLD), S(38)),
        "mid": ImageFont.truetype(str(FONT_REG), S(21)), "midb": ImageFont.truetype(str(FONT_BOLD), S(21)), "small": ImageFont.truetype(str(FONT_REG), S(17)),
        "lab": ImageFont.truetype(str(FONT_BOLD), S(15)), "cap": ImageFont.truetype(str(FONT_BOLD), S(24)), "tiny": ImageFont.truetype(str(FONT_REG), S(13)),
        "grid": ImageFont.truetype(str(FONT_BOLD), S(18)),
    }

    video_s = min(max_seconds, (m.N / m.fps - start_s) / speed)
    n_frames = int(video_s * fps_out)
    tscale = video_s / 90.0
    wsum = sum(s[1] for s in SEGMENTS)
    bounds, acc = [], 0.0
    for key, wgt, en, th in SEGMENTS:
        bounds.append((acc, acc + video_s * wgt / wsum, key, en, th))
        acc += video_s * wgt / wsum
    tools = [(key, t0 * tscale, en, th, cen, cth) for key, t0, en, th, cen, cth in TOOLS]
    tool_on = {key: t0 for key, t0, *_ in tools}

    def seg_at(t: float) -> int:
        for i, b in enumerate(bounds):
            if t < b[1]:
                return i
        return len(bounds) - 1

    def single_params(i: int, t: float) -> dict[str, Any]:
        b = bounds[i]
        u = (t - b[0]) / max(1e-6, b[1] - b[0])
        cur = cam_params(b[2], u, L, Wd)
        if i > 0 and (t - b[0]) < TRANS:
            pb = bounds[i - 1]
            prev = cam_params(pb[2], 1.0, L, Wd)
            return blend_params(prev, cur, smooth01((t - b[0]) / TRANS))
        return cur

    def style_at(t: float, i: int) -> dict[str, Any]:
        key = bounds[i][2]
        st: dict[str, Any] = {"labels": True}
        st["trails"] = smooth01((t - tool_on["trails"]) / 0.8)
        st["hull"] = smooth01((t - tool_on["hull"]) / 0.8)
        if key == "orbit":
            b = bounds[i]
            u = (t - b[0]) / (b[1] - b[0])
            st["heat_alpha"] = smooth01((t - b[0]) / 2.5) * (1 - smooth01((t - (b[1] - 1.5)) / 1.5))
            st["heat_team"] = "a" if u < 0.5 else "b"
            if abs(u - 0.5) < 0.04:   # brief dip while the team switches
                st["heat_alpha"] *= abs(u - 0.5) / 0.04
        if key == "shape":
            st["avg"] = smooth01((t - bounds[i][0]) / 1.2)
        return st

    out.parent.mkdir(parents=True, exist_ok=True)
    container = stream = None
    if not stills:
        container = av.open(str(out), mode="w")
        stream = container.add_stream("libx264", rate=fps_out)
        stream.width, stream.height, stream.pix_fmt = W_, H_, "yuv420p"
        stream.options = {"crf": "19", "preset": "medium"}
    grid_views = ["top", "broadcast", "goal1", "goal2"]
    grid_labels = {"top": "Top-down / มุมบน", "broadcast": "Broadcast / มุมข้างสนาม", "goal1": "Behind G1 / หลังประตู G1", "goal2": "Behind G2 / หลังประตู G2"}
    start_pos = start_s * m.fps
    step_samples = speed * m.fps / fps_out

    frame_list = sorted({min(n_frames - 1, int(st_ * fps_out)) for st_ in stills}) if stills else range(n_frames)
    for kf in frame_list:
        t = kf / fps_out
        pos = start_pos + kf * step_samples
        fd = FrameData(m, pos, trail_s)
        i = seg_at(t)
        key = bounds[i][2]
        st = style_at(t, i)
        texts: list = []
        frame = np.zeros((H_, W_, 3), np.uint8)
        frame[:] = (20, 16, 12)

        def single(params, tl):
            return draw_scene(m, fd, make_camera(params, vw, vh), st, tl, 0, top_h, False, cache)

        if key == "grid":
            hw, hh = vw // 2, vh // 2
            view = np.zeros((vh, vw, 3), np.uint8)
            for gi, gk in enumerate(grid_views):
                gx, gy = (gi % 2) * hw, (gi // 2) * hh
                view[gy : gy + hh, gx : gx + hw] = draw_scene(m, fd, make_camera(cam_params(gk, 0.0, L, Wd), hw, hh), st, texts, gx, top_h + gy, True, cache)
            cv2.line(view, (hw, 0), (hw, vh), (20, 16, 12), 4)
            cv2.line(view, (0, hh), (vw, hh), (20, 16, 12), 4)
            tt = t - bounds[i][0]
            dur = bounds[i][1] - bounds[i][0]
            scratch: list = []
            fading = False
            if tt < TRANS and i > 0:                  # cross-fade from the previous single camera
                other = single(cam_params(bounds[i - 1][2], 1.0, L, Wd), scratch)
                a = smooth01(tt / TRANS)
                view = cv2.addWeighted(other, 1 - a, view, a, 0)
                fading = True
            elif dur - tt < TRANS and i + 1 < len(bounds):   # cross-fade into the next segment's first camera
                other = single(cam_params(bounds[i + 1][2], 0.0, L, Wd), scratch)
                a = smooth01((dur - tt) / TRANS)
                view = cv2.addWeighted(other, 1 - a, view, a, 0)
                fading = True
            if fading:
                texts = []                           # no player labels while cross-fading (avoids pops)
            else:
                for gi, gk in enumerate(grid_views):
                    gx, gy = (gi % 2) * hw, (gi // 2) * hh
                    texts.append(("grid", gx + 14, top_h + gy + 10, grid_labels[gk], (255, 255, 255)))
            frame[top_h:, :vw] = view
        else:
            frame[top_h:, :vw] = single(single_params(i, t), texts)

        if st.get("heat_alpha", 0) > 0.05:
            texts.append(("grid", vw - S(400), top_h + S(12), f"Heatmap: Team {st['heat_team'].upper()}  |  ฮีตแมป: ทีม {st['heat_team'].upper()}", (255, 255, 255)))
        # ---- HUD (shapes with cv2, then text with PIL)
        cv2.rectangle(frame, (0, 0), (W_, top_h), (20, 16, 12), -1)
        panel = frame[top_h:, vw:]
        panel[:] = (28, 22, 18)
        cv2.line(frame, (vw, top_h), (vw, H_), (60, 50, 44), 2)
        # tool chips (left of the view) and the caption bar for the most recently enabled tool
        chip_y = top_h + S(14)
        chips = [tl for tl in tools if t >= tl[1]] if key != "grid" else []   # hidden in the 2x2 grid (the tiles need the room)
        ball_note = m.ball is None
        ov = frame.copy()
        for ci in range(len(chips) + (0 if key == "grid" else 1)):
            y = chip_y + ci * S(36)
            cv2.rectangle(ov, (S(14), y), (S(14) + S(470), y + S(30)), (24, 18, 14), -1)
        frame = cv2.addWeighted(ov, 0.72, frame, 0.28, 0)       # only the rectangles differ between ov and frame
        cap = None
        for tkey, t0, en, th, cen, cth in tools:
            if 0 <= t - t0 < 6.5:
                cap = (cen, cth, smooth01((t - t0) / 0.5) * (1 - smooth01((t - t0 - 5.5) / 1.0)))
        if cap and cap[2] > 0.01:
            ov = frame.copy()
            cv2.rectangle(ov, (S(14), top_h + vh - S(96)), (vw - S(14), top_h + vh - S(14)), (24, 18, 14), -1)
            frame = cv2.addWeighted(ov, 0.75 * cap[2], frame, 1 - 0.75 * cap[2], 0)
        for ci in range(len(chips)):
            cv2.circle(frame, (S(30), chip_y + ci * S(36) + S(15)), S(7), (140, 220, 110), -1, cv2.LINE_AA)

        # live metrics / leaderboard cards in the panel
        px0 = vw + S(18)
        pil = Image.fromarray(cv2.cvtColor(frame, cv2.COLOR_BGR2RGB))
        d = ImageDraw.Draw(pil)
        d.text((S(18), S(6)), "SPTRACKBALL 3D replay  |  ทบทวนแมตช์ 3 มิติ", font=fonts["title"], fill=(255, 255, 255))
        d.text((S(18), S(46)), f"{bounds[i][3]}  |  {bounds[i][4]}", font=fonts["seg"], fill=(120, 220, 160))
        d.text((S(18), S(80)), f"segment {i + 1}/{len(bounds)}  |  ช่วงที่ {i + 1}/{len(bounds)}   -   replay speed x{speed:g}  |  ความเร็วเล่นซ้ำ x{speed:g}", font=fonts["small"], fill=(160, 172, 184))
        tcs = fmt_tc(pos / m.fps)
        tcw = d.textlength(tcs, font=fonts["time"])
        d.text((W_ - tcw - S(20), S(6)), tcs, font=fonts["time"], fill=(255, 255, 255))
        ftxt = f"data time / เวลาข้อมูล   frame {m.f0 + fd.idx} | เฟรม {m.f0 + fd.idx}"
        d.text((W_ - S(20) - d.textlength(ftxt, font=fonts["small"]), S(52)), ftxt, font=fonts["small"], fill=(160, 172, 184))
        for ci, (tkey, t0, en, th, cen, cth) in enumerate(chips):
            y = chip_y + ci * S(36)
            a = smooth01((t - t0) / 0.5)
            d.text((S(46), y + S(4)), f"ON  {en}  |  {th}", font=fonts["small"], fill=(int(120 + 100 * a), int(150 + 90 * a), int(160 + 70 * a)))
        y = chip_y + len(chips) * S(36)
        if ball_note and key != "grid":
            d.text((S(46), y + S(4)), "needs ball data  |  ต้องมีข้อมูลบอล", font=fonts["small"], fill=(255, 200, 90))
            d.ellipse((S(23), y + S(8), S(37), y + S(22)), outline=(255, 200, 90), width=2)
        elif key != "grid":
            d.text((S(46), y + S(4)), "ON  Ball  |  บอล", font=fonts["small"], fill=(220, 240, 230))
        if cap and cap[2] > 0.02:
            a = cap[2]
            col = (int(255 * a + 20 * (1 - a)),) * 3
            d.text((S(30), top_h + vh - S(88)), cap[0], font=fonts["cap"], fill=col)
            d.text((S(30), top_h + vh - S(54)), cap[1], font=fonts["cap"], fill=(int(190 * a + 20), int(215 * a + 16), int(255 * a + 12)))
        # panel: legend
        yy = top_h + S(14)
        d.text((px0, yy), "Legend  |  คำอธิบาย", font=fonts["midb"], fill=(255, 255, 255))
        yy += S(32)
        for ck, txt in (("a", f"Team A / ทีม A {m.team_names['a']}"), ("b", f"Team B / ทีม B {m.team_names['b']}"), ("gk", "Goalkeeper / ผู้รักษาประตู"), ("ref", "Referee / ผู้ตัดสิน"), ("other", "Other, unknown / อื่น ๆ ไม่ทราบ")):
            d.ellipse((px0, yy + S(4), px0 + S(14), yy + S(18)), fill=COL_RGB[ck], outline=(0, 0, 0))
            d.text((px0 + S(24), yy), txt, font=fonts["small"], fill=(220, 228, 236))
            yy += S(25)
        yy += S(10)
        if t >= tool_on["metrics"]:
            a = smooth01((t - tool_on["metrics"]) / 0.8)
            d.text((px0, yy), "Team metrics (live)  |  สถิติทีม (สด)", font=fonts["midb"], fill=(255, 255, 255))
            yy += S(30)
            for tm in ("a", "b"):
                mt = fd.metrics[tm]
                d.ellipse((px0, yy + S(5), px0 + S(14), yy + S(19)), fill=HULL_RGB[tm], outline=(0, 0, 0))
                d.text((px0 + S(24), yy), f"Team {tm.upper()} / ทีม {tm.upper()}", font=fonts["mid"], fill=(255, 255, 255))
                yy += S(27)
                if mt:
                    rows = [(f"Width / กว้าง", f"{mt['w']:.1f} m"), (f"Length / ยาว", f"{mt['l']:.1f} m"), (f"Compactness / ความกระชับ", f"{mt['compact']:.1f} m"), (f"Hull area / พื้นที่", f"{mt['area']:.0f} m2")]
                else:
                    rows = [("UNKNOWN / ไม่ทราบ", "(< 3 players located)")]
                for lab, val in rows:
                    d.text((px0 + S(10), yy), lab, font=fonts["small"], fill=(160, 172, 184))
                    d.text((vw + panel_w - S(24) - d.textlength(val, font=fonts["small"]), yy), val, font=fonts["small"], fill=(235, 240, 245))
                    yy += S(23)
                yy += S(8)
            d.text((px0, yy), "compactness = mean distance to centroid", font=fonts["tiny"], fill=(130, 142, 154))
            yy += S(28)
        if t >= tool_on["dist"]:
            d.text((px0, yy), "Distance covered, top 5 (estimated)", font=fonts["midb"], fill=(255, 255, 255))
            yy += S(28)
            d.text((px0, yy), "ระยะวิ่ง 5 อันดับ (ประมาณการ)", font=fonts["small"], fill=(190, 200, 210))
            yy += S(26)
            board = sorted(((rec["cum"][fd.idx] / 1000.0, rec) for rec in m.players.values() if rec["team"] in ("a", "b")), key=lambda x: -x[0])[:5]
            for rank, (km, rec) in enumerate(board, 1):
                d.ellipse((px0, yy + S(5), px0 + S(14), yy + S(19)), fill=COL_RGB[colour_key(rec)], outline=(0, 0, 0))
                nm = f"{rank}. #{rec['label']}  ({rec['team'].upper()})" + ("  GK" if rec["role"] == "goalkeeper" else "")
                d.text((px0 + S(24), yy), nm, font=fonts["small"], fill=(225, 232, 240))
                val = f"{km:.2f} km"
                d.text((vw + panel_w - S(24) - d.textlength(val, font=fonts["small"]), yy), val, font=fonts["small"], fill=(235, 240, 245))
                yy += S(26)
            d.text((px0, yy + S(2)), "estimated: 1 s smoothing, gaps skipped | ประมาณการ", font=fonts["tiny"], fill=(130, 142, 154))
        # footer credit
        words, lines_, cur_ = m.source.split(), [], ""
        for wd_ in words:
            if d.textlength((cur_ + " " + wd_).strip(), font=fonts["tiny"]) > panel_w - S(40):
                lines_.append(cur_)
                cur_ = wd_
            else:
                cur_ = (cur_ + " " + wd_).strip()
        lines_.append(cur_)
        for li, ln in enumerate(lines_[:4]):
            d.text((px0, H_ - S(14) - (min(4, len(lines_)) - li) * S(16) + S(14)), ln, font=fonts["tiny"], fill=(150, 162, 174))
        foot = f"Pitch {L:g} x {Wd:g} m ({m.pitch_status} / " + ("สมมติ" if m.pitch_status == "assumed" else "ยืนยันแล้ว") + ")"
        d.text((px0, H_ - S(14) - min(4, len(lines_)) * S(16) - S(2)), foot, font=fonts["tiny"], fill=(150, 162, 174))
        # in-view texts (player labels, grid captions)
        for kind, tx_, ty_, text, col in texts:
            if kind == "lab":
                f = fonts["lab"]
                wlab = d.textlength(text, font=f)
                d.rounded_rectangle((tx_ - wlab / 2 - 4, ty_ - S(10), tx_ + wlab / 2 + 4, ty_ + S(10)), 5, fill=(10, 14, 18))
                d.text((tx_ - wlab / 2, ty_ - S(10)), text, font=f, fill=col)
            elif kind == "grid":
                wl = d.textlength(text, font=fonts["grid"])
                d.rounded_rectangle((tx_ - 6, ty_ - 3, tx_ + wl + 6, ty_ + S(26)), 6, fill=(10, 14, 18))
                d.text((tx_, ty_), text, font=fonts["grid"], fill=col)
        if stills:
            pil.save(out.parent / f"still_{t:05.1f}s.png")
            continue
        arr = np.asarray(pil)
        vf = av.VideoFrame.from_ndarray(arr, format="rgb24")
        for packet in stream.encode(vf):
            container.mux(packet)
        if kf % 250 == 0:
            print(f"frame {kf}/{n_frames}", flush=True)
    if container is not None:
        for packet in stream.encode():
            container.mux(packet)
        container.close()
    return {"video": str(out), "frames": n_frames, "video_seconds": n_frames / fps_out, "size": [W_, H_], "fps": fps_out, "speed": speed, "start_s": start_s,
            "segments": [(b[2], round(b[0], 1), round(b[1], 1)) for b in bounds]}


# ------------------------------------------------------------------ PNG diagrams (matplotlib)
def setup_matplotlib():
    import matplotlib

    matplotlib.use("Agg")
    from matplotlib import font_manager

    for f in (FONT_REG, FONT_BOLD):
        font_manager.fontManager.addfont(str(f))
    matplotlib.rcParams["font.family"] = "Tahoma"
    import matplotlib.pyplot as plt

    return plt


def draw_pitch(ax, L: float, W: float, line_col: str = "white") -> None:
    ax.set_facecolor("#2f7d3a")
    for pl in pitch_polylines(L, W):
        a = np.array(pl)
        ax.plot(a[:, 0], a[:, 1], color=line_col, lw=1.4, zorder=3)
    for sx in (L / 2, 11, L - 11):
        ax.plot([sx], [W / 2], "o", color=line_col, ms=3, zorder=3)
    ax.set_xlim(-3, L + 3)
    ax.set_ylim(W + 3, -3)   # y down: T1 at the top, G1 at the left (same as the viewer's tactical view)
    ax.set_aspect("equal")
    ax.set_xticks([])
    ax.set_yticks([])


def kde_grid(m: Model, team: str) -> np.ndarray:
    cols, rows = int(math.ceil(m.L)), int(math.ceil(m.W))
    xs, ys = [], []
    for rec in m.players.values():
        if rec["team"] == team and rec["role"] != "referee":
            ok = ~np.isnan(rec["x"])
            xs.append(rec["x"][ok])
            ys.append(rec["y"][ok])
    x, y = np.concatenate(xs), np.concatenate(ys)
    hist, _, _ = np.histogram2d(y, x, bins=[rows, cols], range=[[0, rows], [0, cols]])   # rows = y, cols = x (1 m bins)
    r = int(math.ceil(3 * SIGMA_M))
    k = np.exp(-(np.arange(-r, r + 1) ** 2) / (2 * SIGMA_M**2))
    k /= k.sum()
    tmp = np.apply_along_axis(lambda v: np.convolve(v, k, mode="same"), 1, hist)
    return np.apply_along_axis(lambda v: np.convolve(v, k, mode="same"), 0, tmp)


def render_pngs(m: Model, out_dir: Path, snapshot_s: float) -> list[str]:
    plt = setup_matplotlib()
    from matplotlib.colors import LinearSegmentedColormap

    written: list[str] = []
    L, W = m.L, m.W
    cmaps = {
        "a": LinearSegmentedColormap.from_list("ha", [(1, 0.94, 0.47, 0.0), (1, 0.59, 0.12, 0.75), (0.86, 0.08, 0.08, 0.92)]),
        "b": LinearSegmentedColormap.from_list("hb", [(0.47, 0.94, 1, 0.0), (0.24, 0.51, 1, 0.75), (0.47, 0.12, 0.86, 0.92)]),
    }
    for tm in ("a", "b"):
        g = kde_grid(m, tm)
        fig, ax = plt.subplots(figsize=(11, 7.4), dpi=110)
        draw_pitch(ax, L, W)
        im = ax.imshow(g / g.max(), extent=(0, math.ceil(L), math.ceil(W), 0), cmap=cmaps[tm], vmin=0, vmax=1, interpolation="bicubic", zorder=2)
        nm = m.team_names.get(tm, "")
        ax.set_title(f"Team {tm.upper()} heatmap {nm}  |  ฮีตแมปทีม {tm.upper()} {nm}", color="white", fontsize=14, pad=10)
        cb = fig.colorbar(im, ax=ax, fraction=0.03, pad=0.01)
        cb.set_label("relative density / ความหนาแน่นสัมพัทธ์", color="white")
        cb.ax.yaxis.set_tick_params(color="white", labelcolor="white")
        fig.text(0.5, 0.02, f"KDE on 1 m grid, sigma {SIGMA_M} m, all frames, goalkeepers included | pitch {L:g} x {W:g} m ({m.pitch_status}) | attack direction not normalised"
                 f"\n{m.source[:150]}", ha="center", color="#cbd5dd", fontsize=8)
        fig.patch.set_facecolor("#101418")
        fig.subplots_adjust(bottom=0.1)
        path = out_dir / f"heatmap_team_{tm}.png"
        fig.savefig(path, facecolor=fig.get_facecolor())
        plt.close(fig)
        written.append(str(path))

    # team shape: average positions over all frames (left) and an instantaneous snapshot (right)
    fig, axes = plt.subplots(1, 2, figsize=(17, 6.4), dpi=110)
    fig.patch.set_facecolor("#101418")
    snap_pos = snapshot_s * m.fps
    for ax, mode in zip(axes, ("avg", "snap")):
        draw_pitch(ax, L, W)
        ttl = "Average positions, all frames | ตำแหน่งเฉลี่ยทั้งหมด" if mode == "avg" else f"Snapshot at {int(snapshot_s // 60)}:{snapshot_s % 60:04.1f} | ภาพ ณ เวลา {int(snapshot_s // 60)}:{snapshot_s % 60:04.1f}"
        ax.set_title(ttl, color="white", fontsize=13, pad=8)
        for tm in ("a", "b"):
            hull_pts = []
            for rec in m.players.values():
                if rec["team"] != tm:
                    continue
                if mode == "avg":
                    ok = ~np.isnan(rec["x"])
                    if ok.sum() < 5:
                        continue
                    p = (float(rec["x"][ok].mean()), float(rec["y"][ok].mean()))
                else:
                    p = m.at(rec, snap_pos)
                    if p is None:
                        continue
                ck = colour_key(rec)
                ax.scatter([p[0]], [p[1]], s=330, c=[np.array(COL_RGB[ck]) / 255], edgecolors="black", linewidths=1.2, zorder=5)
                ax.text(p[0], p[1], rec["label"], ha="center", va="center", fontsize=8, color="black" if ck in ("a", "ref") else "white", zorder=6, fontweight="bold")
                if rec["role"] == "player":
                    hull_pts.append(p)
            if len(hull_pts) >= 3:
                hp = convex_hull(np.array(hull_pts))
                c = np.array(HULL_RGB[tm]) / 255
                ax.fill(hp[:, 0], hp[:, 1], color=c, alpha=0.18, zorder=2)
                ax.plot(np.append(hp[:, 0], hp[0, 0]), np.append(hp[:, 1], hp[0, 1]), color=c, lw=2, zorder=4)
                cen = np.array(hull_pts).mean(axis=0)
                ax.scatter([cen[0]], [cen[1]], marker="X", s=190, c=[c], edgecolors="black", linewidths=1.2, zorder=7)
                wdt = max(p[1] for p in hull_pts) - min(p[1] for p in hull_pts)
                lng = max(p[0] for p in hull_pts) - min(p[0] for p in hull_pts)
                ax.text(0.01 if tm == "a" else 0.99, 0.015, f"Team {tm.upper()}: centroid ({cen[0]:.1f}, {cen[1]:.1f}) m  width {wdt:.1f} m  length {lng:.1f} m",
                        transform=ax.transAxes, ha="left" if tm == "a" else "right", va="bottom", color="white", fontsize=8.5,
                        bbox=dict(facecolor="#101418", alpha=0.75, edgecolor="none", pad=2), zorder=8)
    fig.suptitle("Team shape (hull of outfield players, X = centroid)  |  รูปทรงทีม (เปลือกนูนของผู้เล่นในสนาม, X = จุดศูนย์กลาง)", color="white", fontsize=14)
    fig.text(0.5, 0.01, f"white = Team A / ทีม A, blue = Team B / ทีม B, magenta = goalkeeper / ผู้รักษาประตู | width = y extent, length = x extent | pitch {L:g} x {W:g} m ({m.pitch_status}) | {m.source[:120]}",
             ha="center", color="#cbd5dd", fontsize=8)
    fig.subplots_adjust(left=0.01, right=0.99, top=0.88, bottom=0.07, wspace=0.03)
    path = out_dir / "team_shape.png"
    fig.savefig(path, facecolor=fig.get_facecolor())
    plt.close(fig)
    written.append(str(path))
    return written


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--data", type=Path, required=True, help="viewer-format JSON (tools/viewer3d/README.md)")
    ap.add_argument("--out-dir", type=Path, default=Path(os.environ.get("SPTB_DATA_DIR") or r"C:\SPTRACKBALL\data") / "reports" / "T30b")
    ap.add_argument("--size", default="1920x1080")
    ap.add_argument("--fps", type=int, default=25)
    ap.add_argument("--speed", type=float, default=0.0, help="replay speed; 0 = auto (fit into --max-seconds, at least 1)")
    ap.add_argument("--max-seconds", type=float, default=90.0)
    ap.add_argument("--start-s", type=float, default=0.0)
    ap.add_argument("--smooth-s", type=float, default=0.6, help="moving-average smoothing of drawn positions (0 = off)")
    ap.add_argument("--trail-s", type=float, default=4.0)
    ap.add_argument("--snapshot-s", type=float, default=120.0)
    ap.add_argument("--stills", default="", help="comma-separated video times (s): write PNG stills of those frames instead of the MP4 (preview)")
    ap.add_argument("--skip-video", action="store_true")
    ap.add_argument("--skip-png", action="store_true")
    args = ap.parse_args()

    data = json.loads(args.data.read_text(encoding="utf-8"))
    m = Model(data)
    m.apply_smoothing(args.smooth_s)
    w, h = (int(v) for v in args.size.lower().split("x"))
    speed = args.speed if args.speed > 0 else max(1.0, round((m.N / m.fps - args.start_s) / args.max_seconds))
    args.out_dir.mkdir(parents=True, exist_ok=True)
    if not args.skip_png:
        for p in render_pngs(m, args.out_dir, min(args.snapshot_s, m.N / m.fps - 1)):
            print("wrote", p)
    if not args.skip_video:
        print(json.dumps(render_video(m, args.out_dir / "replay_3d.mp4", (w, h), speed, args.max_seconds, args.start_s, args.trail_s, args.fps,
                                       [float(v) for v in args.stills.split(',')] if args.stills else None)))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
