"""Estimate the GSR->video frame offset from player motion (no ball needed).

For anchor A and frames f in A..A+n-1: take the tiled RF-DETR person detections on video frame f and,
for every GSR player (category 1/2), the nearest detection centre (<= 45 px). If GSR file number f+1+k
describes video frame f, then  det_x - gsr_x(f) = -k * vx - bias  where vx is the GSR centre velocity
(px/frame). The least-squares slope of (det_x - gsr_x) against vx is therefore  -k  (frames).
Box centres are used because GSR boxes in this file are pitch-derived (h=43 px fixed), not tight boxes.

Usage (PYTHONPATH=cv/src): python alignment_slope.py --anchors 3000 12000 --n 30
"""

from __future__ import annotations

import argparse
import json

import cv2
import numpy as np

import check_alignment as ca
from sptb_cv.detect.onnx_detector import OnnxPersonDetector
from sptb_cv.detect.tiling import compute_pitch_tiles


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", default="rf-detr-n")
    ap.add_argument("--device-id", type=int, default=1)
    ap.add_argument("--anchors", type=int, nargs="+", default=[3000, 12000, 24000, 36000, 48000, 60000])
    ap.add_argument("--n", type=int, default=30)
    ap.add_argument("--out", default="alignment_slope.json")
    args = ap.parse_args()

    rows = np.load(ca.BOXES)["rows"]
    rows = rows[np.isin(rows[:, 1], (1, 2))]
    rows = rows[np.argsort(rows[:, 0], kind="stable")]
    starts = np.searchsorted(rows[:, 0], np.arange(70000))

    def frame_tracks(f: int) -> dict[int, tuple[float, float]]:
        r = rows[starts[f] : starts[f + 1]]
        return {int(t): (cx, cy) for t, cx, cy in zip(r[:, 2], r[:, 3], r[:, 4])}

    det = OnnxPersonDetector(args.model, session=ca.make_session(args.model, args.device_id))
    tiles = compute_pitch_tiles(4096, 1080)
    results = []
    for a in args.anchors:
        cap = cv2.VideoCapture(str(ca.VIDEO))
        cap.set(cv2.CAP_PROP_POS_FRAMES, a)
        xs, vs = [], []
        for i in range(args.n):
            ok, fr = cap.read()
            if not ok:
                break
            f = a + i
            d, _ = det.detect_frame(fr, strategy="tiled", score_threshold=0.5, tiles=tiles)
            if len(d) == 0 or f < 1:
                continue
            dc = np.column_stack(((d[:, 0] + d[:, 2]) / 2, (d[:, 1] + d[:, 3]) / 2))
            t0, tm, tp = frame_tracks(f), frame_tracks(f - 1), frame_tracks(f + 1)
            for t, (cx, cy) in t0.items():
                if t not in tm or t not in tp:
                    continue
                dist = np.hypot(dc[:, 0] - cx, dc[:, 1] - cy)
                j = int(np.argmin(dist))
                if dist[j] > 45:
                    continue
                xs.append(dc[j, 0] - cx)
                vs.append((tp[t][0] - tm[t][0]) / 2)
        cap.release()
        x, v = np.array(xs), np.array(vs)
        design = np.column_stack((v, np.ones_like(v)))
        sol, *_ = np.linalg.lstsq(design, x, rcond=None)
        resid = x - design @ sol
        se = float(np.sqrt(resid.var() / (len(v) * v.var())))
        res = {"anchor": a, "n_pairs": len(x), "offset_k_frames": float(-sol[0]), "se": se, "bias_px": float(sol[1])}
        results.append(res)
        print(res, flush=True)
    (ca.OUT / args.out).write_text(json.dumps(results, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
