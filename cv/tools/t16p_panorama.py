"""T16p phase A: camera models for a curved (stitched) panorama and the fit / evaluation helpers.

Pitch frame (domain-v1 section 3 style, as in the SoccerTrack gsr files): origin at the pitch centre, X along the
length (left goal at -L/2, right goal at +L/2), Y across (far touchline at -W/2 = top of the picture, near at +W/2).

Models map pitch metres -> pixels and back:
  homography : pixel = H(p)                                        (what T16 does; 8 numbers)
  cylinder   : plane = H(p); u = cx + f*atan(x/f), v = cy + f*y/hypot(x, f)        (8 + f, cy; cx fixed)
  radial     : plane = H(p); pixel = c + (plane - c)*(1 + k1 r^2 + k2 r^4)     (8 + k1, k2; c fixed at image centre)
The "plane" is an ideal undistorted picture, so a straight pitch line is straight there.

Fitting uses a small, human-realistic set of clicked points (known pitch coordinates, or only "lies on this pitch
line") and never sees the evaluation data.  Evaluation uses gsr player foot points (bottom middle of bbox_image vs
bbox_pitch bottom middle), which the fit never touches.

  python -I cv/tools/t16p_panorama.py [--set S19]     (needs the subset made by t16p_extract_gsr.py)
"""

from __future__ import annotations

import argparse
import json
import sys
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from scipy.optimize import least_squares

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from sptb_cv import paths  # noqa: E402

# IFAB marking sizes (laws of the game, fixed for every pitch): metres.
BIG_DEPTH, BIG_HALF = 16.5, 20.16  # penalty area depth, half of 40.32
SMALL_DEPTH, SMALL_HALF = 5.5, 9.16  # goal area depth, half of 18.32
CIRCLE_R = 9.15
GOAL_HALF = 3.66


# ------------------------------------------------------------------------------------------------ models


def apply_h(hm: np.ndarray, p: np.ndarray) -> np.ndarray:
    p = np.atleast_2d(p).astype(np.float64)
    q = np.c_[p, np.ones(len(p))] @ hm.T
    return q[:, :2] / q[:, 2:3]


@dataclass
class Model:
    kind: str  # homography | cylinder | radial
    hm: np.ndarray  # 3x3 pitch -> ideal plane
    extra: np.ndarray  # cylinder: [f, cy]; radial: [k1, k2]; homography: []
    size: tuple[float, float]  # image width, height

    @property
    def cx(self) -> float:
        return self.size[0] / 2.0

    def forward(self, p: np.ndarray) -> np.ndarray:
        """pitch (n,2) -> pixel (n,2)."""
        plane = apply_h(self.hm, p)
        return self.plane_to_pixel(plane)

    def backward(self, px: np.ndarray) -> np.ndarray:
        """pixel (n,2) -> pitch (n,2)."""
        plane = self.pixel_to_plane(np.atleast_2d(px).astype(np.float64))
        return apply_h(np.linalg.inv(self.hm), plane)

    def plane_to_pixel(self, q: np.ndarray) -> np.ndarray:
        if self.kind == "homography":
            return q
        if self.kind == "cylinder":
            f, cy = self.extra
            x, y = q[:, 0], q[:, 1]
            return np.c_[self.cx + f * np.arctan(x / f), cy + f * y / np.hypot(x, f)]
        if self.kind == "radial":
            k1, k2 = self.extra
            c = np.array([self.cx, self.size[1] / 2.0])
            d = (q - c) / self.cx
            r2 = (d**2).sum(1, keepdims=True)
            return c + (q - c) * (1 + k1 * r2 + k2 * r2**2)
        if self.kind == "cylrad":
            f, cy, k1 = self.extra
            x, y = q[:, 0], q[:, 1]
            u = np.c_[self.cx + f * np.arctan(x / f), cy + f * y / np.hypot(x, f)]
            c = np.array([self.cx, self.size[1] / 2.0])
            r2 = (((u - c) / self.cx) ** 2).sum(1, keepdims=True)
            return c + (u - c) * (1 + k1 * r2)
        raise ValueError(self.kind)

    def pixel_to_plane(self, px: np.ndarray) -> np.ndarray:
        if self.kind == "homography":
            return px
        if self.kind == "cylinder":
            f, cy = self.extra
            x = f * np.tan((px[:, 0] - self.cx) / f)
            y = (px[:, 1] - cy) * np.hypot(x, f) / f
            return np.c_[x, y]
        if self.kind == "radial":
            k1, k2 = self.extra
            c = np.array([self.cx, self.size[1] / 2.0])
            q = px.copy()
            for _ in range(30):  # Newton / fixed point on q: pixel = c + (q-c)*s(q)
                d = (q - c) / self.cx
                r2 = (d**2).sum(1, keepdims=True)
                q = c + (px - c) / (1 + k1 * r2 + k2 * r2**2)
            return q
        if self.kind == "cylrad":
            f, cy, k1 = self.extra
            c = np.array([self.cx, self.size[1] / 2.0])
            u = px.copy()
            for _ in range(30):
                r2 = (((u - c) / self.cx) ** 2).sum(1, keepdims=True)
                u = c + (px - c) / (1 + k1 * r2)
            x = f * np.tan((u[:, 0] - self.cx) / f)
            y = (u[:, 1] - cy) * np.hypot(x, f) / f
            return np.c_[x, y]
        raise ValueError(self.kind)

    def params(self) -> list[float]:
        return list(self.hm.ravel()[:8] / self.hm[2, 2]) + list(self.extra)


