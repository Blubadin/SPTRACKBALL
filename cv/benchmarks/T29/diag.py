"""Tuning-clip diagnostics only (never run on test clips): classify ID switches as fragmentation vs swap/theft."""
from __future__ import annotations
import sys
import numpy as np
from scipy.optimize import linear_sum_assignment
from sptb_cv import paths
from sptb_cv.eval.mot_io import load_mot_gt
from sptb_cv.eval.pitch import filter_tracks_by_pitch
from sptb_cv.eval.detection import compute_iou_matrix
from common import Scorer, load_clip, add_noise, baseline_tracks
from run_eval import run_v2, parse_params


def classify(gt, pred, n):
    last = {}  # gt id -> pred id
    alive_prev = set()
    seen_ids = set()
    frag = swap = other = 0
    nn = []
    for f in range(n):
        gi, gb = gt.get(f, (np.empty(0, int), np.empty((0, 4))))
        pi, pb, _ = pred.get(f, (np.empty(0, int), np.empty((0, 4)), None))
        cur_ids = set(int(i) for i in pi)
        if len(gi) and len(pi):
            iou = compute_iou_matrix(gb, pb)
            r, c = linear_sum_assignment(-iou)
            for a, b in zip(r, c):
                if iou[a, b] < 0.5:
                    continue
                g, p = int(gi[a]), int(pi[b])
                if g in last and last[g] != p:
                    old = last[g]
                    if p not in seen_ids:
                        frag += 1  # new id appears
                    elif old not in cur_ids and old in seen_ids:
                        other += 1  # old gone, new is an older id (merge / re-id)
                    else:
                        swap += 1  # old id still present elsewhere
                        ft = np.column_stack(((gb[:, 0] + gb[:, 2]) / 2, gb[:, 3]))
                        d = np.hypot(*(ft - ft[a]).T) / ((gb[a, 3] - gb[a, 1]) / 1.75)
                        d[a] = 1e9
                        nn.append(float(d.min()))
                last[g] = p
        seen_ids |= cur_ids
    print('swap events: nearest other GT (m) quantiles 10/50/90:', np.percentile(nn, [10, 50, 90]).round(2) if nn else None)
    return frag, swap, other


if __name__ == "__main__":
    clip, model, mode = sys.argv[1:4]
    assert clip not in ("118578", "132877"), "tuning clips only"
    dets, meta, cols = load_clip(clip, model)
    n = int(meta["frame_count"])
    sc = Scorer(clip, meta)
    d = add_noise(dets, 1)
    if mode == "base":
        tr = baseline_tracks(d, n, model)
    else:
        tr, _ = run_v2(d, cols, n, parse_params(model, sys.argv[4:]), use_colour="nocol" not in mode)
    pt = filter_tracks_by_pitch(tr, sc.poly)
    ids = set()
    for f, (i, b, s) in pt.items():
        ids |= set(i.tolist())
    print(mode, "unique ids in pitch", len(ids), "classes frag/new,swap(old id elsewhere),re-id", classify(sc.gt_pitch, pt, n))
    print(sc.score(tr))
