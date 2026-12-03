"""Football pitch model (IFAB Laws of the Game, law 1) in pitch metres, domain-v1 section 3 axes.

X runs from the goal line of G1 (X = 0) to the goal line of G2 (X = L); Y runs from touchline T1 (Y = 0) to the
other touchline (Y = W). Standing at G1 and facing G2, T1 is on the left (so Y grows to the right of that view,
i.e. the plan view with X to the right has Y growing downwards, like image coordinates).

Markings (all lines 12 cm wide in reality, treated as centre-lines here): touchlines, goal lines, halfway line,
centre circle (r 9.15 m), penalty areas (16.5 m deep, 40.32 m wide), goal areas (5.5 m deep, 18.32 m wide),
penalty spots (11 m) and penalty arcs (r 9.15 m around the spot, only the part outside the penalty area).
"""

from __future__ import annotations

import math
from dataclasses import dataclass

import numpy as np

CENTRE_CIRCLE_R = 9.15
PENALTY_AREA_DEPTH = 16.5
PENALTY_AREA_HALF_WIDTH = 20.16  # (7.32 + 2 * 16.5) / 2
GOAL_AREA_DEPTH = 5.5
GOAL_AREA_HALF_WIDTH = 9.16  # (7.32 + 2 * 5.5) / 2
PENALTY_SPOT = 11.0
GOAL_HALF_WIDTH = 3.66


@dataclass(frozen=True)
class PitchSpec:
    """Pitch size in metres. `status` is `assumed` until a human confirms it (domain-v1 section 3)."""

    length_m: float = 105.0
    width_m: float = 68.0
    status: str = "assumed"

    def as_dict(self) -> dict:
        return {"length_m": self.length_m, "width_m": self.width_m, "status": self.status}


def landmarks(spec: PitchSpec) -> dict[str, tuple[float, float]]:
    """Named, clickable pitch points (pitch metres). Names say which goal (g1/g2) and touchline (t1/t2)."""
    L, W = float(spec.length_m), float(spec.width_m)
    cy = W / 2.0
    lm: dict[str, tuple[float, float]] = {}
    for g, gx, s in (("g1", 0.0, 1.0), ("g2", L, -1.0)):
        for t, y in (("t1", 0.0), ("t2", W)):
            lm[f"corner_{g}_{t}"] = (gx, y)
    lm["halfway_t1"] = (L / 2.0, 0.0)
    lm["halfway_t2"] = (L / 2.0, W)
    lm["centre_spot"] = (L / 2.0, cy)
    lm["centre_circle_t1"] = (L / 2.0, cy - CENTRE_CIRCLE_R)
    lm["centre_circle_t2"] = (L / 2.0, cy + CENTRE_CIRCLE_R)
    for g, gx, s in (("g1", 0.0, 1.0), ("g2", L, -1.0)):
        for t, sy in (("t1", -1.0), ("t2", 1.0)):
            lm[f"pen_{g}_{t}_goalline"] = (gx, cy + sy * PENALTY_AREA_HALF_WIDTH)
            lm[f"pen_{g}_{t}_outer"] = (gx + s * PENALTY_AREA_DEPTH, cy + sy * PENALTY_AREA_HALF_WIDTH)
            lm[f"goalarea_{g}_{t}_goalline"] = (gx, cy + sy * GOAL_AREA_HALF_WIDTH)
            lm[f"goalarea_{g}_{t}_outer"] = (gx + s * GOAL_AREA_DEPTH, cy + sy * GOAL_AREA_HALF_WIDTH)
            dy = math.sqrt(CENTRE_CIRCLE_R**2 - (PENALTY_AREA_DEPTH - PENALTY_SPOT) ** 2)
            lm[f"pen_arc_{g}_{t}"] = (gx + s * PENALTY_AREA_DEPTH, cy + sy * dy)
            lm[f"goalpost_{g}_{t}"] = (gx, cy + sy * GOAL_HALF_WIDTH)
        lm[f"penalty_spot_{g}"] = (gx + s * PENALTY_SPOT, cy)
    return lm


def _segment(p0, p1, step_m: float) -> np.ndarray:
    p0 = np.asarray(p0, dtype=np.float64)
    p1 = np.asarray(p1, dtype=np.float64)
    n = max(2, int(math.ceil(float(np.linalg.norm(p1 - p0)) / step_m)) + 1)
    t = np.linspace(0.0, 1.0, n)[:, None]
    return p0 + (p1 - p0) * t


def _arc(cx: float, cy: float, r: float, a0: float, a1: float, step_m: float) -> np.ndarray:
    n = max(8, int(math.ceil(abs(a1 - a0) * r / step_m)) + 1)
    a = np.linspace(a0, a1, n)
    return np.column_stack((cx + r * np.cos(a), cy + r * np.sin(a)))