# ------------------------------------------------------------------------------------------------ fit data


@dataclass
class Clicks:
    """A small clicked set.  known: (px(2), pitch(2) as function of (a, b)); online: (px(2), line id)."""

    known: list[tuple[tuple[float, float], str]]  # pixel, landmark key
    online: list[tuple[tuple[float, float], str]]  # pixel, line key


def landmark(key: str, a: float, b: float) -> tuple[float, float]:
    """Pitch coordinates of a named landmark; a = L/2, b = W/2."""
    t = {
        "c-ctl": (-a, -b), "c-ctr": (a, -b), "c-cbl": (-a, b), "c-cbr": (a, b),
        "mid-top": (0, -b), "mid-bot": (0, b), "spot": (0, 0), "circ-top": (0, -CIRCLE_R), "circ-bot": (0, CIRCLE_R),
        "bigL-top": (-a + BIG_DEPTH, -BIG_HALF), "bigL-bot": (-a + BIG_DEPTH, BIG_HALF),
        "bigR-top": (a - BIG_DEPTH, -BIG_HALF), "bigR-bot": (a - BIG_DEPTH, BIG_HALF),
        "bigLg-top": (-a, -BIG_HALF), "bigLg-bot": (-a, BIG_HALF),
        "bigRg-top": (a, -BIG_HALF), "bigRg-bot": (a, BIG_HALF),
        "smL-top": (-a + SMALL_DEPTH, -SMALL_HALF), "smL-bot": (-a + SMALL_DEPTH, SMALL_HALF),
        "smR-top": (a - SMALL_DEPTH, -SMALL_HALF), "smR-bot": (a - SMALL_DEPTH, SMALL_HALF),
        "smLg-top": (-a, -SMALL_HALF), "smLg-bot": (-a, SMALL_HALF),
        "smRg-top": (a, -SMALL_HALF), "smRg-bot": (a, SMALL_HALF),
        "postL-top": (-a, -GOAL_HALF), "postL-bot": (-a, GOAL_HALF),
        "postR-top": (a, -GOAL_HALF), "postR-bot": (a, GOAL_HALF),
    }
    return t[key]


def line_segment(key: str, a: float, b: float) -> tuple[tuple[float, float], tuple[float, float]]:
    return {
        "touch-top": ((-a, -b), (a, -b)), "touch-bot": ((-a, b), (a, b)),
        "goal-L": ((-a, -b), (-a, b)), "goal-R": ((a, -b), (a, b)), "mid": ((0, -b), (0, b)),
    }[key]


