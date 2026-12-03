"""Shared helpers for the T30 report scripts (reads a finished `sptb_cv run` output folder; footage-derived outputs go
only to %SPTB_DATA_DIR%\\reports\\T30, never into git)."""

from __future__ import annotations

import json
import sys
from pathlib import Path

import cv2
import numpy as np
import pyarrow as pa
import pyarrow.parquet as pq

from sptb_cv import paths
from sptb_cv.camera.homography import apply_h
from sptb_cv.camera.pitch_model import PitchSpec, model_polylines

REPORT_ROOT = paths.get_data_dir() / "reports" / "T30"
TEAM_BGR = {"a": (60, 60, 230), "b": (230, 120, 40), "none": (0, 215, 255), "unknown": (180, 180, 180)}


def report_dir(name: str, allow_other: Path | None = None) -> Path:
    """`<data>/reports/T30/<name>`; the report scripts refuse to write anywhere else."""
    d = (allow_other or REPORT_ROOT / name).resolve()
    if REPORT_ROOT.resolve() not in d.parents and d != REPORT_ROOT.resolve():
        raise SystemExit(f"refusing to write outside {REPORT_ROOT}: {d}")
    d.mkdir(parents=True, exist_ok=True)
    return d


def load_run(out: Path) -> dict:
    manifest = json.loads((out / "manifest.json").read_text(encoding="utf-8"))

    def table(name: str) -> pa.Table | None:
        parts = manifest.get("parts", {}).get(name, [])
        if not parts:
            return None
        return pa.concat_tables([pq.read_table(out / name / p) for p in parts])

    return {"manifest": manifest, "tracks": table("tracks"), "teams": table("teams"), "camera": table("camera"),
            "video": manifest["video"]["path"]}


def team_of(teams: pa.Table | None) -> dict[int, str]:
    if teams is None:
        return {}
    return {int(t): str(k) for t, k in zip(teams.column("track_id").to_pylist(), teams.column("team").to_pylist())}


def spec_of(manifest: dict) -> PitchSpec:
    p = manifest["config_effective"]["camera"]["pitch"]
    return PitchSpec(p["length_m"], p["width_m"], p["status"])


def draw_pitch(spec: PitchSpec, scale: float = 6.0, margin: int = 24) -> tuple[np.ndarray, callable]:
    """Plan view image (X right, Y down, like domain-v1 section 3) and a function pitch metres -> pixel."""
    w = int(spec.length_m * scale + 2 * margin)
    h = int(spec.width_m * scale + 2 * margin)
    img = np.full((h, w, 3), (45, 110, 45), np.uint8)

    def px(p):
        return int(round(margin + p[0] * scale)), int(round(margin + p[1] * scale))

    for pl in model_polylines(spec, 0.5).values():
        cv2.polylines(img, [np.array([px(p) for p in pl], np.int32).reshape(-1, 1, 2)], False, (235, 235, 235), 1, cv2.LINE_AA)
    return img, px


def homography_rows(camera: pa.Table | None) -> dict[int, np.ndarray | None]:
    out: dict[int, np.ndarray | None] = {}
    if camera is None:
        return out
    cols = [camera.column(f"h{r}{c}").to_pylist() for r in range(3) for c in range(3)]
    for i, f in enumerate(camera.column("frame").to_pylist()):
        v = [c[i] for c in cols]
        out[int(f)] = None if any(x is None for x in v) else np.array(v, dtype=np.float64).reshape(3, 3)
    return out


def draw_model_on_frame(img: np.ndarray, spec: PitchSpec, h_img2pitch: np.ndarray, colour=(0, 255, 255)) -> None:
    hinv = np.linalg.inv(h_img2pitch)
    for pl in model_polylines(spec, 0.5).values():
        xy = apply_h(hinv, pl)
        ok = np.isfinite(xy).all(axis=1) & (np.abs(xy) < 20000).all(axis=1)
        run = []
        for p, g in zip(xy, ok):
            if g:
                run.append(p)
            else:
                if len(run) > 1:
                    cv2.polylines(img, [np.round(np.array(run)).astype(np.int32).reshape(-1, 1, 2)], False, colour, 1, cv2.LINE_AA)
                run = []
        if len(run) > 1:
            cv2.polylines(img, [np.round(np.array(run)).astype(np.int32).reshape(-1, 1, 2)], False, colour, 1, cv2.LINE_AA)


def eprint(*a) -> None:
    print(*a, file=sys.stderr)
