"""T38: box-level precision / recall / F1 of person detections against the human MOT ground truth (numpy only).

One greedy matching pass per (IoU, class set) at the lowest score of interest gives, for every higher score threshold,
exactly the same counts as dropping the low scores first (greedy matching goes by descending score, so a lower-scored
box can never take a ground-truth box from a higher-scored one). The matching itself is `eval.detection.match_frame_greedy`
(the T03 code); nothing here changes it.

`Dets` = `{frame: (boxes_xyxy (n,4), scores (n,), class_ids (n,))}`; ground truth = `{frame: boxes_xyxy (m,4)}`.
"""

from __future__ import annotations

from collections.abc import Iterable, Mapping, Sequence
from typing import Any

import numpy as np

from sptb_cv.eval.detection import compute_iou_matrix, match_frame_greedy
from sptb_cv.eval.pitch import filter_boxes_by_pitch

Dets = dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]]
Gt = dict[int, np.ndarray]


def prf(tp: int, fp: int, fn: int) -> dict[str, float]:
    p = tp / (tp + fp) if tp + fp > 0 else 0.0
    r = tp / (tp + fn) if tp + fn > 0 else 0.0
    f1 = 2 * p * r / (p + r) if p + r > 0 else 0.0
    return {"precision": float(p), "recall": float(r), "f1": float(f1)}


def gt_boxes_only(gt_tracks: Mapping[int, tuple[np.ndarray, np.ndarray]]) -> Gt:
    """`load_mot_gt` output `{frame: (ids, boxes)}` -> `{frame: boxes}`."""
    return {int(f): np.asarray(b, dtype=np.float64).reshape(-1, 4) for f, (_, b) in gt_tracks.items()}


def filter_gt_in_pitch(gt: Gt, polygon: Sequence[Sequence[float]]) -> Gt:
    out: Gt = {}
    for f, b in gt.items():
        m = filter_boxes_by_pitch(b, polygon) if len(b) else np.zeros((0,), dtype=bool)
        out[f] = b[m] if len(b) else b
    return out


def filter_dets_in_pitch(dets: Dets, polygon: Sequence[Sequence[float]]) -> Dets:
    """Keep detections whose foot point (bottom centre) is inside the pitch polygon (the T03 rule)."""
    out: Dets = {}
    for f, (b, s, c) in dets.items():
        if len(b) == 0:
            continue
        m = filter_boxes_by_pitch(b, polygon)
        if np.any(m):
            out[f] = (b[m], s[m], c[m])
    return out


def select_classes(dets: Dets, class_ids: Iterable[int]) -> dict[int, tuple[np.ndarray, np.ndarray]]:
    """Per-frame `(boxes, scores)` of the rows whose class id is in `class_ids`."""
    ids = np.asarray(sorted(set(int(c) for c in class_ids)), dtype=np.int64)
    out: dict[int, tuple[np.ndarray, np.ndarray]] = {}
    for f, (b, s, c) in dets.items():
        m = np.isin(c, ids)
        if np.any(m):
            out[f] = (b[m], s[m])
    return out


def match_table(
    gt: Gt,
    preds: Mapping[int, tuple[np.ndarray, np.ndarray]],
    iou: float,
    min_score: float,
    frames: Iterable[int] | None = None,
) -> tuple[np.ndarray, np.ndarray, int]:
    """`(scores, is_tp, n_gt)` of every prediction with score >= `min_score` after greedy matching at `iou`."""
    fs = sorted(set(gt) | set(preds)) if frames is None else sorted(set(int(f) for f in frames))
    score_parts: list[np.ndarray] = []
    tp_parts: list[np.ndarray] = []
    n_gt = 0
    empty4 = np.empty((0, 4), dtype=np.float64)
    for f in fs:
        g = gt.get(f, empty4)
        n_gt += int(len(g))
        entry = preds.get(f)
        if entry is None or len(entry[0]) == 0:
            continue
        b, s = np.asarray(entry[0], dtype=np.float64), np.asarray(entry[1], dtype=np.float64)
        keep = s >= min_score
        if not np.any(keep):
            continue
        ss, tp, _ = match_frame_greedy(g, b[keep], s[keep], iou_threshold=iou)
        score_parts.append(ss)
        tp_parts.append(tp)
    if not score_parts:
        return np.empty((0,)), np.empty((0,), dtype=bool), n_gt
    return np.concatenate(score_parts), np.concatenate(tp_parts), n_gt