def clicks_from_labels(lines: dict, size: tuple[int, int], keys: set[str] | None = None) -> Clicks:
    """Turn the human-labelled gsr pitch lines (normalised x,y per named polyline) into clicks.

    Which labelled point is which landmark follows from the line names and the point order in the file; the order was
    checked against the picture (left goal at small image x, far touchline at small image y).
    """
    w, h = size

    def pt(name: str, i: int) -> tuple[float, float]:
        p = lines[name][i]
        return (p["x"] * w, p["y"] * h)

    known: dict[str, tuple[float, float]] = {
        "c-ctl": pt("Side line left", 0), "c-cbl": pt("Side line left", 7),
        "c-ctr": pt("Side line right", 0), "c-cbr": pt("Side line right", 7),
        "mid-top": pt("Middle line", 0), "circ-top": pt("Middle line", 1), "spot": pt("Middle line", 2),
        "circ-bot": pt("Middle line", 3), "mid-bot": pt("Middle line", 4),
        "bigL-top": pt("Big rect. left main", 0), "bigL-bot": pt("Big rect. left main", 1),
        "bigR-top": pt("Big rect. right main", 0), "bigR-bot": pt("Big rect. right main", 1),
        "bigLg-top": pt("Side line left", 1), "bigLg-bot": pt("Side line left", 6),
        "bigRg-top": pt("Side line right", 1), "bigRg-bot": pt("Side line right", 6),
        "smL-top": pt("Small rect. left main", 0), "smL-bot": pt("Small rect. left main", 1),
        "smR-top": pt("Small rect. right main", 0), "smR-bot": pt("Small rect. right main", 1),
        "smLg-top": pt("Side line left", 2), "smLg-bot": pt("Side line left", 5),
        "smRg-top": pt("Side line right", 2), "smRg-bot": pt("Side line right", 5),
        "postL-top": pt("Side line left", 3), "postL-bot": pt("Side line left", 4),
        "postR-top": pt("Side line right", 3), "postR-bot": pt("Side line right", 4),
    }
    online: dict[str, tuple[float, float]] = {}
    for i in (1, 2, 4, 5):  # interior points of the touchlines
        online[f"touch-top#{i}"] = pt("Side line top", i)
        online[f"touch-bot#{i}"] = pt("Side line bottom", i)
    use = keys if keys is not None else set(known) | set(online)
    return Clicks(
        known=[(v, k) for k, v in known.items() if k in use],
        online=[(v, k) for k, v in online.items() if k in use],
    )


# human-realistic fit sets (<= 20 clicked points); "S19" is the default
FIT_SETS: dict[str, list[str]] = {
    "S19": [
        "c-ctl", "c-ctr", "c-cbl", "c-cbr", "mid-top", "mid-bot", "spot", "circ-top", "circ-bot",
        "bigL-top", "bigL-bot", "bigR-top", "bigR-bot",
        "touch-top#2", "touch-top#4", "touch-bot#2", "touch-bot#4", "postL-top", "postR-bot",
    ],
    # the 13 ready-made points of the .NET app (PitchModel has no goal posts) on a pitch fixed to 105 x 68: the set behind the .NET test figure
    "NET13": [
        "c-ctl", "c-ctr", "c-cbl", "c-cbr", "mid-top", "mid-bot", "spot", "circ-top", "circ-bot",
        "bigL-top", "bigL-bot", "bigR-top", "bigR-bot",
    ],
    "S12": [
        "c-ctl", "c-ctr", "c-cbl", "c-cbr", "mid-top", "mid-bot", "spot", "circ-top", "circ-bot",
        "bigL-top", "bigR-bot", "touch-bot#2",
    ],
}


# Sets whose pitch size is known and fixed (the app asks the person for it) instead of fitted, and landmark families left out of the held-out check.
FIXED_AB: dict[str, tuple[float, float]] = {"NET13": (52.5, 34.0)}
HELDOUT_EXCLUDE: dict[str, tuple[str, ...]] = {"NET13": ("post",)}  # PitchModel (.NET) has no goal-post landmarks

