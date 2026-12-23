"""Streaming hard-cut detection on small thumbnails (T37a); fades are in ``shots_fade``.

Everything works on sample indices (one sample per scanned frame) and keeps only a short ring of
thumbnails, so memory does not grow with the length of the video.

* Cut: an isolated step that no single camera motion, colour cast or lighting change explains, and
  where the picture does not come back within the flash window.
* Dissolve: a window whose inner frames are a rising linear blend of its two end frames.
* Fade through black/white: a flat dark/bright run with a contrast ramp on one or both sides.
"""

from __future__ import annotations

import math
import statistics
from collections import deque

import numpy as np

from sptb_cv.camera.shots_fade import FadeSearch
from sptb_cv.camera.shots_measure import (
    THUMB_H,
    THUMB_W,
    DetectParams,
    Sample,
    _correlation,
    aligned_score,
    cast_residual,
    compensated_score,
    has_large_change,
    lighting_residual,
    make_sample,
    static_score,
)

__all__ = ["THUMB_H", "THUMB_W", "DetectParams", "TransitionDetector", "make_sample"]


class TransitionDetector(FadeSearch):
    """Feed samples in order with :meth:`push`, then call :meth:`finish` once."""

    def __init__(
        self, *, stride: int = 1, min_shot_frames: int = 5, max_fade_frames: int = 60,
        params: DetectParams | None = None,
    ) -> None:
        self.p = params or DetectParams()
        self.stride = stride
        self.min_shot_frames = min_shot_frames
        self.max_fade_frames = max_fade_frames
        self.flash = max(1, math.ceil((min_shot_frames - 1) / stride))
        self.fade_samples = max(4, math.ceil(max_fade_frames / stride))
        self.delay = max(self.flash, self.p.neighbour_samples)
        self.capacity = self.fade_samples + max(24, 2 * self.delay + 8)
        self.windows = self._window_sizes(self.fade_samples + 10)
        self.ring: deque[Sample] = deque(maxlen=self.capacity)
        self.count = 0
        self.max_buffered = 0
        self.cuts: list[int] = []  # sample index of the first frame of the new shot
        self.blends: list[dict] = []  # per dissolve: window estimates and the refined result
        self._tight: dict[tuple[int, int], tuple[float, int, int] | None] = {}
        self.flat_fades: list[tuple[int, int]] = []  # frames
        self._diff: dict[int, tuple[float, float]] = {}  # sample -> (structure, hue) change from previous
        self._raw: dict[int, float] = {}  # sample -> 1 - plain correlation with the previous one
        self._visible: Sample | None = None  # last sample that showed a picture
        self._opened_black = False
        self._flat_start: int | None = None
        self._out_ramp: float | None = None
        self._pending_flat: list[tuple[int, int, float | None]] = []

    @staticmethod
    def _window_sizes(largest: int) -> list[int]:
        sizes, w = [], 8
        while w < largest:
            sizes.append(w)
            w = max(w + 2, int(round(w * 1.22)))
        return sizes + [largest]

    def get(self, n: int) -> Sample | None:
        first = self.count - len(self.ring)
        return self.ring[n - first] if first <= n < self.count else None

    # -- pair measures -----------------------------------------------------------------
    def _is_flat(self, s: Sample) -> bool:
        return s.flat

    def _mark_flat(self, s: Sample) -> None:
        """Flat means low contrast AND unlike the recent picture: a dimmed picture still matches it."""
        if s.std < self.p.flat_std:
            seen = self._visible
            if seen is None:
                # nothing to compare with yet: only a run that opens at sensor-noise level is black
                self._opened_black |= s.std < self.p.black_start_std
                s.flat = self._opened_black
            else:
                s.flat = not (s.std > 1.0 and _correlation(seen.grey, s.grey) > self.p.dim_match)
        if not s.flat:
            self._visible = s

    def _is_black_or_white(self, s: Sample) -> bool:
        return self._is_flat(s) and (s.mean < self.p.black_max_mean or s.mean > self.p.white_min_mean)

    def _colour_gap(self, a: Sample, b: Sample) -> float:
        return float(np.abs(a.mix.mean(axis=(0, 1)) - b.mix.mean(axis=(0, 1))).max())

    def difference(self, a: Sample, b: Sample) -> tuple[float, float]:
        """(structural change 0..2, hue change 0..1) between two samples."""
        if self._is_flat(a) or self._is_flat(b):
            if self._is_flat(a) and self._is_flat(b):
                return (1.0 if self._colour_gap(a, b) > self.p.flat_colour_diff else 0.0), 0.0
            return 1.0, 0.0
        hue = 0.0
        if a.hue is not None and b.hue is not None:
            hue = 0.5 * float(np.abs(a.hue - b.hue).sum())
        raw = _correlation(a.grey, b.grey)
        if raw > 0.93 and hue < self.p.hue_cut:
            return 1.0 - raw, hue
        return 1.0 - compensated_score(a.grey, b.grey), hue

    def came_back(self, a: Sample, b: Sample, structure: float, hue: float) -> bool:
        """Is the change from ``a`` to ``b`` small next to the jump ``(structure, hue)``?"""
        s, h = self.difference(a, b)
        return s <= min(self.p.same_structure, max(0.02, 0.5 * structure)) and h <= max(0.04, min(0.5 * hue, self.p.hue_cut))

    def different_scenes(self, a: Sample, b: Sample) -> bool:
        structure, hue = self.difference(a, b)
        colour_alone = structure > self.p.hue_min_struct or hue > self.p.hue_alone
        return structure > 0.35 or (hue > self.p.hue_cut and colour_alone)

    # -- streaming ---------------------------------------------------------------------
    def push(self, sample: Sample) -> None:
        n = self.count
        self._mark_flat(sample)
        prev = self.ring[-1] if self.ring else None
        self.ring.append(sample)
        self.count += 1
        self.max_buffered = max(self.max_buffered, len(self.ring))
        if prev is not None:
            self._diff[n] = self.difference(prev, sample)
            self._diff.pop(n - 3 * self.delay, None)
            flat = prev.flat or sample.flat
            self._raw[n] = 0.0 if flat else 1.0 - _correlation(prev.grey, sample.grey)
            self._raw.pop(n - 3 * self.delay, None)
        self._track_flat(n, sample)
        if n - self.delay >= 1:
            self._check_cut(n - self.delay)
        if n % 4 == 0:
            self._search_blend(n - 4)
        self._refine_due()

    def finish(self) -> None:
        for t in range(max(1, self.count - self.delay), self.count - 1):
            self._check_cut(t)
        for back in range(6):
            if self.count - 1 - back > 0:
                self._search_blend(self.count - 1 - back)
        self._refine_due(everything=True)
        if self._flat_start is not None:
            self._close_flat(self.count - 1, at_end=True)
        while self._pending_flat:
            self._finish_flat(*self._pending_flat.pop(0))

    # -- cuts --------------------------------------------------------------------------
    def _near(self, table: dict, t: int, column: int | None = None) -> float:
        """The larger of the median step sizes just before and just after ``t``."""
        k = self.p.neighbour_samples
        medians = [0.0]
        for side in (range(t - k, t), range(t + 1, t + k + 1)):
            values = [table[i] if column is None else table[i][column] for i in side if i in table]
            if values:
                medians.append(float(statistics.median(values)))  # far cheaper than NumPy on four numbers
        return max(medians)

    def _check_cut(self, t: int) -> None:
        a, b = self.get(t - 1), self.get(t)
        if t not in self._diff or a is None or b is None:
            return
        structure, hue = self._diff[t]
        raw = self._raw[t]
        near_s, near_h = self._near(self._diff, t, 0), self._near(self._diff, t, 1)
        near_raw = self._near(self._raw, t)
        by_structure = structure > self.p.struct_cut and structure > 1.6 * near_s + 0.1
        by_hue = hue > self.p.hue_cut and hue > 3.0 * near_h + 0.05
        by_jump = (
            structure > max(self.p.jump_struct, 1.4 * near_s + 0.01)
            and hue > max(self.p.jump_hue, 5.0 * near_h + 0.03)
            and lighting_residual(a.mix, b.mix) > self.p.jump_residual
        )
        # another camera: no single motion of the whole picture explains the step
        spike = raw > self.p.other_camera_raw and raw > 2.0 * near_raw + 0.03
        # a camera cannot jump in one step and stop dead: same camera, another moment
        isolated = raw > self.p.isolated_raw and raw > 5.0 * near_raw + 0.03
        by_colour = False
        if not (by_structure or by_hue or by_jump or spike or isolated):
            # two flat colour fields (graphics) may differ in colour alone
            if not (near_raw < 0.01 and near_h < 0.02 and hue > 0.1 and self._colour_step(a, b) > self.p.flat_colour_diff):
                return
            by_colour = True
        if self._is_flat(a) or self._is_flat(b):
            if not (by_structure or by_hue or by_jump):
                return
        else:
            cast = cast_residual(a.mix, b.mix)
            if by_colour and cast <= self.p.cast_residual:
                return
            align, kept, movement = aligned_score(a, b)
            # most of the picture stayed exactly where and as it was: a caption or inset appeared
            same_colours = float(np.median(np.abs(a.mix - b.mix).max(axis=2))) < 8.0
            if kept >= self.p.kept_blocks and movement < 6.0 and same_colours and not by_colour and has_large_change(a.mix, b.mix):
                return
            other = spike and align < self.p.other_camera_align and cast > self.p.spike_residual
            # nearly the whole picture carried over with a tiny motion: a jolt, not a jump
            jolt = align > 0.9 and kept > 0.8 and movement < self.p.jolt_pixels
            isolated = (
                isolated and not jolt and cast > self.p.isolated_residual and static_score(a, b) < self.p.isolated_static_align
            )
            # the same content under a colour cast or lighting change is not a cut
            if cast <= self.p.cast_residual and align > self.p.same_content_align and not isolated:
                return
            if by_hue and not (structure > self.p.hue_min_struct or cast > self.p.cast_residual):
                by_hue = False
            if not (by_structure or by_hue or by_jump or by_colour or other or isolated):
                return
        if self._is_one_sample_flash(t) or self._is_one_sample_flash(t - 1):
            return
        # a jump seen only by plain correlation must "come back" by plain correlation too
        only_jump = not (by_structure or by_hue or by_jump or by_colour or other)
        if self._comes_back(t, structure, hue, raw if only_jump else None):
            return
        self.cuts.append(t)

    def _colour_step(self, a: Sample, b: Sample) -> float:
        return float(np.abs(a.mix - b.mix).mean(axis=(0, 1)).max())

    def _is_one_sample_flash(self, n: int) -> bool:
        """Is sample ``n`` unlike both neighbours while those two are alike (even if things moved)?"""
        if self.min_shot_frames < 2:
            return False
        a, b, c = self.get(n - 1), self.get(n), self.get(n + 1)
        if a is None or b is None or c is None:
            return False
        outer = float(np.abs(a.mix - c.mix).mean())
        inner = min(float(np.abs(a.mix - b.mix).mean()), float(np.abs(c.mix - b.mix).mean()))
        if inner <= 12.0 or outer >= 0.5 * inner:
            return False
        if a.flat or c.flat:
            return False
        return self.difference(a, c)[0] < 0.15 or aligned_score(a, c)[0] > self.p.other_camera_align

    def _comes_back(self, t: int, structure: float, hue: float, raw: float | None = None) -> bool:
        """Flash or glitch: a picture from just before comes back just after. Linear in the window."""
        pairs = [(t - 2, t)]
        for k in range(1, self.flash + 1):
            pairs += [(t - 1, t + k), (t - 1 - k, t), (t - 2, t + k - 1), (t - 1 - k, t + 1)]
        for i, j in dict.fromkeys(pairs):
            if j - i > self.flash + 1 or j - i < 2:
                continue
            a, b = self.get(i), self.get(j)
            # only a near-identical colour layout can be "the same picture"
            if a is None or b is None or float(np.abs(a.mix - b.mix).mean()) > 40.0:
                continue
            if raw is not None:
                if 1.0 - _correlation(a.grey, b.grey) < 0.4 * raw:
                    return True
            elif self.came_back(a, b, max(structure, 0.1), max(hue, 0.08)):
                return True
        return False

    # -- result ------------------------------------------------------------------------
    def transitions(self, frames_total: int) -> list[dict[str, object]]:
        """Fades and cuts in frame order, with cuts inside or beside a fade removed."""
        fades: list[list] = []
        for start, end in self.flat_fades:
            end = frames_total - 1 if end < 0 else min(end, frames_total - 1)
            fades.append([start, end, end - start + 1 > self.max_fade_frames])
        for blend in self.blends:
            if blend["dropped"]:
                continue
            start, end, approximate = blend["result"]
            start, end = max(0, start), min(end, frames_total - 1)
            if not any(start <= e + 2 and end >= s - 2 for s, e, _ in fades):
                fades.append([start, end, approximate])
        merged: list[list] = []
        for start, end, approximate in sorted(fades):
            if end < start:
                continue
            if merged and start <= merged[-1][1] + 1:
                merged[-1][1:] = [max(end, merged[-1][1]), True]
            else:
                merged.append([start, end, approximate])
        fades = merged
        margin = max(2, self.stride)
        cuts: list[int] = []
        first = 0  # first cut of the group of close cuts
        for t in self.cuts:
            frame = t * self.stride
            if not self.min_shot_frames <= frame <= frames_total - self.min_shot_frames or any(s - margin <= frame <= e + margin + 1 for s, e, _ in fades):
                continue
            if cuts and frame - first < self.min_shot_frames:
                if frame - first <= 2 * self.stride:
                    cuts[-1] = frame  # flash on a cut: keep the first clean frame of the new shot
                continue  # a chain of short shots must not move the cut further and further
            cuts.append(frame)
            first = frame
        out = [{"type": "cut", "start_frame": f, "end_frame": f, "approximate": False} for f in cuts]
        out += [{"type": "fade", "start_frame": s, "end_frame": e, "approximate": bool(x)} for s, e, x in fades]
        return sorted(out, key=lambda t: t["start_frame"])
