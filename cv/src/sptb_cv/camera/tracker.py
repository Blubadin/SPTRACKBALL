"""Per-frame image -> pitch homography for a moving (panning / zooming) camera.

Pipeline per frame (cv-io-v1 section 10, T30):
 1. shot filter on the grass ratio: no grass view -> `not_pitch_view`, no homography;
 2. a human anchor on this frame sets the homography directly (`human_anchor`);
 3. otherwise the previous homography is carried over with the frame-to-frame homography G of the pitch plane
    (players masked): H_t = H_{t-1} G^-1 (`propagated`); if that fails the camera tries a relocalisation against
    keyframes (anchor frames and good frames seen earlier);
 4. the white line pixels are compared with the pitch lines projected through H_t (distance transform); every
    `refine_every` frames, or when the fit is poor, H_t is moved to minimise that distance (`refined`);
 5. the state follows the residual: `ok`, `uncertain`, or `lost` (no homography, UNKNOWN).

All geometry runs at `work_width` pixels; the homographies in `CameraRow` are for the full-resolution frame.
"""

from __future__ import annotations

import dataclasses
from dataclasses import dataclass, field
from typing import Any

import cv2
import numpy as np

from sptb_cv.camera import lines as L
from sptb_cv.camera.grass import ShotFilter, grass_mask, grass_ratio
from sptb_cv.camera.homography import apply_h, normalise, scale_to_orig, scale_to_work
from sptb_cv.camera.pitch_model import PitchSpec, sample_model_points_dir
from sptb_cv.camera.autoinit import AutoInitParams, angle_diff_deg, auto_init, heading_deg, pick_orientation
from sptb_cv.camera.register import Keyframe, PlaneTracker, describe, feature_mask, relocalise

STATES = ("ok", "uncertain", "lost", "not_pitch_view")


@dataclass(frozen=True)
class CameraParams:
    """All tunables; written to the manifest (no hidden defaults)."""

    work_width: int = 640
    grass_enter_below: float = 0.35
    grass_resume_above: float = 0.45
    refine: bool = True
    refine_every: int = 2
    refine_trigger_px: float = 1.5  # refine only when the line residual (full-res px) is at least this
    ok_residual_px: float = 4.0  # full-resolution pixels
    lost_residual_px: float = 15.0
    min_support_pts: int = 40
    blind_limit_frames: int = 120
    min_inliers: int = 25
    keyframe_every: int = 300
    max_auto_keyframes: int = 8
    reloc_every: int = 5
    reloc_min_inliers: int = 20
    model_step_m: float = 0.5
    dt_cap_px: float = 20.0
    refine_max_shift_px: float = 40.0
    auto_init: bool = True  # find the pitch from the lines without anchors (camera/autoinit.py)
    init_every: int = 30  # frames between automatic initialisation attempts while there is no homography
    init_min_hit_frac: float = 0.6
    init_min_explained: float = 0.55  # share of line pixels explained by the projected pitch model
    init_min_visible: int = 120
    require_two_directions: bool = True  # `ok` needs line support from >= 2 non-parallel marking directions
    dir_hit_px: float = 3.0  # work px: a projected model point counts as supported within this distance of a line pixel
    dir_min_pts: int = 6  # supported points needed in a 30-degree direction bin
    min_span_frames: int = 60  # a lost/not_pitch run this long is reported as "needs an anchor"

    def as_dict(self) -> dict[str, Any]:
        return dataclasses.asdict(self)


@dataclass
class CameraRow:
    frame: int
    h: np.ndarray | None  # full-resolution image -> pitch metres; None when state is lost / not_pitch_view
    state: str
    residual_px: float | None
    source: str  # human_anchor | propagated | refined | auto_init | relocalised
    anchor_frame: int | None
    info: dict = field(default_factory=dict)
    geom_state: str = ""  # state of the geometry alone (ignores whether G1/G2 is known); equals `state` when resolved


