"""Automatic pitch registration of a single frame (no human clicks): line detection, vanishing-point families,
closed-form homography hypotheses from two lines per family, chamfer scoring of the whole pitch model.

Idea (OpenCV / NumPy / SciPy only):
 1. white line pixels -> straight segments (probabilistic Hough, merged, refitted, straightness checked);
 2. two vanishing points (RANSAC over line pairs) split the lines into two parallel families; one family is
    parallel to the goal lines (constant X), the other to the touchlines (constant Y), in either order;
 3. two image lines of each family matched to two model lines of the matching family fix the homography in closed
    form: with Q mapping model lines to image lines, Q = [q1 q2 h] where h = VP_a x VP_b is the horizon line and
    q1 = s_a l_a + x_a h with s_a from l_a, l_b and h being concurrent lines (same for the other family);
 4. every hypothesis is scored by how many of the projected pitch-model points fall on line pixels (chamfer),
    the best few are refined by the line fit and re-scored with a two-way chamfer;
 5. the pitch is symmetric under a half turn, so each solution has a twin with G1 and G2 swapped; both are
    returned and the caller decides (orientation hint, continuity) or leaves it UNKNOWN.
"""

from __future__ import annotations

import itertools
from dataclasses import dataclass, field

import cv2
import numpy as np

from sptb_cv.camera import lines as L
from sptb_cv.camera.homography import apply_h
from sptb_cv.camera.pitch_model import PitchSpec, family_values, sample_model_points


@dataclass(frozen=True)
class AutoInitParams:
    hough_threshold: int = 25
    min_line_len: int = 30
    max_line_gap: int = 8
    keep_line_len: float = 35.0
    min_coverage: float = 0.6
    vp_angle_deg: float = 3.0
    max_lines_per_family: int = 6
    prefilter_step_m: float = 1.5
    top_k: int = 60
    refine_k: int = 8
    hit_px: float = 2.5
    min_visible_pts: int = 25
    min_hit_frac: float = 0.55
    dt_cap_px: float = 20.0
    soft_px: float = 6.0  # prefilter kernel: hits count fully at 0 px and not at all beyond soft_px / 2


@dataclass
class Line:
    l: np.ndarray  # (3,) a, b, c with a*x + b*y + c = 0 and a^2 + b^2 = 1
    p0: np.ndarray
    p1: np.ndarray
    length: float
    coverage: float


@dataclass
class Candidate:
    h_work: np.ndarray  # image -> pitch
    score: float
    n_visible: int
    hit_frac: float
    residual_px: float  # work px
    twin: bool = False
    info: dict = field(default_factory=dict)


def _norm_line(l: np.ndarray) -> np.ndarray:
    n = np.hypot(l[0], l[1])
    return l / n if n > 1e-12 else l


def detect_lines(mask: np.ndarray, p: AutoInitParams) -> list[Line]:
    segs = cv2.HoughLinesP(mask, 1, np.pi / 360, p.hough_threshold, minLineLength=p.min_line_len, maxLineGap=p.max_line_gap)
    if segs is None:
        return []
    segs = segs.reshape(-1, 4).astype(np.float64)
    length = np.hypot(segs[:, 2] - segs[:, 0], segs[:, 3] - segs[:, 1])
    segs = segs[np.argsort(-length)]
    merged: list[dict] = []
    for x0, y0, x1, y1 in segs:
        d = np.array([x1 - x0, y1 - y0])
        n = np.linalg.norm(d)
        if n < 1e-9:
            continue
        d /= n
        m = np.array([(x0 + x1) / 2, (y0 + y1) / 2])
        for M in merged:
            if abs(d @ M["d"]) < np.cos(np.radians(2.0)):
                continue
            if abs((m - M["c"]) @ np.array([-M["d"][1], M["d"][0]])) < 2.5:
                M["pts"].extend([(x0, y0), (x1, y1)])
                break
        else:
            merged.append({"d": d, "c": m, "pts": [(x0, y0), (x1, y1)]})
    ys, xs = np.nonzero(mask)
    pix = np.column_stack((xs, ys)).astype(np.float64)
    out: list[Line] = []
    for M in merged:
        pts = np.array(M["pts"])
        d, c = M["d"], M["c"]
        t = (pts - c) @ d
        a0, a1 = c + d * t.min(), c + d * t.max()
        if np.linalg.norm(a1 - a0) < p.keep_line_len or len(pix) == 0:
            continue
        nrm = np.array([-d[1], d[0]])
        dist = (pix - c) @ nrm
        along = (pix - c) @ d
        sel = (np.abs(dist) < 2.5) & (along > t.min() - 3) & (along < t.max() + 3)
        if sel.sum() < 10:
            continue
        vx, vy, x0f, y0f = cv2.fitLine(pix[sel].astype(np.float32), cv2.DIST_HUBER, 0, 0.01, 0.01).ravel()
        d = np.array([vx, vy], dtype=np.float64)
        c = np.array([x0f, y0f], dtype=np.float64)
        nrm = np.array([-d[1], d[0]])
        dist = (pix - c) @ nrm
        along = (pix - c) @ d
        sel = (np.abs(dist) < 2.0) & (along > t.min() - 3) & (along < t.max() + 3)
        if sel.sum() < 10:
            continue
        al = along[sel]
        lo, hi = al.min(), al.max()
        length = hi - lo
        if length < p.keep_line_len:
            continue
        bins = np.unique(np.floor(al - lo).astype(int))
        coverage = len(bins) / (length + 1.0)
        if coverage < p.min_coverage:
            continue
        l = _norm_line(np.array([nrm[0], nrm[1], -(nrm @ c)]))
        out.append(Line(l=l, p0=c + d * lo, p1=c + d * hi, length=float(length), coverage=float(coverage)))
    out.sort(key=lambda s: -s.length * s.coverage)
    return out[:60]


