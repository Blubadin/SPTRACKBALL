"""Crop <-> full-frame transforms and box maths for labelling packets.

Coordinate convention: full-frame pixel units with (0, 0) at the top-left *corner* of the first pixel (pixel edges, so a
box covering pixels 10..19 is x1=10, x2=20). Crop images use the same convention in their own pixels.
"""

from __future__ import annotations

from dataclasses import dataclass

import cv2
import numpy as np


@dataclass(frozen=True)
class Transform:
    """Where a crop of the full frame sits inside an output image.

    A full-frame point (x, y) shows at ``u = out_x + (x - x0) * sx``, ``v = out_y + (y - y0) * sy`` in the image.
    ``(out_x, out_y)`` is non-zero for a cell pasted into a contact sheet.
    """

    x0: float
    y0: float
    sx: float
    sy: float
    out_x: int
    out_y: int
    out_w: int
    out_h: int

    def to_full(self, u: float, v: float) -> tuple[float, float]:
        return self.x0 + (u - self.out_x) / self.sx, self.y0 + (v - self.out_y) / self.sy

    def to_crop(self, x: float, y: float) -> tuple[float, float]:
        return self.out_x + (x - self.x0) * self.sx, self.out_y + (y - self.y0) * self.sy

    def as_dict(self) -> dict:
        return {
            "x0": self.x0, "y0": self.y0, "sx": self.sx, "sy": self.sy,
            "out_x": self.out_x, "out_y": self.out_y, "out_w": self.out_w, "out_h": self.out_h,
        }

    @staticmethod
    def from_dict(d: dict) -> "Transform":
        return Transform(
            float(d["x0"]), float(d["y0"]), float(d["sx"]), float(d["sy"]),
            int(d["out_x"]), int(d["out_y"]), int(d["out_w"]), int(d["out_h"]),
        )


def crop_resize(frame: np.ndarray, x0: int, y0: int, x1: int, y1: int, scale: float) -> tuple[np.ndarray, Transform]:
    """Crop ``frame[y0:y1, x0:x1]`` and resize by ``scale``; returns the image and its exact transform."""
    h, w = frame.shape[:2]
    x0, y0 = max(0, int(x0)), max(0, int(y0))
    x1, y1 = min(w, int(x1)), min(h, int(y1))
    if x1 <= x0 or y1 <= y0:
        raise ValueError(f"empty crop {(x0, y0, x1, y1)} of a {w}x{h} frame")
    cw, ch = x1 - x0, y1 - y0
    ow, oh = max(1, round(cw * scale)), max(1, round(ch * scale))
    crop = frame[y0:y1, x0:x1]
    if (ow, oh) == (cw, ch):
        img = crop.copy()
    else:
        interp = cv2.INTER_CUBIC if scale > 1 else cv2.INTER_AREA
        img = cv2.resize(crop, (ow, oh), interpolation=interp)
    return img, Transform(float(x0), float(y0), ow / cw, oh / ch, 0, 0, ow, oh)


def iou(a: tuple[float, float, float, float], b: tuple[float, float, float, float]) -> float:
    """IoU of two (x1, y1, x2, y2) boxes."""
    iw = min(a[2], b[2]) - max(a[0], b[0])
    ih = min(a[3], b[3]) - max(a[1], b[1])
    if iw <= 0 or ih <= 0:
        return 0.0
    inter = iw * ih
    union = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter
    return float(inter / union) if union > 0 else 0.0
