"""Automatic initialisation on random synthetic raised-camera views (T30 acceptance 1 / design change 3 Dec).

    python cv/benchmarks/T30/eval_autoinit_synth.py --n 60 --seed 0

Each view is a random pan / tilt / zoom of the pitch model drawn on striped grass with players, white clutter and an
occluder (camera/synth.py). One `CameraTracker.update` is run per view (first frame, no anchor) with the true heading as
orientation reference. Reports: share of views that give a homography (state ok/uncertain), among those the share with
median pitch error <= 0.5 m, and the time per view. Views the generator rejects (horizon in the picture, < 22 degrees
depression, fewer than two lines per family) are not counted.
"""

from __future__ import annotations

import argparse
import json
import time

import numpy as np

from sptb_cv.camera.autoinit import heading_deg
from sptb_cv.camera.homography import apply_h
from sptb_cv.camera.pitch_model import PitchSpec
from sptb_cv.camera.synth import add_clutter, random_view, render_texture, render_view
from sptb_cv.camera.tracker import CameraParams, CameraTracker

SIZE = (640, 360)


def median_error_m(h_est: np.ndarray, h_true: np.ndarray) -> float:
    xs, ys = np.meshgrid(np.linspace(40, 600, 9), np.linspace(100, 340, 7))
    pts = np.column_stack((xs.ravel(), ys.ravel()))
    return float(np.nanmedian(np.linalg.norm(apply_h(h_est, pts) - apply_h(h_true, pts), axis=1)))


def evaluate(n: int, seed: int, params: CameraParams | None = None, min_per_family: int = 2) -> dict:
    spec = PitchSpec()
    tex, ppm = render_texture(spec, ppm=14)
    rng = np.random.default_rng(seed)
    rows = []
    t_all = []
    while len(rows) < n:
        h_p2i = random_view(rng, spec, SIZE, min_per_family=min_per_family)
        if h_p2i is None:
            continue
        img = add_clutter(render_view(tex, ppm, h_p2i, SIZE, noise_seed=len(rows)), rng)
        h_true = np.linalg.inv(h_p2i)
        hint = heading_deg(h_true, SIZE)
        tr = CameraTracker(spec, {}, params or CameraParams(), SIZE, orientation_heading_deg=hint)
        t0 = time.time()
        row = tr.update(0, img)
        t_all.append(time.time() - t0)
        if row.h is None:
            rows.append({"locked": False, "err": None, "state": row.state})
        else:
            rows.append({"locked": True, "err": median_error_m(row.h, h_true), "state": row.state})
    locked = [r for r in rows if r["locked"]]
    good = [r for r in locked if r["err"] <= 0.5]
    return {
        "views": len(rows), "locked": len(locked), "locked_pct": 100.0 * len(locked) / len(rows),
        "locked_and_within_0.5m": len(good), "within_0.5m_pct_of_views": 100.0 * len(good) / len(rows),
        "precision_pct_of_locked": 100.0 * len(good) / max(1, len(locked)),
        "wrong_locks": [round(r["err"], 1) for r in locked if r["err"] > 0.5],
        "median_error_m_of_good": float(np.median([r["err"] for r in good])) if good else None,
        "seconds_per_view_mean": float(np.mean(t_all)),
    }


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--n", type=int, default=40)
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--min-per-family", type=int, default=2, help="views must show this many distinct lines per family")
    a = ap.parse_args()
    print(json.dumps(evaluate(a.n, a.seed, min_per_family=a.min_per_family), indent=2))