def _vp_support(lines: list[Line], vp: np.ndarray, cos_thr: float) -> np.ndarray:
    ok = np.zeros(len(lines), bool)
    for i, ln in enumerate(lines):
        m = 0.5 * (ln.p0 + ln.p1)
        dv = vp[:2] - vp[2] * m
        n = np.linalg.norm(dv)
        if n < 1e-12:
            continue
        d = ln.p1 - ln.p0
        d = d / np.linalg.norm(d)
        ok[i] = abs(d @ (dv / n)) >= cos_thr
    return ok


def _fit_vp(lines: list[Line], idx: np.ndarray) -> np.ndarray:
    a = np.array([lines[i].l * np.sqrt(lines[i].length) for i in idx])
    _, _, vt = np.linalg.svd(a)
    v = vt[-1]
    return v / np.linalg.norm(v)


def vanishing_families(lines: list[Line], p: AutoInitParams, max_pairs: int = 1500) -> list[tuple[np.ndarray, np.ndarray]]:
    """Up to two (line indices, VP) families, longest first."""
    cos_thr = np.cos(np.radians(p.vp_angle_deg))
    remaining = list(range(len(lines)))
    fams: list[tuple[np.ndarray, np.ndarray]] = []
    for _ in range(2):
        best: tuple[float, np.ndarray] | None = None
        pairs = list(itertools.combinations(remaining, 2))
        if len(pairs) > max_pairs:
            pairs = pairs[:max_pairs]
        sub = [lines[i] for i in remaining]
        for i, j in pairs:
            vp = np.cross(lines[i].l, lines[j].l)
            n = np.linalg.norm(vp)
            if n < 1e-9:
                continue
            vp = vp / n
            ok = _vp_support([lines[k] for k in remaining], vp, cos_thr)
            w = sum(sub[k].length * sub[k].coverage for k in np.flatnonzero(ok))
            if best is None or w > best[0]:
                best = (w, vp)
        if best is None:
            break
        ok = _vp_support([lines[k] for k in remaining], best[1], cos_thr)
        members = np.array([remaining[k] for k in np.flatnonzero(ok)])
        if len(members) < 2:
            break
        vp = _fit_vp(lines, members)
        ok2 = _vp_support([lines[k] for k in remaining], vp, cos_thr)
        members = np.array([remaining[k] for k in np.flatnonzero(ok2)])
        fams.append((members, vp))
        remaining = [r for r in remaining if r not in set(members.tolist())]
        if len(remaining) < 2:
            break
    return fams


