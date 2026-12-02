"""Zero-shot COCO "sports ball" detection with the registered RF-DETR / YOLOX ONNX models.

Reuses the T03 pre/post-processing and tiling (``sptb_cv.detect``) but keeps the ball class instead of
the person class. RF-DETR uses the 91-class COCO index (sports ball = 37), YOLOX the 80-class index
(sports ball = 32). Outputs are ``(N, 3)`` arrays of ``(cx, cy, score)`` in full-frame pixels.
"""

from __future__ import annotations

from typing import Any

import numpy as np

from sptb_cv.detect.onnx_detector import (
    DETECTOR_SPECS,
    DetectorSpec,
    decode_rfdetr,
    preprocess_rfdetr,
    preprocess_yolox,
)
from sptb_cv.detect.tiling import TileBox, compute_pitch_tiles, nms_xyxy

BALL_CLASS_ID = {"rfdetr": 37, "yolox": 32}  # COCO-91 for RF-DETR, COCO-80 for YOLOX


def decode_yolox_class(
    output: np.ndarray,
    ratio: float,
    orig_w: int,
    orig_h: int,
    class_id: int,
    score_threshold: float = 0.05,
    nms_iou: float = 0.45,
) -> tuple[np.ndarray, np.ndarray]:
    """Decode ``(N, 85)`` YOLOX output for one class by score = objectness * class prob.

    Unlike the person decoder this does not require the class to be the arg-max class, because a small
    ball is often outscored by another class for the same anchor.
    """
    arr = np.asarray(output, dtype=np.float32)
    if arr.ndim == 3:
        arr = arr[0]
    if arr.size == 0:
        return np.empty((0, 4)), np.empty((0,))
    scores = arr[:, 4] * arr[:, 5 + class_id]
    keep = scores >= score_threshold
    if not np.any(keep):
        return np.empty((0, 4)), np.empty((0,))
    cand, sc = arr[keep], scores[keep].astype(np.float64)
    inv = 1.0 / float(ratio)
    cx, cy, bw, bh = cand[:, 0], cand[:, 1], cand[:, 2], cand[:, 3]
    xyxy = np.column_stack(
        (
            np.clip((cx - bw * 0.5) * inv, 0.0, float(orig_w)),
            np.clip((cy - bh * 0.5) * inv, 0.0, float(orig_h)),
            np.clip((cx + bw * 0.5) * inv, 0.0, float(orig_w)),
            np.clip((cy + bh * 0.5) * inv, 0.0, float(orig_h)),
        )
    ).astype(np.float64)
    return nms_xyxy(xyxy, sc, iou_threshold=nms_iou)


def boxes_to_points(boxes: np.ndarray, scores: np.ndarray) -> np.ndarray:
    """xyxy boxes + scores -> (N, 3) of (cx, cy, score)."""
    if len(boxes) == 0:
        return np.empty((0, 3), dtype=np.float64)
    return np.column_stack(((boxes[:, 0] + boxes[:, 2]) / 2, (boxes[:, 1] + boxes[:, 3]) / 2, scores))


class OnnxBallDetector:
    """Ball detector on top of an ONNX Runtime session of a registered model."""

    def __init__(self, model_name: str, session: Any) -> None:
        if model_name not in DETECTOR_SPECS:
            raise KeyError(f"Unknown detector '{model_name}'. Expected one of {sorted(DETECTOR_SPECS)}")
        self.spec: DetectorSpec = DETECTOR_SPECS[model_name]
        self.class_id = BALL_CLASS_ID[self.spec.family]
        self.session = session
        self.input_name = session.get_inputs()[0].name
        self.output_names = [o.name for o in session.get_outputs()]

    def detect_crop(self, bgr: np.ndarray, score_threshold: float = 0.05) -> tuple[np.ndarray, np.ndarray]:
        """Ball boxes (xyxy, crop pixels) and scores for one crop."""
        h, w = bgr.shape[:2]
        if self.spec.family == "rfdetr":
            inp = preprocess_rfdetr(bgr, self.spec.input_height, self.spec.input_width)
            outs = self.session.run(None, {self.input_name: inp})
            m = dict(zip(self.output_names, outs))
            boxes, logits = m.get("dets", outs[0]), m.get("labels", outs[1])
            # num_select = everything: otherwise the per-query top-K over (query, class) pairs can drop
            # the weak ball scores in favour of strong person scores.
            return decode_rfdetr(
                boxes,
                logits,
                orig_w=w,
                orig_h=h,
                score_threshold=score_threshold,
                person_class_id=self.class_id,
                num_select=10**9,
            )
        inp, ratio = preprocess_yolox(bgr, self.spec.input_height, self.spec.input_width)
        outs = self.session.run(None, {self.input_name: inp})
        return decode_yolox_class(outs[0], ratio, w, h, self.class_id, score_threshold)

    def detect_frame(
        self,
        frame_bgr: np.ndarray,
        strategy: str = "full_frame",
        score_threshold: float = 0.05,
        nms_iou: float = 0.3,
        tiles: list[TileBox] | None = None,
    ) -> np.ndarray:
        """Return an ``(N, 3)`` array ``(cx, cy, score)`` in full-frame pixels."""
        if strategy == "full_frame":
            b, s = self.detect_crop(frame_bgr, score_threshold)
            b, s = nms_xyxy(b, s, nms_iou)
            return boxes_to_points(b, s)
        if strategy != "tiled":
            raise ValueError(f"Unsupported input strategy '{strategy}'")
        h, w = frame_bgr.shape[:2]
        active = tiles if tiles is not None else compute_pitch_tiles(w, h)
        all_b: list[np.ndarray] = []
        all_s: list[np.ndarray] = []
        for t in active:
            tb, ts = self.detect_crop(frame_bgr[t.y0 : t.y1, t.x0 : t.x1], score_threshold)
            if len(tb):
                tb = tb.copy()
                tb[:, [0, 2]] += float(t.x0)
                tb[:, [1, 3]] += float(t.y0)
                all_b.append(tb)
                all_s.append(ts)
        if not all_b:
            return np.empty((0, 3), dtype=np.float64)
        b, s = nms_xyxy(np.vstack(all_b), np.concatenate(all_s), nms_iou)
        return boxes_to_points(b, s)
