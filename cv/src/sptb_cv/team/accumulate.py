"""Collects shirt-colour samples per track while `sptb_cv run` tracks (state is part of the checkpoint)."""

from __future__ import annotations

from dataclasses import dataclass, field

import numpy as np

from sptb_cv.team.classify import TrackEvidence
from sptb_cv.team.features import crop_features

SAMPLE_EVERY = 5  # a track is sampled on every 5th detected frame it appears in (and on its first usable one)
MAX_SAMPLES = 160  # per track; beyond that the oldest half is thinned and the sampling period doubles
OVERLAP_SKIP = 0.25  # skip a sample when another box covers more than this share of the track's own box


@dataclass
class _TrackSamples:
    seen: int = 0  # frames the track appeared in (opportunities)
    step: int = 1  # period multiplier, doubled every time the samples are thinned
    due: bool = False
    lab: list[list[float]] = field(default_factory=list)  # CIELAB, for the teams/ colour columns
    colour: list[list[float]] = field(default_factory=list)  # the feature the decision is made in (HSV circle)
    foot_x: list[float] = field(default_factory=list)
    in_pitch: list[bool] = field(default_factory=list)


def _covered_share(boxes: np.ndarray) -> np.ndarray:
    """Per box: area covered by any other box / own area (pairwise sum, capped at 1)."""
    n = len(boxes)
    out = np.zeros(n)
    if n < 2:
        return out
    x1 = np.maximum(boxes[:, None, 0], boxes[None, :, 0])
    y1 = np.maximum(boxes[:, None, 1], boxes[None, :, 1])
    x2 = np.minimum(boxes[:, None, 2], boxes[None, :, 2])
    y2 = np.minimum(boxes[:, None, 3], boxes[None, :, 3])
    inter = np.clip(x2 - x1, 0, None) * np.clip(y2 - y1, 0, None)
    np.fill_diagonal(inter, 0.0)
    area = np.clip((boxes[:, 2] - boxes[:, 0]) * (boxes[:, 3] - boxes[:, 1]), 1e-9, None)
    return np.minimum(1.0, inter.sum(axis=1) / area)


class TeamAccumulator:
    """Deterministic: the choice of samples depends only on the track's own history, so a resumed run (state loaded
    from the checkpoint) gives the same samples as an uninterrupted one."""

    def __init__(self, sample_every: int = SAMPLE_EVERY, max_samples: int = MAX_SAMPLES, colour_fn=crop_features) -> None:
        self.sample_every = sample_every
        self.max_samples = max_samples
        self.colour_fn = colour_fn  # (bgr image, xyxy box) -> (lab, decision colour) or None; module-level function (pickled by name)
        self.tracks: dict[int, _TrackSamples] = {}

    def update(self, bgr: np.ndarray, ids: np.ndarray, boxes: np.ndarray, in_pitch: np.ndarray | None) -> None:
        """One detected frame: `ids`/`boxes` (xyxy) are the confirmed tracks of that frame."""
        boxes = np.asarray(boxes, dtype=np.float64).reshape(-1, 4)
        covered = _covered_share(boxes)
        for i, tid in enumerate(np.asarray(ids).tolist()):
            acc = self.tracks.setdefault(int(tid), _TrackSamples())
            if acc.seen % (self.sample_every * acc.step) == 0:
                acc.due = True
            acc.seen += 1
            if not (acc.due or not acc.lab):
                continue
            if acc.lab and covered[i] > OVERLAP_SKIP:
                continue  # stays due: the next usable frame takes the sample
            col = self.colour_fn(bgr, boxes[i])
            if col is None:
                continue
            acc.lab.append([float(v) for v in col[0]])
            acc.colour.append([float(v) for v in col[1]])
            acc.foot_x.append(float((boxes[i, 0] + boxes[i, 2]) * 0.5))
            if in_pitch is not None:
                acc.in_pitch.append(bool(in_pitch[i]))
            acc.due = False
            if len(acc.lab) > self.max_samples:
                acc.lab, acc.colour, acc.foot_x = acc.lab[::2], acc.colour[::2], acc.foot_x[::2]
                acc.in_pitch = acc.in_pitch[::2]
                acc.step *= 2

    def evidence(self) -> list[TrackEvidence]:
        out = []
        for tid in sorted(self.tracks):
            t = self.tracks[tid]
            out.append(
                TrackEvidence(
                    tid,
                    np.asarray(t.colour, dtype=np.float64).reshape(-1, 3),
                    np.asarray(t.foot_x, dtype=np.float64),
                    np.asarray(t.in_pitch, dtype=bool) if len(t.in_pitch) == len(t.lab) and t.in_pitch else None,
                    np.asarray(t.lab, dtype=np.float64).reshape(-1, 3),
                )
            )
        return out
