"""Grass mask, pitch polygon extraction, and wide-angle shot filter (T28 / research/06)."""

from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Sequence

import cv2
import numpy as np

# OpenCV HSV: H 0..179. Pitch green (dark and light mowing stripes) sits well inside 30..90.
GRASS_H_LO, GRASS_H_HI = 30, 90
GRASS_S_MIN = 45
GRASS_V_MIN = 35

# Broad candidate envelope used when adaptive=True (covers natural grass, artificial turf, night floodlights).
_ADAPTIVE_H_LO, _ADAPTIVE_H_HI = 24, 98
_ADAPTIVE_S_FLOOR = 25
_ADAPTIVE_V_FLOOR = 20


@dataclass(frozen=True)
class PitchPolygonProposal:
    """Result of automatic HSV pitch boundary extraction on a single frame.

    When the frame is not a clear wide-angle pitch view (low grass ratio, close-up,
    scoreboard graphic, etc.), ``polygon`` is ``None`` (UNKNOWN — never a guessed rectangle)
    and ``is_wide_shot`` is ``False``.
    """

    polygon: list[tuple[float, float]] | None
    grass_ratio: float
    coverage_ratio: float
    is_wide_shot: bool
    reason: str


@dataclass(frozen=True)
class ShotDecision:
    """Per-frame wide-angle shot classification decision."""

    is_wide_shot: bool
    grass_ratio: float
    coverage_ratio: float
    reason: str


def grass_mask(
    img_bgr: np.ndarray,
    *,
    h_lo: int = GRASS_H_LO,
    h_hi: int = GRASS_H_HI,
    s_min: int = GRASS_S_MIN,
    v_min: int = GRASS_V_MIN,
    v_max: int = 255,
    adaptive: bool = False,
) -> np.ndarray:
    """uint8 mask (255 = grass) from an HSV threshold.

    Calling ``grass_mask(img_bgr)`` with no keyword arguments preserves the exact legacy T30 behaviour.
    Setting ``adaptive=True`` refines HSV bounds around the dominant green peak to accommodate
    natural grass, artificial turf, and dim night floodlights without admitting non-grass colours.
    """
    hsv = cv2.cvtColor(img_bgr, cv2.COLOR_BGR2HSV)
    if not adaptive:
        return cv2.inRange(hsv, (h_lo, s_min, v_min), (h_hi, 255, v_max))

    broad = cv2.inRange(hsv, (26, 30, 25), (96, 255, v_max))
    cand_count = int(np.count_nonzero(broad))
    if broad.size == 0 or (cand_count / float(broad.size)) < 0.05:
        return cv2.inRange(hsv, (h_lo, s_min, v_min), (h_hi, 255, v_max))

    sel = broad > 0
    h_vals = hsv[:, :, 0][sel]
    s_vals = hsv[:, :, 1][sel]
    v_vals = hsv[:, :, 2][sel]

    med_h = float(np.median(h_vals))
    p10_s = float(np.percentile(s_vals, 10))
    p10_v = float(np.percentile(v_vals, 10))

    ah_lo = max(_ADAPTIVE_H_LO, int(round(med_h - 22.0)))
    ah_hi = min(_ADAPTIVE_H_HI, int(round(med_h + 22.0)))
    as_min = max(_ADAPTIVE_S_FLOOR, min(s_min, int(round(p10_s - 8.0))))
    av_min = max(_ADAPTIVE_V_FLOOR, min(v_min, int(round(p10_v - 8.0))))
    return cv2.inRange(hsv, (ah_lo, as_min, av_min), (ah_hi, 255, v_max))


def grass_ratio(img_bgr: np.ndarray, mask: np.ndarray | None = None) -> float:
    m = grass_mask(img_bgr) if mask is None else mask
    if m.size == 0:
        return 0.0
    return float(np.count_nonzero(m)) / float(m.size)


def _odd(n: int) -> int:
    return n if n % 2 == 1 else n + 1


