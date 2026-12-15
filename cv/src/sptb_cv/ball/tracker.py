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

        self._tentative: list[tuple[int, float, float, float]] = []
        self._pending: dict[int, BallFrame] = {}
        self._static_spots: list[_StaticSpot] = []
        self.static_spots_suppressed: int = 0

    @property
    def lost_frames(self) -> int:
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

    def _update_static_spots(self, frame: int, dets: np.ndarray) -> np.ndarray:
        """Track stationary false-positive clusters and filter out detections on suppressed spots."""
        if len(dets) == 0:
            return dets
        p = self.params
        keep = np.ones(len(dets), dtype=bool)
        for i, (dx, dy, _) in enumerate(dets):
            matched: _StaticSpot | None = None
            for sp in self._static_spots:
                if math.hypot(dx - sp.x, dy - sp.y) <= p.static_radius_px:
                    matched = sp
                    break
            if matched is None:
                self._static_spots.append(_StaticSpot(float(dx), float(dy), 1, frame, False))
            else:
                disp = math.hypot(dx - matched.x, dy - matched.y)
                if disp <= p.static_max_disp_px:
                    matched.hits += 1
                    matched.x = 0.8 * matched.x + 0.2 * float(dx)
                    matched.y = 0.8 * matched.y + 0.2 * float(dy)
                else:
                    matched.hits = max(1, matched.hits - 1)
                    matched.x = float(dx)
                    matched.y = float(dy)
                matched.last_frame = frame
                if not matched.suppressed and matched.hits >= p.static_min_hits:
                    matched.suppressed = True
                    self.static_spots_suppressed += 1
                if matched.suppressed:
                    keep[i] = False
        # Prune stale non-suppressed spots to keep state bounded
        self._static_spots = [
            sp for sp in self._static_spots if sp.suppressed or (frame - sp.last_frame) <= 120
        ]
        return dets[keep]

    def _within_velocity_gate(self, f0: int, x0: float, y0: float, f1: int, x1: float, y1: float) -> bool:
        dt = max(1.0 / max(1.0, self.params.fps), float(abs(f1 - f0)) / max(1.0, self.params.fps))
        max_dist = self.params.max_speed_px_s * dt + self.params.gate_base_px
        return math.hypot(x1 - x0, y1 - y0) <= max_dist

    def _pick_detection(self, frame: int, dets: np.ndarray) -> tuple[float, float, float] | None:
        if len(dets) == 0:
            return None
        p = self.params
        # Filter by low_conf_threshold
        valid = dets[dets[:, 2] >= p.low_conf_threshold]
        if len(valid) == 0:
            return None

        if self._state is not None and self._last_confirmed is not None:
            pred = self.predicted_position(frame)
            assert pred is not None
            px, py = pred
            best: tuple[float, float, float] | None = None
            best_dist = float("inf")
            for dx, dy, sc in valid:
                # Must pass velocity gate against both prediction and last confirmed
                if not self._within_velocity_gate(
                    self._last_confirmed.frame,
                    float(self._last_confirmed.x),
                    float(self._last_confirmed.y),
                    frame,
                    float(dx),
                    float(dy),
                ):
                    continue
                d = math.hypot(float(dx) - px, float(dy) - py)
                if d < best_dist:
                    best_dist = d
                    best = (float(dx), float(dy), float(sc))
            return best

        # Not locked: prefer >= op_threshold, else strongest >= low_conf_threshold
        high = valid[valid[:, 2] >= p.op_threshold]
        pool = high if len(high) > 0 else valid
        idx = int(np.argmax(pool[:, 2]))
        return (float(pool[idx, 0]), float(pool[idx, 1]), float(pool[idx, 2]))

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

    def _emit_closed(self, up_to_frame: int) -> list[BallFrame]:
        closed_keys = sorted(f for f in self._pending if f <= up_to_frame)
        return [self._pending.pop(f) for f in closed_keys]

    def step(self, frame: int, dets: np.ndarray) -> list[BallFrame]:
        """Process detections ``(N, 3)`` ``(cx, cy, score)`` for ``frame``, returning closed ``BallFrame`` rows."""
        p = self.params
        arr = np.asarray(dets, dtype=np.float64).reshape(-1, 3) if len(dets) else np.empty((0, 3), dtype=np.float64)
        arr = self._update_static_spots(frame, arr)

        # Default pending entry for this frame is unknown
        self._pending[frame] = BallFrame(frame=frame, state="unknown", x=None, y=None, confidence=0.0, source="cv")

        chosen = self._pick_detection(frame, arr)
        if chosen is not None:
            dx, dy, sc = chosen
            if self._state is not None and self._last_confirmed is not None:
                # Locked: update Kalman and emit confirmed
                fx, fy = self._kf_update(frame, dx, dy)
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
                    if not self._within_velocity_gate(pf, px, py, frame, dx, dy) or (frame - pf - 1) > p.max_interp_gap:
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
        else:
            if self._state is not None:
                self._lost_frames += 1
                if self._lost_frames > p.max_interp_gap:
                    # Lost too long -> drop lock so next acquisition starts fresh
                    self._state = None
                    self._cov = None
                    self._last_kf_frame = None
                    self._last_confirmed = None

        horizon = max(p.max_interp_gap, p.min_consec) + 1
        return self._emit_closed(frame - horizon)

    def flush(self) -> list[BallFrame]:
        """Finalize and return all remaining pending frames at EOF."""
        self._tentative.clear()
        keys = sorted(self._pending.keys())
        return [self._pending.pop(k) for k in keys]
