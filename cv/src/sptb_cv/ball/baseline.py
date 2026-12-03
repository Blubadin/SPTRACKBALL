"""Run a ball detector over a list of frames and score it against ball labels (T16b baseline)."""

from __future__ import annotations

import time
from dataclasses import dataclass, field
from typing import Callable, Iterable

import numpy as np

from sptb_cv.ball.labels import BallLabel
from sptb_cv.ball.metrics import FrameResult, summarize

DEFAULT_THRESHOLDS = (0.05, 0.1, 0.2, 0.3, 0.5)
TOLERANCES_PX = (10.0, 20.0)


@dataclass
class RunResult:
    frames: list[int]
    dets: list[np.ndarray]
    infer_seconds: float
    per_frame_ms: list[float] = field(default_factory=list)

    @property
    def fps(self) -> float:
        return len(self.frames) / self.infer_seconds if self.infer_seconds > 0 else float("nan")


def run_detector(
    frame_iter: Iterable[tuple[int, np.ndarray]],
    detect: Callable[[np.ndarray], np.ndarray],
    warmup: Callable[[np.ndarray], None] | None = None,
) -> RunResult:
    """Run ``detect`` on every (frame_index, image); time only the detector (not decoding)."""
    frames: list[int] = []
    dets: list[np.ndarray] = []
    times: list[float] = []
    first = True
    for idx, img in frame_iter:
        if first and warmup is not None:
            warmup(img)
        first = False
        t0 = time.perf_counter()
        d = detect(img)
        times.append(time.perf_counter() - t0)
        frames.append(idx)
        dets.append(d)
    return RunResult(frames, dets, float(sum(times)), [t * 1000 for t in times])


def to_frame_results(
    run: RunResult, labels: dict[int, BallLabel]
) -> list[FrameResult]:
    """Pair detections with labels. Frames that are UNKNOWN (not in ``labels``) are dropped.

    A frame labelled not-visible has ``gt=None``: every detection there is a false positive, and it does
    not count towards recall.
    """
    out: list[FrameResult] = []
    for f, d in zip(run.frames, run.dets):
        lab = labels.get(f)
        if lab is None:
            continue
        out.append(FrameResult(gt=(lab.x, lab.y) if lab.visible else None, dets=d))
    return out


def baseline_row(
    run: RunResult,
    labels: dict[int, BallLabel],
    thresholds: Iterable[float] = DEFAULT_THRESHOLDS,
    tolerances: Iterable[float] = TOLERANCES_PX,
) -> dict:
    """Metrics for every (threshold, tolerance) plus speed."""
    results = to_frame_results(run, labels)
    table = []
    for thr in thresholds:
        entry = {"score_thr": float(thr)}
        for tol in tolerances:
            s = summarize(results, tol, thr)
            entry[f"recall@{int(tol)}px"] = s["recall"]
            entry[f"fp_per_frame@{int(tol)}px"] = s["fp_per_frame"]
            entry[f"hits@{int(tol)}px"] = s["hits"]
        entry["n_frames"] = len(results)
        entry["n_gt_frames"] = sum(1 for r in results if r.gt is not None)
        table.append(entry)
    return {
        "fps": run.fps,
        "ms_per_frame_mean": float(np.mean(run.per_frame_ms)) if run.per_frame_ms else float("nan"),
        "table": table,
    }


def candidate_stats(run: RunResult, thresholds: Iterable[float] = DEFAULT_THRESHOLDS) -> list[dict]:
    """Label-free statistics: detections per frame and share of frames with at least one detection."""
    out = []
    n = max(1, len(run.dets))
    for thr in thresholds:
        counts = [int((d[:, 2] >= thr).sum()) if len(d) else 0 for d in run.dets]
        out.append(
            {
                "score_thr": float(thr),
                "dets_per_frame": float(np.mean(counts)) if counts else float("nan"),
                "frames_with_detection_pct": 100.0 * sum(c > 0 for c in counts) / n,
            }
        )
    return out
