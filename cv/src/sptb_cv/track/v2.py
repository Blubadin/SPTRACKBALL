"""Tracker v2 (T29): Kalman on ground coordinates + colour/size aware two-round association + offline merge.

Why (docs/plan/capsules/T29.md): the existing ByteTrack (`runners.OnlineTracker`) associates image boxes by IoU only, so
a player that is occluded, undetected for a moment or crossed by another person gets a new ID or is swapped. v2 keeps
the ByteTrack idea (high scores first, then low scores) but:

* tracks the FOOT POINT (bottom centre of the box) with a constant-velocity Kalman filter. With a homography
  (`h_img2pitch`, moving camera / calibrated clip) the filter works in metres on the pitch. Without one it works in image
  pixels and every distance is divided by `box height / person_height_m` (pixels per metre at that spot), so gates,
  noise and speeds are still in (pseudo-)metres. Nothing here needs a calibration;
* cost = Mahalanobis motion distance + box-height change + shirt-colour distance (T14 `crop_features`, called not
  edited). A colour that is far from the track's colour is a hard no (a referee never takes a player's box when the two
  colours are known); a colour that is NaN (too small / too few pixels) is neutral: unknown stays unknown;
* keeps lost tracks for `max_lost_s` seconds, with a gate that grows with the time lost (bounded by `vmax_mps`);
* after the run, `merge_tracklets` links a track that ended with a track that started later (same person that was
  lost): time gap <= `max_gap_s`, reachable at <= `vmax_mps`, colours compatible, never overlapping in time, one
  successor per predecessor (Hungarian). The gap is never filled: those frames stay without a row (UNKNOWN).

Everything is deterministic (no randomness, ordering by explicit sort keys) and picklable (checkpoints).
"""

from __future__ import annotations

import math
from dataclasses import asdict, dataclass, field
from typing import Any

import numpy as np
from scipy.optimize import linear_sum_assignment

INF = 1e9


@dataclass(frozen=True)
class V2Params:
    """Every value that changes a result; written to manifest.json by `run` (`config_effective.tracker.v2`)."""

    fps: float = 25.0
    # score thresholds: first round >= high_thr, second round [low_thr, high_thr), new tracks only from >= new_thr
    low_thr: float = 0.30
    high_thr: float = 0.75
    new_thr: float = 0.75
    min_hits: int = 3  # consecutive matched frames before a track gets an ID (like ByteTrack min_consec)
    max_lost_s: float = 1.0  # a lost track is kept this long (T03 ByteTrack: 60 frames = 2.4 s); the merge reaches further
    max_dets: int = 100
    # ground model
    person_height_m: float = 1.75
    sigma_meas_m: float = 0.12  # foot point noise (metres)
    sigma_acc: float = 8.0  # random acceleration (m/s^2); large: the filter trusts the boxes, not the extrapolation
    sigma_vel0: float = 3.0  # initial speed uncertainty (m/s)
    # gating
    gate_sigma: float = 3.5  # first round: Mahalanobis distance limit
    gate_sigma_low: float = 3.0  # second round
    vmax_mps: float = 10.0  # hard limit: distance <= gate_floor_m + vmax * seconds since the track was last seen
    gate_floor_m: float = 1.5
    low_round_max_lost: int = 2  # second round only for tracks lost at most this many frames (ByteTrack: tracked ones)
    y_stretch: float = 1.0  # image mode: vertical pixel differences count this many times more (ground is foreshortened in y)
    cascade: bool = True  # tracks seen in the previous frame take detections before tracks that have been lost longer
    dup_iou: float = 0.5  # an unmatched detection overlapping a matched detection this much starts no track (0 = off)
    vel_decay: float = 0.0  # 1/s: speed of a lost track decays by exp(-vel_decay * dt) (0 = constant velocity)
    w_iou: float = 4.0  # cost per (1 - IoU) between the predicted box and the detection box
    # cost weights
    w_height: float = 1.5  # per |ln(height ratio)|
    height_gate: float = 0.7  # |ln ratio| above this is never matched
    w_colour: float = 1.0  # per colour unit above colour_dead, divided by colour_scale
    colour_dead: float = 8.0  # colour distances below this cost nothing (same shirt under different light)
    colour_scale: float = 12.0
    colour_hard: float = 38.0  # a known colour farther than this from the track colour is never matched
    colour_alpha: float = 0.1  # running colour: EMA weight of a new sample
    colour_overlap_skip: float = 0.25  # no colour sample when other boxes cover more than this share of the box
    colour_min_samples: int = 3  # the track colour counts only after this many samples
    colour_every: int = 5  # a track whose match is not ambiguous is re-sampled every this many frames (cost: ms per box)
    # offline merge
    merge: bool = True
    max_gap_s: float = 8.0
    merge_vmax_mps: float = 8.0
    merge_floor_m: float = 2.0
    merge_v_typ: float = 2.5  # typical speed: scale of the position cost
    merge_colour_hard: float = 30.0
    merge_w_colour: float = 1.0
    merge_w_gap: float = 0.3
    merge_max_cost: float = 3.0
    merge_min_rows: int = 3  # a track shorter than this is neither a predecessor nor a successor
    merge_passes: int = 3
    merge_edge_rows: int = 8  # rows at each end used for position / velocity / colour

    def as_dict(self) -> dict[str, Any]:
        return asdict(self)