# The clicked picture points of the clip 117093_1st (4096 x 1080) behind the NET13 figure, as numbers so that the figure can be rerun with no dataset:
# fit points (13) and the held-out landmarks (12); the same numbers are the test data of tests/Sptb.Analytics.Tests/PanoramaClipData.cs.
NET13_SIZE = (4096, 1080)
NET13_FIT_PIXELS: dict[str, tuple[float, float]] = {
    "c-ctl": (1156.007, 219.623), "c-cbl": (111.399, 598.321), "c-ctr": (2895.986, 198.894), "c-cbr": (3935.257, 552.040),
    "mid-top": (2033.257, 156.373), "mid-bot": (2129.340, 714.498), "spot": (2050.104, 245.278),
    "circ-top": (2043.104, 211.278), "circ-bot": (2059.104, 297.778),
    "bigL-top": (1293.819, 225.561), "bigL-bot": (711.569, 455.561), "bigR-top": (2770.278, 208.811), "bigR-bot": (3364.111, 423.227),
}
NET13_HELDOUT_PIXELS: dict[str, tuple[float, float]] = {
    "bigLg-top": (1034.319, 258.436), "bigLg-bot": (434.819, 475.561), "bigRg-top": (3017.319, 234.249), "bigRg-bot": (3619.069, 437.477),
    "smL-top": (991.069, 289.311), "smL-bot": (730.819, 386.311), "smR-top": (3067.944, 265.811), "smR-bot": (3333.944, 355.561),
    "smLg-top": (913.319, 299.186), "smLg-bot": (646.944, 395.686), "smRg-top": (3143.694, 274.311), "smRg-bot": (3412.944, 364.311),
}


def net13_reference() -> dict:
    """Held-out landmark errors (metres) of the cylinder and of a geometric-fit homography, from the 13 fit points on a 105 x 68 pitch.

    Needs no dataset.  Reference figures: cylinder median 0.560 / max 1.108, homography median 4.539 (12 held-out landmarks).
    """
    a, b = FIXED_AB["NET13"]
    clicks = Clicks(known=[(v, k) for k, v in NET13_FIT_PIXELS.items()], online=[])
    out: dict = {"n_fit": len(NET13_FIT_PIXELS), "n_heldout": len(NET13_HELDOUT_PIXELS), "pitch": [2 * a, 2 * b]}
    for kind in ("cylinder", "homography"):
        model, _, info = fit(kind, clicks, NET13_SIZE, fixed_ab=(a, b))
        errs = np.array([float(np.linalg.norm(model.backward(np.array([p]))[0] - np.array(landmark(k, a, b))))
                         for k, p in NET13_HELDOUT_PIXELS.items()])
        out[kind] = {"rms_px": info["rms_px"], "median": float(np.median(errs)), "max": float(errs.max()), "params": model.params()}
    return out


def _online_line(k: str) -> str:
    base = k.split("#")[0]
    return base


# ------------------------------------------------------------------------------------------------ fitting


def _unpack(kind: str, th: np.ndarray, size: tuple[float, float]) -> tuple[Model, float, float]:
    hm = np.r_[th[:8], 1.0].reshape(3, 3)
    n_extra = {"homography": 0, "cylinder": 2, "radial": 2, "cylrad": 3}[kind]
    extra = th[8 : 8 + n_extra]
    a, b = th[8 + n_extra], th[9 + n_extra]
    return Model(kind, hm, extra, size), a, b


def residuals(th: np.ndarray, kind: str, clicks: Clicks, size: tuple[float, float], fixed_ab: tuple[float, float] | None):
    m, a, b = _unpack(kind, th, size)
    if fixed_ab is not None:
        a, b = fixed_ab
    out = []
    if clicks.known:
        pts = np.array([landmark(k, a, b) for _, k in clicks.known])
        px = np.array([p for p, _ in clicks.known])
        out.append((m.forward(pts) - px).ravel())
    for p, k in clicks.online:
        s0, s1 = line_segment(_online_line(k), a, b)
        t = np.linspace(0, 1, 400)[:, None]
        samp = m.forward(np.array(s0) * (1 - t) + np.array(s1) * t)
        out.append(np.array([_dist_polyline(np.array(p), samp)]))
    return np.concatenate(out)


