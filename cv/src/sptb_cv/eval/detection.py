"""Detection evaluation: greedy per-frame matching, COCO 101-point AP@0.5, and operating P/R."""

from __future__ import annotations

from dataclasses import dataclass

import numpy as np


@dataclass(frozen=True)
class DetectionMetrics:
    """Detection accuracy metrics over a clip or sequence."""

    ap50: float
    precision: float
    recall: float
    tp: int
    fp: int
    fn: int
    num_gt: int
    num_preds_at_threshold: int
    num_preds_total: int
    iou_threshold: float
    score_threshold: float


def compute_iou_matrix(boxes_a: np.ndarray, boxes_b: np.ndarray) -> np.ndarray:
    """Compute pairwise IoU matrix of shape `(len(boxes_a), len(boxes_b))` for `xyxy` boxes."""
    a = np.asarray(boxes_a, dtype=np.float64)
    b = np.asarray(boxes_b, dtype=np.float64)
    if a.size == 0 or b.size == 0:
        return np.zeros((a.shape[0] if a.ndim == 2 else 0, b.shape[0] if b.ndim == 2 else 0), dtype=np.float64)

    x1 = np.maximum(a[:, None, 0], b[None, :, 0])
    y1 = np.maximum(a[:, None, 1], b[None, :, 1])
    x2 = np.minimum(a[:, None, 2], b[None, :, 2])
    y2 = np.minimum(a[:, None, 3], b[None, :, 3])

    inter = np.maximum(0.0, x2 - x1) * np.maximum(0.0, y2 - y1)
    area_a = np.maximum(0.0, a[:, 2] - a[:, 0]) * np.maximum(0.0, a[:, 3] - a[:, 1])
    area_b = np.maximum(0.0, b[:, 2] - b[:, 0]) * np.maximum(0.0, b[:, 3] - b[:, 1])
    union = area_a[:, None] + area_b[None, :] - inter

    iou = np.zeros_like(inter, dtype=np.float64)
    valid = union > 0.0
    iou[valid] = inter[valid] / union[valid]
    return iou


