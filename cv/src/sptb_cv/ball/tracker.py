"""2D constant-velocity Kalman ball tracker with velocity gating, static-FP suppression, and short-gap interpolation (T17b)."""

from __future__ import annotations

import math
from dataclasses import dataclass

import numpy as np


@dataclass(frozen=True)
class BallTrackerParams:
    fps: float = 25.0
    op_threshold: float = 0.55
    low_conf_threshold: float = 0.25
    max_speed_px_s: float = 2500.0
    gate_base_px: float = 35.0
    max_interp_gap: int = 6
    min_consec: int = 2
    static_radius_px: float = 12.0
    static_min_hits: int = 8
    static_max_disp_px: float = 4.0
    process_noise: float = 400.0
    meas_noise: float = 16.0
    static_competitor_frames: int = 5  # consecutive frames a non-static candidate >= op_threshold must co-exist to suppress a spot
    static_expire_frames: int = 120  # a static spot unseen for this many FRAMES is forgotten (even if suppressed)
    detect_stride: int = 1  # detector runs every Nth frame; every skipped frame still gets exactly one output row


@dataclass(frozen=True)
class BallFrame:
    frame: int
    state: str  # "visible" | "not_visible" | "unknown"
    x: float | None
    y: float | None
    confidence: float
    source: str  # "cv" | "interpolated"


@dataclass
class _StaticSpot:
    x: float
    y: float
    hits: int
    last_frame: int
    suppressed: bool = False
    comp_run: int = 0  # consecutive frames a non-static competitor (>= op_threshold, other spot) was present


