"""Parameter sweep on the TUNING clip(s) only (never the test clips): runs several V2Params settings in parallel
(few workers: shared machine) on the first N frames, mean over a few noise seeds.

Usage: python sweep.py --clip 117093 --model yolox-m --frames 2500 --seeds 1 2 --workers 3 -- "w_iou=2 gate_sigma=3.5" "w_iou=2 gate_sigma=3"
"""
from __future__ import annotations
import argparse
import json
from multiprocessing import Pool

import numpy as np

from common import TEST_CLIPS, Scorer, add_noise, load_clip
from run_eval import parse_params, run_v2

_G = {}


def _init(clip, model, frames):
    dets, meta, cols = load_clip(clip, model)
    _G.update(dets=dets, meta=meta, cols=cols, scorer=Scorer(clip, meta, frames), model=model, frames=frames)


def _job(arg):
    pstr, seed = arg
    n = _G["scorer"].n
    dets = {f: v for f, v in add_noise(_G["dets"], seed).items() if f < n}
    if pstr == "BASE":
        from common import baseline_tracks
        tracks = baseline_tracks(dets, n, _G["model"])
    else:
        tracks, _ = run_v2(dets, _G["cols"], n, parse_params(_G["model"], pstr.split()))
    m = _G["scorer"].score(tracks, name=f"sw{seed}")
    return pstr, seed, m


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--clip", default="117093")
    ap.add_argument("--model", default="yolox-m")
    ap.add_argument("--frames", type=int, default=2500)
    ap.add_argument("--seeds", type=int, nargs="+", default=[1, 2])
    ap.add_argument("--workers", type=int, default=3)
    ap.add_argument("--out", default=None)
    ap.add_argument("sets", nargs="*")
    a = ap.parse_args()
    assert a.clip not in TEST_CLIPS, "never tune on the test clips"
    jobs = [(s, seed) for s in a.sets for seed in a.seeds]
    res = {}
    with Pool(a.workers, initializer=_init, initargs=(a.clip, a.model, a.frames)) as pool:
        for pstr, seed, m in pool.imap_unordered(_job, jobs):
            res.setdefault(pstr, []).append(m)
    for pstr in a.sets:
        ms = res[pstr]
        mean = {k: float(np.mean([m[k] for m in ms])) for k in ("hota", "assa", "idf1", "idsw")}
        print(f"{pstr or '(defaults)':70s} hota={mean['hota']:.4f} assa={mean['assa']:.4f} idf1={mean['idf1']:.4f} idsw={mean['idsw']:.0f}", flush=True)
        if a.out:
            with open(a.out, "a", encoding="utf-8") as f:
                f.write(json.dumps({"clip": a.clip, "model": a.model, "frames": a.frames, "seeds": a.seeds, "params": pstr, **mean}) + "\n")


if __name__ == "__main__":
    main()
