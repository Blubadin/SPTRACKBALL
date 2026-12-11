"""Acceptance 6: the same cached detections give the same tracks, digit for digit, twice (v2 incl. offline merge)."""
from __future__ import annotations

import hashlib
import json
import sys

import numpy as np

from common import add_noise, load_clip
from run_eval import parse_params, run_v2


def digest(tracks) -> str:
    h = hashlib.sha256()
    for f in sorted(tracks):
        ids, b, s = tracks[f]
        h.update(np.int64(f).tobytes() + np.asarray(ids, np.int64).tobytes() + np.asarray(b, np.float64).tobytes() + np.asarray(s, np.float64).tobytes())
    return h.hexdigest()


def main(argv):
    out = []
    for clip in argv or ["117093", "118578", "132877"]:
        for model in ("yolox-m", "rf-detr-s"):
            dets, meta, cols = load_clip(clip, model)
            n = int(meta["frame_count"])
            d = add_noise(dets, 3)
            a, _ = run_v2(d, cols, n, parse_params(model, []))
            b, _ = run_v2(d, cols, n, parse_params(model, []))
            da, db = digest(a), digest(b)
            out.append({"clip": clip, "model": model, "run1": da[:16], "run2": db[:16], "identical": da == db, "rows": int(sum(len(v[0]) for v in a.values()))})
            print(json.dumps(out[-1]), flush=True)


if __name__ == "__main__":
    main(sys.argv[1:])
