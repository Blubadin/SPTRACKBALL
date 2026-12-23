"""Dissolves and fades through black or white (T37a), a mixin of :class:`TransitionDetector`."""

from __future__ import annotations

import math

import numpy as np

from sptb_cv.camera.shots_measure import (
    Sample,
    _correlation,
    aligned_score,
    cast_residual,
    compensated_score,
    is_brightness_change,
    is_colour_cast,
    lighting_residual,
)


class FadeSearch:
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
                    if not self._other_view(a, b_end, fit[0]) or self._only_relit(a, b_end, fit[0]):
                        fit = None
                self._tight[(lo, hi)] = fit
                if len(self._tight) > 4 * self.capacity:
                    self._tight.pop(next(iter(self._tight)))
            if self._tight[(lo, hi)] is not None:
                self._add_blend(*self._tight[(lo, hi)])

    def _relit_moving(self, a: Sample, b: Sample, residual: float) -> bool:
        """A brightness change over moving content: one common gain, and a poor linear blend."""
        return residual > self.p.relit_blend_residual and is_brightness_change(a.mix, b.mix)

    def _only_relit(self, a: Sample, b: Sample, residual: float) -> bool:
        """The same scene (under another colour cast or light, or moved on) is not a dissolve."""
        if is_colour_cast(a.mix, b.mix) or self._relit_moving(a, b, residual):
            return True
        if aligned_score(a, b)[0] <= self.p.same_content_align:
            return False
        # the same place after one camera motion: the colours must be explained too (same hues, or a gain/offset)
        return (
            self.difference(a, b)[1] <= self.p.clean_blend_hue
            or lighting_residual(a.mix, b.mix) <= self.p.jump_residual
        )

    def _other_view(self, a: Sample, b: Sample, residual: float) -> bool:
        """Are the ends of a blend two views? Two close-ups can look alike overall.

        The looser test needs a very clean blend (``residual``), which moving players rarely give.
        """
        if self.different_scenes(a, b):
            return True
        if a.flat or b.flat or residual >= self.p.clean_blend_residual:
            return False
        if self.difference(a, b)[1] <= self.p.clean_blend_hue or cast_residual(a.mix, b.mix) <= self.p.clean_blend_cast:
            return False
        if lighting_residual(a.mix, b.mix) <= self.p.jump_residual:
            return False
        # the measure used for cuts: no single motion of the whole picture explains the change
        return 1.0 - _correlation(a.grey, b.grey) > self.p.other_camera_raw and aligned_score(a, b)[0] < self.p.other_camera_align

    def _add_blend(self, residual: float, start: int, end: int) -> None:
        """Many windows see the same dissolve; collect their estimates, refine them once later."""
        for blend in self.blends[-3:]:
            s, e = blend["estimates"][0]
            if min(e, end) - max(s, start) > 0.5 * min(e - s, end - start):
                if blend["result"] is None:
                    blend["estimates"].append((start, end))
                    blend["residual"] = min(blend["residual"], residual)
                return
        self.blends.append({"estimates": [(start, end)], "residual": residual, "result": None})

    def _refine_due(self, *, everything: bool = False) -> None:
        """Refine dissolves whose frames have all arrived and are still in the ring."""
        for blend in self.blends:
            if blend["result"] is not None:
                continue
            estimates = blend["estimates"]
            last = max(e for _, e in estimates) // self.stride
            first = min(s for s, _ in estimates) // self.stride
            if everything or self.count - 1 >= last + 16 or self.count - first >= self.capacity - 8:
                blend["result"] = self._refine(estimates)
                start, end, _ = blend["result"]
                # seen again from further out: a cast or brightness change on a moving picture is not a dissolve
                a = self.get(max(start // self.stride - 6, self.count - len(self.ring)))
                b = self.get(min(end // self.stride + 6, self.count - 1))
                blend["dropped"] = is_colour_cast(a.mix, b.mix) or self._relit_moving(a, b, blend["residual"])

    def _refine(self, estimates: list[tuple[int, int]]) -> tuple[int, int, bool]:
        """(start, end, approximate): start and end are fitted independently on wider anchors."""
        found = np.array(estimates)
        # windows cut a fade short far more often than they stretch it: lean outwards
        start, end = int(np.percentile(found[:, 0], 25)), int(np.percentile(found[:, 1], 75))
        stride = self.stride
        length = end - start + 1
        approximate = bool(np.ptp(found, axis=0).max() > max(3 * stride, 0.2 * length))
        approximate |= length > 0.6 * self.max_fade_frames
        first, last = start // stride, -(-end // stride)
        margin = max(6, (last - first) // 2 + 2)
        lo = max(first - margin, self.count - len(self.ring), max([c for c in self.cuts if c <= first], default=0))
        hi = min(last + margin, self.count - 1, min([c - 1 for c in self.cuts if c > last], default=self.count))
        if hi - lo < 6:
            return start, end, True
        frames = np.stack([self.get(n).mix for n in range(lo, hi + 1)]).reshape(hi - lo + 1, -1)
        a, b = frames[:2].mean(axis=0), frames[-2:].mean(axis=0)
        direction = b - a
        size = float(np.abs(direction).mean())
        if size < self.p.fade_min_diff:
            return start, end, True
        strong = np.abs(direction) > max(8.0, 0.5 * size)
        alpha = np.median((frames[:, strong] - a[strong]) / direction[strong], axis=1)
        x = np.arange(lo, hi + 1, dtype=np.float32) * stride
        # ramp from 0 at t0 to 1 at t1: every pair of positions, half a sample apart
        grid = np.arange(lo * stride, hi * stride + 1, max(1, stride // 2), dtype=np.float32)
        t0, t1 = (grid[i] for i in np.triu_indices(len(grid), k=4))
        if t0.size == 0:
            return start, end, True
        model = np.clip((x[None, :] - t0[:, None]) / (t1 - t0)[:, None], 0.0, 1.0)
        error = np.sqrt(np.mean((model - alpha[None, :].astype(np.float32)) ** 2, axis=1))
        best = int(np.argmin(error))
        fitted = (int(round(float(t0[best]))) + 1, int(round(float(t1[best]))) - 1)
        # moving pictures at the anchors, or a ramp that runs into them, leave the ends unsure
        for anchor, step in ((lo, -4), (hi, 4)):
            beyond = self.get(anchor + step)
            if beyond is not None:
                moved = np.abs(beyond.mix.ravel() - frames[anchor - lo]).mean()
                approximate |= bool(moved > 0.25 * size)
        approximate |= fitted[0] <= lo * stride + 2 * stride or fitted[1] >= hi * stride - 2 * stride
        if error[best] > self.p.approximate_rms or not self.p.fade_min_frames <= fitted[1] - fitted[0] + 1:
            return start, end, True
        approximate |= max(abs(fitted[0] - start), abs(fitted[1] - end)) > max(3 * stride, 0.2 * length)
        # each end on its own: take the fit only where the windows are clearly off
        if abs(fitted[0] - start) > 6:
            start = min(start, fitted[0])
        if abs(fitted[1] - end) > 6:
            end = max(end, fitted[1])
        return start, end, bool(approximate)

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
        if reference < 1e-6:
            return None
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
        # a fade starts near zero contrast beside the flat run; a flash in a moving picture does not
        per_sample = abs(float(slope)) * self.stride
        unseen = self.p.flat_std / reference  # contrast this low already counts as flat
        if level[0] > unseen + per_sample + 0.15:
            return None
        if abs(float(-offset / slope) - edge * self.stride) > unseen / abs(float(slope)) + 2 * self.stride + 2:
            return None
        return float((1.0 - offset) / slope)
