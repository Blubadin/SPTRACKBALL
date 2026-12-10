"""Acceptance 4 with the T14 blind labels (132877, 80 labelled tracks of the T14 CLI run).

The labelled tracks of the T14 run (ByteTrack, YOLOX-M) tell where non-player people were (label `ref` = referee/assistants,
`other` = staff, substitutes, spectators at the line; `gk`/`a`/`b` = players). Their boxes are the reference for "non-player
rows". A track of the tracker under test is MIXED when it has at least MIN_ROWS rows on a `ref` box AND at least MIN_ROWS
rows on a GT player box (IoU >= 0.5, same frame; a row is claimed by the best-IoU one). Also reports the same with
`ref + other`. Counted on tracker output over the whole clip (not only in the pitch polygon).
Usage: python referee_mix_labels.py --seeds 1 2 3 4 5
"""

from __future__ import annotations

import argparse
import csv
import json

import numpy as np

from sptb_cv import paths
from sptb_cv.eval.detection import compute_iou_matrix
from sptb_cv.eval.mot_io import load_mot_gt

from common import SEEDS, add_noise, baseline_tracks, load_clip
from run_eval import parse_params, run_v2

import importlib.util  # noqa: E402

_spec = importlib.util.spec_from_file_location("t14_common", paths.get_repo_root() / "cv" / "benchmarks" / "T14" / "common.py")
_t14 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_t14)  # T14's helpers (its module is also called `common`, so it is loaded under another name)
load_run, tracks_by_frame = _t14.load_run, _t14.tracks_by_frame

MIN_ROWS = 15
CLIP = "132877"


def non_player_boxes(labels_to_use: set[str]):
    root = paths.get_data_dir()
    _, trk = load_run(root / "runs" / "T14" / f"team_{CLIP}")
    by_frame = tracks_by_frame(trk)
    lab = {}
    with open(root / "reports" / "T14" / CLIP / f"labels_{CLIP}.csv", encoding="utf-8") as fh:
        for r in csv.DictReader(fh):
            lab[int(r["track_id"])] = r["label"]
    out = {}
    for f, (ids, boxes, _) in by_frame.items():
        sel = [i for i, t in enumerate(ids.tolist()) if lab.get(int(t)) in labels_to_use]
        if sel:
            out[f] = boxes[sel]
    return out, lab


def mixed(tracks, gt, nonp) -> dict:
    cnt: dict[int, list[int]] = {}
    for f, (ids, boxes, _) in tracks.items():
        if len(ids) == 0:
            continue
        iou_g = compute_iou_matrix(boxes, gt[f][1]).max(axis=1) if f in gt and len(gt[f][1]) else np.zeros(len(ids))
        iou_n = compute_iou_matrix(boxes, nonp[f]).max(axis=1) if f in nonp else np.zeros(len(ids))
        for k, tid in enumerate(ids.tolist()):
            c = cnt.setdefault(int(tid), [0, 0])
            if iou_n[k] >= 0.5 and iou_n[k] > iou_g[k]:
                c[1] += 1
            elif iou_g[k] >= 0.5:
                c[0] += 1
    n_mixed = sum(1 for c in cnt.values() if c[0] >= MIN_ROWS and c[1] >= MIN_ROWS)
    n_nonp = sum(1 for c in cnt.values() if c[1] >= MIN_ROWS)
    return {"tracks_with_nonplayer_rows": n_nonp, "mixed": n_mixed, "tracks": len(cnt)}


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--seeds", nargs="+", type=int, default=list(SEEDS))
    ap.add_argument("--model", default="yolox-m")
    a = ap.parse_args(argv)
    gt = load_mot_gt(paths.get_data_dir() / "soccertrack-v2" / "mot" / f"{CLIP}.txt")
    ref_only, lab = non_player_boxes({"ref"})
    ref_other, _ = non_player_boxes({"ref", "other"})
    n_lab = {k: sum(1 for v in lab.values() if v == k) for k in set(lab.values())}
    print("T14 labels used:", n_lab, flush=True)
    dets0, meta, cols = load_clip(CLIP, a.model)
    n = int(meta["frame_count"])
    out = paths.get_data_dir() / "reports" / "T29" / "referee_mix_labels.jsonl"
    for seed in a.seeds:
        d = add_noise(dets0, seed)
        res = {}
        for name, trk in (("base", baseline_tracks(d, n, a.model)), ("v2", run_v2(d, cols, n, parse_params(a.model, []))[0])):
            res[name] = {"ref": mixed(trk, gt, ref_only), "ref_plus_other": mixed(trk, gt, ref_other)}
        row = {"clip": CLIP, "model": a.model, "seed": seed, "labels_used": n_lab, **res}
        print(json.dumps(row), flush=True)
        with open(out, "a", encoding="utf-8") as fh:
            fh.write(json.dumps(row) + "\n")


if __name__ == "__main__":
    main()