class CameraTracker:
    def __init__(self, spec: PitchSpec, anchors: dict[int, np.ndarray], params: CameraParams | None = None,
                 frame_size: tuple[int, int] = (1280, 720), orientation_heading_deg: float | None = None) -> None:
        self.spec = spec
        self.params = params or CameraParams()
        self.anchors = {int(k): np.asarray(v, dtype=np.float64) for k, v in anchors.items()}
        w, h = int(frame_size[0]), int(frame_size[1])
        self.frame_size = (w, h)
        self.scale = min(1.0, self.params.work_width / float(w))
        self.work_size = (int(round(w * self.scale)), int(round(h * self.scale)))
        self.model_pts, self.model_ang = sample_model_points_dir(spec, self.params.model_step_m)
        self.shot = ShotFilter(self.params.grass_enter_below, self.params.grass_resume_above)
        # chain state
        self.h_work: np.ndarray | None = None
        self.anchor_frame: int | None = None
        self.plane = PlaneTracker(min_inliers=self.params.min_inliers)
        self.prev_gray: np.ndarray | None = None
        self.prev_mask: np.ndarray | None = None
        self.keyframes: list[Keyframe] = []
        self.last_refine_frame = -10**9
        self.last_keyframe_frame = -10**9
        self.last_reloc_try = -10**9
        self.blind = 0
        self.last_frame: int | None = None
        # G1/G2: the pitch looks the same after a half turn, so an automatic fix needs a heading reference (a person's
        # one-time orientation file, or the heading of the last resolved homography); without one it stays UNKNOWN
        self.heading_hint = orientation_heading_deg
        self.last_heading: float | None = None
        self.orient_ok = False
        self.last_init_try = -10**9
        self.auto_inits = 0
        self.init_attempts = 0
        self.init_info: dict = {}
        self.geom_counts = {s: 0 for s in STATES}
        # statistics for the manifest
        self.counts = {s: 0 for s in STATES}
        self.residuals: list[float] = []
        self.sources = {"human_anchor": 0, "propagated": 0, "refined": 0, "auto_init": 0, "relocalised": 0}
        self.anchor_jumps_m: list[float] = []
        self.anchors_used = 0
        self.spans: list[tuple[int, int, str]] = []
        self._run_start: int | None = None
        self._run_state = ""

    # ---- public helpers (also used by tests and the overlay renderer) ----------------------------------------------

    def _work_img(self, img: np.ndarray) -> np.ndarray:
        if self.scale >= 0.999:
            return img
        return cv2.resize(img, self.work_size, interpolation=cv2.INTER_AREA)

    def _analyse(self, img: np.ndarray, boxes: np.ndarray | None) -> dict:
        work = self._work_img(img)
        grass = grass_mask(work)
        region = L.pitch_region(grass)
        excl = L.boxes_mask(grass.shape, boxes, self.scale)
        return {"work": work, "grass": grass, "ratio": grass_ratio(work, grass), "region": region, "excl": excl}

    def _line_dt(self, a: dict) -> np.ndarray:
        if "dt" not in a:
            lm = L.line_mask(a["work"], a["region"], a["excl"])
            a["line_mask"] = lm
            a["dt"] = L.distance_to_lines(lm, self.params.dt_cap_px)
        return a["dt"]

    def _residual(self, a: dict, h_work: np.ndarray) -> tuple[float | None, int]:
        """Median distance (work px) of visible projected pitch lines to the nearest line pixel; None if too little."""
        try:
            p = np.linalg.inv(h_work)
        except np.linalg.LinAlgError:
            return None, 0
        xy, front = L.project(p, self.model_pts)
        sel = L.visible_points(xy, front, a["region"], a["excl"])
        n = int(sel.sum())
        if n < self.params.min_support_pts:
            return None, n
        dt = self._line_dt(a)
        if int(np.count_nonzero(a["line_mask"])) < 20:
            return None, n
        return L.median_residual(dt, xy[sel], self.params.dt_cap_px), n

    def _direction_support(self, a: dict, h_work: np.ndarray) -> bool:
        """True when the lines that fit (projected model points within `dir_hit_px` of a line pixel) come from at least
        two marking directions that differ by 60 degrees or more (a touchline alone leaves the position along it free)."""
        p = self.params
        try:
            pinv = np.linalg.inv(h_work)
        except np.linalg.LinAlgError:
            return False
        xy, front = L.project(pinv, self.model_pts)
        sel = L.visible_points(xy, front, a["region"], a["excl"])
        if not sel.any():
            return False
        d = L.sample_dt(self._line_dt(a), xy[sel], p.dt_cap_px)
        ang = self.model_ang[sel][d <= p.dir_hit_px]
        counts = np.bincount(np.minimum((ang // 30.0).astype(int), 5), minlength=6)
        bins = np.flatnonzero(counts >= p.dir_min_pts)
        for i in bins:
            for j in bins:
                if min((i - j) % 6, (j - i) % 6) >= 2:
                    return True
        return False

    def line_residual_px(self, img: np.ndarray, h_orig: np.ndarray, boxes: np.ndarray | None = None) -> float | None:
        a = self._analyse(img, boxes)
        r, _ = self._residual(a, scale_to_work(h_orig, self.scale))
        return None if r is None else r / self.scale

    def refine_with_lines(self, img: np.ndarray, h_orig: np.ndarray, boxes: np.ndarray | None = None) -> tuple[np.ndarray, dict]:
        a = self._analyse(img, boxes)
        h_new, info = self._refine(a, scale_to_work(h_orig, self.scale))
        info = dict(info)
        info["residual_before_px"] = info.get("residual_before", float("nan")) / self.scale
        info["residual_px"] = info.get("residual_after", float("nan")) / self.scale
        return scale_to_orig(h_new, self.scale), info

    def _refine(self, a: dict, h_work: np.ndarray) -> tuple[np.ndarray, dict]:
        dt = self._line_dt(a)
        return L.refine_chamfer(h_work, dt, self.model_pts, a["region"], a["excl"], cap=self.params.dt_cap_px,
                                max_shift_px=self.params.refine_max_shift_px)

    # ---- plausibility ------------------------------------------------------------------------------------------------

    def _plausible(self, h_work: np.ndarray | None) -> bool:
        if h_work is None or not np.isfinite(h_work).all():
            return False
        w, h = self.work_size
        c = apply_h(h_work, np.array([[w / 2.0, h / 2.0], [w / 2.0, h * 0.9]]))
        if not np.isfinite(c).all():
            return False
        x, y = c[0]
        return (-30.0 <= x <= self.spec.length_m + 30.0) and (-25.0 <= y <= self.spec.width_m + 25.0)

    # ---- keyframes ---------------------------------------------------------------------------------------------------

    def _add_keyframe(self, frame: int, gray: np.ndarray, mask: np.ndarray, h_work: np.ndarray, kind: str) -> None:
        kp, desc = describe(gray, mask)
        if len(desc) < self.params.reloc_min_inliers:
            return
        self.keyframes.append(Keyframe(frame, h_work.copy(), self.anchor_frame, kp, desc, kind, self.orient_ok))
        auto = [k for k in self.keyframes if k.kind == "auto"]
        while len(auto) > self.params.max_auto_keyframes:
            self.keyframes.remove(auto.pop(0))
        self.last_keyframe_frame = frame

    def auto_candidates(self, img: np.ndarray, boxes: np.ndarray | None = None) -> list:
        """Automatic fits for one full-resolution frame (best first, each followed by its half-turn twin); the
        homographies are for the work resolution (see `scale`)."""
        a = self._analyse(img, boxes)
        dt = self._line_dt(a)
        return auto_init(a["line_mask"], dt, a["region"], a["excl"], self.spec, AutoInitParams(dt_cap_px=self.params.dt_cap_px),
                         model_pts=self.model_pts)

    def _auto_init(self, a: dict, info: dict) -> np.ndarray | None:
        """Pitch homography from the lines alone; None when no trustworthy fit or the half-turn twin cannot be told."""
        p = self.params
        dt = self._line_dt(a)
        self.init_attempts += 1
        cands = auto_init(a["line_mask"], dt, a["region"], a["excl"], self.spec, AutoInitParams(dt_cap_px=p.dt_cap_px),
                          model_pts=self.model_pts)
        if not cands:
            return None
        best = cands[0]
        expl = float(best.info.get("explained", 0.0))
        info["init"] = {"score": round(best.score, 1), "visible": best.n_visible, "hit_frac": round(best.hit_frac, 3),
                        "explained": round(expl, 3)}
        res_px = best.residual_px / self.scale
        if best.n_visible < p.init_min_visible or best.hit_frac < p.init_min_hit_frac or expl < p.init_min_explained                 or res_px > p.ok_residual_px * 1.5:
            return None
        ref = self.heading_hint if self.heading_hint is not None else self.last_heading
        chosen, why = pick_orientation(cands, self.work_size, ref)
        if chosen is None and why == "orientation_unknown":
            self.orient_ok = False
            return best.h_work  # geometry known, G1/G2 not: the caller reports UNKNOWN coordinates
        if chosen is None:  # no candidate heading within 80 degrees of the reference: a view that does not fit the rule
            info["init"]["orientation"] = why
            return None
        self.orient_ok = True
        return chosen.h_work

    def _try_relocalise(self, frame: int, gray: np.ndarray, fmask: np.ndarray) -> tuple[np.ndarray, Keyframe] | None:
        for kf in sorted(self.keyframes, key=lambda k: (k.kind != "anchor", -k.frame)):
            r = relocalise(kf, gray, fmask, self.params.reloc_min_inliers)
            if r is not None and self._plausible(r[0]):
                return r[0], kf
        return None

    # ---- main --------------------------------------------------------------------------------------------------------

    def update(self, frame: int, img: np.ndarray, boxes: np.ndarray | None = None) -> CameraRow:
        p = self.params
        a = self._analyse(img, boxes)
        gray = cv2.cvtColor(a["work"], cv2.COLOR_BGR2GRAY)
        fmask = feature_mask(a["region"], L.boxes_mask(gray.shape, boxes, self.scale, pad=4))
        if not self.shot.is_pitch_view(a["ratio"]):
            row = self._break(frame, "not_pitch_view")
            self.prev_gray = None
            return self._finish(row)

        source = "propagated"
        h_new: np.ndarray | None = None
        info: dict = {}
        anchor_hit = frame in self.anchors
        restart_plane = False
        origin: str | None = None
        if anchor_hit:
            restart_plane = True
            h_new = scale_to_work(self.anchors[frame], self.scale)
            if self.h_work is not None:
                c = np.array([[self.work_size[0] / 2.0, self.work_size[1] * 0.75]])
                self.anchor_jumps_m.append(float(np.linalg.norm(apply_h(self.h_work, c) - apply_h(h_new, c))))
            self.anchor_frame = frame
            self.anchors_used += 1
            self.orient_ok = True  # a person placed the landmarks with G1/G2 named
            source = "human_anchor"
            self.blind = 0
        else:
            if self.h_work is not None and self.prev_gray is not None and self.plane.active:
                h_new = self.plane.step(self.prev_gray, gray)
                if h_new is not None:
                    info["lk_inliers"] = self.plane.last_inliers
                    if not self._plausible(h_new):
                        h_new = None
            if h_new is None and self.keyframes and frame - self.last_reloc_try >= p.reloc_every:
                self.last_reloc_try = frame
                got = self._try_relocalise(frame, gray, fmask)
                if got is not None:
                    h_new, kf = got
                    restart_plane = True
                    origin = "relocalised"
                    self.orient_ok = kf.orient_ok
                    self.anchor_frame = kf.anchor_frame
                    info["relocalised_from"] = kf.frame
            if h_new is None and p.auto_init and frame - self.last_init_try >= p.init_every:
                self.last_init_try = frame
                got = self._auto_init(a, info)
                if got is not None:
                    h_new = got
                    restart_plane = True
                    origin = "auto_init"
                    self.anchor_frame = None
                    self.auto_inits += 1
                    info["auto_init"] = True
            if h_new is None:
                row = self._break(frame, "lost")
                self.prev_gray, self.prev_mask = gray, fmask
                return self._finish(row)

        res, n_pts = self._residual(a, h_new)
        refined = False
        if p.refine and not anchor_hit and n_pts >= p.min_support_pts and res is not None and (
            res >= p.refine_trigger_px * self.scale
            and (frame - self.last_refine_frame >= p.refine_every or res > p.ok_residual_px * self.scale)
        ):
            h_ref, rinfo = self._refine(a, h_new)
            info["refine"] = {k: v for k, v in rinfo.items() if k in ("applied", "reason", "n_used", "max_corner_shift_px")}
            if rinfo.get("applied") and self._plausible(h_ref):
                h_new, refined = h_ref, True
                a.pop("dt", None)
                res, n_pts = self._residual(a, h_new)
            self.last_refine_frame = frame
        if res is not None and res > p.lost_residual_px * self.scale and not anchor_hit and self.keyframes:
            got = self._try_relocalise(frame, gray, fmask)
            if got is not None:
                res2, _ = self._residual(a, got[0])
                if res2 is not None and res2 < res:
                    h_new, res = got[0], res2
                    restart_plane = True
                    origin = "relocalised"
                    self.orient_ok = got[1].orient_ok
                    self.anchor_frame = got[1].anchor_frame
                    info["relocalised_from"] = got[1].frame
                    refined = False
        if source != "human_anchor":
            source = origin or ("refined" if refined else "propagated")

        res_px = None if res is None else res / self.scale
        if res is None:
            self.blind += 1
        else:
            self.blind = 0
        self.h_work = h_new
        self.prev_gray, self.prev_mask = gray, fmask
        if res is None:
            state = "uncertain" if (self.blind <= p.blind_limit_frames or anchor_hit) else "lost"
        elif res_px <= p.ok_residual_px:
            # `ok` needs the fit to be pinned down in two directions; one line family leaves a free slide
            state = "ok" if (not p.require_two_directions or self._direction_support(a, h_new)) else "uncertain"
            if state == "uncertain":
                info["reason"] = "one_line_direction"
        elif res_px <= p.lost_residual_px or anchor_hit:
            state = "uncertain"
        else:
            state = "lost"
        if state == "lost" and res is not None:
            self.h_work = None  # the chain is wrong: drop it and wait for an anchor or a keyframe match
            self.plane.reset()
        elif restart_plane:
            self.plane.start(gray, fmask, h_new)
        else:
            self.plane.commit(gray, fmask, h_new)
        if state in ("ok", "uncertain") and self.h_work is not None and res_px is not None and res_px <= p.ok_residual_px:
            if frame - self.last_keyframe_frame >= p.keyframe_every or anchor_hit:
                self._add_keyframe(frame, gray, fmask, self.h_work, "anchor" if anchor_hit else "auto")
        elif anchor_hit and self.h_work is not None:
            self._add_keyframe(frame, gray, fmask, self.h_work, "anchor")
        h_out = None if state == "lost" else scale_to_orig(h_new, self.scale)
        geom_state = state
        if state in ("ok", "uncertain") and self.orient_ok:
            if frame % 30 == 0 or self.last_heading is None:
                hd = heading_deg(h_new, self.work_size)
                if hd is not None:
                    self.last_heading = hd
        if state in ("ok", "uncertain") and not self.orient_ok:
            state, h_out = "lost", None  # which goal is G1 is not known: coordinates are UNKNOWN (never guessed)
            info["reason"] = "orientation_unknown"
        row = CameraRow(frame=frame, h=h_out, state=state, residual_px=res_px, source=source,
                        anchor_frame=self.anchor_frame, info=info, geom_state=geom_state)
        return self._finish(row)

    def _break(self, frame: int, state: str) -> CameraRow:
        """No usable homography on this frame: chain broken, H is UNKNOWN."""
        self.h_work = None
        self.plane.reset()
        self.blind = 0
        return CameraRow(frame=frame, h=None, state=state, residual_px=None, source="propagated", anchor_frame=None,
                         geom_state=state)

    def _finish(self, row: CameraRow) -> CameraRow:
        self.last_frame = row.frame
        self.counts[row.state] += 1
        self.geom_counts[row.geom_state or row.state] += 1
        if row.residual_px is not None and (row.geom_state or row.state) in ("ok", "uncertain"):
            self.residuals.append(float(row.residual_px))
        if row.state in ("ok", "uncertain"):
            self.sources[row.source] += 1
        bad = row.state in ("lost", "not_pitch_view")
        if bad:
            if self._run_start is None:
                self._run_start, self._run_state = row.frame, row.state
            elif self._run_state != row.state:
                self._close_run(row.frame - 1)
                self._run_start, self._run_state = row.frame, row.state
        elif self._run_start is not None:
            self._close_run(row.frame - 1)
        return row

    def _close_run(self, end: int) -> None:
        if self._run_start is not None and end - self._run_start + 1 >= self.params.min_span_frames:
            self.spans.append((self._run_start, end, self._run_state))
        self._run_start = None

    def summary(self) -> dict[str, Any]:
        n = sum(self.counts.values())
        res = np.asarray(self.residuals, dtype=np.float64)
        pitch = n - self.counts["not_pitch_view"]
        spans = list(self.spans)
        if self._run_start is not None and self.last_frame is not None and self.last_frame - self._run_start + 1 >= self.params.min_span_frames:
            spans.append((self._run_start, self.last_frame, self._run_state))
        return {
            "frames": n,
            "state_counts": dict(self.counts),
            "state_pct": {k: (round(100.0 * v / n, 3) if n else None) for k, v in self.counts.items()},
            "ok_pct_of_pitch_view": round(100.0 * self.counts["ok"] / pitch, 3) if pitch else None,
            "geometry_state_counts": dict(self.geom_counts),
            "geometry_ok_pct_of_pitch_view": (
                round(100.0 * self.geom_counts["ok"] / (n - self.geom_counts["not_pitch_view"]), 3)
                if n - self.geom_counts["not_pitch_view"] else None
            ),
            "auto_inits": self.auto_inits,
            "auto_init_attempts": self.init_attempts,
            "orientation": {"hint_heading_deg": self.heading_hint, "last_heading_deg": self.last_heading,
                            "resolved_now": self.orient_ok},
            "residual_px": {
                "median": float(np.median(res)) if len(res) else None,
                "p90": float(np.percentile(res, 90)) if len(res) else None,
                "n": int(len(res)),
            },
            "sources": dict(self.sources),
            "anchors_used": self.anchors_used,
            "anchor_jump_m": {
                "n": len(self.anchor_jumps_m),
                "median": float(np.median(self.anchor_jumps_m)) if self.anchor_jumps_m else None,
                "max": float(np.max(self.anchor_jumps_m)) if self.anchor_jumps_m else None,
            },
            "needs_anchor_spans": [{"start": s, "end": e, "state": st} for s, e, st in spans],
        }
