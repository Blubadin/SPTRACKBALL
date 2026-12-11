"""Acceptance 4 (GT-derived proxy): tracks that hold both a player segment and a non-player segment.

SoccerTrack GT only has the 22 players, so a person inside the pitch that no GT box matches is a referee, assistant,
substitute or clutter. A track is MIXED when, inside the pitch polygon, it has at least MIN_ROWS rows matched to a GT player
(IoU >= 0.5, per-frame Hungarian) AND a run of at least MIN_RUN consecutive frames that match no GT player (a referee that took
over a player's ID or the other way round). `pure_nonplayer` counts tracks (>= 50 rows) with < 10 % player rows: a clean
referee/staff track. Blind human labels of the tracks (cv/benchmarks/T14/make_label_sheets.py) are NOT part of this script.
Usage: python referee_mix.py --clips 132877 --models yolox-m --seeds 1 2 3 4 5
"""

from __future__ import annotations

import argparse
import json

import numpy as np
from scipy.optimize import linear_sum_assignment

from sptb_cv import paths
from sptb_cv.eval.detection import compute_iou_matrix
from sptb_cv.eval.pitch import filter_tracks_by_pitch

from common import SEEDS, Scorer, add_noise, baseline_tracks, load_clip
from run_eval import parse_params, run_v2

MIN_ROWS = 15
MIN_RUN = 15


def mixed_stats(tracks, scorer: Scorer) -> dict:
    pt = filter_tracks_by_pitch({f: v for f, v in tracks.items() if f < scorer.n}, scorer.poly)
    rows: dict[int, list[tuple[int, bool]]] = {}
    for f in sorted(pt):
        ids, boxes, _ = pt[f]
        gi, gb = scorer.gt_pitch.get(f, (np.empty(0, int), np.empty((0, 4))))
        matched = np.zeros(len(ids), dtype=bool)
        if len(gi) and len(ids):
            iou = compute_iou_matrix(gb, boxes)
            r, c = linear_sum_assignment(-iou)
            for a, b in zip(r, c):
                if iou[a, b] >= 0.5:
                    matched[b] = True
        for tid, m in zip(ids.tolist(), matched.tolist()):
            rows.setdefault(int(tid), []).append((f, bool(m)))
    mixed = pure = long_tracks = 0
    for tid, rr in rows.items():
        n = len(rr)
        if n >= 30:
            long_tracks += 1
        player = sum(1 for _, m in rr if m)
        longest = run = 0
        prev = None
        for f, m in rr:
            if not m:
                run = run + 1 if prev is not None and f - prev <= 1 else 1
                longest = max(longest, run)
            else:
                run = 0
            prev = f
        if player >= MIN_ROWS and longest >= MIN_RUN:
            mixed += 1
        if n >= 50 and player < 0.1 * n:
            pure += 1
    return {"tracks_in_pitch": len(rows), "tracks_30plus_rows": long_tracks, "mixed": mixed, "pure_nonplayer": pure}


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--clips", nargs="+", required=True)
    ap.add_argument("--models", nargs="+", default=["yolox-m"])
    ap.add_argument("--seeds", nargs="+", type=int, default=list(SEEDS))
    ap.add_argument("--param", nargs="*", default=[])
    ap.add_argument("--tag", default="referee_mix")
    a = ap.parse_args(argv)
    out = paths.get_data_dir() / "reports" / "T29" / f"{a.tag}.jsonl"
    for clip in a.clips:
        for model in a.models:
            dets0, meta, cols = load_clip(clip, model)
            n = int(meta["frame_count"])
            sc = Scorer(clip, meta)
            for seed in a.seeds:
                d = add_noise(dets0, seed)
                res = {}
                res["base"] = mixed_stats(baseline_tracks(d, n, model), sc)
                tr, _ = run_v2(d, cols, n, parse_params(model, a.param))
                res["v2"] = mixed_stats(tr, sc)
                row = {"clip": clip, "model": model, "seed": seed, **res}
                print(json.dumps(row), flush=True)
                with open(out, "a", encoding="utf-8") as fh:
                    fh.write(json.dumps(row) + "\n")


if __name__ == "__main__":
    main()