def _largest_filled_pitch_component(
    mask: np.ndarray,
) -> tuple[np.ndarray | None, np.ndarray | None, float, tuple[int, int, int, int]]:
    """Apply morphology (close lines/players, open banners/crowd), keep largest component, fill holes."""
    h, w = mask.shape[:2]
    close_k = _odd(max(7, int(round(w * 0.025))))
    open_k = _odd(max(5, int(round(w * 0.015))))

    close_kernel = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (close_k, close_k))
    open_kernel = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (open_k, open_k))

    cleaned = cv2.morphologyEx(mask, cv2.MORPH_CLOSE, close_kernel)
    cleaned = cv2.morphologyEx(cleaned, cv2.MORPH_OPEN, open_kernel)

    num_labels, labels, stats, _ = cv2.connectedComponentsWithStats(cleaned, connectivity=8)
    if num_labels <= 1:
        return None, None, 0.0, (0, 0, 0, 0)

    areas = stats[1:, cv2.CC_STAT_AREA]
    best_idx = int(np.argmax(areas)) + 1
    if int(stats[best_idx, cv2.CC_STAT_AREA]) <= 0:
        return None, None, 0.0, (0, 0, 0, 0)

    comp = np.zeros_like(cleaned)
    comp[labels == best_idx] = 255

    contours, _ = cv2.findContours(comp, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return None, None, 0.0, (0, 0, 0, 0)

    main_contour = max(contours, key=cv2.contourArea)
    filled = np.zeros_like(cleaned)
    cv2.drawContours(filled, [main_contour], -1, 255, thickness=cv2.FILLED)

    coverage = float(np.count_nonzero(filled)) / float(filled.size) if filled.size > 0 else 0.0
    bbox = (
        int(stats[best_idx, cv2.CC_STAT_LEFT]),
        int(stats[best_idx, cv2.CC_STAT_TOP]),
        int(stats[best_idx, cv2.CC_STAT_WIDTH]),
        int(stats[best_idx, cv2.CC_STAT_HEIGHT]),
    )
    return filled, main_contour, coverage, bbox


def extract_pitch_polygon(
    img_bgr: np.ndarray,
    *,
    min_grass_ratio: float = 0.25,
    min_coverage_ratio: float = 0.20,
    min_width_span: float = 0.35,
    min_height_span: float = 0.20,
    min_solidity: float = 0.50,
    min_vertices: int = 4,
    max_vertices: int = 16,
    adaptive: bool = True,
    work_width: int = 640,
) -> PitchPolygonProposal:
    """Extract a pitch polygon from grass colour (HSV + morphology + largest component + hull/approxPolyDP).

    Returns ``polygon=None`` (UNKNOWN) and ``is_wide_shot=False`` whenever the frame does not
    show a clear wide-angle grass pitch; never invents a fake rectangle.
    """
    if img_bgr is None or img_bgr.ndim != 3 or img_bgr.shape[2] < 3:
        return PitchPolygonProposal(None, 0.0, 0.0, False, "invalid_frame")
    orig_h, orig_w = img_bgr.shape[:2]
    if orig_w < 16 or orig_h < 16:
        return PitchPolygonProposal(None, 0.0, 0.0, False, "invalid_frame")

    if orig_w > work_width:
        scale = work_width / float(orig_w)
        work_h = max(16, int(round(orig_h * scale)))
        work = cv2.resize(img_bgr, (work_width, work_h), interpolation=cv2.INTER_AREA)
    else:
        work = img_bgr
        work_h = orig_h
    actual_w = work.shape[1]
    actual_h = work.shape[0]
    scale_x = orig_w / float(actual_w)
    scale_y = orig_h / float(actual_h)

    mask = grass_mask(work, adaptive=adaptive)
    raw_ratio = grass_ratio(work, mask)
    if raw_ratio < min_grass_ratio:
        return PitchPolygonProposal(None, raw_ratio, 0.0, False, "low_grass_ratio")

    filled, main_contour, coverage, (_, _, bw, bh) = _largest_filled_pitch_component(mask)
    if filled is None or main_contour is None:
        return PitchPolygonProposal(None, raw_ratio, 0.0, False, "no_pitch_component")

    if coverage < min_coverage_ratio:
        return PitchPolygonProposal(None, raw_ratio, coverage, False, "low_coverage")

    if (bw / float(actual_w)) < min_width_span or (bh / float(actual_h)) < min_height_span:
        return PitchPolygonProposal(None, raw_ratio, coverage, False, "narrow_pitch_region")

    hull = cv2.convexHull(main_contour)
    hull_area = float(cv2.contourArea(hull))
    filled_area = float(cv2.contourArea(main_contour))
    if hull_area <= 0.0 or (filled_area / hull_area) < min_solidity:
        return PitchPolygonProposal(None, raw_ratio, coverage, False, "fragmented_grass")

    peri = float(cv2.arcLength(hull, closed=True))
    if peri <= 0.0:
        return PitchPolygonProposal(None, raw_ratio, coverage, False, "degenerate_polygon")

    eps = 0.008 * peri
    approx = cv2.approxPolyDP(hull, eps, closed=True)
    while len(approx) > max_vertices and eps < 0.25 * peri:
        eps *= 1.25
        approx = cv2.approxPolyDP(hull, eps, closed=True)

    if len(approx) < min_vertices and len(hull) >= min_vertices:
        for factor in (0.004, 0.002, 0.001):
            candidate = cv2.approxPolyDP(hull, factor * peri, closed=True)
            if min_vertices <= len(candidate) <= max_vertices:
                approx = candidate
                break

    if len(approx) < 3:
        return PitchPolygonProposal(None, raw_ratio, coverage, False, "degenerate_polygon")

    if len(approx) > max_vertices:
        # Uniformly subsample hull vertices as a last resort while preserving cyclic order.
        idx = np.linspace(0, len(approx) - 1, max_vertices, dtype=np.int32)
        approx = approx[idx]

    polygon: list[tuple[float, float]] = []
    for pt in approx.reshape(-1, 2):
        x = float(np.clip(pt[0] * scale_x, 0.0, float(orig_w)))
        y = float(np.clip(pt[1] * scale_y, 0.0, float(orig_h)))
        polygon.append((round(x, 2), round(y, 2)))

    return PitchPolygonProposal(
        polygon=polygon,
        grass_ratio=raw_ratio,
        coverage_ratio=coverage,
        is_wide_shot=True,
        reason="ok",
    )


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


class WideAngleShotClassifier:
    """Hysteresis + largest grass region + optional player-height + debounce classifier for wide pitch views.

    Rejects close-ups, broadcast graphics, and 1-frame flashes without dropping true wide-angle shots.
    """

    def __init__(
        self,
        *,
        enter_below: float = 0.35,
        resume_above: float = 0.45,
        min_coverage_ratio: float = 0.25,
        resume_coverage_ratio: float = 0.32,
        max_player_height_ratio: float = 0.22,
        min_confirm_frames: int = 2,
        adaptive: bool = True,
        work_width: int = 320,
    ) -> None:
        if not enter_below <= resume_above:
            raise ValueError("enter_below must not exceed resume_above")
        if not min_coverage_ratio <= resume_coverage_ratio:
            raise ValueError("min_coverage_ratio must not exceed resume_coverage_ratio")
        if min_confirm_frames < 1:
            raise ValueError("min_confirm_frames must be >= 1")
        self.enter_below = enter_below
        self.resume_above = resume_above
        self.min_coverage_ratio = min_coverage_ratio
        self.resume_coverage_ratio = resume_coverage_ratio
        self.max_player_height_ratio = max_player_height_ratio
        self.min_confirm_frames = min_confirm_frames
        self.adaptive = adaptive
        self.work_width = work_width

        self._state: bool | None = None
        self._pending_count: int = 0

    @property
    def is_wide_shot(self) -> bool:
        return bool(self._state)

    def reset(self) -> None:
        self._state = None
        self._pending_count = 0

    def update_metrics(
        self,
        ratio: float,
        coverage: float,
        *,
        max_player_height_ratio: float | None = None,
    ) -> ShotDecision:
        """Advance classifier state from pre-computed grass ratio, largest-region coverage, and optional player height."""
        closeup_by_player = (
            max_player_height_ratio is not None
            and np.isfinite(max_player_height_ratio)
            and max_player_height_ratio > self.max_player_height_ratio
        )

        if self._state is None:
            if closeup_by_player:
                raw_wide = False
                reason = "closeup_player_size"
            elif ratio >= self.resume_above and coverage >= self.resume_coverage_ratio:
                raw_wide = True
                reason = "ok"
            elif ratio >= self.enter_below and coverage >= self.min_coverage_ratio:
                raw_wide = True
                reason = "ok"
            else:
                raw_wide = False
                reason = "low_grass_ratio" if ratio < self.enter_below else "low_coverage"
            self._state = raw_wide
            self._pending_count = 0
            return ShotDecision(self._state, ratio, coverage, reason)

        if self._state:
            # Currently wide: leave if player is huge or grass/coverage drops below enter thresholds.
            if closeup_by_player:
                raw_wide = False
                reason = "closeup_player_size"
            elif ratio < self.enter_below or coverage < self.min_coverage_ratio:
                raw_wide = False
                reason = "low_grass_ratio" if ratio < self.enter_below else "low_coverage"
            else:
                raw_wide = True
                reason = "ok"
        else:
            # Currently non-wide: resume only above resume thresholds and not close-up.
            if closeup_by_player:
                raw_wide = False
                reason = "closeup_player_size"
            elif ratio >= self.resume_above and coverage >= self.resume_coverage_ratio:
                raw_wide = True
                reason = "ok"
            else:
                raw_wide = False
                reason = "low_grass_ratio" if ratio < self.resume_above else "low_coverage"

        if raw_wide == self._state:
            self._pending_count = 0
            return ShotDecision(self._state, ratio, coverage, reason)

        self._pending_count += 1
        if self._pending_count >= self.min_confirm_frames:
            self._state = raw_wide
            self._pending_count = 0
            return ShotDecision(self._state, ratio, coverage, reason)

        # Debounced transient flash: hold previous state.
        return ShotDecision(self._state, ratio, coverage, "flash_ignored")

    def update(
        self,
        img_bgr: np.ndarray,
        *,
        player_bboxes: Sequence[Sequence[float]] | None = None,
        player_heights_ratio: Iterable[float] | None = None,
    ) -> ShotDecision:
        """Classify a BGR frame, optionally considering detected player bboxes ``(x1, y1, x2, y2)``."""
        if img_bgr is None or img_bgr.ndim != 3 or img_bgr.shape[0] < 16 or img_bgr.shape[1] < 16:
            return self.update_metrics(0.0, 0.0)

        orig_h, orig_w = img_bgr.shape[:2]
        if orig_w > self.work_width:
            scale = self.work_width / float(orig_w)
            work_h = max(16, int(round(orig_h * scale)))
            work = cv2.resize(img_bgr, (self.work_width, work_h), interpolation=cv2.INTER_AREA)
        else:
            work = img_bgr

        mask = grass_mask(work, adaptive=self.adaptive)
        ratio = grass_ratio(work, mask)
        if ratio < 0.05:
            coverage = 0.0
        else:
            _, _, coverage, _ = _largest_filled_pitch_component(mask)

        max_h_ratio: float | None = None
        ratios: list[float] = []
        if player_heights_ratio is not None:
            ratios.extend(float(r) for r in player_heights_ratio if np.isfinite(r) and r >= 0.0)
        if player_bboxes is not None and orig_h > 0:
            for box in player_bboxes:
                if len(box) >= 4:
                    bh = abs(float(box[3]) - float(box[1]))
                    if np.isfinite(bh):
                        ratios.append(bh / float(orig_h))
        if ratios:
            # Use 75th percentile (or single value) so one stray outlier box doesn't falsely trigger,
            # while a genuine close-up of 1-3 players triggers reliably.
            max_h_ratio = float(np.percentile(ratios, 75)) if len(ratios) >= 4 else max(ratios)

        return self.update_metrics(ratio, coverage, max_player_height_ratio=max_h_ratio)


def scan_video_shots(
    video_path: str | Path,
    *,
    sample_stride: int = 1,
    classifier: WideAngleShotClassifier | None = None,
    min_segment_frames: int = 3,
) -> dict[str, object]:
    """Scan a video and return wide-angle pitch shot segments (filtering out short spurious runs)."""
    if sample_stride < 1:
        raise ValueError("sample_stride must be >= 1")
    if min_segment_frames < 1:
        raise ValueError("min_segment_frames must be >= 1")

    path = Path(video_path)
    cap = cv2.VideoCapture(str(path))
    if hasattr(cv2, "CAP_PROP_ORIENTATION_AUTO"):
        cap.set(cv2.CAP_PROP_ORIENTATION_AUTO, 0)
    if not cap.isOpened():
        raise FileNotFoundError(f"Could not open video: {path}")

    clf = classifier if classifier is not None else WideAngleShotClassifier()
    samples: list[tuple[int, bool]] = []
    frame_idx = 0
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                break
            if frame_idx % sample_stride == 0:
                decision = clf.update(frame)
                samples.append((frame_idx, decision.is_wide_shot))
            frame_idx += 1
    finally:
        cap.release()

    # Merge contiguous wide-shot runs and drop runs shorter than min_segment_frames.
    raw_segments: list[tuple[int, int, int]] = []
    seg_start: int | None = None
    seg_end: int = -1
    seg_count = 0
    for f_idx, is_wide in samples:
        if is_wide:
            if seg_start is None:
                seg_start = f_idx
                seg_count = 1
            else:
                seg_count += 1
            seg_end = f_idx
        else:
            if seg_start is not None:
                raw_segments.append((seg_start, seg_end, seg_count))
                seg_start = None
                seg_count = 0
    if seg_start is not None:
        raw_segments.append((seg_start, seg_end, seg_count))

    segments = [
        {"start_frame": s, "end_frame": e}
        for s, e, count in raw_segments
        if count >= min_segment_frames
    ]
    wide_samples = sum(count for _, _, count in raw_segments if count >= min_segment_frames)
    total_scanned = len(samples)
    wide_ratio = (wide_samples / float(total_scanned)) if total_scanned > 0 else 0.0

    return {
        "video": str(path),
        "frames_total": frame_idx,
        "frames_scanned": total_scanned,
        "sample_stride": sample_stride,
        "wide_frames": wide_samples,
        "wide_ratio": round(wide_ratio, 6),
        "segments": segments,
    }
