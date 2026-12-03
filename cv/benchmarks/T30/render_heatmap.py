"""Heatmaps on the pitch plan from a moving-camera run: per team and per track (T30 acceptance 4).

    python cv/benchmarks/T30/render_heatmap.py --run-out <out dir> --name fra-usa_010

Reads tracks/ (pitch_x, pitch_y; rows whose position is UNKNOWN are skipped, never filled) and teams/; the density is a
Gaussian kernel (sigma 2 m) over a 1 m grid. Writes PNGs and `heatmap_summary.json` (numbers only) to
%SPTB_DATA_DIR%\\reports\\T30\\<name>\\ (footage-derived images stay out of git).
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import cv2
import numpy as np
from scipy.ndimage import gaussian_filter

from common import draw_pitch, load_run, report_dir, spec_of, team_of

SIGMA_M = 2.0
GRID_M = 1.0


def density(xy: np.ndarray, spec, sigma_m: float = SIGMA_M, grid_m: float = GRID_M) -> np.ndarray:
    """KDE on a `grid_m` grid covering the pitch plus 3 m around it: counts per cell smoothed with a Gaussian."""
    nx = int(np.ceil(spec.length_m / grid_m)) + 6
    ny = int(np.ceil(spec.width_m / grid_m)) + 6
    ix = np.floor(xy[:, 0] / grid_m).astype(int) + 3
    iy = np.floor(xy[:, 1] / grid_m).astype(int) + 3
    ok = (ix >= 0) & (ix < nx) & (iy >= 0) & (iy < ny)
    h = np.zeros((ny, nx))
    np.add.at(h, (iy[ok], ix[ok]), 1.0)
    return gaussian_filter(h, sigma_m / grid_m)


def render(dens: np.ndarray, spec, title: str, scale: float = 6.0, margin: int = 24) -> np.ndarray:
    base, px = draw_pitch(spec, scale, margin)
    if dens.max() > 0:
        d = (dens / dens.max() * 255).astype(np.uint8)
        big = cv2.resize(d, None, fx=scale * GRID_M, fy=scale * GRID_M, interpolation=cv2.INTER_CUBIC)
        # cell (3, 3) of the grid is pitch (0, 0): shift by the 3 m border
        h, w = base.shape[:2]
        canvas = np.zeros((h, w), np.uint8)
        x0, y0 = int(margin - 3 * scale), int(margin - 3 * scale)
        xs, ys = max(0, x0), max(0, y0)
        xe, ye = min(w, x0 + big.shape[1]), min(h, y0 + big.shape[0])
        canvas[ys:ye, xs:xe] = big[ys - y0 : ye - y0, xs - x0 : xe - x0]
        heat = cv2.applyColorMap(canvas, cv2.COLORMAP_JET)
        alpha = (canvas.astype(np.float32) / 255.0)[:, :, None] * 0.75
        base = (base * (1 - alpha) + heat * alpha).astype(np.uint8)
        from common import draw_pitch as _dp  # redraw the lines over the heat
        lines, _ = _dp(spec, scale, margin)
        mask = (lines == (235, 235, 235)).all(axis=2)
        base[mask] = (235, 235, 235)
    cv2.putText(base, title, (margin, 16), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (255, 255, 255), 1, cv2.LINE_AA)
    return base


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--run-out", type=Path, required=True)
    ap.add_argument("--name", required=True, help="sub-folder of reports/T30")
    ap.add_argument("--top-tracks", type=int, default=6)
    ap.add_argument("--min-pitch-conf", type=float, default=0.0)
    args = ap.parse_args(argv)
    run = load_run(args.run_out)
    spec = spec_of(run["manifest"])
    tr = run["tracks"]
    if tr is None or "pitch_x" not in tr.schema.names:
        raise SystemExit("this run has no pitch_x / pitch_y columns (camera.mode must be 'moving')")
    out = report_dir(args.name)
    tid = np.array(tr.column("track_id").to_pylist())
    px = np.array([np.nan if v is None else v for v in tr.column("pitch_x").to_pylist()])
    py = np.array([np.nan if v is None else v for v in tr.column("pitch_y").to_pylist()])
    pc = np.array([np.nan if v is None else v for v in tr.column("pitch_conf").to_pylist()])
    known = np.isfinite(px) & np.isfinite(py) & (np.nan_to_num(pc) >= args.min_pitch_conf)
    teams = team_of(run["teams"])
    summary = {"rows": int(len(tid)), "rows_with_pitch_position": int(known.sum()), "pitch": spec.as_dict(),
               "teams": {}, "tracks": {}, "note": "rows with UNKNOWN position are skipped, not filled"}
    for team in ("a", "b"):
        ids = [t for t, k in teams.items() if k == team]
        sel = known & np.isin(tid, ids)
        xy = np.column_stack((px[sel], py[sel]))
        summary["teams"][team] = {"tracks": len(ids), "rows": int(sel.sum())}
        cv2.imwrite(str(out / f"heatmap_team_{team}.png"), render(density(xy, spec), spec, f"team {team}  rows {int(sel.sum())}  pitch {spec.length_m:g}x{spec.width_m:g} m ({spec.status})"))
    counts = {int(t): int((known & (tid == t)).sum()) for t in np.unique(tid)}
    for t, n in sorted(counts.items(), key=lambda kv: -kv[1])[: args.top_tracks]:
        sel = known & (tid == t)
        xy = np.column_stack((px[sel], py[sel]))
        summary["tracks"][str(t)] = {"rows": n, "team": teams.get(t, "unknown")}
        cv2.imwrite(str(out / f"heatmap_track_{t}.png"), render(density(xy, spec), spec, f"track {t} (team {teams.get(t, 'unknown')}) rows {n}"))
    (out / "heatmap_summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(json.dumps({k: v for k, v in summary.items() if k != "tracks"}))
    print("wrote", out)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
