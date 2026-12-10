"""Acceptance 5: tracker cost per frame (ms) on real frames of a tuning clip, colour crops included.

Decoding is excluded (the `run` pipeline decodes on its own thread). Compares with the detection time per frame of
T13 (`docs/plan/handoffs/cv.md`, dml-rtx4050 stride 1: 7.07 fps = 141 ms/frame). Prints the machine load next to the numbers.
Usage: python speed.py [clip] [model] [first_frame] [n_frames]
"""

from __future__ import annotations

import json
import os
import sys
import time

import cv2
import numpy as np

from sptb_cv import paths
from sptb_cv.track.runners import OnlineTracker, TrackerConfig
from sptb_cv.track.v2 import TrackerV2

from common import load_clip
from run_eval import MODEL_PARAMS, parse_params

DETECT_MS_PER_FRAME = {"dml-rtx4050 stride 1": 1000 / 7.071, "dml-rtx4050 stride 2": 1000 / 14.269, "cuda-rtx4050 stride 1": 1000 / 7.561}


def main(argv):
    clip = argv[0] if argv else "117093"
    model = argv[1] if len(argv) > 1 else "yolox-m"
    first = int(argv[2]) if len(argv) > 2 else 1000
    n = int(argv[3]) if len(argv) > 3 else 300
    assert clip not in ("118578", "132877"), "speed is measured on a tuning clip"
    dets, meta, _ = load_clip(clip, model)
    cap = cv2.VideoCapture(str(paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips" / f"{clip}.mp4"))
    cap.set(cv2.CAP_PROP_POS_FRAMES, first)
    imgs = []
    for _ in range(n):
        ok, img = cap.read()
        if not ok:
            break
        imgs.append(img)
    cap.release()
    params = parse_params(model, [])
    v2 = TrackerV2(params)
    base = OnlineTracker(TrackerConfig("bytetrack", 25.0, 0.35, 100, 0.75, 60, 0.75, 0.75, 2))
    t_v2, t_base = [], []
    for i, img in enumerate(imgs):
        b, s = dets[first + i]
        t0 = time.perf_counter()
        v2.update(b, s, frame=img)
        t_v2.append(time.perf_counter() - t0)
        t0 = time.perf_counter()
        base.update(b, s)
        t_base.append(time.perf_counter() - t0)
    t0 = time.perf_counter()
    v2.merge_map()
    t_merge = time.perf_counter() - t0
    w = 20  # skip warm-up
    out = {
        "clip": clip, "model": model, "frames": len(imgs), "first_frame": first, "cpu_count": os.cpu_count(),
        "v2_ms_per_frame_mean": round(1000 * float(np.mean(t_v2[w:])), 2),
        "v2_ms_per_frame_p95": round(1000 * float(np.percentile(t_v2[w:], 95)), 2),
        "bytetrack_ms_per_frame_mean": round(1000 * float(np.mean(t_base[w:])), 2),
        "merge_once_s": round(t_merge, 3),
        "detection_ms_per_frame_T13": {k: round(v, 1) for k, v in DETECT_MS_PER_FRAME.items()},
        "share_of_detection_time_pct": {k: round(100 * 1000 * float(np.mean(t_v2[w:])) / v, 1) for k, v in DETECT_MS_PER_FRAME.items()},
        "mean_detections_above_low_thr": round(float(np.mean([int((dets[first + i][1] >= params.low_thr).sum()) for i in range(len(imgs))])), 1),
    }
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main(sys.argv[1:])
