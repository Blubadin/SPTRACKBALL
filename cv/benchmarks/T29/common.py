"""Shared helpers for the T29 measurements: cached detections + colour features + T13-style noise + in-pitch scoring.

Everything is read from SPTB_DATA_DIR (default C:\\SPTRACKBALL\\data); no relative data paths (AGENTS.md rule 9).
"""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

from sptb_cv import paths
from sptb_cv.detect.cache import get_cache_path, load_detections_parquet
from sptb_cv.eval.mot_io import load_mot_gt
from sptb_cv.eval.pitch import filter_tracks_by_pitch, load_pitch_masks
from sptb_cv.eval.tracking import evaluate_tracking

TUNING_CLIPS = ("117092", "117093", "118575", "118576", "118577", "128058")
TEST_CLIPS = ("118578", "132877")
MODELS = ("yolox-m", "rf-detr-s")
SEEDS = (1, 2, 3, 4, 5)  # noise seeds (box sigma 0.05 px, score sigma 0.001), as T13 (seed 0 = no noise)
BOX_SIGMA = 0.05
SCORE_SIGMA = 0.001
COLOUR_MIN_SCORE = 0.30  # colour features are cached for detections at or above this score; others are NaN

# Baseline ByteTrack configs of T03 (cv/benchmarks/T03/tuned_config_117093.json): low, op, lost buffer, min consecutive
BASELINE_CFG = {
    "yolox-m": dict(low_conf_threshold=0.35, op=0.75, lost=60, min_consec=2),
    "rf-detr-s": dict(low_conf_threshold=0.25, op=0.75, lost=30, min_consec=2),
}


def colour_cache_path(clip: str, model: str) -> Path:
    return paths.get_data_dir() / "cache" / "T29" / f"colour_{model}_{clip}.npz"


def load_clip(clip: str, model: str):
    """(detections {frame: (boxes, scores)}, meta, colours {frame: (n, 3) float32 with NaN}) from the T03 cache."""
    dets, meta = load_detections_parquet(get_cache_path(clip, model, "tiled"))
    cols = {}
    p = colour_cache_path(clip, model)
    if p.exists():
        z = np.load(p)
        flat, off = z["colour"], z["offsets"]
        frames = z["frames"]
        for k, f in enumerate(frames.tolist()):
            cols[int(f)] = flat[off[k]:off[k + 1]]
    return dets, meta, cols


def add_noise(dets, seed: int, box_sigma: float = BOX_SIGMA, score_sigma: float = SCORE_SIGMA):
    """Exactly the noise of cv/benchmarks/T13/tracker_noise.py (same rng draw order); seed 0 = no noise."""
    if seed == 0:
        return dets
    rng = np.random.default_rng(seed)
    noisy = {}
    for f, (b, s) in dets.items():
        noisy[f] = (b + rng.normal(0, box_sigma, b.shape), s + rng.normal(0, score_sigma, s.shape))
    return noisy


class Scorer:
    """in_pitch HOTA/AssA/IDF1/IDsw of a tracks_by_frame dict against the SoccerTrack GT (clips with a pitch mask only)."""

    def __init__(self, clip: str, meta: dict, max_frames: int | None = None):
        self.clip = clip
        self.meta = meta
        gt = load_mot_gt(paths.get_data_dir() / "soccertrack-v2" / "mot" / f"{clip}.txt")
        masks = load_pitch_masks(paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "pitch_masks.json")
        self.poly = masks[clip]
        self.gt_pitch = filter_tracks_by_pitch(gt, self.poly)
        self.n = int(meta["frame_count"]) if max_frames is None else min(int(max_frames), int(meta["frame_count"]))
        self.gt_pitch = {f: v for f, v in self.gt_pitch.items() if f < self.n}

    def score(self, tracks, name="t29"):
        tracks = {f: v for f, v in tracks.items() if f < self.n}
        tp = filter_tracks_by_pitch(tracks, self.poly)
        m = evaluate_tracking(self.gt_pitch, tp, num_frames=self.n, width=int(self.meta["width"]),
                              height=int(self.meta["height"]), fps=25.0, seq_name=self.clip, tracker_name=name)
        return {"hota": m.hota, "deta": m.deta, "assa": m.assa, "idf1": m.idf1, "idsw": m.idsw}


def baseline_tracks(dets, n: int, model: str, fps: float = 25.0):
    from sptb_cv.track.runners import TrackerConfig, track_from_detections

    b = BASELINE_CFG[model]
    cfg = TrackerConfig("bytetrack", fps, b["low_conf_threshold"], 100, b["op"], b["lost"], b["op"], b["op"], b["min_consec"])
    return track_from_detections(dets, n, cfg)


def mean_sd(rows, key):
    v = np.array([r[key] for r in rows], dtype=float)
    return float(v.mean()), float(v.std(ddof=1)) if len(v) > 1 else 0.0


def dump(path, obj):
    with open(path, "a", encoding="utf-8") as f:
        f.write(json.dumps(obj) + "\n")
