"""Run one tactical-cam clip through `sptb_cv run` in moving-camera mode and summarise it (numbers only).

    python cv/benchmarks/T30/run_clip.py --clip fra-usa_010 --out <abs dir> [--orientation <json>] [--anchors <json>]
        [--tracking pitch|botsort_cmc] [--start 0 --end 1799] [--device dml|cpu|cuda] [--detect-stride 1] [--tiles auto]

One CV job at a time (machine is RAM-limited). The summary (`summary.json` next to the manifest) has the camera state
shares, residual median/p90, registration/pipeline fps and track plausibility (pitch speeds); no footage is written.
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
from pathlib import Path

import numpy as np

from sptb_cv import paths
from sptb_cv.cvio.outputs import read_parts

CLIPS = paths.get_data_dir() / "tactical-cam" / "wwc2019-fra-usa" / "clips"
SRC = Path(__file__).resolve().parents[2] / "src"


def make_config(args) -> dict:
    cam: dict = {"mode": "moving", "anchors": str(args.anchors) if args.anchors else None,
                 "orientation": str(args.orientation) if args.orientation else None,
                 "tracking": args.tracking, "pitch": {"length_m": 105, "width_m": 68, "status": "assumed"},
                 "params": json.loads(args.camera_params) if args.camera_params else {}}
    return {
        "contract": "cv-io-v1",
        "detector": {"model": "yolox-m", "strategy": "tiled", "tiles": "auto", "min_score": 0.1, "batch": "auto",
                     "detect_stride": args.detect_stride},
        "tracker": {"name": "botsort" if args.tracking == "botsort_cmc" else "bytetrack", "op_threshold": 0.75, "low_conf_threshold": 0.35, "lost_buffer": 60, "min_consec": 2},
        "pitch_polygon": None,
        "team": {"enabled": args.team, "references": None},
        "frames": {"start": args.start, "end": args.end},
        "checkpoint_every": 500,
        "camera": cam,
    }


def track_plausibility(trk, fps: float) -> dict:
    tid = np.array(trk.column("track_id").to_pylist())
    fr = np.array(trk.column("frame").to_pylist())
    px = np.array([np.nan if v is None else v for v in trk.column("pitch_x").to_pylist()])
    py = np.array([np.nan if v is None else v for v in trk.column("pitch_y").to_pylist()])
    src = np.array(trk.column("source").to_pylist())
    order = np.lexsort((fr, tid))
    tid, fr, px, py, src = tid[order], fr[order], px[order], py[order], src[order]
    speeds = []
    for t in np.unique(tid):
        sel = tid == t
        f, x, y = fr[sel], px[sel], py[sel]
        ok = np.isfinite(x) & np.isfinite(y)
        f, x, y = f[ok], x[ok], y[ok]
        if len(f) < 2:
            continue
        gap = np.diff(f)
        d = np.hypot(np.diff(x), np.diff(y))
        good = gap <= 3
        speeds.extend((d[good] / (gap[good] / fps)).tolist())
    lengths = [int((tid == t).sum()) for t in np.unique(tid)]
    sp = np.array(speeds) if speeds else np.array([0.0])
    return {
        "tracks": len(lengths), "rows": int(len(tid)),
        "mean_track_len_frames": float(np.mean(lengths)) if lengths else None,
        "median_track_len_frames": float(np.median(lengths)) if lengths else None,
        "speed_m_s": {"median": float(np.median(sp)), "p95": float(np.percentile(sp, 95)), "p99": float(np.percentile(sp, 99)),
                      "share_over_12": float(np.mean(sp > 12.0)), "n_steps": int(len(speeds))},
    }


def summarise(out: Path) -> dict:
    man = json.loads((out / "manifest.json").read_text(encoding="utf-8"))
    cam = man.get("camera", {})
    fps = man["video"]["fps_num"] / man["video"]["fps_den"]
    s = {"status": man["status"], "frames_done": man["frames_done"], "elapsed_s": man["timing"]["elapsed_s"],
         "pipeline_fps": man["timing"]["fps"], "camera": cam}
    if man["parts"].get("tracks"):
        s["tracks"] = track_plausibility(read_parts(out, man, "tracks"), fps)
    (out / "summary.json").write_text(json.dumps(s, indent=2), encoding="utf-8")
    return s


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--clip", required=True)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--orientation", type=Path)
    ap.add_argument("--anchors", type=Path)
    ap.add_argument("--tracking", default="pitch", choices=("pitch", "botsort_cmc"))
    ap.add_argument("--start", type=int, default=0)
    ap.add_argument("--end", type=int, default=None)
    ap.add_argument("--device", default="dml")
    ap.add_argument("--detect-stride", type=int, default=1)
    ap.add_argument("--camera-params", default="", help="JSON overrides of CameraParams")
    ap.add_argument("--team", action="store_true")
    ap.add_argument("--resume", action="store_true", help="continue a run that was stopped (same config)")
    ap.add_argument("--summary-only", action="store_true")
    args = ap.parse_args(argv)
    if args.summary_only:
        print(json.dumps(summarise(args.out), indent=2))
        return 0
    cfg = make_config(args)
    args.out.mkdir(parents=True, exist_ok=True)
    cfg_path = args.out.parent / (args.out.name + ".config.json")
    cfg_path.write_text(json.dumps(cfg, indent=2), encoding="utf-8")
    env = dict(os.environ, PYTHONPATH=str(SRC) + os.pathsep + os.environ.get("PYTHONPATH", ""), PYTHONIOENCODING="utf-8")
    cmd = [sys.executable, "-m", "sptb_cv", "run", "--video", str(CLIPS / f"{args.clip}.mp4"), "--out", str(args.out),
           "--config", str(cfg_path), "--device", args.device]
    if args.resume:
        cmd.append("--resume")
    rc = subprocess.run(cmd, env=env, stdout=subprocess.DEVNULL).returncode
    print("exit", rc)
    print(json.dumps(summarise(args.out), indent=2))
    return rc


if __name__ == "__main__":
    raise SystemExit(main())