def match_frame_greedy(
    gt_boxes: np.ndarray,
    pred_boxes: np.ndarray,
    pred_scores: np.ndarray,
    iou_threshold: float = 0.5,
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Greedily match predictions to GT boxes 1-to-1 in descending score order.

    Returns:
        `(sorted_scores, is_tp, matched_ious)` aligned with the score-sorted predictions.
    """
    gt = np.asarray(gt_boxes, dtype=np.float64)
    preds = np.asarray(pred_boxes, dtype=np.float64)
    scores = np.asarray(pred_scores, dtype=np.float64)

    if preds.size == 0:
        return (
            np.empty((0,), dtype=np.float64),
            np.empty((0,), dtype=bool),
            np.empty((0,), dtype=np.float64),
        )

    order = np.argsort(-scores, kind="mergesort")
    sorted_preds = preds[order]
    sorted_scores = scores[order]

    n_pred = sorted_preds.shape[0]
    is_tp = np.zeros((n_pred,), dtype=bool)
    matched_ious = np.zeros((n_pred,), dtype=np.float64)

    if gt.size == 0:
        return sorted_scores, is_tp, matched_ious

    iou_mat = compute_iou_matrix(sorted_preds, gt)
    gt_matched = np.zeros((gt.shape[0],), dtype=bool)
    max_per_pred = iou_mat.max(axis=1)
    candidates = np.flatnonzero(max_per_pred >= iou_threshold)

    for i in candidates:
        ious = iou_mat[i]
        if gt_matched.any():
            ious = np.where(gt_matched, -1.0, ious)
        best_gt = int(np.argmax(ious))
        best_iou = float(ious[best_gt])
        if best_iou >= iou_threshold:
            gt_matched[best_gt] = True
            is_tp[i] = True
            matched_ious[i] = best_iou
            if gt_matched.all():
                break

    return sorted_scores, is_tp, matched_ious


def compute_coco_ap_101(tp: np.ndarray, fp: np.ndarray, num_gt: int) -> float:
    """Compute COCO 101-point interpolated AP given globally score-sorted `tp` and `fp` flags."""
    if num_gt <= 0 or tp.size == 0:
        return 0.0

    tp_cum = np.cumsum(tp, dtype=np.float64)
    fp_cum = np.cumsum(fp, dtype=np.float64)
    recalls = tp_cum / float(num_gt)
    precisions = tp_cum / np.maximum(tp_cum + fp_cum, np.spacing(1))

    # Enforce monotonic non-increasing precision envelope from right to left.
    prec_env = np.maximum.accumulate(precisions[::-1])[::-1]

    rec_thresholds = np.linspace(0.0, 1.0, 101)
    inds = np.searchsorted(recalls, rec_thresholds, side="left")
    interpolated = np.zeros((101,), dtype=np.float64)
    valid = inds < prec_env.shape[0]
    interpolated[valid] = prec_env[inds[valid]]
    return float(np.mean(interpolated))


def evaluate_detection(
    gt_by_frame: dict[int, np.ndarray],
    pred_by_frame: dict[int, tuple[np.ndarray, np.ndarray]],
    iou_threshold: float = 0.5,
    score_threshold: float = 0.25,
) -> DetectionMetrics:
    """Evaluate AP@IoU (COCO 101-pt) across all scores plus P/R at `score_threshold`."""
    all_frames = sorted(set(gt_by_frame.keys()) | set(pred_by_frame.keys()))
    num_gt = sum(int(len(gt_by_frame[f])) for f in gt_by_frame)

    all_scores_list: list[np.ndarray] = []
    all_tp_list: list[np.ndarray] = []
    num_preds_total = 0

    op_tp = 0
    op_fp = 0
    num_preds_at_threshold = 0

    for f in all_frames:
        gt_boxes = gt_by_frame.get(f, np.empty((0, 4), dtype=np.float64))
        pred_entry = pred_by_frame.get(f)
        if pred_entry is None or len(pred_entry[0]) == 0:
            continue
        pred_boxes, pred_scores = pred_entry
        pred_boxes = np.asarray(pred_boxes, dtype=np.float64)
        pred_scores = np.asarray(pred_scores, dtype=np.float64)
        num_preds_total += int(len(pred_scores))

        s_scores, s_tp, _ = match_frame_greedy(
            gt_boxes, pred_boxes, pred_scores, iou_threshold=iou_threshold
        )
        all_scores_list.append(s_scores)
        all_tp_list.append(s_tp)

        keep = s_scores >= score_threshold
        if np.any(keep):
            num_preds_at_threshold += int(np.sum(keep))
            frame_tp = int(np.sum(s_tp[keep]))
            op_tp += frame_tp
            op_fp += int(np.sum(keep) - frame_tp)

    if num_preds_total == 0 or num_gt == 0:
        ap50 = 0.0
    else:
        cat_scores = np.concatenate(all_scores_list)
        cat_tp = np.concatenate(all_tp_list)
        global_order = np.argsort(-cat_scores, kind="mergesort")
        sorted_tp = cat_tp[global_order].astype(np.float64)
        sorted_fp = 1.0 - sorted_tp
        ap50 = compute_coco_ap_101(sorted_tp, sorted_fp, num_gt)

    op_fn = max(0, num_gt - op_tp)
    precision = float(op_tp / (op_tp + op_fp)) if (op_tp + op_fp) > 0 else 0.0
    recall = float(op_tp / num_gt) if num_gt > 0 else 0.0

    return DetectionMetrics(
        ap50=ap50,
        precision=precision,
        recall=recall,
        tp=op_tp,
        fp=op_fp,
        fn=op_fn,
        num_gt=num_gt,
        num_preds_at_threshold=num_preds_at_threshold,
        num_preds_total=num_preds_total,
        iou_threshold=iou_threshold,
        score_threshold=score_threshold,
    )