def counts_at(scores: np.ndarray, is_tp: np.ndarray, n_gt: int, threshold: float) -> dict[str, Any]:
    keep = scores >= threshold
    tp = int(np.sum(is_tp & keep))
    fp = int(np.sum(~is_tp & keep))
    return {"tp": tp, "fp": fp, "fn": int(n_gt - tp), "n_gt": int(n_gt), **prf(tp, fp, max(0, n_gt - tp))}


def evaluate(
    gt: Gt,
    dets: Dets,
    class_ids: Iterable[int],
    ious: Sequence[float] = (0.5, 0.75),
    thresholds: Sequence[float] = (0.75,),
    frames: Iterable[int] | None = None,
) -> dict[float, dict[float, dict[str, Any]]]:
    """`result[iou][score_threshold]` = tp/fp/fn/n_gt/precision/recall/f1 for the chosen classes over `frames` (default: all)."""
    preds = select_classes(dets, class_ids)
    frame_list = None if frames is None else list(frames)
    lo = min(thresholds)
    out: dict[float, dict[float, dict[str, Any]]] = {}
    for iou in ious:
        scores, is_tp, n_gt = match_table(gt, preds, iou, lo, frame_list)
        out[iou] = {t: counts_at(scores, is_tp, n_gt, t) for t in thresholds}
    return out


def best_threshold(by_threshold: Mapping[float, Mapping[str, Any]]) -> dict[str, Any]:
    """Threshold with the highest F1 (ties: the lower threshold). Optimistic when chosen on the data it is scored on."""
    t = max(by_threshold, key=lambda k: (by_threshold[k]["f1"], -k))
    return {"threshold": t, **{k: by_threshold[t][k] for k in ("precision", "recall", "f1", "tp", "fp", "fn")}}


def compare_detections(
    a: Mapping[int, tuple[np.ndarray, np.ndarray]],
    b: Mapping[int, tuple[np.ndarray, np.ndarray]],
    min_score: float,
    frames: Iterable[int] | None = None,
    pair_iou: float = 0.9,
    high_score: float = 0.75,
) -> dict[str, Any]:
    """How far two sets of `(boxes, scores)` are from each other (e.g. a live run vs a cache). Boxes at or above
    `min_score` are paired one-to-one by overlap (greedy by score of `a`, IoU >= `pair_iou`); for pairs the largest box
    coordinate and score differences are reported, unpaired boxes are counted (and those scoring >= `high_score`)."""
    fs = sorted(set(a) | set(b)) if frames is None else sorted(set(int(f) for f in frames))
    tot = {"boxes_a": 0, "boxes_b": 0, "matched": 0, "unmatched_a": 0, "unmatched_b": 0,
           "unmatched_a_high": 0, "unmatched_b_high": 0}
    max_box = 0.0
    max_score = 0.0
    for f in fs:
        parts = []
        for d in (a, b):
            bx, sc = d.get(f, (np.empty((0, 4)), np.empty((0,))))
            bx, sc = np.asarray(bx, dtype=np.float64).reshape(-1, 4), np.asarray(sc, dtype=np.float64)
            keep = sc >= min_score
            order = np.argsort(-sc[keep], kind="mergesort")
            parts.append((bx[keep][order], sc[keep][order]))
        (b1, s1), (b2, s2) = parts
        tot["boxes_a"] += len(s1)
        tot["boxes_b"] += len(s2)
        used = np.zeros(len(s2), dtype=bool)
        pair_a = np.zeros(len(s1), dtype=bool)
        if len(s1) and len(s2):
            iou = compute_iou_matrix(b1, b2)
            for i in range(len(s1)):
                cand = np.where(used, -1.0, iou[i])
                j = int(np.argmax(cand))
                if cand[j] >= pair_iou:
                    used[j] = True
                    pair_a[i] = True
                    max_box = max(max_box, float(np.abs(b1[i] - b2[j]).max()))
                    max_score = max(max_score, abs(float(s1[i] - s2[j])))
        tot["matched"] += int(pair_a.sum())
        tot["unmatched_a"] += int((~pair_a).sum())
        tot["unmatched_b"] += int((~used).sum())
        tot["unmatched_a_high"] += int(np.sum(~pair_a & (s1 >= high_score)))
        tot["unmatched_b_high"] += int(np.sum(~used & (s2 >= high_score)))
    return {"frames": len(fs), **tot, "max_box_diff": max_box, "max_score_diff": max_score}