def _dedupe(lines: list[Line], idx: np.ndarray, limit: int) -> list[Line]:
    chosen: list[Line] = []
    for i in sorted(idx, key=lambda k: -lines[k].length * lines[k].coverage):
        ln = lines[i]
        m = 0.5 * (ln.p0 + ln.p1)
        dup = False
        for c in chosen:
            if abs(c.l[0] * m[0] + c.l[1] * m[1] + c.l[2]) < 3.0 and abs(c.l[:2] @ ln.l[:2]) > 0.998:
                dup = True
                break
        if not dup:
            chosen.append(ln)
        if len(chosen) >= limit:
            break
    return chosen


def _pair_terms(la: np.ndarray, lb: np.ndarray, h: np.ndarray) -> tuple[float, float]:
    """(w_a, w_b) with w_a l_a - w_b l_b = h (least squares)."""
    a = np.column_stack((la, -lb))
    sol, *_ = np.linalg.lstsq(a, h, rcond=None)
    return float(sol[0]), float(sol[1])


def _quad_hypotheses(la: np.ndarray, lb: np.ndarray, lc: np.ndarray, ld: np.ndarray, vals_a: np.ndarray,
                     vals_b: np.ndarray, a_is_y: bool) -> np.ndarray:
    """Image -> pitch homographies (n, 3, 3) from the image line pairs (la, lb) and (lc, ld).

    The pair (la, lb) is matched to two lines of model family "y" (constant X, values `vals_a`) when `a_is_y`,
    otherwise to family "x"; (lc, ld) to the other family; all ordered choices of model lines are produced."""
    vpa, vpb = np.cross(la, lb), np.cross(lc, ld)
    hz = np.cross(vpa, vpb)
    n = np.linalg.norm(hz)
    if n < 1e-9:
        return np.zeros((0, 3, 3))
    hz = hz / n
    wa, _ = _pair_terms(la, lb, hz)
    wc, _ = _pair_terms(lc, ld, hz)
    ordered_a = np.array(list(itertools.permutations(range(len(vals_a)), 2)))
    ordered_b = np.array(list(itertools.permutations(range(len(vals_b)), 2)))
    va0, va1 = vals_a[ordered_a[:, 0]], vals_a[ordered_a[:, 1]]
    vb0, vb1 = vals_b[ordered_b[:, 0]], vals_b[ordered_b[:, 1]]
    qa = ((va1 - va0) * wa)[:, None, None] * la[None, None, :] + va0[:, None, None] * hz[None, None, :]
    qb = ((vb1 - vb0) * wc)[None, :, None] * lc[None, None, :] + vb0[None, :, None] * hz[None, None, :]
    qa = np.broadcast_to(qa, (len(ordered_a), len(ordered_b), 3))
    qb = np.broadcast_to(qb, (len(ordered_a), len(ordered_b), 3))
    hh = np.broadcast_to(hz, qa.shape)
    q1, q2 = (qa, qb) if a_is_y else (qb, qa)  # Q = [q1 (constant-X lines), q2 (constant-Y lines), h]
    Q = np.stack((q1, q2, hh), axis=-1).reshape(-1, 3, 3)
    return np.transpose(Q, (0, 2, 1))  # H = Q^T


