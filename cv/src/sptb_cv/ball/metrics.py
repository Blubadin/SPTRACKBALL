"""Ball-detection metrics: centre-distance recall and false detections per frame."""

from __future__ import annotations

import math
from dataclasses import dataclass
from typing import Iterable, Sequence

import numpy as np


@dataclass(frozen=True)
class FrameResult:
    """One evaluated frame. ``gt`` is the visible ball centre (x, y) or None (not visible / UNKNOWN).

    ``dets`` is an (N, 3) array of (cx, cy, score) ball detections.
    """

    gt: tuple[float, float] | None
    dets: np.ndarray


def match_frame(
    gt: tuple[float, float] | None,
    dets: np.ndarray,
    tol_px: float,
    score_thr: float,
) -> tuple[bool, int]:
    """Return (hit, false_positives) for one frame.

    Only detections with score >= score_thr count. There is at most one ball per frame, so the
    nearest detection within tol_px (inclusive) is the hit and every other detection is a false
    positive. With no visible GT ball every detection is a false positive.
    """
    arr = np.asarray(dets, dtype=np.float64).reshape(-1, 3)
    arr = arr[arr[:, 2] >= score_thr]
    n = len(arr)
    if gt is None or n == 0:
        return False, n
    dist = np.hypot(arr[:, 0] - gt[0], arr[:, 1] - gt[1])
    hit = bool(dist.min() <= tol_px)
    return hit, n - 1 if hit else n


def summarize(frames: Sequence[FrameResult], tol_px: float, score_thr: float) -> dict[str, float]:
    """Aggregate recall (over frames with a visible GT ball) and false positives per frame (all frames)."""
    hits = 0
    fps = 0
    n_gt = 0
    for fr in frames:
        hit, fp = match_frame(fr.gt, fr.dets, tol_px, score_thr)
        hits += int(hit)
        fps += fp
        n_gt += int(fr.gt is not None)
    n = len(frames)
    return {
        "tol_px": float(tol_px),
        "score_thr": float(score_thr),
        "n_frames": n,
        "n_gt_frames": n_gt,
        "hits": hits,
        "recall": hits / n_gt if n_gt else math.nan,
        "false_positives": fps,
        "fp_per_frame": fps / n if n else math.nan,
    }


def recall_at(frames: Iterable[FrameResult], tol_px: float, score_thr: float) -> float:
    """Recall at a centre-distance tolerance; NaN when there is no visible GT frame."""
    return summarize(list(frames), tol_px, score_thr)["recall"]
