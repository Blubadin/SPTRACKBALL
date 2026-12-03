"""How much does HOTA/IDF1 move when T03's cached detections get float-level noise? (explains acceptance 2 gap)

Takes the T03 detection cache (CUDA) of a clip, adds tiny noise (box sigma in px, score sigma), re-runs the same
ByteTrack config and scores in_pitch like T03. Seed 0 with zero noise reproduces results.csv.
"""

from __future__ import annotations

import argparse
import json

import numpy as np

from sptb_cv import paths
from sptb_cv.detect.cache import get_cache_path, load_detections_parquet
from sptb_cv.eval.mot_io import load_mot_gt
from sptb_cv.eval.pitch import filter_tracks_by_pitch, load_pitch_masks
from sptb_cv.eval.tracking import evaluate_tracking
from sptb_cv.track.runners import TrackerConfig, track_from_detections


def main(argv=None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--clip", default="132877")
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--box-sigma", type=float, default=0.0)
    ap.add_argument("--score-sigma", type=float, default=0.0)
    ap.add_argument("--run-out", default=None, help="use the detections parts of a `sptb_cv run` folder instead")
    args = ap.parse_args(argv)
    cid = args.clip
    gt = load_mot_gt(paths.get_data_dir() / "soccertrack-v2" / "mot" / f"{cid}.txt")
    poly = load_pitch_masks(paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "pitch_masks.json")[cid]
    dets, meta = load_detections_parquet(get_cache_path(cid, "yolox-m", "tiled"))
    if args.run_out:
        from pathlib import Path

        from sptb_cv.cvio.outputs import read_parts

        out = Path(args.run_out)
        man = json.loads((out / "manifest.json").read_text(encoding="utf-8"))
        t = read_parts(out, man, "detections")
        f = t.column("frame").to_numpy()
        b = np.column_stack([t.column(c).to_numpy() for c in ("x1", "y1", "x2", "y2")]).astype(np.float64)
        sc = t.column("score").to_numpy().astype(np.float64)
        dets = {int(fr): (b[f == fr], sc[f == fr]) for fr in np.unique(f)}
    rng = np.random.default_rng(args.seed)
    noisy = {}
    for f, (b, s) in dets.items():
        noisy[f] = (b + rng.normal(0, args.box_sigma, b.shape) if args.box_sigma else b,
                    s + rng.normal(0, args.score_sigma, s.shape) if args.score_sigma else s)
    n = int(meta["frame_count"])
    cfg = TrackerConfig("bytetrack", 25.0, 0.35, 100, 0.75, 60, 0.75, 0.75, 2)
    tr = track_from_detections(noisy, n, cfg)
    tm = evaluate_tracking(filter_tracks_by_pitch(gt, poly), filter_tracks_by_pitch(tr, poly), num_frames=n,
                           width=int(meta["width"]), height=int(meta["height"]), fps=25.0, seq_name=cid, tracker_name=f"noise{args.seed}")
    print(json.dumps({"clip": cid, "source": args.run_out or "T03 cache", "seed": args.seed, "box_sigma": args.box_sigma, "score_sigma": args.score_sigma,
                      "hota": round(tm.hota, 6), "idf1": round(tm.idf1, 6), "idsw": tm.idsw}), flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