def line_quads(lines: list[Line], p: AutoInitParams, region: np.ndarray | None = None, max_lines: int = 12,
               top_quads: int = 60) -> list[tuple[int, int, int, int]]:
    """Promising (pair, pair) choices of image lines: two vanishing points (from two line pairs) that together
    explain as much line length as possible (a RANSAC over vanishing-point pairs, no greedy clustering)."""
    chosen = _dedupe(lines, np.arange(len(lines)), max_lines)
    pos = {id(l): i for i, l in enumerate(lines)}
    idx = [pos[id(c)] for c in chosen]
    n = len(idx)
    if n < 4:
        return []
    cos_thr = np.cos(np.radians(p.vp_angle_deg))
    w = np.array([lines[i].length * lines[i].coverage for i in idx])
    pairs = list(itertools.combinations(range(n), 2))
    sup = np.zeros((len(pairs), n), bool)
    ok_pair = np.zeros(len(pairs), bool)
    for k, (i, j) in enumerate(pairs):
        vp = np.cross(lines[idx[i]].l, lines[idx[j]].l)
        nv = np.linalg.norm(vp)
        if nv < 1e-9:
            continue
        sup[k] = _vp_support([lines[t] for t in idx], vp / nv, cos_thr)
        sup[k, [i, j]] = True
        ok_pair[k] = True
    gp = None
    if region is not None:
        ys, xs = np.nonzero(region[::6, ::6])
        if len(xs):
            sel = np.linspace(0, len(xs) - 1, min(60, len(xs))).astype(int)
            gp = np.column_stack((xs[sel] * 6.0, ys[sel] * 6.0, np.ones(len(sel))))
    vps = np.array([np.cross(lines[idx[i]].l, lines[idx[j]].l) for i, j in pairs])
    vps = vps / np.maximum(np.linalg.norm(vps, axis=1, keepdims=True), 1e-12)
    scored: list[tuple[float, tuple[int, int, int, int]]] = []
    for a in range(len(pairs)):
        if not ok_pair[a]:
            continue
        for b in range(a + 1, len(pairs)):
            if not ok_pair[b] or set(pairs[a]) & set(pairs[b]):
                continue
            if gp is not None:
                # the horizon (line through both vanishing points) must stay off the visible grass
                hz = np.cross(vps[a], vps[b])
                v = gp @ hz
                if not (np.all(v > 0) or np.all(v < 0)):
                    continue
            u = sup[a] | sup[b]
            # the two vanishing points must explain different lines (not one family counted twice)
            if (sup[a] & sup[b]).sum() > 1:
                continue
            scored.append((float(w[u].sum()), (idx[pairs[a][0]], idx[pairs[a][1]], idx[pairs[b][0]], idx[pairs[b][1]])))
    scored.sort(key=lambda t: -t[0])
    return [q for _, q in scored[:top_quads]]


def _batch_score(hs: np.ndarray, pts: np.ndarray, dt: np.ndarray, region: np.ndarray, excl: np.ndarray | None,
                 p: AutoInitParams, chunk: int = 4000) -> tuple[np.ndarray, np.ndarray]:
    """(score, n_visible) per hypothesis (image -> pitch). score = hits - 0.25 * misses over visible model points."""
    h_img, w_img = dt.shape
    n = len(hs)
    pre_min_vis = max(8, int(p.min_visible_pts * len(pts) / 700.0))
    score = np.full(n, -1e9)
    nvis = np.zeros(n, int)
    ph = np.column_stack((pts, np.ones(len(pts))))
    good_mask = (region > 0) if excl is None else ((region > 0) & (excl == 0))
    for s in range(0, n, chunk):
        hc = hs[s : s + chunk]
        try:
            pinv = np.linalg.inv(hc)
        except np.linalg.LinAlgError:
            continue
        q = np.einsum("nij,kj->nki", pinv, ph)
        w = q[..., 2]
        with np.errstate(divide="ignore", invalid="ignore"):
            x = q[..., 0] / w
            y = q[..., 1] / w
        ok = (w > 1e-9) & np.isfinite(x) & np.isfinite(y) & (x >= 3) & (x < w_img - 3) & (y >= 3) & (y < h_img - 3)
        xi = np.clip(np.round(np.where(ok, x, 0)).astype(int), 0, w_img - 1)
        yi = np.clip(np.round(np.where(ok, y, 0)).astype(int), 0, h_img - 1)
        vis = ok & good_mask[yi, xi]
        d = dt[yi, xi]
        nv = vis.sum(axis=1)
        sc = np.where(vis, 1.0 - np.minimum(d, p.soft_px) / (p.soft_px / 2.0), 0.0).sum(axis=1)
        sc[nv < pre_min_vis] = -1e9
        score[s : s + chunk] = sc
        nvis[s : s + chunk] = nv
    return score, nvis