def _dist_polyline(p: np.ndarray, poly: np.ndarray) -> float:
    a, b = poly[:-1], poly[1:]
    ab = b - a
    t = np.clip(((p - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-12), 0, 1)
    d = a + ab * t[:, None] - p
    return float(np.sqrt((d * d).sum(1).min()))


def fit(kind: str, clicks: Clicks, size: tuple[float, float], fixed_ab: tuple[float, float] | None = None,
        f0: float = 2000.0) -> tuple[Model, tuple[float, float], dict]:
    """Fit a model to the clicks.  fixed_ab=None: pitch half-length a and half-width b are fitted too."""
    import cv2

    allpts = np.array([p for p, _ in clicks.known] + [p for p, _ in clicks.online], dtype=np.float64)
    if len(clicks.known) < 4 or len(allpts) < 8 or not np.isfinite(allpts).all():
        raise ValueError("not enough clicked points, or a click is not a number")
    a0, b0 = fixed_ab if fixed_ab is not None else (52.5, 34.0)
    pts = np.array([landmark(k, a0, b0) for _, k in clicks.known], dtype=np.float32)
    px = np.array([p for p, _ in clicks.known], dtype=np.float32)
    h0, _ = cv2.findHomography(pts, px, 0)
    if h0 is None:
        raise ValueError("degenerate clicks")
    h0 = h0 / h0[2, 2]
    best = None
    inits: list[np.ndarray] = []
    if kind == "homography":
        inits = [np.r_[h0.ravel()[:8]]]
    elif kind == "cylinder":
        for f in (f0 * 0.6, f0, f0 * 1.6):
            # h0 maps pitch -> pixels; as a first guess treat pixels as the plane, centred on the principal point
            t = np.array([[1, 0, -size[0] / 2], [0, 1, -size[1] / 2], [0, 0, 1]])
            hh = t @ h0
            inits.append(np.r_[hh.ravel()[:8] / hh[2, 2], f, size[1] / 2])
    elif kind == "radial":
        inits = [np.r_[h0.ravel()[:8], 0.0, 0.0]]
    elif kind == "cylrad":
        for f in (f0 * 0.6, f0, f0 * 1.6):
            t = np.array([[1, 0, -size[0] / 2], [0, 1, -size[1] / 2], [0, 0, 1]])
            hh = t @ h0
            inits.append(np.r_[hh.ravel()[:8] / hh[2, 2], f, size[1] / 2, 0.0])
    for th0 in inits:
        full = th0 if fixed_ab is not None else np.r_[th0, a0, b0]
        if fixed_ab is not None:
            full = np.r_[th0, a0, b0]  # keep layout; a, b ignored in residuals
        free = np.ones(len(full), bool)
        if fixed_ab is not None:
            free[-2:] = False
        scale = np.maximum(np.abs(full), 1e-3)

        def fun(z, full=full, free=free, scale=scale):
            t = full.copy()
            t[free] = z * scale[free]
            return residuals(t, kind, clicks, size, fixed_ab)

        r = least_squares(fun, np.ones(free.sum()), method="lm", x_scale=1.0, max_nfev=4000)
        t = full.copy()
        t[free] = r.x * scale[free]
        cost = float(np.sqrt(np.mean(r.fun**2)))
        if best is None or cost < best[0]:
            best = (cost, t)
    cost, t = best
    m, a, b = _unpack(kind, t, size)
    if fixed_ab is not None:
        a, b = fixed_ab
    info = {"rms_px": cost, "n_known": len(clicks.known), "n_online": len(clicks.online),
            "n_params": int(len(t) - (2 if fixed_ab is not None else 0))}
    return m, (float(a), float(b)), info


# ------------------------------------------------------------------------------------------------ evaluation


def load_subset(path: Path | None = None, clip: str = "117093_1st", step: int = 5):
    p = path or paths.get_data_dir() / "derived" / "t16p" / f"{clip}_step{step}.npz"
    d = np.load(p)
    return {
        "players": d["players"], "lines": json.loads(str(d["lines_json"])),
        "size": (int(d["w_h"][0]), int(d["w_h"][1])), "n_frames": int(d["n_frames"]),
    }


def foot_points(players: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Bottom middle of the image box, and the gsr metric foot point."""
    px = np.c_[players[:, 3] + players[:, 5] / 2.0, players[:, 4] + players[:, 6]]
    return px, players[:, 7:9]


def zone_stats(err: np.ndarray, gt: np.ndarray, a: float) -> dict:
    """median / p95 / max of the error by zone: far (Y <= 0) / near (Y > 0) x left / centre / right thirds of the length."""

    def st(e: np.ndarray) -> dict:
        if len(e) == 0:
            return {"n": 0}
        return {"n": int(len(e)), "median": float(np.median(e)), "p95": float(np.percentile(e, 95)), "max": float(e.max())}

    x, y = gt[:, 0], gt[:, 1]
    out = {"all": st(err)}
    third = 2 * a / 3.0
    for ny, my in (("far", y <= 0), ("near", y > 0)):
        for nx, mx in (("left", x < -a + third), ("centre", (x >= -a + third) & (x <= a - third)), ("right", x > a - third)):
            out[f"{ny}-{nx}"] = st(err[my & mx])
    return out


def load_mot(clip: str = "117093") -> np.ndarray:
    """MOT ground truth of the 4-minute clip (tight boxes, 22 people per frame): frame, id, x, y, w, h."""
    return np.loadtxt(paths.get_data_dir() / "soccertrack-v2" / "mot" / f"{clip}.txt", delimiter=",")[:, :6]


def mot_matched_errors(model: Model, players: np.ndarray, mot: np.ndarray, gate_m: float = 6.0) -> tuple[np.ndarray, np.ndarray]:
    """Independent pixel anchor: feet of the tight MOT boxes (bottom middle) mapped to the pitch and matched, frame by
    frame (Hungarian, identity-free), to the gsr metric positions.  Returns (error metres, gsr position).

    Matching picks the nearest partner, so the numbers are optimistic; gsr and MOT are not locked to the same frame
    (T16b: +-5 frame tolerance, ~0.1-0.5 s of running).
    """
    from scipy.optimize import linear_sum_assignment

    errs, gts = [], []
    frames = np.unique(players[:, 0]).astype(int)
    feet_all = np.c_[mot[:, 2] + mot[:, 4] / 2.0, mot[:, 3] + mot[:, 5]]
    pit_all = model.backward(feet_all)
    for f in frames:
        sm = mot[:, 0] == f
        if not sm.any():
            continue
        g = players[players[:, 0] == f][:, 7:9]
        c = np.linalg.norm(pit_all[sm][:, None] - g[None], axis=2)
        r, k = linear_sum_assignment(c)
        ok = c[r, k] < gate_m
        errs += list(c[r, k][ok])
        gts += list(g[k][ok])
    return np.asarray(errs), np.asarray(gts).reshape(-1, 2)


def evaluate(model: Model, players: np.ndarray, a: float, b: float, inpitch_margin: float = 1.0) -> dict:
    px, gt = foot_points(players)
    pred = model.backward(px)
    e = np.linalg.norm(pred - gt, axis=1)
    inside = (np.abs(gt[:, 0]) <= a + inpitch_margin) & (np.abs(gt[:, 1]) <= b + inpitch_margin)
    res = {"all_people": zone_stats(e, gt, a), "in_pitch": zone_stats(e[inside], gt[inside], a),
           "frames": int(len(np.unique(players[:, 0]))), "n_points": int(len(e)), "n_outside_pitch": int((~inside).sum())}
    return res


def heldout_landmarks(model: Model, lines: dict, size: tuple[int, int], used: set[str], a: float, b: float,
                      exclude: tuple[str, ...] = ()) -> dict:
    """Metres of error at labelled landmarks the fit did not use (same human labelling, different points)."""
    allc = clicks_from_labels(lines, size)
    errs = {}
    for p, k in allc.known:
        if k not in used and not k.startswith(exclude):
            q = model.backward(np.array([p]))[0]
            errs[k] = float(np.linalg.norm(q - np.array(landmark(k, a, b))))
    v = np.array(list(errs.values()))
    return {"n": len(v), "median": float(np.median(v)), "max": float(v.max()), "by_point": errs}


def phase_a(clip: str = "117093_1st", step: int = 5, set_name: str = "S19") -> dict:
    d = load_subset(clip=clip, step=step)
    lines = d["lines"]["0"]
    mot = load_mot(clip.split("_")[0])
    used = set(FIT_SETS[set_name])
    clicks = clicks_from_labels(lines, d["size"], used)
    out: dict = {"fit_set": set_name, "fit_points": sorted(used), "n_clicks": len(clicks.known) + len(clicks.online),
                 "frames_gsr_box": int(len(np.unique(d["players"][:, 0]))), "models": {}}
    fixed = FIXED_AB.get(set_name)
    exclude = HELDOUT_EXCLUDE.get(set_name, ())
    cyl, (a, b), info = fit("cylinder", clicks, d["size"], fixed_ab=fixed)
    variants = {
        "cylinder": (cyl, a, b, info),
        "homography (same a,b as cylinder)": (*fit("homography", clicks, d["size"], fixed_ab=(a, b))[:1], a, b, None),
        "homography (105 x 68)": (*fit("homography", clicks, d["size"], fixed_ab=(52.5, 34.0))[:1], 52.5, 34.0, None),
    }
    for name, (m, aa, bb, inf) in variants.items():
        e_mot, g_mot = mot_matched_errors(m, d["players"], mot)
        out["models"][name] = {
            "a": aa, "b": bb, "fit": inf, "params": m.params(),
            "gsr_box_protocol": evaluate(m, d["players"], aa, bb),
            "mot_feet_matched": {"n": int(len(e_mot)), "zones": zone_stats(e_mot, g_mot, aa)},
            "heldout_landmarks": heldout_landmarks(m, lines, d["size"], used, aa, bb, exclude),
        }
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description="T16p phase A: fit from <= 20 clicks, evaluate on held-out gsr players.")
    ap.add_argument("--clip", default="117093_1st")
    ap.add_argument("--step", type=int, default=5)
    ap.add_argument("--set", default="S19", choices=sorted(FIT_SETS))
    ap.add_argument("--out", default=None, help="JSON report path (default: <data>/reports/t16p/phaseA_<set>.json)")
    ap.add_argument("--net13", action="store_true", help="only print the dataset-free NET13 reference figure and exit")
    a = ap.parse_args()
    if a.net13:
        print(json.dumps(net13_reference(), indent=1))
        return 0
    rep = phase_a(a.clip, a.step, a.set)
    out = Path(a.out) if a.out else paths.get_data_dir() / "reports" / "t16p" / f"phaseA_{a.set}.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(rep, indent=1))
    for name, r in rep["models"].items():
        g = r["gsr_box_protocol"]["in_pitch"]["all"]
        m = r["mot_feet_matched"]["zones"]["all"]
        h = r["heldout_landmarks"]
        print(f"{name:36s} L={2*r['a']:.2f} W={2*r['b']:.2f} | gsr-box in-pitch n={g['n']} med {g['median']:.2f} p95 {g['p95']:.2f} max {g['max']:.1f}"
              f" | MOT feet n={m['n']} med {m['median']:.2f} p95 {m['p95']:.2f} | held-out landmarks med {h['median']:.2f} max {h['max']:.2f}")
    print("report:", out)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
