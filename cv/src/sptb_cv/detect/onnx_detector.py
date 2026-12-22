"""ONNX person detectors for RF-DETR (N/S/M) and YOLOX (s/m) without torch/rfdetr runtime deps."""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Literal

import cv2
import numpy as np

from sptb_cv.detect.tiling import TileBox, compute_pitch_tiles, nms_xyxy
from sptb_cv.eval.mot_io import VideoMetadata, read_video_metadata
from sptb_cv.models import load_onnx

_IMAGENET_MEAN = np.array([0.485, 0.456, 0.406], dtype=np.float32)
_IMAGENET_STD = np.array([0.229, 0.224, 0.225], dtype=np.float32)


@dataclass(frozen=True)
class DetectorSpec:
    """Static architecture and preprocessing specification for a registered detector."""

    name: str
    family: Literal["rfdetr", "yolox"]
    input_height: int
    input_width: int
    person_class_id: int
    # (logits column, class name) pairs of a multi-class fine-tuned model (T38); empty for the single-class COCO models
    class_map: tuple[tuple[int, str], ...] = ()
    # Tracker defaults of this detector (T38 phase 2b): `((tracker name, ((key, value), ...)), ...)` over the `tracker`
    # keys of cv-io-v1 (op_threshold, low_conf_threshold, lost_buffer, min_consec). They replace the cv-io-v1 defaults when
    # this detector is selected and the config does not set the key; an empty tuple (every older detector) changes nothing.
    tracker_profile: tuple[tuple[str, tuple[tuple[str, float | int], ...]], ...] = ()

    @property
    def class_ids(self) -> tuple[int, ...]:
        """Logits columns this detector reports: every mapped class, or just `person_class_id` when there is no map."""
        return tuple(c for c, _ in self.class_map) if self.class_map else (self.person_class_id,)


DETECTOR_SPECS: dict[str, DetectorSpec] = {
    "rf-detr-n": DetectorSpec("rf-detr-n", "rfdetr", 384, 384, 1),
    "rf-detr-s": DetectorSpec("rf-detr-s", "rfdetr", 512, 512, 1),
    "rf-detr-m": DetectorSpec("rf-detr-m", "rfdetr", 576, 576, 1),
    "yolox-s": DetectorSpec("yolox-s", "yolox", 640, 640, 0),
    "yolox-m": DetectorSpec("yolox-m", "yolox", 640, 640, 0),
    # T38: RF-DETR-S fine-tuned on the AI-labelled person set. Logits columns follow the training label order
    # (class_names position): 0 = player (player + goalkeeper), 1 = referee, column 2 is the spare head column.
    # `person_class_id` = player, so the tracker pipeline sees players only. Verified against the checkpoint by
    # cv/tools/t38_export_onnx.py before the entry is registered.
    # T38 phase 2b. Tracker defaults tuned on the validation clip 132831 only (grid in cv/benchmarks/T38/results): the model's
    # scores are compressed (the highest is about 0.93 and 13% of the boxes are >= 0.9), so ByteTrack/v2 with the cv-io-v1
    # defaults (op 0.75) start tracks from far too many boxes. op 0.90 / low 0.10 gave HOTA 0.453 against 0.253 (ByteTrack)
    # and 0.508 against 0.311 (v2) on 132831. NOTE: op >= 0.94 leaves no box at all (score ceiling), 0.92 is already worse.
    "person-rfdetr-s-t38": DetectorSpec(
        "person-rfdetr-s-t38",
        "rfdetr",
        512,
        512,
        0,
        class_map=((0, "player"), (1, "referee")),
        tracker_profile=(
            ("bytetrack", (("op_threshold", 0.9), ("low_conf_threshold", 0.1))),
            ("v2", (("op_threshold", 0.9), ("low_conf_threshold", 0.1))),
        ),
    ),
}


def tracker_profile_for(model: str, tracker_name: str) -> dict[str, float | int]:
    """Tracker defaults a detector brings along for one tracker (`{}` for an unknown model or no profile)."""
    spec = DETECTOR_SPECS.get(model)
    if spec is None:
        return {}
    for name, items in spec.tracker_profile:
        if name == tracker_name:
            return dict(items)
    return {}


