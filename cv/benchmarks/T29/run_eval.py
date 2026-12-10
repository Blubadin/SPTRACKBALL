"""Score tracker v2 (and the ByteTrack baseline) on cached detections with 5 noise seeds (in-pitch, T13 method).

Usage: python run_eval.py --clips 117093 --models yolox-m --mode v2|base [--param key=value ...] [--tag NAME] [--seeds 1 2 3 4 5]
Appends one JSON line per (clip, model, seed) to SPTB_DATA_DIR/reports/T29/<tag>.jsonl and prints mean +- sd.
"""

from __future__ import annotations

import argparse
import json
import time
from dataclasses import fields, replace

import numpy as np

from sptb_cv import paths
from sptb_cv.track.v2 import TrackerV2, V2Params

from common import SEEDS, Scorer, add_noise, baseline_tracks, load_clip, mean_sd

MODEL_PARAMS = {  # v2 defaults (V2Params) are used for both detectors; the per-model dict is only for experiments
    "yolox-m": {},
    "rf-detr-s": {},
}


def parse_params(model: str, kv: list[str]) -> V2Params:
    base = V2Params(**MODEL_PARAMS[model])
    types = {f.name: f.type for f in fields(V2Params)}
    upd = {}
    for item in kv or []:
        k, v = item.split("=")
        t = types[k]
        upd[k] = (v.lower() in ("1", "true", "yes")) if "bool" in str(t) else (int(v) if "int" in str(t) else float(v))
    return replace(base, **upd)


def run_v2(dets, cols, n, params: V2Params, use_colour=True, merge=None):
    tr = TrackerV2(params)
    out = {}
    for f in range(n):
        if f in dets:
            b, s = dets[f]
            c = cols.get(f) if use_colour else None
        else:
            b, s, c = np.empty((0, 4)), np.empty((0,)), None
        ids, bx, sc = tr.update(b, s, colours=c)
        if len(ids):
            out[f] = (ids, bx, sc)
    if params.merge:
        mp = tr.merge_map()
        out = {f: (np.array([mp.get(int(i), int(i)) for i in ids], dtype=np.int64), bx, sc) for f, (ids, bx, sc) in out.items()}
    return out, tr


_G: dict = {}


def _init(clip, model, mode, tag, param, max_frames, no_colour):
    dets0, meta, cols = load_clip(clip, model)
    scorer = Scorer(clip, meta, max_frames)
    _G.update(dets0=dets0, meta=meta, cols=cols, scorer=scorer, clip=clip, model=model, mode=mode, tag=tag, param=param,
              no_colour=no_colour, n=scorer.n if max_frames else int(meta["frame_count"]))


def _job(seed):
    g = _G
    n = g["n"]
    dets = add_noise(g["dets0"], seed)
    t0 = time.perf_counter()
    extra = {}
    if g["mode"] == "base":
        tracks = baseline_tracks(dets, n, g["model"])
    else:
        params = parse_params(g["model"], g["param"])
        tracks, tr = run_v2(dets, g["cols"], n, params, use_colour=not g["no_colour"])
        extra = {"n_tracks": len(tr.tracklets())}
    dt = time.perf_counter() - t0
    m = g["scorer"].score(tracks, name=f"{g['tag']}_{seed}")
    return {"tag": g["tag"], "clip": g["clip"], "model": g["model"], "mode": g["mode"], "seed": seed, "params": g["param"],
            "seconds": round(dt, 2), "ms_per_frame": round(1000 * dt / n, 3),
            **{k: round(v, 6) if isinstance(v, float) else v for k, v in m.items()}, **extra}


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--clips", nargs="+", required=True)
    ap.add_argument("--models", nargs="+", default=["yolox-m"])
    ap.add_argument("--mode", choices=["v2", "base"], default="v2")
    ap.add_argument("--param", nargs="*", default=[])
    ap.add_argument("--tag", default="scratch")
    ap.add_argument("--seeds", nargs="+", type=int, default=list(SEEDS))
    ap.add_argument("--no-colour", action="store_true")
    ap.add_argument("--max-frames", type=int, default=None, help="tuning speed-up: score only the first N frames")
    ap.add_argument("--workers", type=int, default=1)
    args = ap.parse_args(argv)
    out_dir = paths.get_data_dir() / "reports" / "T29"
    out_dir.mkdir(parents=True, exist_ok=True)
    from multiprocessing import Pool

    for clip in args.clips:
        for model in args.models:
            initargs = (clip, model, args.mode, args.tag, args.param, args.max_frames, args.no_colour)
            if args.workers > 1:
                with Pool(args.workers, initializer=_init, initargs=initargs) as pool:
                    rows = pool.map(_job, args.seeds)
            else:
                _init(*initargs)
                rows = [_job(sd) for sd in args.seeds]
            with open(out_dir / f"{args.tag}.jsonl", "a", encoding="utf-8") as fh:
                for row in rows:
                    fh.write(json.dumps(row) + "\n")
            summ = {k: mean_sd(rows, k) for k in ("hota", "assa", "idf1", "idsw")}
            print(clip, model, args.mode, args.param, " ".join(f"{k}={v[0]:.4f}+-{v[1]:.4f}" for k, v in summ.items()),
                  f"ms/f={np.mean([r['ms_per_frame'] for r in rows]):.2f}", flush=True)


if __name__ == "__main__":
    main()
