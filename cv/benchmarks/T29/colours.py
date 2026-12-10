"""Cache the T14 shirt-colour feature (HSV hue-circle, 3 numbers) of every cached detection with score >= 0.30.

Output: SPTB_DATA_DIR/cache/T29/colour_<model>_<clip>.npz (aligned with the T03 detection cache row order; NaN rows
where the box is too small / has too few non-grass pixels). Uses `sptb_cv.team.features.crop_features` (called, not edited).
One clip at a time (RAM/CPU shared machine). Usage: python colours.py 117093 [yolox-m rf-detr-s]
"""

from __future__ import annotations

import sys

import cv2
import numpy as np

from sptb_cv import paths
from sptb_cv.team.features import crop_features

from common import COLOUR_MIN_SCORE, MODELS, colour_cache_path, load_clip


def main(argv):
    clip = argv[0]
    models = argv[1:] or list(MODELS)
    data = {m: load_clip(clip, m)[0] for m in models}
    n = max(max(d) for d in data.values()) + 1
    cap = cv2.VideoCapture(str(paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips" / f"{clip}.mp4"))
    out = {m: [] for m in models}
    for f in range(n):
        ok, img = cap.read()
        if not ok:
            raise RuntimeError(f"decode failed at frame {f}")
        for m in models:
            if f not in data[m]:
                continue
            boxes, scores = data[m][f]
            arr = np.full((len(boxes), 3), np.nan, dtype=np.float32)
            for i in np.flatnonzero(scores >= COLOUR_MIN_SCORE):
                got = crop_features(img, boxes[i])
                if got is not None:
                    arr[i] = got[1]
            out[m].append((f, arr))
        if f % 1000 == 0:
            print(clip, f, flush=True)
    cap.release()
    for m in models:
        frames = np.array([f for f, _ in out[m]], dtype=np.int64)
        lens = np.array([len(a) for _, a in out[m]], dtype=np.int64)
        off = np.concatenate([[0], np.cumsum(lens)])
        p = colour_cache_path(clip, m)
        p.parent.mkdir(parents=True, exist_ok=True)
        np.savez(p, frames=frames, offsets=off, colour=np.vstack([a for _, a in out[m]]))
        print("wrote", p, int(off[-1]), flush=True)


if __name__ == "__main__":
    main(sys.argv[1:])