# ---------------------------------------------------------------------------------------------------------------------
# helpers


def _covered_share(boxes: np.ndarray) -> np.ndarray:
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


def hsv_feature(bgr: np.ndarray, box: np.ndarray) -> np.ndarray | None:
    """The T14 decision colour of one box (median HSV hue-circle feature of the non-grass pixels of the torso window),
    same values as `team.features.crop_features(...)[1]` but without the CIELAB part, which `run` does not need here."""
    import cv2

    from sptb_cv.team import features as tf

    hgt, wid = bgr.shape[:2]
    win = tf.torso_region(box, wid, hgt)
    if win is None:
        return None
    x0, y0, x1, y1 = win
    hsv = cv2.cvtColor(np.ascontiguousarray(bgr[y0:y1, x0:x1]), cv2.COLOR_BGR2HSV).reshape(-1, 3)
    h, sat, val = hsv[:, 0], hsv[:, 1], hsv[:, 2]
    grass = (h >= tf.GRASS_H[0]) & (h <= tf.GRASS_H[1]) & (sat >= tf.GRASS_S_MIN) & (val >= tf.GRASS_V_MIN)
    keep = ~grass
    if int(keep.sum()) < tf.MIN_PIXELS:
        return None
    k = hsv[keep].astype(np.float64)
    theta = k[:, 0] * (2.0 * np.pi / 180.0)
    sk, vk = k[:, 1] / 255.0, k[:, 2] / 255.0
    feat = np.column_stack([sk * np.cos(theta), sk * np.sin(theta), vk]) * tf.HSV_SCALE
    return np.median(feat, axis=0)


def _push(head: list, tail: list, item: tuple, n: int) -> None:
    """Keep the first `n` and the last `n` items of a stream."""
    if len(head) < n:
        head.append(item)
    tail.append(item)
    if len(tail) > n:
        del tail[0]


def _max_iou(box: np.ndarray, others: np.ndarray) -> float:
    x1 = np.maximum(box[0], others[:, 0])
    y1 = np.maximum(box[1], others[:, 1])
    x2 = np.minimum(box[2], others[:, 2])
    y2 = np.minimum(box[3], others[:, 3])
    inter = np.clip(x2 - x1, 0, None) * np.clip(y2 - y1, 0, None)
    a1 = (box[2] - box[0]) * (box[3] - box[1])
    a2 = (others[:, 2] - others[:, 0]) * (others[:, 3] - others[:, 1])
    return float(np.max(inter / np.maximum(a1 + a2 - inter, 1e-9)))


def _empty():
    return (np.empty((0,), dtype=np.int64), np.empty((0, 4), dtype=np.float64), np.empty((0,), dtype=np.float64))


