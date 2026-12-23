"""Streaming hard-cut and fade detection on small thumbnails (T37a).

Everything works on sample indices (one sample per scanned frame) and keeps only a short ring of
thumbnails, so memory does not grow with the length of the video.

* Cut: consecutive samples whose structure (motion compensated) or hue differs as an isolated
  spike, and where the picture does not come back within the flash window.
* Dissolve: a window whose inner frames are a rising linear blend of its two end frames.
* Fade through black/white: a flat dark/bright run with a contrast ramp on one or both sides.
"""

from __future__ import annotations

import math
from collections import deque
from dataclasses import dataclass

import cv2
import numpy as np

THUMB_W, THUMB_H = 160, 90
_MIX_W, _MIX_H = 32, 18
_HUE_BINS = 18


@dataclass(frozen=True)
class DetectParams:
    """Detection thresholds. Grey levels are 0..255, scores are correlations (-1..1)."""

    flat_std: float = 6.0
    black_max_mean: float = 40.0
    white_min_mean: float = 215.0
    flat_colour_diff: float = 25.0
    struct_cut: float = 0.45  # 1 - compensated correlation
    hue_cut: float = 0.18  # total variation distance of hue histograms
    hue_min_struct: float = 0.07
    hue_alone: float = 0.5  # a hue change this large is a cut even when the structure stays
    same_structure: float = 0.30  # largest change still counted as "the picture came back"
    jump_struct: float = 0.035  # weaker change that still counts when it is far above its neighbours
    jump_hue: float = 0.07
    jump_residual: float = 12.0  # grey levels a gain/offset lighting change cannot explain
    neighbour_samples: int = 4
    fade_min_frames: int = 4
    fade_min_diff: float = 10.0
    blend_median_residual: float = 0.38
    blend_max_residual: float = 0.55


@dataclass
class Sample:
    grey: np.ndarray
    mix: np.ndarray
    hue: np.ndarray | None
    mean: float
    std: float