def _plausible_batch(hs: np.ndarray, size_wh: tuple[int, int], spec: PitchSpec, region: np.ndarray | None = None) -> np.ndarray:
    """Orientation (det of the image -> pitch Jacobian > 0) and the image centre lies near the pitch."""
    w, h = size_wh
    pts = np.array([[w / 2.0, h / 2.0], [w / 2.0 + 10, h / 2.0], [w / 2.0, h / 2.0 + 10]])
    ph = np.column_stack((pts, np.ones(3)))
    q = np.einsum("nij,kj->nki", hs, ph)
    with np.errstate(divide="ignore", invalid="ignore"):
        xy = q[..., :2] / q[..., 2:3]
    a = xy[:, 1] - xy[:, 0]
    b = xy[:, 2] - xy[:, 0]
    det = a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0]
    c = xy[:, 0]
    ok = np.isfinite(xy).all(axis=(1, 2)) & (det > 0)
    ok &= (c[:, 0] > -30) & (c[:, 0] < spec.length_m + 30) & (c[:, 1] > -25) & (c[:, 1] < spec.width_m + 25)
    # metres per pixel at the centre must be sensible (about 1 cm .. 1.5 m per pixel)
    mpp = np.sqrt(np.abs(det)) / 10.0
    ok &= (mpp > 0.01) & (mpp < 1.5)
    if region is not None and ok.any():
        # every visible pitch pixel must be in front of the camera and land near the pitch (horizon above the grass)
        ys, xs = np.nonzero(region[::6, ::6])
        if len(xs):
            sel = np.linspace(0, len(xs) - 1, min(60, len(xs))).astype(int)
            gp = np.column_stack((xs[sel] * 6.0, ys[sel] * 6.0, np.ones(len(sel))))
            idx = np.flatnonzero(ok)
            qg = np.einsum("nij,kj->nki", hs[idx], gp)
            wq = qg[..., 2]
            with np.errstate(divide="ignore", invalid="ignore"):
                gx, gy = qg[..., 0] / wq, qg[..., 1] / wq
            # the sign of the homogeneous coordinate must be constant (no horizon crossing)
            same = (np.all(wq > 0, axis=1) | np.all(wq < 0, axis=1))
            near = (np.nanmax(gx, axis=1) < spec.length_m + 45) & (np.nanmin(gx, axis=1) > -45) &                    (np.nanmax(gy, axis=1) < spec.width_m + 40) & (np.nanmin(gy, axis=1) > -40)
            good = same & near & np.isfinite(gx).all(axis=1)
            ok[idx[~good]] = False
    return ok


def twin_of(h: np.ndarray, spec: PitchSpec) -> np.ndarray:
    """Same view with G1 and G2 swapped (half turn of the pitch: X -> L - X, Y -> W - Y)."""
    r = np.array([[-1.0, 0, spec.length_m], [0, -1.0, spec.width_m], [0, 0, 1.0]])
    t = r @ h
    return t / t[2, 2]


def heading_deg(h_img2pitch: np.ndarray, size_wh: tuple[int, int]) -> float | None:
    """Direction (degrees, atan2(dY, dX) in pitch axes) of the image 'up' vector at the image centre."""
    w, h = size_wh
    p = apply_h(h_img2pitch, np.array([[w / 2.0, h / 2.0], [w / 2.0, h / 2.0 - 10.0]]))
    if not np.isfinite(p).all():
        return None
    d = p[1] - p[0]
    return float(np.degrees(np.arctan2(d[1], d[0])))


def angle_diff_deg(a: float, b: float) -> float:
    return abs((a - b + 180.0) % 360.0 - 180.0)


def auto_init(line_mask: np.ndarray, dt: np.ndarray, region: np.ndarray, excl: np.ndarray | None, spec: PitchSpec,
              p: AutoInitParams | None = None, model_pts: np.ndarray | None = None) -> list[Candidate]:
    """Best pitch homographies for one frame, best first (each solution is followed by its half-turn twin)."""
    p = p or AutoInitParams()
    size_wh = (dt.shape[1], dt.shape[0])
    lines = detect_lines(line_mask, p)
    if len(lines) < 4:
        return []
    quads = line_quads(lines, p, region)
    if not quads:
        return []
    vals = family_values(spec)
    hs_list = []
    for qa_, qb_, qc_, qd_ in quads:
        la, lb, lc, ld = (lines[i].l for i in (qa_, qb_, qc_, qd_))
        hs_list.append(_quad_hypotheses(la, lb, lc, ld, vals["y"], vals["x"], a_is_y=True))
        hs_list.append(_quad_hypotheses(la, lb, lc, ld, vals["x"], vals["y"], a_is_y=False))
    hs = np.concatenate([h for h in hs_list if len(h)]) if any(len(h) for h in hs_list) else np.zeros((0, 3, 3))
    if len(hs) == 0:
        return []
    hs = hs[_plausible_batch(hs, size_wh, spec, region)]
    if len(hs) == 0:
        return []
    pre = sample_model_points(spec, p.prefilter_step_m)
    score, nvis = _batch_score(hs, pre, dt, region, excl, p)
    order = np.argsort(-score)[: p.top_k]
    order = order[score[order] > -1e8]
    if len(order) == 0:
        return []
    full_pts = model_pts if model_pts is not None else sample_model_points(spec, 0.5)
    cands: list[Candidate] = []
    for k in order[: p.refine_k * 3]:
        h = hs[k] / hs[k][2, 2]
        h2, info = L.refine_chamfer(h, dt, full_pts, region, excl, cap=p.dt_cap_px, max_shift_px=60.0)
        c = _evaluate(h2, dt, full_pts, region, excl, p, line_mask)
        if c is not None:
            c.info.update({"prefilter_score": float(score[k]), "refine_applied": bool(info.get("applied"))})
            cands.append(c)
    cands.sort(key=lambda c: -c.score)
    out: list[Candidate] = []
    for c in cands:  # drop near-duplicates (same view reached from different line pairs)
        if all(_h_distance(c.h_work, o.h_work, size_wh) > 0.5 for o in out):
            out.append(c)
        if len(out) >= p.refine_k:
            break
    final: list[Candidate] = []
    for c in out:
        final.append(c)
        t = Candidate(twin_of(c.h_work, spec), c.score, c.n_visible, c.hit_frac, c.residual_px, True, dict(c.info))
        final.append(t)
    return final