class BallTracker:
    """Online, picklable 2D constant-velocity Kalman ball tracker.

    Emits closed ``BallFrame`` rows once future frames can no longer retroactively
    confirm a blip or interpolate across a short gap. Call ``flush()`` at EOF.
    """

    def __init__(self, params: BallTrackerParams | None = None) -> None:
        self.params = params or BallTrackerParams()
        self._state: np.ndarray | None = None  # [x, y, vx, vy]
        self._cov: np.ndarray | None = None  # (4, 4)
        self._last_kf_frame: int | None = None
        self._last_confirmed: BallFrame | None = None
        self._confirmed_count: int = 0
        self._lost_frames: int = 0

        self._last_step_frame: int | None = None
        self._emitted_upto: int | None = None  # highest frame already returned to the caller (never re-emitted)

        self._tentative: list[tuple[int, float, float, float]] = []
        self._pending: dict[int, BallFrame] = {}
        self._static_spots: list[_StaticSpot] = []
        self.static_spots_suppressed: int = 0

    @property
    def lost_frames(self) -> int:
        """FRAMES (not detector steps) between the last confirmed detection and the last processed step."""
        return self._lost_frames

    def lost_frames_at(self, frame: int) -> int:
        """Frames since the last confirmed detection, as seen just before processing ``frame`` (0 if it was last frame)."""
        if self._state is not None and self._last_confirmed is not None:
            return max(0, frame - self._last_confirmed.frame - 1)
        return self._lost_frames

    def predicted_position(self, frame: int) -> tuple[float, float] | None:
        """Predict ball (x, y) at ``frame`` when locked (or within short lost window)."""
        if self._state is None or self._last_kf_frame is None:
            return None
        dt = max(0.0, float(frame - self._last_kf_frame) / max(1.0, self.params.fps))
        return (
            float(self._state[0] + self._state[2] * dt),
            float(self._state[1] + self._state[3] * dt),
        )

    def _kf_predict(self, frame: int) -> tuple[np.ndarray, np.ndarray]:
        assert self._state is not None and self._cov is not None and self._last_kf_frame is not None
        dt = max(1.0 / max(1.0, self.params.fps), float(frame - self._last_kf_frame) / max(1.0, self.params.fps))
        F = np.array(
            [
                [1.0, 0.0, dt, 0.0],
                [0.0, 1.0, 0.0, dt],
                [0.0, 0.0, 1.0, 0.0],
                [0.0, 0.0, 0.0, 1.0],
            ],
            dtype=np.float64,
        )
        q = self.params.process_noise
        dt2 = dt * dt
        dt3 = dt2 * dt * 0.5
        dt4 = dt2 * dt2 * 0.25
        Q = q * np.array(
            [
                [dt4, 0.0, dt3, 0.0],
                [0.0, dt4, 0.0, dt3],
                [dt3, 0.0, dt2, 0.0],
                [0.0, dt3, 0.0, dt2],
            ],
            dtype=np.float64,
        )
        x_pred = F @ self._state
        P_pred = F @ self._cov @ F.T + Q
        return x_pred, P_pred

    def _kf_init(self, frame: int, x: float, y: float, vx: float = 0.0, vy: float = 0.0) -> None:
        self._state = np.array([x, y, vx, vy], dtype=np.float64)
        self._cov = np.diag([self.params.meas_noise, self.params.meas_noise, 400.0, 400.0])
        self._last_kf_frame = frame

    def _kf_update(self, frame: int, x: float, y: float) -> tuple[float, float]:
        x_pred, P_pred = self._kf_predict(frame)
        H = np.array([[1.0, 0.0, 0.0, 0.0], [0.0, 1.0, 0.0, 0.0]], dtype=np.float64)
        R = np.eye(2, dtype=np.float64) * self.params.meas_noise
        z = np.array([x, y], dtype=np.float64)
        S = H @ P_pred @ H.T + R
        K = P_pred @ H.T @ np.linalg.inv(S)
        self._state = x_pred + K @ (z - H @ x_pred)
        self._cov = (np.eye(4, dtype=np.float64) - K @ H) @ P_pred
        self._last_kf_frame = frame
        return float(self._state[0]), float(self._state[1])

    def _spot_at(self, x: float, y: float) -> _StaticSpot | None:
        r = self.params.static_radius_px
        for sp in self._static_spots:
            if math.hypot(x - sp.x, y - sp.y) <= r:
                return sp
        return None

    def _expire_static_spots(self, frame: int) -> None:
        """Forget spots not seen for ``static_expire_frames`` frames (suppressed or not) so state stays bounded."""
        lim = self.params.static_expire_frames
        self._static_spots = [sp for sp in self._static_spots if (frame - sp.last_frame) <= lim]

    def _track_is_crossing(self, frame: int, sp: _StaticSpot) -> bool:
        """True when the locked track was last confirmed close to ``sp`` and is predicted onto it (ball rolling over the spot)."""
        lc = self._last_confirmed
        if self._state is None or lc is None or lc.x is None or lc.y is None:
            return False
        pred = self.predicted_position(frame)
        r = self.params.static_radius_px
        return pred is not None and math.hypot(pred[0] - sp.x, pred[1] - sp.y) <= r and math.hypot(lc.x - sp.x, lc.y - sp.y) <= 3.0 * r

    def _drop_suppressed(self, frame: int, dets: np.ndarray) -> np.ndarray:
        """Remove detections on an already-suppressed static spot (keeps that spot alive while seen)."""
        if len(dets) == 0 or not any(sp.suppressed for sp in self._static_spots):
            return dets
        keep = np.ones(len(dets), dtype=bool)
        for i, (dx, dy, _) in enumerate(dets):
            sp = self._spot_at(float(dx), float(dy))
            if sp is not None and sp.suppressed:
                sp.last_frame = frame
                # A detection sitting ON the false positive (within static_max_disp_px of its centre) is always dropped:
                # during an occlusion it is the only candidate and must not take the lock. Only a detection clearly
                # off-centre, while the confirmed ball is predicted onto the spot, is the real ball rolling over it.
                off_centre = math.hypot(float(dx) - sp.x, float(dy) - sp.y) > self.params.static_max_disp_px
                if not (off_centre and self._track_is_crossing(frame, sp)):
                    keep[i] = False
        return dets[keep]

    def _count_static(self, frame: int, dets: np.ndarray) -> list[_StaticSpot]:
        """Accumulate stationary-cluster hits from ALL detections (the tracked one included) and suppress spots.

        A spot is suppressed only when it is stationary (``static_min_hits``) AND a competing NON-static candidate
        (score >= op_threshold, on a different spot whose own hits are below ``static_min_hits``) co-existed for
        ``static_competitor_frames`` consecutive frames. A still real ball with no such competitor (kick-off, free
        kick, corner, penalty) is therefore never suppressed, while a static false positive that wins the lock over a
        moving ball is. Returns the spots suppressed on this frame.
        """
        p = self.params
        touched: list[tuple[_StaticSpot, float]] = []
        for dx, dy, sc in dets:
            matched = self._spot_at(float(dx), float(dy))
            if matched is None:
                matched = _StaticSpot(float(dx), float(dy), 1, frame, False)
                self._static_spots.append(matched)
            elif matched.suppressed:
                matched.last_frame = frame
                continue
            elif math.hypot(dx - matched.x, dy - matched.y) <= p.static_max_disp_px:
                matched.hits += 1
                matched.x = 0.8 * matched.x + 0.2 * float(dx)
                matched.y = 0.8 * matched.y + 0.2 * float(dy)
                matched.last_frame = frame
            else:
                matched.hits = max(1, matched.hits - 1)
                matched.comp_run = 0
                matched.x = float(dx)
                matched.y = float(dy)
                matched.last_frame = frame
            touched.append((matched, float(sc)))
        movers = [sp for sp, sc in touched if sc >= p.op_threshold and sp.hits < p.static_min_hits]
        newly: list[_StaticSpot] = []
        seen: set[int] = set()
        for sp, _ in touched:
            if id(sp) in seen:
                continue
            seen.add(id(sp))
            if any(m is not sp for m in movers):
                sp.comp_run += 1
            else:
                sp.comp_run = 0
            if sp.hits >= p.static_min_hits and sp.comp_run >= p.static_competitor_frames and not sp.suppressed:
                sp.suppressed = True
                self.static_spots_suppressed += 1
                newly.append(sp)
        return newly

    def _drop_lock(self) -> None:
        self._state = None
        self._cov = None
        self._last_kf_frame = None
        self._last_confirmed = None

    def _within_velocity_gate(self, f0: int, x0: float, y0: float, f1: int, x1: float, y1: float) -> bool:
        dt = max(1.0 / max(1.0, self.params.fps), float(abs(f1 - f0)) / max(1.0, self.params.fps))
        max_dist = self.params.max_speed_px_s * dt + self.params.gate_base_px
        return math.hypot(x1 - x0, y1 - y0) <= max_dist

    def _pick_detection(self, frame: int, dets: np.ndarray) -> int | None:
        """Index into ``dets`` of the detection taken as the ball for ``frame`` (or None)."""
        if len(dets) == 0:
            return None
        p = self.params
        idxs = np.nonzero(dets[:, 2] >= p.low_conf_threshold)[0]
        if len(idxs) == 0:
            return None

        if self._state is not None and self._last_confirmed is not None:
            pred = self.predicted_position(frame)
            assert pred is not None
            px, py = pred
            best: int | None = None
            best_dist = float("inf")
            for i in idxs:
                dx, dy = float(dets[i, 0]), float(dets[i, 1])
                if not self._within_velocity_gate(
                    self._last_confirmed.frame, float(self._last_confirmed.x), float(self._last_confirmed.y), frame, dx, dy
                ):
                    continue
                d = math.hypot(dx - px, dy - py)
                if d < best_dist:
                    best_dist = d
                    best = int(i)
            return best

        # Not locked: prefer >= op_threshold, else strongest >= low_conf_threshold
        high = idxs[dets[idxs, 2] >= p.op_threshold]
        pool = high if len(high) > 0 else idxs
        return int(pool[int(np.argmax(dets[pool, 2]))])

    def _interpolate_gap(self, a: BallFrame, b: BallFrame) -> None:
        gap = b.frame - a.frame - 1
        if gap <= 0 or gap > self.params.max_interp_gap:
            return
        if a.x is None or a.y is None or b.x is None or b.y is None:
            return
        if not self._within_velocity_gate(a.frame, a.x, a.y, b.frame, b.x, b.y):
            return
        base_conf = min(a.confidence, b.confidence)
        span = float(b.frame - a.frame)
        for f in range(a.frame + 1, b.frame):
            if self._emitted_upto is not None and f <= self._emitted_upto:
                continue
            t = float(f - a.frame) / span
            ix = a.x + t * (b.x - a.x)
            iy = a.y + t * (b.y - a.y)
            dist = min(f - a.frame, b.frame - f)
            conf = float(min(1.0, max(0.0, base_conf * (0.9 ** dist))))
            self._pending[f] = BallFrame(
                frame=f,
                state="visible",
                x=ix,
                y=iy,
                confidence=conf,
                source="interpolated",
            )

    def _closed_boundary(self, frame: int) -> int:
        """Frames strictly below the returned value can no longer change (see module notes in step())."""
        b = frame + 1
        if self._state is not None and self._last_confirmed is not None:
            # a later detection can only interpolate frames AFTER the last confirmed one
            b = min(b, self._last_confirmed.frame + 1)
        if self._tentative:
            # a later detection can confirm the open acquisition chain, rewriting every frame from its first point
            b = min(b, self._tentative[0][0])
        return b

    def _emit_closed(self, boundary: int) -> list[BallFrame]:
        closed_keys = sorted(f for f in self._pending if f < boundary)
        out = [self._pending.pop(f) for f in closed_keys]
        if out:
            self._emitted_upto = out[-1].frame if self._emitted_upto is None else max(self._emitted_upto, out[-1].frame)
        return out

    def _link_gap(self) -> int:
        """Largest frame gap (frames strictly between two detections) that still links an acquisition chain."""
        return max(self.params.max_interp_gap, self.params.detect_stride - 1)

    def step(self, frame: int, dets: np.ndarray) -> list[BallFrame]:
        """Process detections ``(N, 3)`` ``(cx, cy, score)`` for ``frame``, returning closed ``BallFrame`` rows.

        ``frame`` must increase between calls but need not be contiguous (``detect_stride > 1``): every skipped
        frame still receives exactly one row (``unknown`` unless a short gap is bridged between two confirmed
        detections, in which case it is ``interpolated``). Each frame is returned exactly once.
        """
        p = self.params
        if self._last_step_frame is not None and frame <= self._last_step_frame:
            raise ValueError(f"BallTracker.step frames must increase: got {frame} after {self._last_step_frame}")
        arr = np.asarray(dets, dtype=np.float64).reshape(-1, 3) if len(dets) else np.empty((0, 3), dtype=np.float64)
        if len(arr):
            arr = arr[np.isfinite(arr).all(axis=1)]

        if self._last_step_frame is not None:
            for f in range(self._last_step_frame + 1, frame):  # frames the detector skipped
                self._pending.setdefault(f, BallFrame(frame=f, state="unknown", x=None, y=None, confidence=0.0, source="cv"))
        self._pending[frame] = BallFrame(frame=frame, state="unknown", x=None, y=None, confidence=0.0, source="cv")
        self._last_step_frame = frame

        if self._tentative and frame - self._tentative[-1][0] - 1 > self._link_gap():
            self._tentative.clear()  # chain can no longer be continued: its frames are final

        self._expire_static_spots(frame)
        arr = self._drop_suppressed(frame, arr)

        chosen_idx = self._pick_detection(frame, arr)
        for sp in self._count_static(frame, arr):
            lc = self._last_confirmed
            if self._state is not None and lc is not None and lc.x is not None and lc.y is not None \
                    and math.hypot(lc.x - sp.x, lc.y - sp.y) <= p.static_radius_px:
                self._drop_lock()  # the lock sat on the spot that was just proven static: let the competitor acquire
            if chosen_idx is not None and math.hypot(arr[chosen_idx, 0] - sp.x, arr[chosen_idx, 1] - sp.y) <= p.static_radius_px:
                chosen_idx = None

        if chosen_idx is not None:
            dx, dy, sc = (float(v) for v in arr[chosen_idx])
            if self._state is not None and self._last_confirmed is not None:
                # Locked: update Kalman and emit confirmed
                self._kf_update(frame, dx, dy)
                cur = BallFrame(frame=frame, state="visible", x=dx, y=dy, confidence=sc, source="cv")
                # Check if we just bridged a short gap from _last_confirmed
                if frame - self._last_confirmed.frame > 1:
                    self._interpolate_gap(self._last_confirmed, cur)
                self._pending[frame] = cur
                self._last_confirmed = cur
                self._lost_frames = 0
                self._confirmed_count += 1
            else:
                # Tentative acquisition buffer
                if self._tentative:
                    pf, px, py, _ = self._tentative[-1]
                    if not self._within_velocity_gate(pf, px, py, frame, dx, dy):
                        self._tentative.clear()
                self._tentative.append((frame, dx, dy, sc))
                if len(self._tentative) >= p.min_consec:
                    # Confirm all tentative frames and initialize Kalman
                    f0, x0, y0, _ = self._tentative[0]
                    f1, x1, y1, _ = self._tentative[-1]
                    dt = max(1.0 / max(1.0, p.fps), float(f1 - f0) / max(1.0, p.fps))
                    vx = (x1 - x0) / dt if f1 > f0 else 0.0
                    vy = (y1 - y0) / dt if f1 > f0 else 0.0
                    self._kf_init(f1, x1, y1, vx, vy)
                    prev_bf: BallFrame | None = None
                    for tf, tx, ty, tsc in self._tentative:
                        bf = BallFrame(frame=tf, state="visible", x=tx, y=ty, confidence=tsc, source="cv")
                        self._pending[tf] = bf
                        if prev_bf is not None and tf - prev_bf.frame > 1:
                            self._interpolate_gap(prev_bf, bf)
                        prev_bf = bf
                    self._last_confirmed = prev_bf
                    self._lost_frames = 0
                    self._confirmed_count += len(self._tentative)
                    self._tentative.clear()
        elif self._state is not None and self._last_confirmed is not None:
            self._lost_frames = frame - self._last_confirmed.frame
            if self._lost_frames > p.max_interp_gap:
                # Lost for more than max_interp_gap FRAMES -> drop lock so the next acquisition starts fresh
                self._drop_lock()

        return self._emit_closed(self._closed_boundary(frame))

    def flush(self) -> list[BallFrame]:
        """Finalize and return all remaining pending frames at EOF."""
        self._tentative.clear()
        return self._emit_closed(max(self._pending, default=-1) + 1)