def make_sample(thumb_bgr: np.ndarray) -> Sample:
    """Features of one ``THUMB_W`` x ``THUMB_H`` BGR thumbnail."""
    grey = cv2.cvtColor(thumb_bgr, cv2.COLOR_BGR2GRAY)
    grey = cv2.GaussianBlur(grey, (3, 3), 0).astype(np.float32)
    mix = cv2.resize(thumb_bgr, (_MIX_W, _MIX_H), interpolation=cv2.INTER_AREA).astype(np.float32)
    hsv = cv2.cvtColor(thumb_bgr, cv2.COLOR_BGR2HSV)
    sat = (hsv[:, :, 1] > 40) & (hsv[:, :, 2] > 30)
    hue = None
    if np.count_nonzero(sat) > 0.2 * sat.size:
        hue = np.bincount((hsv[:, :, 0][sat] // (180 // _HUE_BINS)).ravel(), minlength=_HUE_BINS).astype(np.float32)
        # circular smoothing so a small colour cast does not jump between bins
        hue = 0.5 * hue + 0.25 * (np.roll(hue, 1) + np.roll(hue, -1))
        hue /= hue.sum()
    return Sample(grey, mix, hue, float(grey.mean()), float(grey.std()))


def _correlation(a: np.ndarray, b: np.ndarray) -> float:
    a = a - a.mean()
    b = b - b.mean()
    den = math.sqrt(float(np.vdot(a, a)) * float(np.vdot(b, b)))
    return float(np.vdot(a, b)) / den if den > 1e-6 else 0.0


def lighting_residual(a: np.ndarray, b: np.ndarray) -> float:
    """Mean colour error of the best per-channel ``b = gain * a + offset``, clipped pixels ignored."""
    total = 0.0
    for c in range(3):
        x, y = a[:, :, c].ravel(), b[:, :, c].ravel()
        keep = (x > 5) & (x < 250) & (y > 5) & (y < 250)
        if np.count_nonzero(keep) < 0.2 * x.size:
            return 0.0
        x, y = x[keep] - x[keep].mean(), y[keep] - y[keep].mean()
        gain = float(np.dot(x, y)) / max(float(np.dot(x, x)), 1e-6)
        total += float(np.abs(y - gain * x).mean())
    return total / 3.0


def _match(window: np.ndarray, template: np.ndarray) -> float:
    value = float(cv2.matchTemplate(window, template, cv2.TM_CCOEFF_NORMED).max())
    return value if math.isfinite(value) else 0.0


def compensated_score(a: np.ndarray, b: np.ndarray) -> float:
    """Best correlation between two thumbnails allowing camera pan, zoom and a moving object."""
    best = _correlation(a, b)
    if best > 0.93:
        return best
    centre = b[21:69, 40:120]
    for window, template_src in ((a, centre), (b, a[21:69, 40:120])):
        for scale in (1.0, 0.87, 1.15):
            template = template_src if scale == 1.0 else cv2.resize(template_src, None, fx=scale, fy=scale)
            if template.std() >= 3.0:
                best = max(best, _match(window, template))
            if best > 0.93:
                return best
    blocks = []
    for y in (3, 45):
        for x in (2, 56, 110):
            template = b[y : y + 42, x : x + 48]
            if template.std() >= 3.0:
                blocks.append(_match(a[max(0, y - 8) : y + 50, max(0, x - 36) : x + 84], template))
    if len(blocks) >= 3:
        # half of the picture explained by independently moving blocks
        best = max(best, sorted(blocks, reverse=True)[2])
    return best


class TransitionDetector:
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
        self.blends: list[list[tuple[int, int]]] = []  # per dissolve: (start_frame, end_frame) estimates
        self._tight: dict[tuple[int, int], tuple[float, int, int] | None] = {}
        self.flat_fades: list[tuple[int, int]] = []  # frames
        self._diff: dict[int, tuple[float, float]] = {}  # sample -> (structure, hue) change from previous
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
        return s.std < self.p.flat_std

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
        prev = self.ring[-1] if self.ring else None
        self.ring.append(sample)
        self.count += 1
        self.max_buffered = max(self.max_buffered, len(self.ring))
        if prev is not None:
            self._diff[n] = self.difference(prev, sample)
            self._diff.pop(n - 3 * self.delay, None)
        self._track_flat(n, sample)
        if n - self.delay >= 1:
            self._check_cut(n - self.delay)
        if n % 4 == 0:
            self._search_blend(n - 4)

    def finish(self) -> None:
        for t in range(max(1, self.count - self.delay), self.count - 1):
            self._check_cut(t)
        for back in range(6):
            if self.count - 1 - back > 0:
                self._search_blend(self.count - 1 - back)
        if self._flat_start is not None:
            self._close_flat(self.count - 1, at_end=True)
        while self._pending_flat:
            self._finish_flat(*self._pending_flat.pop(0))

    # -- cuts --------------------------------------------------------------------------
    def _check_cut(self, t: int) -> None:
        if t not in self._diff:
            return
        structure, hue = self._diff[t]
        k = self.p.neighbour_samples
        sides = [[self._diff[i] for i in r if i in self._diff] for r in (range(t - k, t), range(t + 1, t + k + 1))]
        near_s = max([float(np.median([d[0] for d in side])) for side in sides if side] or [0.0])
        near_h = max([float(np.median([d[1] for d in side])) for side in sides if side] or [0.0])
        by_structure = structure > self.p.struct_cut and structure > 1.6 * near_s + 0.1
        colour_alone = structure > self.p.hue_min_struct or hue > self.p.hue_alone
        by_hue = hue > self.p.hue_cut and colour_alone and hue > 3.0 * near_h + 0.05
        by_jump = (
            structure > max(self.p.jump_struct, 1.4 * near_s + 0.01)
            and hue > max(self.p.jump_hue, 5.0 * near_h + 0.03)
            and self._jump_residual(t) > self.p.jump_residual
        )
        if not (by_structure or by_hue or by_jump):
            return
        # Flash or glitch: a picture from just before comes back just after.
        for i in range(t - 1, t - self.flash - 2, -1):
            for j in range(t, t + self.flash + 1):
                if j - i > self.flash + 1 or (i == t - 1 and j == t):
                    continue
                a, b = self.get(i), self.get(j)
                if a is not None and b is not None and self.came_back(a, b, structure, hue):
                    return
        self.cuts.append(t)

    def _jump_residual(self, t: int) -> float:
        a, b = self.get(t - 1), self.get(t)
        return 0.0 if a is None or b is None else lighting_residual(a.mix, b.mix)

    # -- dissolves ---------------------------------------------------------------------
    def _search_blend(self, j: int) -> None:
        b = self.get(j)
        if b is None or self._is_flat(b):
            return
        for size in self.windows:
            a = self.get(j - size)
            if a is None:
                break
            if self._is_flat(a):
                continue
            fit = self._fit_blend(j - size, j)
            if fit is None:
                continue
            _, start, end = fit
            # tighten the anchors around the estimate and fit again
            lo = max(j - size, start // self.stride - 2)
            hi = min(j, -(-end // self.stride) + 2)
            if hi - lo < 4:
                continue
            if (lo, hi) not in self._tight:
                fit = self._fit_blend(lo, hi)
                if fit is not None:
                    a, b_end = self.get(lo), self.get(hi)
                    if not self.different_scenes(a, b_end):
                        fit = None
                self._tight[(lo, hi)] = fit
                if len(self._tight) > 4 * self.capacity:
                    self._tight.pop(next(iter(self._tight)))
            if self._tight[(lo, hi)] is not None:
                self._add_blend(*self._tight[(lo, hi)][1:])

    def _add_blend(self, start: int, end: int) -> None:
        """Many windows see the same dissolve; collect their estimates and use the median."""
        for cluster in self.blends[-3:]:
            s, e = cluster[0]
            if min(e, end) - max(s, start) > 0.5 * min(e - s, end - start):
                cluster.append((start, end))
                return
        self.blends.append([(start, end)])

    def _fit_blend(self, i: int, j: int) -> tuple[float, int, int] | None:
        a, b = self.get(i), self.get(j)
        if a is None or b is None:
            return None
        direction = b.mix - a.mix
        if float(np.abs(direction).mean()) < self.p.fade_min_diff:
            return None
        power = float(np.vdot(direction, direction))
        # cheap rejection before looking at every frame of the window
        for n in ((i + j) // 2, i + (j - i) // 4, j - (j - i) // 4):
            if self._blend_point(n, a, direction, power)[1] > self.p.blend_max_residual:
                return None
        # both ends must already sit on their plateau; much cheaper than the whole window
        if abs(self._blend_point(i + 1, a, direction, power)[0]) > 0.07:
            return None
        if abs(self._blend_point(j - 1, a, direction, power)[0] - 1.0) > 0.07:
            return None
        moved = np.stack([self.get(n).mix for n in range(i, j + 1)]).reshape(j - i + 1, -1) - a.mix.ravel()
        flat_direction = direction.ravel()
        alpha = moved @ flat_direction / power
        rest = moved - alpha[:, None] * flat_direction
        residual = np.sqrt(np.einsum("ij,ij->i", rest, rest) / power)[1:-1]
        if residual.size < 3 or residual.max() > self.p.blend_max_residual:
            return None
        median = float(np.median(residual))
        if median > self.p.blend_median_residual:
            return None
        steps = np.diff(alpha)
        if steps.min() < -0.08 or steps.max() > 0.45:
            return None
        inner = np.nonzero((alpha > 0.1) & (alpha < 0.9))[0]
        if inner.size < (3 if self.stride == 1 else 2):
            return None
        # moving players bias a plain projection, so the end points use a per-pixel median instead
        strong = np.abs(direction) > max(8.0, 0.5 * float(np.abs(direction).mean()))
        keep = strong.ravel()
        robust = np.median(moved[inner][:, keep] / flat_direction[keep], axis=1)
        slope, offset = np.polyfit((inner + i) * self.stride, robust, 1)
        if slope <= 0:
            return None
        # the ramp must stop at both anchors, otherwise the window is only part of a longer fade
        step = slope * self.stride
        for anchor, level, side in ((i, 0.0, -1), (j, 1.0, 1)):
            for k in (4, 3, 2, 1):
                if self.get(anchor + side * k) is not None:
                    beyond = self._blend_point(anchor + side * k, a, direction, power)[0]
                    if side * (beyond - level) > 0.45 * k * step + 0.02:
                        return None
                    break
        x0, x1 = -offset / slope, (1.0 - offset) / slope
        if x0 < (i - 0.5) * self.stride or x1 > (j + 0.5) * self.stride:
            return None
        start, end = int(round(x0)) + 1, int(round(x1)) - 1
        if not self.p.fade_min_frames <= end - start + 1 <= self.max_fade_frames * 1.2:
            return None
        return median, start, end

    def _blend_point(self, n: int, a: Sample, direction: np.ndarray, power: float) -> tuple[float, float]:
        moved = self.get(n).mix - a.mix
        alpha = float(np.vdot(moved, direction)) / power
        rest = moved - alpha * direction
        return alpha, math.sqrt(float(np.vdot(rest, rest)) / power)

    # -- fades through black or white ----------------------------------------------------
    def _track_flat(self, n: int, sample: Sample) -> None:
        if self._is_black_or_white(sample):
            if self._flat_start is None:
                self._flat_start = n
                self._out_ramp = self._ramp(n, -1)
        elif self._flat_start is not None:
            self._close_flat(n - 1, at_end=False)
        while self._pending_flat and n >= self._pending_flat[0][1] + self.fade_samples + 4:
            self._finish_flat(*self._pending_flat.pop(0))

    def _close_flat(self, last: int, *, at_end: bool) -> None:
        start = self._flat_start
        self._flat_start = None
        entry = (start, -1 if at_end else last, self._out_ramp)
        if at_end:
            self._finish_flat(*entry)
        else:
            self._pending_flat.append(entry)

    def _finish_flat(self, first: int, last: int, out_ramp: float | None) -> None:
        in_ramp = self._ramp(last, 1) if last >= 0 else None
        if out_ramp is None and in_ramp is None:
            return
        start = int(round(out_ramp)) + 1 if out_ramp is not None else first * self.stride
        if in_ramp is not None:
            end = int(round(in_ramp)) - 1
        else:
            end = (last + 1) * self.stride - 1 if last >= 0 else -1  # -1: end of file
        self.flat_fades.append((max(0, start), end))

    def _ramp(self, edge: int, step: int) -> float | None:
        """Frame position of the first fully visible picture next to a flat run, or None.

        Contrast (grey std) of ``(1 - a) * picture + a * colour`` is ``(1 - a)`` times that of the
        picture, so a fade shows as a straight ramp of the std.
        """
        stds: list[float] = []
        for m in range(1, self.fade_samples + 8):
            s = self.get(edge + step * m)
            if s is None or self._is_black_or_white(s):
                break
            stds.append(s.std)
        if len(stds) < 3:
            return None
        top = 0
        while top + 1 < len(stds) and max(stds[top + 1 : top + 4]) > stds[top] * 1.03:
            top += 1
        reference = float(np.median(stds[top : top + 4]))
        level = np.array(stds[: top + 1]) / reference
        inner = np.nonzero((level > 0.12) & (level < 0.9))[0]
        if inner.size < 2:
            return None
        shown = self.get(edge + step * (top + 1))
        for m in inner:
            s = self.get(edge + step * (int(m) + 1))
            if not self._is_flat(s) and compensated_score(s.grey, shown.grey) < 0.6:
                return None
        position = (edge + step * (inner + 1)) * self.stride
        slope, offset = np.polyfit(position, level[inner], 1)
        if slope * step <= 0:
            return None
        return float((1.0 - offset) / slope)

    # -- result ------------------------------------------------------------------------
    def transitions(self, frames_total: int) -> list[dict[str, object]]:
        """Fades and cuts in frame order, with cuts inside or beside a fade removed."""
        fades: list[list[int]] = []
        for start, end in [(s, e) for s, e in self.flat_fades]:
            fades.append([start, frames_total - 1 if end < 0 else min(end, frames_total - 1)])
        for cluster in self.blends:
            start, end = (int(round(float(v))) for v in np.median(np.array(cluster), axis=0))
            start, end = max(0, start), min(end, frames_total - 1)
            if not any(start <= e + 2 and end >= s - 2 for s, e in fades):
                fades.append([start, end])
        fades.sort()
        margin = max(2, self.stride)
        cuts: list[int] = []
        for t in self.cuts:
            frame = t * self.stride
            if frame < self.min_shot_frames or any(s - margin <= frame <= e + margin + 1 for s, e in fades):
                continue
            if cuts and frame - cuts[-1] < self.min_shot_frames:
                cuts[-1] = frame  # flash on a cut: keep the first clean frame of the new shot
            else:
                cuts.append(frame)
        out = [{"type": "cut", "start_frame": f, "end_frame": f} for f in cuts]
        out += [{"type": "fade", "start_frame": s, "end_frame": e} for s, e in fades]
        return sorted(out, key=lambda t: t["start_frame"])