def model_polylines(spec: PitchSpec, step_m: float = 0.25) -> dict[str, np.ndarray]:
    """Every marking as a densely sampled polyline `(n, 2)` in pitch metres."""
    L, W = float(spec.length_m), float(spec.width_m)
    cy = W / 2.0
    out: dict[str, np.ndarray] = {
        "touchline_t1": _segment((0, 0), (L, 0), step_m),
        "touchline_t2": _segment((0, W), (L, W), step_m),
        "goal_line_g1": _segment((0, 0), (0, W), step_m),
        "goal_line_g2": _segment((L, 0), (L, W), step_m),
        "halfway_line": _segment((L / 2, 0), (L / 2, W), step_m),
        "centre_circle": _arc(L / 2, cy, CENTRE_CIRCLE_R, 0.0, 2 * math.pi, step_m),
    }
    for g, gx, s in (("g1", 0.0, 1.0), ("g2", L, -1.0)):
        px = gx + s * PENALTY_AREA_DEPTH
        out[f"penalty_area_{g}"] = np.vstack([
            _segment((gx, cy - PENALTY_AREA_HALF_WIDTH), (px, cy - PENALTY_AREA_HALF_WIDTH), step_m),
            _segment((px, cy - PENALTY_AREA_HALF_WIDTH), (px, cy + PENALTY_AREA_HALF_WIDTH), step_m),
            _segment((px, cy + PENALTY_AREA_HALF_WIDTH), (gx, cy + PENALTY_AREA_HALF_WIDTH), step_m),
        ])
        gax = gx + s * GOAL_AREA_DEPTH
        out[f"goal_area_{g}"] = np.vstack([
            _segment((gx, cy - GOAL_AREA_HALF_WIDTH), (gax, cy - GOAL_AREA_HALF_WIDTH), step_m),
            _segment((gax, cy - GOAL_AREA_HALF_WIDTH), (gax, cy + GOAL_AREA_HALF_WIDTH), step_m),
            _segment((gax, cy + GOAL_AREA_HALF_WIDTH), (gx, cy + GOAL_AREA_HALF_WIDTH), step_m),
        ])
        spot_x = gx + s * PENALTY_SPOT
        half = math.acos((PENALTY_AREA_DEPTH - PENALTY_SPOT) / CENTRE_CIRCLE_R)
        # arc on the pitch side of the spot: angles within +-half of the axis pointing at the pitch centre
        base = 0.0 if s > 0 else math.pi
        # the part of the circle beyond the penalty-area line is the arc facing the pitch centre
        a = _arc(spot_x, cy, CENTRE_CIRCLE_R, base - half, base + half, step_m)
        out[f"penalty_arc_{g}"] = a
    return out


def sample_model_points_dir(spec: PitchSpec, step_m: float = 0.5) -> tuple[np.ndarray, np.ndarray]:
    """Like `sample_model_points` plus the tangent direction of the marking at every point (degrees in [0, 180), pitch
    axes); the two arrays are aligned."""
    stride = max(1, int(round(step_m / 0.25)))
    pts_l, ang_l = [], []
    for pl in model_polylines(spec, 0.25).values():
        d = np.gradient(pl, axis=0)
        ang = np.degrees(np.arctan2(d[:, 1], d[:, 0])) % 180.0
        pts_l.append(pl[::stride])
        ang_l.append(ang[::stride])
    pts = np.round(np.vstack(pts_l), 6)
    ang = np.concatenate(ang_l)
    uniq, idx = np.unique(pts, axis=0, return_index=True)
    return uniq, ang[idx]


def sample_model_points(spec: PitchSpec, step_m: float = 0.5) -> np.ndarray:
    """All marking points, roughly `step_m` apart along each line; the corner points are included exactly."""
    return sample_model_points_dir(spec, step_m)[0]


def model_lines(spec: PitchSpec) -> dict[str, tuple[str, float, tuple[float, float]]]:
    """Straight markings as infinite-line families: name -> (family, value, (extent lo, extent hi)).

    family "y" = lines of constant X (parallel to the goal lines, i.e. across the pitch): value is X, extent is a Y
    range. family "x" = lines of constant Y (parallel to the touchlines): value is Y, extent is an X range.
    """
    L, W = float(spec.length_m), float(spec.width_m)
    cy = W / 2.0
    pa, ga = PENALTY_AREA_HALF_WIDTH, GOAL_AREA_HALF_WIDTH
    out: dict[str, tuple[str, float, tuple[float, float]]] = {
        "touchline_t1": ("x", 0.0, (0.0, L)),
        "touchline_t2": ("x", W, (0.0, L)),
        "goal_line_g1": ("y", 0.0, (0.0, W)),
        "goal_line_g2": ("y", L, (0.0, W)),
        "halfway_line": ("y", L / 2.0, (0.0, W)),
        "pen_front_g1": ("y", PENALTY_AREA_DEPTH, (cy - pa, cy + pa)),
        "pen_front_g2": ("y", L - PENALTY_AREA_DEPTH, (cy - pa, cy + pa)),
        "goalarea_front_g1": ("y", GOAL_AREA_DEPTH, (cy - ga, cy + ga)),
        "goalarea_front_g2": ("y", L - GOAL_AREA_DEPTH, (cy - ga, cy + ga)),
    }
    for g, (lo, hi) in (("g1", (0.0, PENALTY_AREA_DEPTH)), ("g2", (L - PENALTY_AREA_DEPTH, L))):
        out[f"pen_side_{g}_t1"] = ("x", cy - pa, (lo, hi))
        out[f"pen_side_{g}_t2"] = ("x", cy + pa, (lo, hi))
    for g, (lo, hi) in (("g1", (0.0, GOAL_AREA_DEPTH)), ("g2", (L - GOAL_AREA_DEPTH, L))):
        out[f"goalarea_side_{g}_t1"] = ("x", cy - ga, (lo, hi))
        out[f"goalarea_side_{g}_t2"] = ("x", cy + ga, (lo, hi))
    return out


def family_values(spec: PitchSpec) -> dict[str, np.ndarray]:
    """Distinct infinite-line positions per family: "y" -> X values, "x" -> Y values (sorted)."""
    vals: dict[str, set[float]] = {"x": set(), "y": set()}
    for fam, v, _ in model_lines(spec).values():
        vals[fam].add(round(v, 6))
    return {k: np.array(sorted(v)) for k, v in vals.items()}
