"""Tiled person detection with all tiles of a frame in one ONNX call (moved from T03 cache_detections.py).

`prepare_batch` builds the `(B, 3, H, W)` input for a list of regions; `TileDetector.run` runs it in chunks of
`batch_size` (1 = tile by tile with a static batch-1 model), decodes each tile, shifts boxes to frame pixels, and
merges tiles with greedy NMS - the same steps and thresholds as T03 (`OnnxPersonDetector.detect_frame`).
"""

from __future__ import annotations

from collections.abc import Sequence
from typing import Any

import cv2
import numpy as np

from sptb_cv.detect.onnx_detector import (
    DetectorSpec,
    decode_rfdetr,
    decode_rfdetr_classes,
    decode_yolox,
    preprocess_yolox,
)
from sptb_cv.detect.tiling import nms_xyxy

_IMAGENET_MEAN = np.array([0.485, 0.456, 0.406], dtype=np.float32)
_IMAGENET_STD = np.array([0.229, 0.224, 0.225], dtype=np.float32)

Region = tuple[int, int, int, int]  # x0, y0, x1, y1
RegionMeta = tuple[int, int, int, int, float]  # x0, y0, w, h, yolox letterbox ratio

TILE_NMS_IOU = 0.5  # cross-tile merge (T03)
YOLOX_NMS_IOU = 0.45  # within one tile (T03)


def _letterbox_into(dst: np.ndarray, crop_bgr: np.ndarray, target_h: int, target_w: int) -> float:
    """YOLOX letterbox (top-left aligned, pad 114) written straight into a uint8 HWC buffer; returns the ratio."""
    src_h, src_w = crop_bgr.shape[:2]
    ratio = min(float(target_h) / float(src_h), float(target_w) / float(src_w))
    resized_w = max(1, int(src_w * ratio))
    resized_h = max(1, int(src_h * ratio))
    dst[...] = 114
    dst[:resized_h, :resized_w] = cv2.resize(crop_bgr, (resized_w, resized_h), interpolation=cv2.INTER_LINEAR)
    return ratio


def prepare_batch(
    frame_bgr: np.ndarray,
    spec: DetectorSpec,
    regions: Sequence[Region],
    layout: str = "nchw_f32",
) -> tuple[np.ndarray, list[RegionMeta]]:
    """Crop, resize and normalise every region exactly as the batch-1 T03 preprocessors do.

    `layout="nhwc_u8"` gives uint8 `(B, H, W, 3)` BGR for ONNX models that take pixels. YOLOX (T13 dynamic-batch ONNX):
    the letterboxed image, cast and transposed on the GPU (a quarter of the bytes to upload, no float work on the CPU).
    RF-DETR (T38 `rfdetr_graph.wrap_uint8_nhwc_input`): the raw crops - the graph does BGR->RGB, resize, `/255` and
    mean/std - so the CPU only slices; regions of unequal size (not produced by the tile planner) are resized to the
    model size on the CPU so that they can share one array.
    """
    metas: list[RegionMeta] = []
    if layout == "nhwc_u8" and spec.family == "rfdetr":
        sizes = {(y1 - y0, x1 - x0) for x0, y0, x1, y1 in regions}
        if len(sizes) == 1:
            h, w = next(iter(sizes))
            batch_u8 = np.empty((len(regions), h, w, 3), dtype=np.uint8)
            for i, (x0, y0, x1, y1) in enumerate(regions):
                batch_u8[i] = frame_bgr[y0:y1, x0:x1]
                metas.append((x0, y0, x1 - x0, y1 - y0, 1.0))
        else:
            batch_u8 = np.empty((len(regions), spec.input_height, spec.input_width, 3), dtype=np.uint8)
            for i, (x0, y0, x1, y1) in enumerate(regions):
                batch_u8[i] = cv2.resize(frame_bgr[y0:y1, x0:x1], (spec.input_width, spec.input_height),
                                         interpolation=cv2.INTER_LINEAR)
                metas.append((x0, y0, x1 - x0, y1 - y0, 1.0))
        return batch_u8, metas
    if layout == "nhwc_u8":
        if spec.family != "yolox":
            raise ValueError(f"nhwc_u8 input is not defined for the {spec.family} family")
        batch_u8 = np.empty((len(regions), spec.input_height, spec.input_width, 3), dtype=np.uint8)
        for i, (x0, y0, x1, y1) in enumerate(regions):
            ratio = _letterbox_into(batch_u8[i], frame_bgr[y0:y1, x0:x1], spec.input_height, spec.input_width)
            metas.append((x0, y0, x1 - x0, y1 - y0, ratio))
        return batch_u8, metas
    if layout != "nchw_f32":
        raise ValueError(f"unknown layout {layout!r}")
    batch = np.empty((len(regions), 3, spec.input_height, spec.input_width), dtype=np.float32)
    if spec.family == "rfdetr":
        rgb = cv2.cvtColor(frame_bgr, cv2.COLOR_BGR2RGB)
        for i, (x0, y0, x1, y1) in enumerate(regions):
            resized = cv2.resize(rgb[y0:y1, x0:x1], (spec.input_width, spec.input_height), interpolation=cv2.INTER_LINEAR)
            norm = (resized.astype(np.float32) / 255.0 - _IMAGENET_MEAN) / _IMAGENET_STD
            batch[i] = norm.transpose(2, 0, 1)
            metas.append((x0, y0, x1 - x0, y1 - y0, 1.0))
    else:
        for i, (x0, y0, x1, y1) in enumerate(regions):
            tensor, ratio = preprocess_yolox(frame_bgr[y0:y1, x0:x1], spec.input_height, spec.input_width)
            batch[i] = tensor[0]
            metas.append((x0, y0, x1 - x0, y1 - y0, ratio))
    return batch, metas


