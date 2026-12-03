"""Check that ``CAP_PROP_POS_FRAMES`` seeking returns the same pixels as sequential decoding.

The labeller seeks by frame index, so a label's frame number is only right if seeking is exact.
One sequential pass hashes the chosen target frames; each target is then fetched by seeking (from a
fresh capture, as the labeller does) and the SHA-256 of the pixel bytes is compared.
"""

from __future__ import annotations

import hashlib
from pathlib import Path

import cv2
import numpy as np


def _hash(img: np.ndarray) -> str:
    return hashlib.sha256(np.ascontiguousarray(img).tobytes()).hexdigest()


def pick_frames(n_frames: int, n: int, seed: int, max_frame: int | None = None) -> list[int]:
    """``n`` distinct random frame indices in ``[0, min(n_frames, max_frame))``, sorted, deterministic."""
    hi = n_frames if max_frame is None else min(n_frames, max_frame)
    rng = np.random.default_rng(seed)
    return sorted(int(x) for x in rng.choice(hi, size=min(n, hi), replace=False))


def check_seek(video: Path, targets: list[int]) -> list[dict]:
    """Return one dict per target: ``{"frame", "match", "sequential_sha256", "seek_sha256"}``."""
    wanted = set(targets)
    last = max(targets)
    seq: dict[int, str] = {}
    cap = cv2.VideoCapture(str(video))
    try:
        for f in range(last + 1):
            if f in wanted:
                ok, img = cap.read()
                if not ok:
                    raise RuntimeError(f"sequential decode failed at frame {f}")
                seq[f] = _hash(img)
            elif not cap.grab():
                raise RuntimeError(f"sequential decode failed at frame {f}")
    finally:
        cap.release()
    fresh = seek_hashes(video, targets, reuse_capture=False)
    reused = seek_hashes(video, list(reversed(targets)), reuse_capture=True)  # backward seeks, one capture
    out = []
    for f in targets:
        out.append(
            {
                "frame": f,
                "match": fresh[f] == seq[f] and reused[f] == seq[f],
                "fresh_match": fresh[f] == seq[f],
                "reused_capture_match": reused[f] == seq[f],
                "sequential_sha256": seq[f],
                "seek_sha256": fresh[f],
            }
        )
    return out


def seek_hashes(video: Path, targets: list[int], reuse_capture: bool) -> dict[int, str]:
    """SHA-256 of each target frame fetched by ``CAP_PROP_POS_FRAMES`` seeking.

    ``reuse_capture=False`` opens a new capture per frame; True keeps one capture and seeks repeatedly
    (this is what the labeller does).
    """
    out: dict[int, str] = {}
    cap = cv2.VideoCapture(str(video)) if reuse_capture else None
    try:
        for f in targets:
            c = cap if reuse_capture else cv2.VideoCapture(str(video))
            try:
                c.set(cv2.CAP_PROP_POS_FRAMES, f)
                ok, img = c.read()
            finally:
                if not reuse_capture:
                    c.release()
            out[f] = _hash(img) if ok else ""
    finally:
        if cap is not None:
            cap.release()
    return out
