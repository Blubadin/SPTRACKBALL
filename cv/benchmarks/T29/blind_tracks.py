"""Shared part of the T29 acceptance-4 blind labelling: tracker output (seed-1 noise, as the T29 eval) + per-track GT hints.

Tracks of 132877 for ByteTrack (baseline config) and tracker v2 (default params, offline merge included) on the cached T03
detections of one detector. For each track with >= MIN_ROWS rows it computes hints used ONLY for choosing which tracks to
show (never shown to the labeller): rows matched to a GT player box (IoU >= 0.5, per-frame Hungarian), rows matched to none,
and the signed distance of the foot point to the pitch polygon. SoccerTrack GT holds only the 22 players, so an unmatched person is a referee,
assistant, substitute, staff, a spectator or a false detection (same idea as referee_mix.py).
All data paths come from sptb_cv.paths (SPTB_DATA_DIR).
"""

from __future__ import annotations

import pickle

import cv2
import numpy as np
from scipy.optimize import linear_sum_assignment

from sptb_cv import paths
from sptb_cv.eval.detection import compute_iou_matrix
from sptb_cv.eval.mot_io import load_mot_gt

from common import Scorer, add_noise, baseline_tracks, load_clip
from run_eval import parse_params, run_v2

CLIP = "132877"
DETECTORS = ("yolox-m", "rf-detr-s")
TRACKERS = ("bytetrack", "v2")
NOISE_SEED = 1
MIN_ROWS = 15
MIX_MIN = 5  # a track with >= MIX_MIN rows on a GT player AND >= MIX_MIN rows on none changes between player and non-player
NONPLAYER_INPITCH_MIN = 8  # or >= this many rows on no GT player while the foot point is inside the pitch polygon (referee / staff)
CACHE_VERSION = 1


def tracker_output(detector: str):
    """{tracker: {frame: (ids, boxes, scores)}} for ByteTrack and v2 (seed-1 noise), plus the Scorer (pitch polygon)."""
    dets0, meta, cols = load_clip(CLIP, detector)
    n = int(meta["frame_count"])
    scorer = Scorer(CLIP, meta)
    d = add_noise(dets0, NOISE_SEED)
    base = baseline_tracks(d, n, detector)
    v2, _ = run_v2(d, cols, n, parse_params(detector, []))
    return {"bytetrack": base, "v2": v2}, scorer, meta


def track_rows(tracks, scorer: Scorer):
    """{track_id: {"frames", "boxes" (n,4), "gt" bool (matched to a GT player), "dist" float}}, only tracks with >= MIN_ROWS rows."""
    gt = load_mot_gt(paths.get_data_dir() / "soccertrack-v2" / "mot" / f"{CLIP}.txt")
    poly = np.asarray(scorer.poly, dtype=np.float32).reshape(-1, 1, 2)
    acc: dict[int, list] = {}
    for f in sorted(tracks):
        if f >= scorer.n:
            continue
        ids, boxes, _ = tracks[f]
        if not len(ids):
            continue
        matched = np.zeros(len(ids), dtype=bool)
        gi, gb = gt.get(f, (np.empty(0, int), np.empty((0, 4))))
        if len(gi):
            iou = compute_iou_matrix(gb, boxes)
            r, c = linear_sum_assignment(-iou)
            for a, b in zip(r, c):
                if iou[a, b] >= 0.5:
                    matched[b] = True
        for k, tid in enumerate(ids.tolist()):
            x1, y1, x2, y2 = (float(v) for v in boxes[k])
            dist = cv2.pointPolygonTest(poly, ((x1 + x2) / 2, y2), True)  # > 0 inside, < 0 outside (pixels)
            acc.setdefault(int(tid), []).append((f, (x1, y1, x2, y2), bool(matched[k]), dist))
    out = {}
    for tid, rows in acc.items():
        if len(rows) < MIN_ROWS:
            continue
        out[tid] = {"frames": np.array([r[0] for r in rows], dtype=np.int64), "boxes": np.array([r[1] for r in rows], dtype=np.float64),
                    "gt": np.array([r[2] for r in rows], dtype=bool), "dist": np.array([r[3] for r in rows], dtype=np.float64)}
    return out


def is_suspect(t: dict) -> bool:
    """GT suggests the track may involve a non-player: it changes between GT-player and non-player rows, or it follows an
    unmatched (non-GT) person inside the pitch for a while."""
    un = ~t["gt"]
    mixed = int(t["gt"].sum()) >= MIX_MIN and int(un.sum()) >= MIX_MIN
    return mixed or int((un & (t["dist"] > 0)).sum()) >= NONPLAYER_INPITCH_MIN


def rows_for(detector: str):
    """{tracker: track_rows} for a detector; cached under SPTB_DATA_DIR/cache/T29 (derived from the T03 detection cache)."""
    cache = paths.get_data_dir() / "cache" / "T29" / f"blind_rows_v{CACHE_VERSION}_{CLIP}_{detector}_seed{NOISE_SEED}.pkl"
    if cache.exists():
        return pickle.loads(cache.read_bytes())
    out, scorer, _ = tracker_output(detector)
    res = {tk: track_rows(out[tk], scorer) for tk in TRACKERS}
    cache.parent.mkdir(parents=True, exist_ok=True)
    cache.write_bytes(pickle.dumps(res))
    return res
