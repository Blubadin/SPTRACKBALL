"""Hard cuts, fades and shot types for broadcast-like video (T37a).

:class:`ShotCollector` is a :class:`WideAngleShotClassifier` that also watches every scanned frame,
so one decode pass gives both the legacy wide-angle segments and the new keys. Frame numbers are
source video frames. With ``sample_stride`` N results can be off by up to N frames, and a fade
shorter than about 3 N frames may be reported as a cut: use stride 1 or 2 when fades matter. Shots
shorter than ``min_shot_frames`` are treated as flashes, also at the start and the end of the file.
A fade with ``approximate`` true has end points that are not well supported. A shot type says what
the picture looks like (``wide`` is a view, it does not mean "live").
"""

from __future__ import annotations

import math
from dataclasses import asdict
from pathlib import Path

import cv2
import numpy as np

from sptb_cv.camera.grass import ShotDecision, WideAngleShotClassifier, scan_video_shots
from sptb_cv.camera.shots_classify import FeatureLog, classify_shot, view_features
from sptb_cv.camera.shots_detect import THUMB_H, THUMB_W, DetectParams, TransitionDetector, make_sample

VERSION = "t37a-3"
MAX_MIN_SHOT_FRAMES = 50  # the look-ahead and the memory grow with it
MAX_MAX_FADE_FRAMES = 250
DEFAULT_MIN_SHOT_FRAMES = 5
DEFAULT_MAX_FADE_FRAMES = 60


class ShotCollector(WideAngleShotClassifier):
    """Pass as ``classifier`` to :func:`scan_video_shots`, then call :meth:`finalize`."""

    def __init__(
        self, *, sample_stride: int = 1, min_shot_frames: int = DEFAULT_MIN_SHOT_FRAMES,
        max_fade_frames: int = DEFAULT_MAX_FADE_FRAMES, params: DetectParams | None = None, **classifier_args,
    ) -> None:
        super().__init__(**classifier_args)
        if sample_stride < 1:
            raise ValueError("sample_stride must be >= 1")
        if not 1 <= min_shot_frames <= MAX_MIN_SHOT_FRAMES:
            raise ValueError(f"min_shot_frames must be 1..{MAX_MIN_SHOT_FRAMES}")
        if not 4 <= max_fade_frames <= MAX_MAX_FADE_FRAMES:
            raise ValueError(f"max_fade_frames must be 4..{MAX_MAX_FADE_FRAMES}")
        self.detector = TransitionDetector(
            stride=sample_stride, min_shot_frames=min_shot_frames, max_fade_frames=max_fade_frames, params=params
        )
        self._log = FeatureLog()
        self._grey: np.ndarray | None = None
        self._view = (0.0, 0.0)
        self._moved = 0.0

    @property
    def buffered_images(self) -> int:
        return len(self.detector.ring)

    @property
    def max_buffered_images(self) -> int:
        return self.detector.capacity

    def update(self, img_bgr: np.ndarray, **kwargs) -> ShotDecision:
        work = img_bgr
        usable = img_bgr is not None and img_bgr.ndim == 3 and min(img_bgr.shape[:2]) >= 16
        if usable and img_bgr.shape[1] > self.work_width:
            # same resize as the parent, which then has nothing left to resize
            work_h = max(16, int(round(img_bgr.shape[0] * (self.work_width / float(img_bgr.shape[1])))))
            work = cv2.resize(img_bgr, (self.work_width, work_h), interpolation=cv2.INTER_AREA)
        decision = super().update(work, **kwargs)
        if usable:
            thumb = cv2.resize(work, (THUMB_W, THUMB_H), interpolation=cv2.INTER_AREA)
        else:
            thumb = np.zeros((THUMB_H, THUMB_W, 3), np.uint8)
        sample = make_sample(thumb)
        # share of the picture that differs from a while ago: nothing at all in a still graphic
        earlier = self.detector.get(max(0, self.detector.count - 8))
        if earlier is not None:
            self._moved = float(np.count_nonzero(cv2.absdiff(sample.grey, earlier.grey) > 12.0)) / sample.grey.size
        # the blob and colour features move slowly, so every second sample is enough
        if self.detector.count % 2 == 0:
            self._view = view_features(thumb)
        change = 255.0 if self._grey is None else float(cv2.absdiff(sample.grey, self._grey).mean())
        self._grey = sample.grey
        self._log.add(decision.grass_ratio, decision.coverage_ratio, *self._view, change, sample.mean, self._moved, sample.std)
        self.detector.push(sample)
        return decision

    def finalize(self, frames_total: int) -> dict[str, object]:
        """The new report keys. Call once, after the last frame."""
        det = self.detector
        det.finish()
        transitions = det.transitions(frames_total)
        shots: list[dict[str, object]] = []
        begin, entered = 0, "start"
        for t in transitions + [{"type": None, "start_frame": frames_total, "end_frame": frames_total}]:
            end = t["start_frame"] - 1
            if end >= begin:
                shots.append(self._shot(len(shots), begin, end, entered))
            begin = t["start_frame"] if t["type"] == "cut" else t["end_frame"] + 1
            entered = t["type"]
        return {
            "transitions": transitions,
            "shots": shots,
            "shot_params": {
                "version": VERSION,
                "confidence_kind": "heuristic_margin_not_probability",
                "sample_stride": det.stride,
                "min_shot_frames": det.min_shot_frames,
                "max_fade_frames": det.max_fade_frames,
                "thumbnail": [THUMB_W, THUMB_H],
                **{
                    name: value if math.isfinite(value) else None  # strict JSON has no Infinity
                    for name, value in (
                        ("wide_grass", self.resume_above),
                        ("wide_coverage", self.resume_coverage_ratio),
                        ("max_player_height_ratio", self.max_player_height_ratio),
                    )
                },
                **asdict(det.p),
            },
        }

    def _shot(self, index: int, first: int, last: int, entered: str) -> dict[str, object]:
        stride = self.detector.stride
        rows = self._log.slice(-(-first // stride), last // stride + 1)
        kind, confidence, reason = classify_shot(
            rows, wide_grass=self.resume_above, wide_coverage=self.resume_coverage_ratio,
            max_player_height=self.max_player_height_ratio,
        )
        return {
            "index": index, "start_frame": first, "end_frame": last, "transition_in": entered,
            "type": kind, "confidence": confidence, "reason": reason,
        }


def analyze_video(
    video_path: str | Path, *, sample_stride: int = 1, min_segment_frames: int = 3,
    min_shot_frames: int = DEFAULT_MIN_SHOT_FRAMES, max_fade_frames: int = DEFAULT_MAX_FADE_FRAMES,
    enter_below: float = 0.35, resume_above: float = 0.45,
) -> dict[str, object]:
    """The legacy :func:`scan_video_shots` report plus ``transitions``, ``shots`` and ``shot_params``."""
    collector = ShotCollector(
        sample_stride=sample_stride, min_shot_frames=min_shot_frames, max_fade_frames=max_fade_frames,
        enter_below=enter_below, resume_above=resume_above,
    )
    report = scan_video_shots(
        video_path, sample_stride=sample_stride, classifier=collector, min_segment_frames=min_segment_frames
    )
    if report["frames_total"] == 0:
        return {**report, "transitions": [], "shots": [], "shot_params": collector.finalize(0)["shot_params"]}
    report.update(collector.finalize(report["frames_total"]))
    return report
