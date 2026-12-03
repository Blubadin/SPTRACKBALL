"""Shared helpers for the T14 benchmark scripts: read a run folder, replay its tracks over the video."""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

from sptb_cv import paths
from sptb_cv.cvio.outputs import read_parts
from sptb_cv.cvio.video import FrameReader, build_frame_index

T03_MASKS = paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "pitch_masks.json"
CLIPS = paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips"
GT_DIR = paths.get_data_dir() / "soccertrack-v2" / "mot"


def load_run(out: Path):
    manifest = json.loads((Path(out) / "manifest.json").read_text(encoding="utf-8"))
    tracks = read_parts(Path(out), manifest, "tracks")
    return manifest, tracks


def tracks_by_frame(tracks, only_cv: bool = True):
    """{frame: (ids, boxes xyxy float64, in_pitch bool array or None)} from a tracks table."""
    f = np.asarray(tracks.column("frame").to_numpy(zero_copy_only=False), dtype=np.int64)
    ids = np.asarray(tracks.column("track_id").to_numpy(zero_copy_only=False), dtype=np.int64)
    boxes = np.column_stack([np.asarray(tracks.column(c).to_numpy(zero_copy_only=False), dtype=np.float64)
                             for c in ("x1", "y1", "x2", "y2")])
    ip = np.asarray(tracks.column("in_pitch").to_pylist(), dtype=bool)
    src = np.asarray(tracks.column("source").to_pylist(), dtype=object)
    keep = (src == "cv") if only_cv else np.ones(len(f), bool)
    f, ids, boxes, ip = f[keep], ids[keep], boxes[keep], ip[keep]
    order = np.argsort(f, kind="stable")
    f, ids, boxes, ip = f[order], ids[order], boxes[order], ip[order]
    out = {}
    cuts = np.flatnonzero(np.diff(f)) + 1
    for lo, hi in zip(np.r_[0, cuts], np.r_[cuts, len(f)]):
        out[int(f[lo])] = (ids[lo:hi], boxes[lo:hi], ip[lo:hi])
    return out


def replay(video: Path, manifest: dict, by_frame: dict, consume) -> None:
    """Decode the clip with the production reader and call consume(frame, bgr, ids, boxes, in_pitch) per tracked frame."""
    index = build_frame_index(Path(video))
    end = manifest["frames_done"]["end"]
    reader = FrameReader(Path(video), index, 0, end, to_bgr=True, want=lambda f: f in by_frame)
    for f, img in reader:
        if img is None:
            continue
        ids, boxes, ip = by_frame[f]
        consume(f, img, ids, boxes, ip)