def preprocess_rfdetr(
    frame_bgr: np.ndarray,
    target_h: int,
    target_w: int,
) -> np.ndarray:
    """Resize BGR image to `(1, 3, target_h, target_w)` float32 tensor with ImageNet normalization."""
    rgb = cv2.cvtColor(frame_bgr, cv2.COLOR_BGR2RGB)
    resized = cv2.resize(rgb, (target_w, target_h), interpolation=cv2.INTER_LINEAR)
    norm = (resized.astype(np.float32) / 255.0 - _IMAGENET_MEAN) / _IMAGENET_STD
    return np.ascontiguousarray(norm.transpose(2, 0, 1)[None, ...], dtype=np.float32)


def _decode_rfdetr_core(
    boxes_cwh: np.ndarray,
    logits: np.ndarray,
    orig_w: int,
    orig_h: int,
    score_threshold: float,
    class_ids: Sequence[int],
    num_select: int | None,
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    boxes = np.asarray(boxes_cwh, dtype=np.float32)
    raw_logits = np.asarray(logits, dtype=np.float32)
    if boxes.ndim == 3:
        boxes = boxes[0]
    if raw_logits.ndim == 3:
        raw_logits = raw_logits[0]
    if raw_logits.size == 0 or boxes.size == 0:
        return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64), np.empty((0,), dtype=np.int64)

    clipped = np.clip(raw_logits, -88.0, 88.0)
    probs = 1.0 / (1.0 + np.exp(-clipped))

    num_queries, num_classes = probs.shape
    cap = min(num_queries if num_select is None else num_select, probs.size)
    flat = probs.reshape(-1)
    if cap < flat.size:
        part_idx = np.argpartition(-flat, cap - 1)[:cap]
        top_idx = part_idx[np.lexsort((part_idx, -flat[part_idx]))]
    else:
        flat_idx = np.arange(flat.size, dtype=np.int64)
        top_idx = np.lexsort((flat_idx, -flat))[:cap]

    top_scores = flat[top_idx]
    top_queries = top_idx // num_classes
    top_classes = top_idx % num_classes

    keep = np.isin(top_classes, np.asarray(tuple(class_ids), dtype=top_classes.dtype)) & (top_scores >= score_threshold)
    if not np.any(keep):
        return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64), np.empty((0,), dtype=np.int64)

    sel_q = top_queries[keep]
    sel_scores = top_scores[keep].astype(np.float64)
    sel_classes = top_classes[keep].astype(np.int64)
    cx, cy, bw, bh = boxes[sel_q].T

    x1 = np.clip((cx - bw * 0.5) * orig_w, 0.0, float(orig_w))
    y1 = np.clip((cy - bh * 0.5) * orig_h, 0.0, float(orig_h))
    x2 = np.clip((cx + bw * 0.5) * orig_w, 0.0, float(orig_w))
    y2 = np.clip((cy + bh * 0.5) * orig_h, 0.0, float(orig_h))
    xyxy = np.column_stack((x1, y1, x2, y2)).astype(np.float64)
    return xyxy, sel_scores, sel_classes


def decode_rfdetr(
    boxes_cwh: np.ndarray,
    logits: np.ndarray,
    orig_w: int,
    orig_h: int,
    score_threshold: float = 0.05,
    person_class_id: int = 1,
    num_select: int | None = None,
) -> tuple[np.ndarray, np.ndarray]:
    """Decode RF-DETR raw `(Q, 4)` normalized `cxcywh` and `(Q, C)` logits for `person`."""
    xyxy, scores, _ = _decode_rfdetr_core(
        boxes_cwh, logits, orig_w, orig_h, score_threshold, (person_class_id,), num_select
    )
    return xyxy, scores