_TOL = 1e-9


def acceptance(new: Mapping[str, Mapping[str, Any]], base: Mapping[str, Mapping[str, Any]]) -> dict[str, Any]:
    """Numbers of the capsule T38 criteria 2-4 for `new` against `base` (per clip: f1_05, f1_075, hota_bytetrack,
    ms_per_frame). `ok` is None when a number needed for the criterion is missing: unknown is not a pass.
    This reports what the numbers say; whether the task is accepted is decided by the owner, not here."""

    def check(key: str, ok_fn, extra=None):
        rows, unknown = {}, False
        for clip, b in base.items():
            n = new.get(clip)
            nv, bv = (n or {}).get(key), b.get(key)
            if nv is None or bv is None:
                rows[clip] = {"new": nv, "base": bv, "ok": None}
                unknown = True
            else:
                rows[clip] = {"new": nv, "base": bv, "ok": bool(ok_fn(nv, bv))}
        if not base or unknown:
            return rows, None
        return rows, all(r["ok"] for r in rows.values())

    r05, ok05 = check("f1_05", lambda n, b: n >= b + 0.03 - _TOL)
    r075, ok075 = check("f1_075", lambda n, b: n >= b - _TOL)
    c2 = None if ok05 is None or ok075 is None else (ok05 and ok075)
    rh, okh = check("hota_bytetrack", lambda n, b: n >= b - 0.005 - _TOL)
    rs, oks = check("ms_per_frame", lambda n, b: n <= 1.3 * b + _TOL)
    return {
        "criterion_2": {"ok": c2, "f1_at_iou_05_plus_003_every_clip": r05, "f1_at_iou_075_not_worse_every_clip": r075},
        "criterion_3": {"ok": okh, "hota_bytetrack_not_lower_than_base_minus_0005": rh},
        "criterion_4": {"ok": oks, "ms_per_frame_at_most_13x_base": rs},
    }


def expand_grid(axes: Mapping[str, Sequence[Any]], valid: Any = None) -> list[dict[str, Any]]:
    """Ordered cartesian product of `{name: [values]}` (first axis varies slowest); `valid(config) -> bool` drops combinations."""
    import itertools

    names = list(axes)
    out = [dict(zip(names, combo)) for combo in itertools.product(*(axes[n] for n in names))]
    return [c for c in out if valid is None or valid(c)]


def best_run(rows: Sequence[Mapping[str, Any]], metric: str, exclude: Any = None) -> Mapping[str, Any] | None:
    """Row with the highest `metric`; ties go to fewer ID switches (`idsw`), then to the one listed first."""
    best = None
    for r in rows:
        if exclude is not None and exclude(r):
            continue
        if best is None or (r[metric], -r.get("idsw", 0)) > (best[metric], -best.get("idsw", 0)):
            best = r
    return best