def session_layout(session: Any) -> str:
    """`nhwc_u8` when the model takes uint8 NHWC input (T13 dynamic-batch YOLOX), else `nchw_f32`."""
    inp = session.get_inputs()[0]
    return "nhwc_u8" if getattr(inp, "type", "") == "tensor(uint8)" else "nchw_f32"


class TileDetector:
    """Runs a detector session over the regions of one frame."""

    def __init__(
        self,
        session: Any,
        spec: DetectorSpec,
        regions: Sequence[Region],
        batch_size: int,
        min_score: float,
        nms_iou: float = TILE_NMS_IOU,
        yolox_nms_iou: float = YOLOX_NMS_IOU,
    ) -> None:
        if batch_size < 1:
            raise ValueError("batch_size must be >= 1")
        self.session = session
        self.spec = spec
        self.regions = list(regions)
        self.batch_size = int(batch_size)
        self.min_score = float(min_score)
        self.nms_iou = float(nms_iou)
        self.yolox_nms_iou = float(yolox_nms_iou)
        self.input_name = session.get_inputs()[0].name
        self.output_names = [o.name for o in session.get_outputs()]

    def infer(self, batch: np.ndarray) -> list[np.ndarray]:
        chunks = [
            self.session.run(None, {self.input_name: batch[s : s + self.batch_size]})
            for s in range(0, len(batch), self.batch_size)
        ]
        if len(chunks) == 1:
            return list(chunks[0])
        return [np.concatenate([c[k] for c in chunks], axis=0) for k in range(len(chunks[0]))]

    def decode(self, outputs: list[np.ndarray], metas: Sequence[RegionMeta]) -> tuple[np.ndarray, np.ndarray]:
        spec = self.spec
        all_boxes: list[np.ndarray] = []
        all_scores: list[np.ndarray] = []
        if spec.family == "rfdetr":
            out_map = dict(zip(self.output_names, outputs))
            boxes_b = out_map.get("dets", outputs[0])
            logits_b = out_map.get("labels", outputs[1])
            per_tile = (
                decode_rfdetr(boxes_b[i], logits_b[i], orig_w=w, orig_h=h, score_threshold=self.min_score,
                              person_class_id=spec.person_class_id)
                for i, (_, _, w, h, _) in enumerate(metas)
            )
        else:
            preds_b = outputs[0]
            per_tile = (
                decode_yolox(preds_b[i], ratio=ratio, orig_w=w, orig_h=h, score_threshold=self.min_score,
                             nms_iou=self.yolox_nms_iou, person_class_id=spec.person_class_id)
                for i, (_, _, w, h, ratio) in enumerate(metas)
            )
        for (x0, y0, _, _, _), (tb, ts) in zip(metas, per_tile):
            if len(tb) > 0:
                tb = tb.copy()
                tb[:, [0, 2]] += float(x0)
                tb[:, [1, 3]] += float(y0)
                all_boxes.append(tb)
                all_scores.append(ts)
        if not all_boxes:
            return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64)
        return nms_xyxy(np.vstack(all_boxes), np.concatenate(all_scores), iou_threshold=self.nms_iou)

    def run(self, batch: np.ndarray, metas: Sequence[RegionMeta]) -> tuple[np.ndarray, np.ndarray]:
        return self.decode(self.infer(batch), metas)

    def decode_classes(
        self, outputs: list[np.ndarray], metas: Sequence[RegionMeta]
    ) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
        """Like `decode`, but keeps every class of the spec (`spec.class_ids`) and returns `(boxes, scores, class_ids)`.

        Tiles are merged with greedy NMS per class, so a player box and a referee box on the same spot both survive.
        For a single-class spec this equals `decode` (class id = `person_class_id`).
        """
        spec = self.spec
        empty = (np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64), np.empty((0,), dtype=np.int64))
        if spec.family != "rfdetr" or not spec.class_map:
            boxes, scores = self.decode(outputs, metas)
            return boxes, scores, np.full((len(scores),), spec.person_class_id, dtype=np.int64)
        out_map = dict(zip(self.output_names, outputs))
        boxes_b = out_map.get("dets", outputs[0])
        logits_b = out_map.get("labels", outputs[1])
        all_boxes: list[np.ndarray] = []
        all_scores: list[np.ndarray] = []
        all_classes: list[np.ndarray] = []
        for i, (x0, y0, w, h, _) in enumerate(metas):
            tb, ts, tc = decode_rfdetr_classes(boxes_b[i], logits_b[i], orig_w=w, orig_h=h,
                                               score_threshold=self.min_score, class_ids=spec.class_ids)
            if len(tb) > 0:
                tb = tb.copy()
                tb[:, [0, 2]] += float(x0)
                tb[:, [1, 3]] += float(y0)
                all_boxes.append(tb)
                all_scores.append(ts)
                all_classes.append(tc)
        if not all_boxes:
            return empty
        boxes, scores, classes = np.vstack(all_boxes), np.concatenate(all_scores), np.concatenate(all_classes)
        kept_b, kept_s, kept_c = [], [], []
        for cid in spec.class_ids:
            m = classes == cid
            if not np.any(m):
                continue
            nb, ns = nms_xyxy(boxes[m], scores[m], iou_threshold=self.nms_iou)
            kept_b.append(nb)
            kept_s.append(ns)
            kept_c.append(np.full((len(ns),), cid, dtype=np.int64))
        if not kept_b:
            return empty
        b, s_, c = np.vstack(kept_b), np.concatenate(kept_s), np.concatenate(kept_c)
        order = np.argsort(-s_, kind="mergesort")
        return b[order], s_[order], c[order]

    def run_classes(self, batch: np.ndarray, metas: Sequence[RegionMeta]) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
        return self.decode_classes(self.infer(batch), metas)

