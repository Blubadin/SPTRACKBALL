"""Full-frame ball detection with the T17a single-class ONNX model: 384 px tiles at native scale, merged across overlaps.

The model (``sptb_cv.train.ball_rfdetr.export_onnx``) takes ``input (B, 3, 384, 384)`` (ImageNet-normalised RGB) and
returns ``dets (B, 300, 4)`` (normalised cx, cy, w, h) and ``labels (B, 300, 2)`` logits; class index 1 is the ball.
Detections are ``(cx, cy, score)`` in full-frame pixels. Works with any onnxruntime provider (DirectML in the app).
"""

from __future__ import annotations

from typing import Any

import numpy as np

from sptb_cv.ball.tiling import TILE, grid_tiles, merge_detections, tile_dets_to_full
from sptb_cv.detect.onnx_detector import preprocess_rfdetr

BALL_CLASS = 1


def _extract_tile_crop(frame_bgr: np.ndarray, x: int, y: int, tile: int) -> np.ndarray:
    """Slice a ``tile x tile`` crop at ``(x, y)``, zero-padding right/bottom if the frame is smaller than ``tile``."""
    crop = frame_bgr[y : y + tile, x : x + tile]
    ch, cw = crop.shape[:2]
    if ch == tile and cw == tile:
        return crop
    padded = np.zeros((tile, tile, frame_bgr.shape[2]), dtype=frame_bgr.dtype)
    padded[:ch, :cw] = crop
    return padded


class TiledBallDetector:
    def __init__(self, session: Any, tile: int = TILE, overlap: int = 64, batch: int = 13, merge_px: float = 8.0,
                 y_min: int = 0, y_max: int | None = None) -> None:
        if tile <= 0:
            raise ValueError(f"tile must be > 0, got {tile}")
        if overlap < 0 or overlap >= tile:
            raise ValueError(f"overlap must satisfy 0 <= overlap < tile, got overlap={overlap}, tile={tile}")
        if batch <= 0:
            raise ValueError(f"batch must be > 0, got {batch}")
        self.session = session
        self.tile, self.overlap, self.batch, self.merge_px = tile, overlap, batch, merge_px
        self.y_min, self.y_max = y_min, y_max
        self.input_name = session.get_inputs()[0].name
        self.output_names = [o.name for o in session.get_outputs()]
        self.out_boxes, self.out_logits = (
            ("dets", "labels")
            if "dets" in self.output_names and "labels" in self.output_names
            else (self.output_names[0], self.output_names[1])
        )

    def tiles(self, w: int, h: int) -> list[tuple[int, int]]:
        return grid_tiles(w, h, self.tile, self.overlap, self.y_min, self.y_max)

    def n_tiles(self, w: int, h: int) -> int:
        return len(self.tiles(w, h))

    def raw_tile_dets(
        self,
        frame_bgr: np.ndarray,
        origins: list[tuple[int, int]],
        score_threshold: float = 0.01,
    ) -> list[np.ndarray]:
        """Per-tile raw detections ``(n, 3)`` ``(cx, cy, score)`` in TILE pixels (score >= threshold, inside the frame).

        One entry per origin, in order. The expensive (inference) half of :meth:`detect_frame`; :meth:`assemble` is the cheap half.
        """
        h, w = frame_bgr.shape[:2]
        raws: list[np.ndarray] = []
        for i in range(0, len(origins), self.batch):
            chunk = origins[i : i + self.batch]
            x = np.concatenate(
                [preprocess_rfdetr(_extract_tile_crop(frame_bgr, xx, y, self.tile), self.tile, self.tile) for xx, y in chunk]
            )
            outs = dict(zip(self.output_names, self.session.run(None, {self.input_name: x})))
            boxes, logits = np.asarray(outs[self.out_boxes]), np.asarray(outs[self.out_logits])
            score = 1.0 / (1.0 + np.exp(-np.clip(logits[..., BALL_CLASS], -88, 88)))
            for (xx, y), s, b in zip(chunk, score, boxes):
                keep = np.flatnonzero(s >= score_threshold)
                d = np.column_stack((b[keep, 0] * self.tile, b[keep, 1] * self.tile, s[keep])) if len(keep) else np.empty((0, 3))
                if len(d) and (xx + self.tile > w or y + self.tile > h):
                    cw, ch = w - xx, h - y
                    d = d[(d[:, 0] >= 0.0) & (d[:, 0] < cw) & (d[:, 1] >= 0.0) & (d[:, 1] < ch)]
                raws.append(d)
        return raws

    def assemble(self, origins: list[tuple[int, int]], raws: list[np.ndarray], score_threshold: float = 0.01) -> np.ndarray:
        """Merge per-tile raw detections into full-frame ``(N, 3)`` ``(cx, cy, score)``, strongest first."""
        found: list[np.ndarray] = []
        for (xx, y), d in zip(origins, raws):
            d = np.asarray(d, dtype=np.float64).reshape(-1, 3)
            d = d[d[:, 2] >= score_threshold]
            if len(d):
                found.append(tile_dets_to_full(merge_detections(d, 6.0), xx, y))
        if not found:
            return np.empty((0, 3))
        return merge_detections(np.concatenate(found), self.merge_px)

    def detect_frame(
        self,
        frame_bgr: np.ndarray,
        score_threshold: float = 0.01,
        tiles: list[tuple[int, int]] | None = None,
    ) -> np.ndarray:
        """``(N, 3)`` ``(cx, cy, score)`` in full-frame pixels, strongest first."""
        h, w = frame_bgr.shape[:2]
        origins = list(tiles) if tiles is not None else self.tiles(w, h)
        if not origins:
            return np.empty((0, 3))
        return self.assemble(origins, self.raw_tile_dets(frame_bgr, origins, score_threshold), score_threshold)