def decode_rfdetr_classes(
    boxes_cwh: np.ndarray,
    logits: np.ndarray,
    orig_w: int,
    orig_h: int,
    score_threshold: float = 0.05,
    class_ids: Sequence[int] = (1,),
    num_select: int | None = None,
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Like `decode_rfdetr` for several logits columns: returns `(xyxy, scores, class_ids)` (same top-k over all columns)."""
    return _decode_rfdetr_core(boxes_cwh, logits, orig_w, orig_h, score_threshold, class_ids, num_select)


def preprocess_yolox(
    frame_bgr: np.ndarray,
    target_h: int = 640,
    target_w: int = 640,
) -> tuple[np.ndarray, float]:
    """Letterbox-pad BGR image with 114 for official YOLOX ONNX (`float32` BGR `[0..255]`)."""
    src_h, src_w = frame_bgr.shape[:2]
    ratio = min(float(target_h) / float(src_h), float(target_w) / float(src_w))
    resized_w = max(1, int(src_w * ratio))
    resized_h = max(1, int(src_h * ratio))

    padded = np.full((target_h, target_w, 3), 114, dtype=np.uint8)
    resized = cv2.resize(frame_bgr, (resized_w, resized_h), interpolation=cv2.INTER_LINEAR)
    padded[:resized_h, :resized_w] = resized

    tensor = np.ascontiguousarray(padded.transpose(2, 0, 1)[None, ...], dtype=np.float32)
    return tensor, ratio


def decode_yolox(
    output: np.ndarray,
    ratio: float,
    orig_w: int,
    orig_h: int,
    score_threshold: float = 0.05,
    nms_iou: float = 0.45,
    person_class_id: int = 0,
) -> tuple[np.ndarray, np.ndarray]:
    """Decode `(N, 85)` YOLOX ONNX outputs for `person` and apply NMS."""
    arr = np.asarray(output, dtype=np.float32)
    if arr.ndim == 3:
        arr = arr[0]
    if arr.size == 0:
        return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64)

    # score = objectness * class prob <= objectness, so rows with objectness below the threshold can never pass;
    # dropping them first gives the same candidates in the same order (T13 speed-up).
    arr = arr[arr[:, 4] >= score_threshold]
    if arr.size == 0:
        return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64)
    cls_probs = arr[:, 5:]
    best_cls = np.argmax(cls_probs, axis=1)
    scores = arr[:, 4] * cls_probs[np.arange(arr.shape[0]), best_cls]

    keep = (best_cls == person_class_id) & (scores >= score_threshold)
    if not np.any(keep):
        return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64)

    cand = arr[keep]
    cand_scores = scores[keep].astype(np.float64)

    inv_r = 1.0 / float(ratio)
    cx = cand[:, 0]
    cy = cand[:, 1]
    bw = cand[:, 2]
    bh = cand[:, 3]
    x1 = np.clip((cx - bw * 0.5) * inv_r, 0.0, float(orig_w))
    y1 = np.clip((cy - bh * 0.5) * inv_r, 0.0, float(orig_h))
    x2 = np.clip((cx + bw * 0.5) * inv_r, 0.0, float(orig_w))
    y2 = np.clip((cy + bh * 0.5) * inv_r, 0.0, float(orig_h))
    xyxy = np.column_stack((x1, y1, x2, y2)).astype(np.float64)
    return nms_xyxy(xyxy, cand_scores, iou_threshold=nms_iou)


class OnnxPersonDetector:
    """Wrapper around an ONNX Runtime session for full-frame and tiled person detection."""

    def __init__(
        self,
        model_name: str,
        session: Any | None = None,
        device: str | None = None,
        providers: list[Any] | None = None,
        models_dir: Path | None = None,
    ) -> None:
        if model_name not in DETECTOR_SPECS:
            raise KeyError(f"Unknown detector '{model_name}'. Expected one of {sorted(DETECTOR_SPECS)}")
        self.spec = DETECTOR_SPECS[model_name]
        self.session = (
            session
            if session is not None
            else load_onnx(model_name, models_dir=models_dir, device=device, providers=providers)
        )
        self.input_name = self.session.get_inputs()[0].name
        self.output_names = [o.name for o in self.session.get_outputs()]

    def detect_crop(
        self,
        bgr: np.ndarray,
        score_threshold: float = 0.05,
        yolox_nms_iou: float = 0.45,
    ) -> tuple[np.ndarray, np.ndarray]:
        """Run inference on a single BGR image or crop and return `(boxes_xyxy, scores)`."""
        h, w = bgr.shape[:2]
        if self.spec.family == "rfdetr":
            inp = preprocess_rfdetr(bgr, self.spec.input_height, self.spec.input_width)
            outputs = self.session.run(None, {self.input_name: inp})
            out_map = dict(zip(self.output_names, outputs))
            boxes_cwh = out_map.get("dets", outputs[0])
            logits = out_map.get("labels", outputs[1])
            return decode_rfdetr(
                boxes_cwh,
                logits,
                orig_w=w,
                orig_h=h,
                score_threshold=score_threshold,
                person_class_id=self.spec.person_class_id,
            )

        inp, ratio = preprocess_yolox(bgr, self.spec.input_height, self.spec.input_width)
        outputs = self.session.run(None, {self.input_name: inp})
        return decode_yolox(
            outputs[0],
            ratio=ratio,
            orig_w=w,
            orig_h=h,
            score_threshold=score_threshold,
            nms_iou=yolox_nms_iou,
            person_class_id=self.spec.person_class_id,
        )

    def detect_frame(
        self,
        frame_bgr: np.ndarray,
        strategy: str = "full_frame",
        score_threshold: float = 0.05,
        nms_iou: float = 0.5,
        tiles: list[TileBox] | None = None,
    ) -> tuple[np.ndarray, np.ndarray]:
        """Detect persons on a full frame using `full_frame` or `tiled` strategy."""
        if strategy == "full_frame":
            boxes, scores = self.detect_crop(frame_bgr, score_threshold=score_threshold)
            return nms_xyxy(boxes, scores, iou_threshold=nms_iou)

        if strategy != "tiled":
            raise ValueError(f"Unsupported input strategy '{strategy}'. Expected 'full_frame' or 'tiled'.")

        h, w = frame_bgr.shape[:2]
        active_tiles = tiles if tiles is not None else compute_pitch_tiles(w, h)
        all_boxes: list[np.ndarray] = []
        all_scores: list[np.ndarray] = []
        for tile in active_tiles:
            crop = frame_bgr[tile.y0 : tile.y1, tile.x0 : tile.x1]
            tb, ts = self.detect_crop(crop, score_threshold=score_threshold)
            if len(tb) > 0:
                shifted = tb.copy()
                shifted[:, [0, 2]] += float(tile.x0)
                shifted[:, [1, 3]] += float(tile.y0)
                all_boxes.append(shifted)
                all_scores.append(ts)

        if not all_boxes:
            return np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64)

        return nms_xyxy(np.vstack(all_boxes), np.concatenate(all_scores), iou_threshold=nms_iou)

    def detect_video(
        self,
        video_path: Path,
        strategy: str = "full_frame",
        score_threshold: float = 0.05,
        nms_iou: float = 0.5,
        max_frames: int | None = None,
        tile_rows: int = 1,
        tile_cols: int = 8,
        tile_overlap: float = 0.18,
    ) -> tuple[dict[int, tuple[np.ndarray, np.ndarray]], VideoMetadata]:
        """Run detector sequentially over frames `0..N-1` of a video file."""
        meta = read_video_metadata(video_path)
        tiles = (
            compute_pitch_tiles(
                meta.width,
                meta.height,
                rows=tile_rows,
                cols=tile_cols,
                overlap=tile_overlap,
            )
            if strategy == "tiled"
            else None
        )

        cap = cv2.VideoCapture(str(meta.path))
        if not cap.isOpened():
            raise RuntimeError(f"Failed to open video {meta.path}")

        det_by_frame: dict[int, tuple[np.ndarray, np.ndarray]] = {}
        limit = meta.frame_count if max_frames is None else min(max_frames, meta.frame_count)
        try:
            for frame_idx in range(limit):
                ok, frame_bgr = cap.read()
                if not ok:
                    break
                boxes, scores = self.detect_frame(
                    frame_bgr,
                    strategy=strategy,
                    score_threshold=score_threshold,
                    nms_iou=nms_iou,
                    tiles=tiles,
                )
                det_by_frame[frame_idx] = (boxes, scores)
        finally:
            cap.release()
        return det_by_frame, meta