def _h_distance(h1: np.ndarray, h2: np.ndarray, size_wh: tuple[int, int]) -> float:
    w, h = size_wh
    xs, ys = np.meshgrid(np.linspace(0.1 * w, 0.9 * w, 5), np.linspace(0.3 * h, 0.9 * h, 5))
    pts = np.column_stack((xs.ravel(), ys.ravel()))
    return float(np.nanmedian(np.linalg.norm(apply_h(h1, pts) - apply_h(h2, pts), axis=1)))


def _evaluate(h: np.ndarray, dt: np.ndarray, pts: np.ndarray, region: np.ndarray, excl: np.ndarray | None,
              p: AutoInitParams, line_mask: np.ndarray) -> Candidate | None:
    try:
        pinv = np.linalg.inv(h)
    except np.linalg.LinAlgError:
        return None
    xy, front = L.project(pinv, pts)
    sel = L.visible_points(xy, front, region, excl)
    nv = int(sel.sum())
    if nv < p.min_visible_pts:
        return None
    d = L.sample_dt(dt, xy[sel], p.dt_cap_px)
    hits = int((d <= p.hit_px).sum())
    # reverse direction: share of line pixels that lie within 3 px of a projected model line
    h_img, w_img = dt.shape
    canvas = np.zeros((h_img, w_img), np.uint8)
    pi = np.round(xy[sel]).astype(np.int32)
    ok = (pi[:, 0] >= 0) & (pi[:, 0] < w_img) & (pi[:, 1] >= 0) & (pi[:, 1] < h_img)
    canvas[pi[ok, 1], pi[ok, 0]] = 255
    canvas = cv2.dilate(canvas, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (7, 7)))
    lm = line_mask > 0
    n_lp = int(lm.sum())
    explained = float((canvas[lm] > 0).sum()) / n_lp if n_lp else 0.0
    score = hits - 0.25 * (nv - hits) + 0.5 * nv * (explained - 0.3)
    return Candidate(h, float(score), nv, hits / nv, float(np.median(d)), False, {"explained": explained})


def pick_orientation(cands: list[Candidate], size_wh: tuple[int, int], ref_heading_deg: float | None,
                     max_diff_deg: float = 80.0) -> tuple[Candidate | None, str]:
    """Best candidate whose heading is within 90 degrees of the reference; (None, reason) when no reference."""
    if not cands:
        return None, "no_candidate"
    best_score = cands[0].score
    top = [c for c in cands if abs(c.score - best_score) <= 1e-6 * max(1.0, abs(best_score)) + 1e-6][:2]
    if ref_heading_deg is None:
        return None, "orientation_unknown"
    scored = []
    for c in top:
        hd = heading_deg(c.h_work, size_wh)
        if hd is None:
            continue
        scored.append((angle_diff_deg(hd, ref_heading_deg), c))
    if not scored:
        return None, "no_candidate"
    scored.sort(key=lambda t: t[0])
    if scored[0][0] > max_diff_deg:
        return None, "orientation_ambiguous"
    return scored[0][1], "ok"
