"""Full-frame ball detection with the T17a single-class ONNX model: 384 px tiles at native scale, merged across overlaps.

The model (``sptb_cv.train.ball_rfdetr.export_onnx``) takes ``input (B, 3, 384, 384)`` (ImageNet-normalised RGB) and
returns ``dets (B, 300, 4)`` (normalised cx, cy, w, h) and ``labels (B, 300, 2)`` logits; class index 1 is the ball.
Detections are ``(cx, cy, score)`` in full-frame pixels. Works with any onnxruntime provider (DirectML in the app).
"""

from __future__ import annotations

from typing import Any

import numpy as np

from sptb_cv.detect.onnx_detector import preprocess_rfdetr
from sptb_cv.train import ball_tiles as bt

BALL_CLASS = 1


class TiledBallDetector:
    def __init__(self, session: Any, tile: int = bt.TILE, overlap: int = 64, batch: int = 13, merge_px: float = 8.0,
                 y_min: int = 0, y_max: int | None = None) -> None:
        self.session = session
        self.tile, self.overlap, self.batch, self.merge_px = tile, overlap, batch, merge_px
        self.y_min, self.y_max = y_min, y_max
        self.input_name = session.get_inputs()[0].name
        names = [o.name for o in session.get_outputs()]
        self.out_boxes, self.out_logits = ("dets", "labels") if "dets" in names and "labels" in names else (names[0], names[1])

    def tiles(self, w: int, h: int) -> list[tuple[int, int]]:
        return bt.grid_tiles(w, h, self.tile, self.overlap, self.y_min, self.y_max)

    def n_tiles(self, w: int, h: int) -> int:
        return len(self.tiles(w, h))

    def detect_frame(self, frame_bgr: np.ndarray, score_threshold: float = 0.01) -> np.ndarray:
        """``(N, 3)`` ``(cx, cy, score)`` in full-frame pixels, strongest first."""
        h, w = frame_bgr.shape[:2]
        origins = self.tiles(w, h)
        found: list[np.ndarray] = []
        for i in range(0, len(origins), self.batch):
            chunk = origins[i : i + self.batch]
            x = np.concatenate([preprocess_rfdetr(frame_bgr[y : y + self.tile, xx : xx + self.tile], self.tile, self.tile)
                                for xx, y in chunk])
            outs = dict(zip([o.name for o in self.session.get_outputs()], self.session.run(None, {self.input_name: x})))
            boxes, logits = np.asarray(outs[self.out_boxes]), np.asarray(outs[self.out_logits])
            score = 1.0 / (1.0 + np.exp(-np.clip(logits[..., BALL_CLASS], -88, 88)))
            for (xx, y), s, b in zip(chunk, score, boxes):
                keep = np.flatnonzero(s >= score_threshold)
                if len(keep):
                    d = np.column_stack((b[keep, 0] * self.tile, b[keep, 1] * self.tile, s[keep]))
                    found.append(bt.tile_dets_to_full(bt.merge_detections(d, 6.0), xx, y))
        if not found:
            return np.empty((0, 3))
        return bt.merge_detections(np.concatenate(found), self.merge_px)
