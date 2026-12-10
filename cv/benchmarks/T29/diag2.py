"""Tuning-clip only: list ID-switch events with context (who held which id)."""
from __future__ import annotations
import sys
import numpy as np
from scipy.optimize import linear_sum_assignment
from sptb_cv.eval.pitch import filter_tracks_by_pitch
from sptb_cv.eval.detection import compute_iou_matrix
from common import Scorer, load_clip, add_noise
from run_eval import run_v2, parse_params

clip, model, nmax = sys.argv[1], sys.argv[2], int(sys.argv[3])
assert clip not in ("118578", "132877")
dets, meta, cols = load_clip(clip, model)
sc = Scorer(clip, meta, nmax)
d = add_noise(dets, 1)
tr, _ = run_v2(d, cols, sc.n, parse_params(model, sys.argv[4:]))
pt = filter_tracks_by_pitch({f: v for f, v in tr.items() if f < sc.n}, sc.poly)
last = {}
ev = []
holder_prev = {}
for f in range(sc.n):
    gi, gb = sc.gt_pitch.get(f, (np.empty(0, int), np.empty((0, 4))))
    pi, pb, _ = pt.get(f, (np.empty(0, int), np.empty((0, 4)), None))
    cur = {}
    if len(gi) and len(pi):
        iou = compute_iou_matrix(gb, pb)
        r, c = linear_sum_assignment(-iou)
        for a, b in zip(r, c):
            if iou[a, b] >= 0.5:
                cur[int(gi[a])] = (int(pi[b]), float(iou[a, b]), gb[a])
    for g, (p, io, box) in cur.items():
        if g in last and last[g][0] != p:
            ev.append((f, g, last[g][0], p, last[g][1], io, last[g][2], f - last[g][3]))
        last[g] = (p, io, box, f)
# classify: pair swap = another GT h switched (b -> a) within 10 frames
byf = {}
for e in ev:
    byf.setdefault(e[0], []).append(e)
pair = 0
for e in ev:
    f, g, old, new = e[:4]
    for ff in range(f - 10, f + 11):
        for e2 in byf.get(ff, []):
            if e2[1] != g and e2[2] == new and e2[3] == old:
                pair += 1
                break
        else:
            continue
        break
print("events", len(ev), "of which part of a pair-swap (other GT swapped the same two ids within 10 frames):", pair)
gaps = np.array([e[7] for e in ev])
print("frames since previous match quantiles 25/50/75/90:", np.percentile(gaps, [25, 50, 75, 90]))
print("gap==1 (immediate switch):", int((gaps == 1).sum()), " gap<=5:", int((gaps <= 5).sum()), " gap>25:", int((gaps > 25).sum()))
ious = np.array([e[4] for e in ev]);
print("iou of previous match median", np.median(ious))