def _colour_dist(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    """(T, 3) x (D, 3) -> (T, D) Euclidean distance; NaN rows give NaN (= unknown)."""
    return np.sqrt(((a[:, None, :] - b[None, :, :]) ** 2).sum(axis=2))


# ---------------------------------------------------------------------------------------------------------------------
# one track


@dataclass
class _Track:
    """Constant-velocity Kalman on one axis pair. The two axes share the same 2x2 covariance (identical noise), so the
    state is four floats and three covariance numbers."""

    uid: int  # internal id (also the order of birth)
    x: float
    y: float
    vx: float
    vy: float
    p00: float
    p01: float
    p11: float
    s: float  # pixels (or ground units) per metre at the track's position; 1.0 in pitch mode
    h: float  # box height in pixels, smoothed
    w: float = 0.0  # box width in pixels, smoothed
    hits: int = 1
    since: int = 0  # frames since the last matched update
    t_last: float = 0.0  # time of the last matched update (seconds)
    out_id: int = 0  # 0 until confirmed
    colour: np.ndarray | None = None  # running colour (HSV feature), None until the first sample
    n_col: int = 0
    # what the merge needs, kept small (a 90-minute match must not keep every row): the first and the last
    # `merge_edge_rows` emitted rows (k, t, x, y, h, s) and colour samples (k, c0, c1, c2), and the row count
    n_rows: int = 0
    head: list = field(default_factory=list)
    tail: list = field(default_factory=list)
    col_head: list = field(default_factory=list)
    col_tail: list = field(default_factory=list)


class TrackerV2:
    """Same `update` contract as `OnlineTracker`: (ids, boxes, scores) of the confirmed tracks matched in this frame.

    Extra optional inputs: `colours` ((n, 3) HSV features of the detections, NaN rows allowed; if None and `frame` is
    given they are computed with `team.features.crop_features`) and `h_img2pitch` (3x3, selects pitch mode).
    """

    def __init__(self, params: V2Params | None = None, timestamp_mode: bool = False) -> None:
        self.params = params or V2Params()
        self.timestamp_mode = timestamp_mode
        self.k = -1  # index of the current update (0-based)
        self.t = 0.0
        self._next_uid = 1
        self._next_id = 1
        self.active: list[_Track] = []
        self.finished: list[_Track] = []  # confirmed tracks that were dropped (kept for the merge)
        self._image_mode = True  # False while the current frame is in pitch metres (a homography was given)

    # -- geometry -------------------------------------------------------------------------------------------------
    def _ground(self, boxes: np.ndarray, h_img2pitch):
        p = self.params
        hgt = np.maximum(boxes[:, 3] - boxes[:, 1], 1e-6)
        if h_img2pitch is None:
            pos = np.column_stack(((boxes[:, 0] + boxes[:, 2]) * 0.5, boxes[:, 3]))
            sc = hgt / p.person_height_m
            return pos, sc, np.ones(len(boxes), dtype=bool)
        from sptb_cv.camera.homography import apply_h

        feet = np.column_stack(((boxes[:, 0] + boxes[:, 2]) * 0.5, boxes[:, 3]))
        pos = apply_h(h_img2pitch, feet, front_only=True)
        ok = np.isfinite(pos).all(axis=1)
        return pos, np.ones(len(boxes)), ok

    # -- Kalman ---------------------------------------------------------------------------------------------------
    def _predict(self, tr: _Track, dt: float) -> None:
        p = self.params
        if dt <= 0.0:
            return
        q = (p.sigma_acc * tr.s) ** 2
        if p.vel_decay > 0.0 and tr.since > 1:
            f = math.exp(-p.vel_decay * dt)
            tr.vx *= f
            tr.vy *= f
        tr.x += tr.vx * dt
        tr.y += tr.vy * dt
        p00 = tr.p00 + dt * (2.0 * tr.p01) + dt * dt * tr.p11 + q * dt ** 4 / 4.0
        p01 = tr.p01 + dt * tr.p11 + q * dt ** 3 / 2.0
        p11 = tr.p11 + q * dt * dt
        tr.p00, tr.p01, tr.p11 = p00, p01, p11

    def _update(self, tr: _Track, z: np.ndarray, s_det: float, h_det: float, w_det: float) -> None:
        p = self.params
        r = (p.sigma_meas_m * s_det) ** 2
        s_inn = tr.p00 + r
        k0 = tr.p00 / s_inn
        k1 = tr.p01 / s_inn
        yx, yy = z[0] - tr.x, z[1] - tr.y
        tr.x += k0 * yx
        tr.y += k0 * yy
        tr.vx += k1 * yx
        tr.vy += k1 * yy
        tr.p11 = tr.p11 - k1 * tr.p01
        tr.p01 = tr.p01 - k0 * tr.p01
        tr.p00 = (1.0 - k0) * tr.p00
        tr.s = 0.8 * tr.s + 0.2 * s_det
        tr.h = 0.7 * tr.h + 0.3 * h_det
        tr.w = 0.7 * tr.w + 0.3 * w_det

    # -- association ------------------------------------------------------------------------------------------------
    def _cost(self, tracks: list[_Track], pos, sc, hgt, col, gate_sigma: float, dboxes=None):
        """(T, D) cost matrix, INF where gated out."""
        p = self.params
        T, D = len(tracks), len(pos)
        tx = np.array([t.x for t in tracks])
        ty = np.array([t.y for t in tracks])
        p00 = np.array([t.p00 for t in tracks])
        ts = np.array([t.s for t in tracks])
        th = np.array([t.h for t in tracks])
        since_s = np.array([(self.t - t.t_last) for t in tracks])
        dx = pos[None, :, 0] - tx[:, None]
        dy = (pos[None, :, 1] - ty[:, None]) * (p.y_stretch if self._image_mode else 1.0)
        d2 = dx * dx + dy * dy
        r = (p.sigma_meas_m * sc) ** 2
        s_inn = p00[:, None] + r[None, :]
        maha = np.sqrt(d2 / s_inn)
        s_pair = np.sqrt(ts[:, None] * sc[None, :])
        dm = np.sqrt(d2) / np.maximum(s_pair, 1e-9)
        ok = (maha <= gate_sigma) & (dm <= p.gate_floor_m + p.vmax_mps * (since_s[:, None] + 1.0 / p.fps))
        lr = np.abs(np.log(np.maximum(hgt[None, :], 1e-6) / np.maximum(th[:, None], 1e-6)))
        ok &= lr <= p.height_gate
        cost = maha + p.w_height * lr
        if p.w_iou > 0.0 and dboxes is not None and self._image_mode:  # in pitch mode tracks are metres, boxes pixels
            tw = np.array([t.w for t in tracks])
            pb = np.column_stack((tx - tw / 2, ty - th, tx + tw / 2, ty))
            x1 = np.maximum(pb[:, None, 0], dboxes[None, :, 0])
            y1 = np.maximum(pb[:, None, 1], dboxes[None, :, 1])
            x2 = np.minimum(pb[:, None, 2], dboxes[None, :, 2])
            y2 = np.minimum(pb[:, None, 3], dboxes[None, :, 3])
            inter = np.clip(x2 - x1, 0, None) * np.clip(y2 - y1, 0, None)
            a1 = (pb[:, 2] - pb[:, 0]) * (pb[:, 3] - pb[:, 1])
            a2 = (dboxes[:, 2] - dboxes[:, 0]) * (dboxes[:, 3] - dboxes[:, 1])
            iou = inter / np.maximum(a1[:, None] + a2[None, :] - inter, 1e-9)
            cost = cost + p.w_iou * (1.0 - iou)
        # colour: only when both sides are known
        has_t = np.array([t.colour is not None and t.n_col >= p.colour_min_samples for t in tracks])
        if col is not None and has_t.any():
            tc = np.array([t.colour if (t.colour is not None) else np.full(3, np.nan) for t in tracks])
            cd = _colour_dist(tc, col)  # NaN where unknown
            known = has_t[:, None] & np.isfinite(cd)
            cd0 = np.where(known, cd, 0.0)
            cost = cost + p.w_colour * np.clip(cd0 - p.colour_dead, 0.0, None) / p.colour_scale
            ok &= ~(known & (cd0 > p.colour_hard))
        return np.where(ok, cost, INF)

    @staticmethod
    def _solve(cost: np.ndarray):
        """Optimal assignment of a gated cost matrix; returns [(row, col)] with finite cost."""
        if cost.size == 0:
            return []
        big = np.where(cost >= INF, INF, cost)
        rows, cols = linear_sum_assignment(big)
        return [(int(r), int(c)) for r, c in zip(rows, cols) if cost[r, c] < INF]

    # -- main -----------------------------------------------------------------------------------------------------
    def update(self, boxes_xyxy: np.ndarray, scores: np.ndarray, timestamp: float | None = None,
               frame: np.ndarray | None = None, colours: np.ndarray | None = None,
               h_img2pitch: np.ndarray | None = None, frame_index: int | None = None):
        p = self.params
        if self.timestamp_mode and timestamp is None:
            raise ValueError("timestamp is required in timestamp mode")
        self.k = self.k + 1 if frame_index is None else int(frame_index)
        self._image_mode = h_img2pitch is None
        t_new = float(timestamp) if self.timestamp_mode else self.k / p.fps
        dt = t_new - self.t if self.k > 0 or self.active else 0.0
        self.t = t_new

        boxes = np.asarray(boxes_xyxy, dtype=np.float64).reshape(-1, 4)
        sc_in = np.asarray(scores, dtype=np.float64).reshape(-1)
        col_in = None if colours is None else np.asarray(colours, dtype=np.float64).reshape(-1, 3)
        keep = sc_in >= p.low_thr
        idx = np.flatnonzero(keep)
        if len(idx):
            order = np.lexsort((boxes[idx, 3], boxes[idx, 2], boxes[idx, 1], boxes[idx, 0], -sc_in[idx]))
            idx = idx[order]
            if p.max_dets > 0 and len(idx) > p.max_dets:
                idx = idx[: p.max_dets]
        b = boxes[idx]
        s = sc_in[idx]
        if h_img2pitch is not None:
            pos, sc_unit, okg = self._ground(b, h_img2pitch)
            if not okg.all():
                b, s, pos, sc_unit = b[okg], s[okg], pos[okg], sc_unit[okg]
                idx = idx[okg]
        else:
            pos, sc_unit, _ = self._ground(b, None)
        hgt = np.maximum(b[:, 3] - b[:, 1], 1e-6)
        D = len(b)

        # detection colours are measured lazily: only for boxes whose association is ambiguous (several candidates),
        # for new tracks, and for the periodic re-sample of a track's own colour (a crop costs about a millisecond)
        if D:
            covered = _covered_share(b) if D > 1 else np.zeros(D)
        else:
            covered = np.zeros(0)
        col = np.full((D, 3), np.nan)
        col_known = np.zeros(D, dtype=bool)

        def ensure_colour(det_ids) -> None:
            for i in det_ids:
                i = int(i)
                if col_known[i]:
                    continue
                col_known[i] = True
                if col_in is not None:
                    col[i] = col_in[idx[i]]
                elif frame is not None:
                    got = hsv_feature(frame, b[i])
                    if got is not None:
                        col[i] = got

        # predict
        for tr in self.active:
            self._predict(tr, dt)
            tr.since += 1

        high = np.flatnonzero(s >= p.high_thr)
        low = np.flatnonzero(s < p.high_thr)
        matched_det: dict[int, int] = {}  # det index -> position in self.active
        matched_trk: set[int] = set()

        def run_round(trk_idx: list[int], det_idx: np.ndarray, gate: float) -> None:
            if not trk_idx or len(det_idx) == 0:
                return
            tracks = [self.active[i] for i in trk_idx]
            args = (tracks, pos[det_idx], sc_unit[det_idx], hgt[det_idx])
            cost0 = self._cost(*args, None, gate, b[det_idx])
            fin = cost0 < INF
            if fin.any():
                amb = (fin.sum(axis=0) >= 2) | ((fin.sum(axis=1) >= 2)[:, None] & fin).any(axis=0)
                ensure_colour(det_idx[amb])
            cost = self._cost(*args, col[det_idx], gate, b[det_idx])
            for r, c in self._solve(cost):
                ti, di = trk_idx[r], int(det_idx[c])
                matched_det[di] = ti
                matched_trk.add(ti)

        confirmed = [i for i, t in enumerate(self.active) if t.out_id > 0]
        tentative = [i for i, t in enumerate(self.active) if t.out_id == 0]
        # round 1: confirmed tracks vs high scores (recently seen ones first), then tentative tracks vs what is left
        if p.cascade:
            recent = [i for i in confirmed if self.active[i].since <= 1]
            older = [i for i in confirmed if self.active[i].since > 1]
            run_round(recent, high, p.gate_sigma)
            rest = np.array([d for d in high if int(d) not in matched_det], dtype=np.int64)
            run_round(older, rest, p.gate_sigma)
        else:
            run_round(confirmed, high, p.gate_sigma)
        rest_high = np.array([d for d in high if int(d) not in matched_det], dtype=np.int64)
        run_round(tentative, rest_high, p.gate_sigma)
        # round 2: tracks still unmatched and recently seen vs low scores
        fresh = [i for i, t in enumerate(self.active) if i not in matched_trk and t.since <= p.low_round_max_lost + 1 and t.out_id > 0]
        run_round(fresh, low, p.gate_sigma_low)

        # apply matches
        for di, ti in matched_det.items():
            tr = self.active[ti]
            self._update(tr, pos[di], sc_unit[di], hgt[di], float(b[di, 2] - b[di, 0]))
            tr.hits += 1
            tr.since = 0
            tr.t_last = self.t
            if (tr.n_col < p.colour_min_samples or (self.k + tr.uid) % p.colour_every == 0) \
                    and covered[di] <= p.colour_overlap_skip and s[di] >= p.high_thr:
                ensure_colour((di,))
            c = col[di]
            if col_known[di] and np.isfinite(c).all() and covered[di] <= p.colour_overlap_skip and s[di] >= p.high_thr:
                if tr.colour is None:
                    tr.colour = c.copy()
                else:
                    tr.colour = (1.0 - p.colour_alpha) * tr.colour + p.colour_alpha * c
                tr.n_col += 1
                if tr.out_id > 0:
                    _push(tr.col_head, tr.col_tail, (self.k, float(c[0]), float(c[1]), float(c[2])), p.merge_edge_rows)

        # new tracks from unmatched high detections
        for di in high:
            di = int(di)
            if di in matched_det or s[di] < p.new_thr:
                continue
            if p.dup_iou > 0.0 and matched_det and _max_iou(b[di], b[list(matched_det)]) > p.dup_iou:
                continue  # a second box on a person that is already tracked
            if covered[di] <= p.colour_overlap_skip:
                ensure_colour((di,))
            c = col[di]
            has = bool(np.isfinite(c).all()) and covered[di] <= p.colour_overlap_skip
            tr = _Track(self._next_uid, float(pos[di, 0]), float(pos[di, 1]), 0.0, 0.0,
                        (p.sigma_meas_m * sc_unit[di]) ** 2, 0.0, (p.sigma_vel0 * sc_unit[di]) ** 2,
                        float(sc_unit[di]), float(hgt[di]), float(b[di, 2] - b[di, 0]), t_last=self.t)
            self._next_uid += 1
            if has:
                tr.colour = c.copy()
                tr.n_col = 1
            self.active.append(tr)
            matched_det[di] = len(self.active) - 1

        # outputs and confirmation
        out_ids, out_boxes, out_scores = [], [], []
        for di in sorted(matched_det):
            tr = self.active[matched_det[di]]
            if tr.out_id == 0 and tr.hits >= p.min_hits:
                tr.out_id = self._next_id
                self._next_id += 1
            if tr.out_id > 0:
                out_ids.append(tr.out_id)
                out_boxes.append(b[di])
                out_scores.append(s[di])
                tr.n_rows += 1
                _push(tr.head, tr.tail, (self.k, self.t, float(pos[di, 0]), float(pos[di, 1]), float(hgt[di]), float(sc_unit[di])),
                      p.merge_edge_rows)

        # remove dead tracks
        alive: list[_Track] = []
        max_lost_frames_s = p.max_lost_s
        for tr in self.active:
            if tr.out_id == 0:
                if tr.since > 0:
                    continue  # tentative track that missed a frame
            elif (self.t - tr.t_last) > max_lost_frames_s:
                self.finished.append(tr)
                continue
            alive.append(tr)
        self.active = alive

        if not out_ids:
            return _empty()
        return (np.asarray(out_ids, dtype=np.int64), np.asarray(out_boxes, dtype=np.float64).reshape(-1, 4),
                np.asarray(out_scores, dtype=np.float64))

    # -- offline merge -----------------------------------------------------------------------------------------------
    def tracklets(self) -> list[_Track]:
        """All confirmed tracks (finished and still active), ordered by ID."""
        allt = [t for t in self.finished + self.active if t.out_id > 0]
        return sorted(allt, key=lambda t: t.out_id)

    def merge_map(self) -> dict[int, int]:
        """{old output id: new output id} (identity for tracks that were not linked)."""
        summ = [summarise(t, self.params) for t in self.tracklets()]
        return merge_tracklets(summ, self.params)


# ---------------------------------------------------------------------------------------------------------------------
# offline merge


@dataclass(frozen=True)
class TrackletSummary:
    """What the merge needs to know about one track (a chain of merged tracks keeps the first start and the last end)."""

    tid: int
    k0: int  # first update index with a row
    k1: int
    t0: float
    t1: float
    n_rows: int
    start_xy: tuple[float, float]
    end_xy: tuple[float, float]
    end_v: tuple[float, float]  # ground units / second at the end
    s0: float  # ground units per metre at the start / end
    s1: float
    colour_start: tuple[float, float, float] | None
    colour_end: tuple[float, float, float] | None


def _median_colour(samples: list) -> tuple[float, float, float] | None:
    if not samples:
        return None
    a = np.asarray([s[1:4] for s in samples], dtype=np.float64)
    m = np.median(a, axis=0)
    return float(m[0]), float(m[1]), float(m[2])


def summarise(tr: _Track, p: V2Params) -> TrackletSummary:
    head, tail = tr.head, tr.tail
    hx = np.mean([r[2] for r in head]), np.mean([r[3] for r in head])
    tx = np.mean([r[2] for r in tail]), np.mean([r[3] for r in tail])
    # velocity over the tail rows: slope of position against time
    if len(tail) >= 3 and tail[-1][1] > tail[0][1]:
        tt = np.array([r[1] for r in tail]) - tail[0][1]
        vx = float(np.polyfit(tt, [r[2] for r in tail], 1)[0])
        vy = float(np.polyfit(tt, [r[3] for r in tail], 1)[0])
    else:
        vx = vy = 0.0
    return TrackletSummary(
        tr.out_id, head[0][0], tail[-1][0], head[0][1], tail[-1][1], tr.n_rows,
        (float(hx[0]), float(hx[1])), (float(tx[0]), float(tx[1])), (vx, vy),
        float(np.mean([r[5] for r in head])), float(np.mean([r[5] for r in tail])),
        _median_colour(tr.col_head), _median_colour(tr.col_tail),
    )


def _link_cost(e: TrackletSummary, s: TrackletSummary, p: V2Params) -> float:
    """Cost of continuing track `e` with track `s` (INF = not allowed)."""
    if s.k0 <= e.k1:
        return INF  # overlap or touching in time: two people at once, never merged
    gap = s.t0 - e.t1
    if gap <= 0.0 or gap > p.max_gap_s:
        return INF
    sm = math.sqrt(max(e.s1, 1e-9) * max(s.s0, 1e-9))
    d_still = math.hypot(s.start_xy[0] - e.end_xy[0], s.start_xy[1] - e.end_xy[1]) / sm
    g_v = min(gap, 1.0)  # extrapolate the end velocity for at most one second
    px = e.end_xy[0] + e.end_v[0] * g_v
    py = e.end_xy[1] + e.end_v[1] * g_v
    d_pred = math.hypot(s.start_xy[0] - px, s.start_xy[1] - py) / sm
    d = min(d_still, d_pred)
    if d > p.merge_floor_m + p.merge_vmax_mps * gap:
        return INF
    cost = d / (p.merge_floor_m + p.merge_v_typ * gap)
    if e.colour_end is not None and s.colour_start is not None:
        cd = math.dist(e.colour_end, s.colour_start)
        if cd > p.merge_colour_hard:
            return INF
        cost += p.merge_w_colour * max(0.0, cd - p.colour_dead) / p.colour_scale
    cost += p.merge_w_gap * gap / p.max_gap_s
    return cost


def merge_tracklets(summaries: list[TrackletSummary], p: V2Params) -> dict[int, int]:
    """Link tracks that are the same person seen again after a gap. Returns {tid: representative tid} (the earliest
    track of each chain). Never merges two tracks that exist in the same frame; never fills the gap."""
    if not p.merge:
        return {s.tid: s.tid for s in summaries}
    chains: dict[int, TrackletSummary] = {s.tid: s for s in summaries if s.n_rows >= p.merge_min_rows}
    rep = {s.tid: s.tid for s in summaries}
    head = {s.tid: s.tid for s in summaries}  # tid -> key of the chain it belongs to
    for _ in range(p.merge_passes):
        ends = sorted(chains.values(), key=lambda c: (c.t1, c.tid))
        starts = sorted(chains.values(), key=lambda c: (c.t0, c.tid))
        if len(ends) < 2:
            break
        cost = np.full((len(ends), len(starts)), INF)
        t0s = np.array([c.t0 for c in starts])
        for i, e in enumerate(ends):  # only tracks that start after e ended, within max_gap_s
            lo = int(np.searchsorted(t0s, e.t1, side="right"))
            hi = int(np.searchsorted(t0s, e.t1 + p.max_gap_s, side="right"))
            for j in range(lo, hi):
                if e.tid != starts[j].tid:
                    cost[i, j] = _link_cost(e, starts[j], p)
        if not (cost < INF).any():
            break
        rows, cols = linear_sum_assignment(cost)
        links = [(ends[r], starts[c], cost[r, c]) for r, c in zip(rows, cols) if cost[r, c] <= p.merge_max_cost]
        if not links:
            break
        for e, s, _c in sorted(links, key=lambda x: (x[2], x[0].tid)):
            ke, ks = head[e.tid], head[s.tid]
            if ke == ks or ke not in chains or ks not in chains:
                continue
            ce, cs = chains[ke], chains[ks]
            if cs.k0 <= ce.k1:
                continue  # would overlap in time (also guards against loops)
            chains[ke] = TrackletSummary(
                ce.tid, ce.k0, cs.k1, ce.t0, cs.t1, ce.n_rows + cs.n_rows, ce.start_xy, cs.end_xy, cs.end_v,
                ce.s0, cs.s1, ce.colour_start, cs.colour_end if cs.colour_end is not None else ce.colour_end,
            )
            del chains[ks]
            for k, v in list(head.items()):
                if v == ks:
                    head[k] = ke
            for k, v in list(rep.items()):
                if v == ks:
                    rep[k] = ke
    return rep


# ---------------------------------------------------------------------------------------------------------------------
# helpers for `sptb_cv run`


# the four shared `tracker` keys of cv-io-v1 when `name` is "v2" and the key is not given (config.py): the T29 choice
V2_RUN_DEFAULTS = {"op_threshold": 0.75, "low_conf_threshold": 0.30, "lost_buffer": 25, "min_consec": 3}


def params_from_run_config(fps: float, op_threshold: float, low_conf_threshold: float, lost_buffer: int, min_consec: int) -> V2Params:
    """The four shared `tracker` keys of cv-io-v1 map onto v2; everything else keeps the values chosen in T29."""
    return V2Params(fps=fps, low_thr=low_conf_threshold, high_thr=op_threshold, new_thr=op_threshold,
                    min_hits=max(1, int(min_consec)), max_lost_s=lost_buffer / fps)


def remap_ids(ids: np.ndarray, mapping: dict[int, int]) -> np.ndarray:
    """Vectorised {old id: new id} (ids not in the map are kept)."""
    ids = np.asarray(ids, dtype=np.int64)
    if not mapping:
        return ids.copy()
    keys = np.array(sorted(mapping), dtype=np.int64)
    vals = np.array([mapping[int(k)] for k in keys], dtype=np.int64)
    pos = np.searchsorted(keys, ids)
    pos_c = np.clip(pos, 0, len(keys) - 1)
    hit = keys[pos_c] == ids
    return np.where(hit, vals[pos_c], ids)


def remap_team_samples(acc: Any, mapping: dict[int, int]) -> None:
    """Fold the colour samples of merged tracks (T14 `TeamAccumulator.tracks`) into the surviving ID, in time order.
    The accumulator class is only used through its public attributes (team/ is not edited)."""
    tracks = acc.tracks
    groups: dict[int, list[int]] = {}
    for old in sorted(tracks):
        groups.setdefault(mapping.get(old, old), []).append(old)
    out: dict[int, Any] = {}
    for new, olds in groups.items():
        first = tracks[olds[0]]
        if len(olds) == 1:
            out[new] = first
            continue
        for fld in ("lab", "colour", "foot_x", "in_pitch"):
            merged: list = []
            for o in olds:
                merged.extend(getattr(tracks[o], fld))
            setattr(first, fld, merged)
        first.seen = sum(tracks[o].seen for o in olds)
        first.step = max(tracks[o].step for o in olds)
        first.due = False
        while len(first.lab) > acc.max_samples:
            first.lab, first.colour, first.foot_x = first.lab[::2], first.colour[::2], first.foot_x[::2]
            first.in_pitch = first.in_pitch[::2]
            first.step *= 2
        out[new] = first
    acc.tracks = out
