"""Ball label storage (CSV ``frame,x,y,visible``), frame sampling and viewport maths for the labeller.

Semantics (MASTER invariant 1): a frame that is absent from the CSV is UNKNOWN. A frame with
``visible=0`` was looked at by a human and the ball was not visible. Only ``visible=1`` rows carry a
position (image pixels of the full video frame, ball centre, 0-based frame index).
"""

from __future__ import annotations

import csv
import os
from dataclasses import dataclass
from pathlib import Path

import numpy as np

from sptb_cv import paths

CSV_HEADER = ("frame", "x", "y", "visible")


def default_label_path(clip: str) -> Path:
    """``%SPTB_DATA_DIR%\\labels\\ball\\<clip>.csv`` (outside git: labels are tied to athlete imagery)."""
    return paths.get_data_dir() / "labels" / "ball" / f"{clip}.csv"


def sample_frames(n_frames: int, n: int, seed: int) -> list[int]:
    """Stratified random sample: one frame per equal-width stratum, deterministic for a seed.

    Returns ``min(n, n_frames)`` sorted unique 0-based frame indices spread over ``[0, n_frames)``.
    """
    if n_frames <= 0 or n <= 0:
        return []
    n = min(n, n_frames)
    rng = np.random.default_rng(seed)
    edges = np.linspace(0, n_frames, n + 1)
    out: list[int] = []
    for lo, hi in zip(edges[:-1], edges[1:]):
        a = int(np.ceil(lo))
        b = max(a + 1, int(np.ceil(hi)))
        out.append(int(rng.integers(a, min(b, n_frames))))
    return sorted(set(out))


@dataclass(frozen=True)
class BallLabel:
    visible: bool
    x: float | None = None
    y: float | None = None


class LabelStore:
    """In-memory label table with atomic CSV save and resume."""

    def __init__(self, path: Path | str) -> None:
        self.path = Path(path)
        self._labels: dict[int, BallLabel] = {}
        if self.path.is_file():
            self._labels = read_labels_csv(self.path)

    def __len__(self) -> int:
        return len(self._labels)

    def get(self, frame: int) -> BallLabel | None:
        """None means UNKNOWN (never labelled)."""
        return self._labels.get(frame)

    def set_visible(self, frame: int, x: float, y: float) -> None:
        self._labels[frame] = BallLabel(True, float(x), float(y))

    def set_invisible(self, frame: int) -> None:
        self._labels[frame] = BallLabel(False)

    def clear(self, frame: int) -> None:
        """Back to UNKNOWN."""
        self._labels.pop(frame, None)

    def counts(self) -> dict[str, int]:
        vis = sum(1 for v in self._labels.values() if v.visible)
        return {"labelled": len(self._labels), "visible": vis, "invisible": len(self._labels) - vis}

    def save(self) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_suffix(self.path.suffix + ".tmp")
        with tmp.open("w", newline="", encoding="utf-8") as fh:
            w = csv.writer(fh)
            w.writerow(CSV_HEADER)
            for frame in sorted(self._labels):
                lab = self._labels[frame]
                if lab.visible:
                    w.writerow([frame, f"{lab.x:.2f}", f"{lab.y:.2f}", 1])
                else:
                    w.writerow([frame, "", "", 0])
        os.replace(tmp, self.path)


def read_labels_csv(path: Path | str) -> dict[int, BallLabel]:
    """Parse a label CSV. Raises ValueError on a malformed header, duplicate frame or missing x/y."""
    out: dict[int, BallLabel] = {}
    with Path(path).open("r", newline="", encoding="utf-8") as fh:
        reader = csv.reader(fh)
        header = next(reader, None)
        # extra trailing columns (confirmed_by, seed_source, ... from T17a) are allowed; the first four are fixed
        if header is None or tuple(h.strip() for h in header[: len(CSV_HEADER)]) != CSV_HEADER:
            raise ValueError(f"Bad ball label header in {path}: {header}")
        for line_no, row in enumerate(reader, start=2):
            if not row:
                continue
            frame = int(row[0])
            if frame in out:
                raise ValueError(f"Duplicate frame {frame} (line {line_no}) in {path}")
            visible = row[3].strip() == "1"
            if visible:
                if not row[1].strip() or not row[2].strip():
                    raise ValueError(f"visible=1 without x/y (line {line_no}) in {path}")
                out[frame] = BallLabel(True, float(row[1]), float(row[2]))
            else:
                out[frame] = BallLabel(False)
    return out


def visible_points(labels: dict[int, BallLabel]) -> dict[int, tuple[float, float]]:
    """Frames with a visible ball -> (x, y)."""
    return {f: (lab.x, lab.y) for f, lab in labels.items() if lab.visible and lab.x is not None}


@dataclass(frozen=True)
class Viewport:
    """Native-pixel window onto a frame, shown 1:1 (``scale`` > 1 zooms in)."""

    x0: int
    y0: int
    width: int
    height: int
    scale: float = 1.0

    def to_frame(self, cx: float, cy: float) -> tuple[float, float]:
        """Canvas pixel -> full-frame pixel."""
        return self.x0 + cx / self.scale, self.y0 + cy / self.scale

    def to_canvas(self, fx: float, fy: float) -> tuple[float, float]:
        return (fx - self.x0) * self.scale, (fy - self.y0) * self.scale


def clamp_viewport(x0: int, y0: int, view_w: int, view_h: int, frame_w: int, frame_h: int) -> tuple[int, int]:
    """Keep a view_w x view_h window inside the frame."""
    x0 = int(min(max(0, x0), max(0, frame_w - view_w)))
    y0 = int(min(max(0, y0), max(0, frame_h - view_h)))
    return x0, y0
