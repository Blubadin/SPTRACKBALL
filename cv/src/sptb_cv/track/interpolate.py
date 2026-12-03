"""Fill frames skipped by `detect_stride` with `source="interpolated"` track rows (cv-io-v1 §6)."""

from __future__ import annotations

import numpy as np

INTERPOLATION_DECAY = 0.9


def _float32_at_most(bound: float) -> float:
    """Largest float32 value <= bound (output columns are float32; rounding up would break the contract bound)."""
    v = np.float32(bound)
    if float(v) > bound:
        v = np.nextafter(v, np.float32(0.0), dtype=np.float32)
    return float(v)


def interpolate_between(
    prev_frame: int,
    prev: dict[int, tuple[np.ndarray, float]],
    cur_frame: int,
    cur_ids: np.ndarray,
    cur_boxes: np.ndarray,
    cur_conf: np.ndarray,
) -> tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray]:
    """Linear boxes for frames strictly between two detected frames, for tracks seen at both ends.

    Confidence follows the contract bound: min(confidence at the two real frames) * 0.9 ** (distance in frames to
    the nearest real frame). Rows are returned in (frame, track_id) order.
    """
    gap = cur_frame - prev_frame
    ids_out: list[int] = []
    frames_out: list[int] = []
    boxes_out: list[np.ndarray] = []
    conf_out: list[float] = []
    if gap > 1 and prev:
        cur_ids = np.asarray(cur_ids, dtype=np.int64)
        order = np.argsort(cur_ids, kind="mergesort")
        steps = np.arange(1, gap, dtype=np.int64)
        for k in order:
            tid = int(cur_ids[k])
            if tid not in prev:
                continue
            box0, c0 = prev[tid]
            box1 = np.asarray(cur_boxes[k], dtype=np.float64)
            # the ends are stored as float32: bound against those stored values
            c = min(float(np.float32(c0)), float(np.float32(cur_conf[k])))
            for s in steps:
                a = s / gap
                frames_out.append(prev_frame + int(s))
                ids_out.append(tid)
                boxes_out.append((1.0 - a) * np.asarray(box0, dtype=np.float64) + a * box1)
                conf_out.append(_float32_at_most(c * INTERPOLATION_DECAY ** int(min(s, gap - s))))
    if not frames_out:
        return (
            np.empty((0,), dtype=np.int64),
            np.empty((0,), dtype=np.int64),
            np.empty((0, 4), dtype=np.float64),
            np.empty((0,), dtype=np.float64),
        )
    frames = np.asarray(frames_out, dtype=np.int64)
    ids = np.asarray(ids_out, dtype=np.int64)
    order = np.lexsort((ids, frames))
    return frames[order], ids[order], np.vstack(boxes_out)[order], np.asarray(conf_out, dtype=np.float64)[order]
