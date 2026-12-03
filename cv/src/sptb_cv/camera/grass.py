"""Grass mask and shot filter (research/06: keep wide pitch views, drop close-ups, graphics and replays)."""

from __future__ import annotations

import cv2
import numpy as np

# OpenCV HSV: H 0..179. Pitch green (dark and light mowing stripes) sits well inside 30..90.
GRASS_H_LO, GRASS_H_HI = 30, 90
GRASS_S_MIN = 45
GRASS_V_MIN = 35


def grass_mask(img_bgr: np.ndarray) -> np.ndarray:
    """uint8 mask (255 = grass) from an HSV threshold."""
    hsv = cv2.cvtColor(img_bgr, cv2.COLOR_BGR2HSV)
    return cv2.inRange(hsv, (GRASS_H_LO, GRASS_S_MIN, GRASS_V_MIN), (GRASS_H_HI, 255, 255))


def grass_ratio(img_bgr: np.ndarray, mask: np.ndarray | None = None) -> float:
    m = grass_mask(img_bgr) if mask is None else mask
    return float(np.count_nonzero(m)) / float(m.size)


class ShotFilter:
    """Hysteresis on the grass ratio: leave the pitch view below `enter_below`, return above `resume_above`."""

    def __init__(self, enter_below: float = 0.35, resume_above: float = 0.45) -> None:
        if not enter_below <= resume_above:
            raise ValueError("enter_below must not exceed resume_above")
        self.enter_below = enter_below
        self.resume_above = resume_above
        self.pitch_view = True

    def is_pitch_view(self, ratio: float) -> bool:
        if self.pitch_view and ratio < self.enter_below:
            self.pitch_view = False
        elif not self.pitch_view and ratio >= self.resume_above:
            self.pitch_view = True
        return self.pitch_view
