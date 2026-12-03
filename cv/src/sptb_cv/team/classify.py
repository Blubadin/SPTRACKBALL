"""Track-level team / role decision from shirt colours (T14).

Pure logic (numpy + scikit-learn), no video access. Input is one `TrackEvidence` per track: the CIELAB shirt colour of
the track on several frames plus where its feet were. Output is one `TeamResult` per track with role
(player / goalkeeper / referee / other / unknown), team (a / b / none / unknown) and a 0..1 confidence.

Rules (docs/plan/capsules/T14.md, cv-io-v1 section 6, MASTER invariant 1 "unknown is UNKNOWN"):
- Two team centres come from weighted 2-means over the track colours (seeded), trimmed of far outliers; with human
  references the centres start from the picked kit colours and tracks close to a picked colour take that role.
- The two centres must be clearly apart and tight (sep and separation ratio) or every team is `unknown`.
- A track far from both centres is a special kind: near a goal end -> goalkeeper, inside the pitch elsewhere ->
  referee, outside the pitch -> other. A goalkeeper's team is only named from a picked goalkeeper colour or, weakly,
  from which team stays on that side; otherwise `unknown`.
- Tracks with too few samples, mixed samples (id switch between teams) or a margin that is too small stay `unknown`.
"""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import asdict, dataclass
from typing import Any

import cv2
import numpy as np
from sklearn.cluster import KMeans


@dataclass(frozen=True)
class TeamParams:
    """Every value that changes a result; written to manifest.json (`config_effective.team.params`)."""

    space: str = "hsv"  # colour feature the decision is made in: "hsv" (s cos h, s sin h, v) or "lab" (CIELAB)
    seed: int = 0  # KMeans random_state
    kmeans_n_init: int = 10
    min_samples: int = 3  # colour samples a track needs before it is judged
    weight_cap: int = 40  # a track weighs min(samples, cap) in the clustering
    min_cluster_tracks: int = 4  # tracks needed to look for two teams
    min_team_share: float = 0.3  # a team cluster holds at least this share of the clustering weight
    min_centre_sep: float = 14.0  # distance between the team centres (in the decision space; HSV feature is scaled to CIELAB-like units)
    min_sep_ratio: float = 2.0  # centre distance / (spread a + spread b) along the axis between them
    outlier_floor: float = 12.0  # a track farther than max(floor, frac * distance between the centres) from both
    outlier_sep_frac: float = 0.75  # centres is a special one (referee / keeper / other)
    trim_iters: int = 3
    min_margin: float = 0.3  # (d_far - d_near) / (d_far + d_near) needed to name a team
    min_vote: float = 0.6  # share of a track's samples that must agree with its team
    support_samples: int = 8  # confidence reaches its ceiling at this many samples
    max_spread: float = 20.0  # median distance of a track's samples to its own median colour (CIELAB); above: unstable
    group_radius: float = 14.0  # special tracks closer than this to each other share a group (one referee, one keeper colour)
    min_group_samples: int = 12  # a special group needs this many samples in total, else its tracks stay `unknown`
    end_zone: float = 0.35  # outer part of the played x range (each side) that counts as "near a goal end"
    end_frac_min: float = 0.85  # share of a special group's samples that must be in the end zones: goalkeeper(s)
    referee_min_vote: float = 0.75  # share of a track's samples in the referee colour needed to cut it as a referee
    referee_std_min: float = 0.15  # x spread (share of the played range) a special group needs to be called referee
    half_offset: float = 0.15  # a narrower group whose mean x is this far from the middle keeps to one half: keeper
    in_pitch_min: float = 0.5  # share of samples with a foot point inside the pitch polygon
    ref_radius: float = 20.0  # a track closer than this to a human-picked colour takes that colour's role
    max_referee_share: float = 0.12  # a referee colour group holding more of the clustering weight is not a referee

    def as_dict(self) -> dict[str, Any]:
        return asdict(self)


@dataclass(frozen=True)
class TrackEvidence:
    track_id: int
    colours: np.ndarray  # (n, 3) CIELAB, one row per accepted frame
    foot_x: np.ndarray  # (n,) image x of the feet on those frames
    in_pitch: np.ndarray | None = None  # (n,) bool, None when no pitch polygon is known
    lab: np.ndarray | None = None  # (n, 3) CIELAB of the same samples, for the output colour; None: `colours` is CIELAB


@dataclass(frozen=True)
class TeamResult:
    track_id: int
    role: str
    team: str
    confidence: float
    colour: tuple[float, float, float] | None
    n_samples: int


def rgb_to_feature(rgb: Sequence[float], space: str) -> np.ndarray:
    """A human-picked 0..255 sRGB colour in the decision space."""
    if space == "lab":
        return rgb_to_lab(rgb)
    from sptb_cv.team.features import hsv_pixels

    px = np.array([[[rgb[2], rgb[1], rgb[0]]]], dtype=np.uint8)
    return hsv_pixels(px)[0]


def rgb_to_lab(rgb: Sequence[float]) -> np.ndarray:
    """0..255 sRGB to CIELAB (L 0..100), the same conversion as the extracted colours."""
    px = np.array([[[rgb[2] / 255.0, rgb[1] / 255.0, rgb[0] / 255.0]]], dtype=np.float32)
    return cv2.cvtColor(px, cv2.COLOR_BGR2LAB)[0, 0].astype(np.float64)


@dataclass
class _Prep:
    tid: int
    n: int
    colours: np.ndarray
    median: np.ndarray | None
    spread: float
    in_pitch_frac: float | None  # None: unknown
    foot_x: np.ndarray
    weight: float
    out_colour: np.ndarray | None = None  # median CIELAB for the teams/ columns


def _prep(t: TrackEvidence, p: TeamParams) -> _Prep:
    c = np.asarray(t.colours, dtype=np.float64).reshape(-1, 3)
    n = len(c)
    x = np.asarray(t.foot_x, dtype=np.float64).reshape(-1)
    ip = None if t.in_pitch is None else float(np.mean(np.asarray(t.in_pitch, dtype=bool))) if len(t.in_pitch) else None
    if n == 0:
        return _Prep(t.track_id, 0, c, None, 0.0, ip, x, 0.0, None)
    med = np.median(c, axis=0)
    spread = float(np.median(np.linalg.norm(c - med, axis=1)))
    lab = c if t.lab is None else np.asarray(t.lab, dtype=np.float64).reshape(-1, 3)
    return _Prep(t.track_id, n, c, med, spread, ip, x, float(min(n, p.weight_cap)), np.median(lab, axis=0))


def _outlier_radius(centres: np.ndarray, p: TeamParams) -> float:
    """A track farther than this from both team centres is not a team member: a fixed share of the distance between the
    two centres (referees and keepers wear colours far from both kits; team members stay within ~half of it)."""
    return max(p.outlier_floor, p.outlier_sep_frac * float(np.linalg.norm(centres[1] - centres[0])))


def _fit_centres(X: np.ndarray, w: np.ndarray, p: TeamParams, init: np.ndarray | None):
    """Weighted 2-means. A cluster that holds less than `min_team_share` of the weight is a pile of odd colours (keepers,
    referee), not a team: its tracks are set aside and the fit repeats on the rest. Then a few rounds refit on the tracks
    that are not far from their centre."""
    use = np.ones(len(X), dtype=bool)
    for _ in range(3):
        if init is None:
            km = KMeans(n_clusters=2, n_init=p.kmeans_n_init, random_state=p.seed)
        else:
            km = KMeans(n_clusters=2, init=init, n_init=1, random_state=p.seed)
        km.fit(X[use], sample_weight=w[use])
        share = [float(w[use][km.labels_ == k].sum()) / float(w[use].sum()) for k in (0, 1)]
        small = int(np.argmin(share))
        if init is not None or share[small] >= p.min_team_share or int(use.sum()) <= p.min_cluster_tracks:
            break
        idx = np.flatnonzero(use)
        use[idx[km.labels_ == small]] = False
    centres = km.cluster_centers_.copy()
    for _ in range(p.trim_iters):
        d = np.linalg.norm(X[:, None, :] - centres[None, :, :], axis=2)
        keep = (d.min(axis=1) <= _outlier_radius(centres, p)) & use
        lab = d.argmin(axis=1)
        new = centres.copy()
        for k in (0, 1):
            m = keep & (lab == k)
            if m.any():
                new[k] = np.average(X[m], axis=0, weights=w[m])
        if np.allclose(new, centres, atol=1e-9):
            centres = new
            break
        centres = new
    return centres, _outlier_radius(centres, p)


def _separation(centres: np.ndarray, X: np.ndarray, w: np.ndarray, r_out: float) -> tuple[float, float]:
    """(distance between centres, distance / (spread a + spread b) along the line between them)."""
    sep = float(np.linalg.norm(centres[1] - centres[0]))
    if sep <= 0:
        return 0.0, 0.0
    axis = (centres[1] - centres[0]) / sep
    d = np.linalg.norm(X[:, None, :] - centres[None, :, :], axis=2)
    lab = d.argmin(axis=1)
    inl = d.min(axis=1) <= r_out
    spreads = []
    for k in (0, 1):
        m = inl & (lab == k)
        if m.sum() < 2:
            spreads.append(0.0)
            continue
        proj = (X[m] - centres[k]) @ axis
        spreads.append(float(np.sqrt(np.average(proj**2, weights=w[m]))))
    return sep, sep / max(spreads[0] + spreads[1], 1e-6)


def _parse_refs(references: dict[str, Any] | None, space: str):
    """-> (kits {team: lab}, goalkeepers {team: lab}, referees [lab])"""
    kits: dict[str, np.ndarray] = {}
    gks: dict[str, np.ndarray] = {}
    refs: list[np.ndarray] = []
    if not references:
        return kits, gks, refs
    for team in ("a", "b"):
        side = references.get(team) or {}
        if side.get("kit") is not None:
            kits[team] = rgb_to_feature(side["kit"], space)
        if side.get("goalkeeper") is not None:
            gks[team] = rgb_to_feature(side["goalkeeper"], space)
    for rgb in references.get("referee") or []:
        refs.append(rgb_to_feature(rgb, space))
    return kits, gks, refs


def _support(n: int, p: TeamParams) -> float:
    return min(1.0, n / float(p.support_samples))


def classify_tracks(
    tracks: Sequence[TrackEvidence],
    params: TeamParams | None = None,
    references: dict[str, Any] | None = None,
) -> list[TeamResult]:
    p = params or TeamParams()
    preps = sorted((_prep(t, p) for t in tracks), key=lambda q: q.tid)
    kits, gks, refs = _parse_refs(references, p.space)
    results: dict[int, TeamResult] = {}

    def put(q: _Prep, role: str, team: str, conf: float) -> None:
        col = None if q.out_colour is None else (float(q.out_colour[0]), float(q.out_colour[1]), float(q.out_colour[2]))
        results[q.tid] = TeamResult(q.tid, role, team, float(max(0.0, min(1.0, conf))), col, q.n)

    # ---- tracks that cannot be judged -------------------------------------------------------------------------------
    judged: list[_Prep] = []
    for q in preps:
        if q.median is None or q.n < p.min_samples:
            put(q, "unknown", "unknown", 0.0)
        elif q.in_pitch_frac is not None and q.in_pitch_frac < p.in_pitch_min:
            put(q, "other", "none", min(1.0, 1.0 - q.in_pitch_frac) * _support(q.n, p))
        elif q.spread > p.max_spread:
            put(q, "unknown", "unknown", 0.0)
        else:
            judged.append(q)

    # ---- human-picked colours win ------------------------------------------------------------------------------------
    cands: list[tuple[str, str, np.ndarray]] = []  # (role, team, lab)
    for team, lab in sorted(kits.items()):
        cands.append(("player", team, lab))
    for team, lab in sorted(gks.items()):
        cands.append(("goalkeeper", team, lab))
    for lab in refs:
        cands.append(("referee", "none", lab))
    rest: list[_Prep] = []
    for q in judged:
        if not cands:
            rest.append(q)
            continue
        d = np.array([np.linalg.norm(q.median - c[2]) for c in cands])
        i = int(d.argmin())
        if d[i] > p.ref_radius:
            rest.append(q)
            continue
        kind = (cands[i][0], cands[i][1])
        other = [d[j] for j, c in enumerate(cands) if (c[0], c[1]) != kind]
        margin = 1.0 if not other else (min(other) - d[i]) / max(min(other) + d[i], 1e-9)
        votes = np.array([[np.linalg.norm(s - c[2]) for c in cands] for s in q.colours])
        vote = float(np.mean([(cands[int(r.argmin())][0], cands[int(r.argmin())][1]) == kind for r in votes]))
        if margin < p.min_margin or vote < p.min_vote:
            put(q, "unknown", "unknown", 0.0)
            continue
        put(q, kind[0], kind[1], margin * vote * _support(q.n, p) * max(0.0, 1.0 - d[i] / (2 * p.ref_radius)) * 2.0)

    # ---- automatic two-team clustering for the rest -----------------------------------------------------------------
    cluster_set = rest
    done_ref_players = {q.tid for q in preps if q.tid in results and results[q.tid].role == "player"}
    centres = None
    r_out = p.outlier_floor
    valid = False
    if len(cluster_set) >= p.min_cluster_tracks or (len(kits) == 2):
        X = np.array([q.median for q in cluster_set]).reshape(-1, 3)
        w = np.array([q.weight for q in cluster_set])
        if len(kits) == 2:
            centres = np.vstack([kits["a"], kits["b"]])
            # refine from the tracks the human colours already claimed
            for k, team in enumerate(("a", "b")):
                m = [q for q in judged if q.tid in done_ref_players and results[q.tid].team == team]
                if m:
                    centres[k] = np.average([q.median for q in m], axis=0, weights=[q.weight for q in m])
            r_out = p.ref_radius
            valid = True
            names = ["a", "b"]
        elif len(kits) == 1 and len(cluster_set) >= 2:
            # one human kit colour: it is team T's centre (refined from the tracks it claimed); the other team's centre
            # starts at the far half of the remaining tracks, then both are refit together
            (only_team, only_lab), = kits.items()
            claimed = [q for q in judged if q.tid in done_ref_players and results[q.tid].team == only_team]
            c_t = np.average([q.median for q in claimed], axis=0, weights=[q.weight for q in claimed]) if claimed else only_lab
            dist = np.linalg.norm(X - c_t, axis=1)
            far = dist >= np.median(dist)
            c_o = np.average(X[far], axis=0, weights=w[far])
            X_all = np.vstack([X] + [q.median[None, :] for q in claimed])
            w_all = np.concatenate([w, [q.weight for q in claimed]])
            centres, r_out = _fit_centres(X_all, w_all, p, np.vstack([c_t, c_o]))
            sep, ratio = _separation(centres, X_all, w_all, r_out)
            valid = sep >= p.min_centre_sep and ratio >= p.min_sep_ratio
            names = [only_team, "b" if only_team == "a" else "a"]
        elif len(cluster_set) >= p.min_cluster_tracks and len(np.unique(X, axis=0)) >= 2:
            centres, r_out = _fit_centres(X, w, p, None)
            sep, ratio = _separation(centres, X, w, r_out)
            valid = sep >= p.min_centre_sep and ratio >= p.min_sep_ratio
            bright = 0 if p.space == "lab" else 2  # L in CIELAB, v in the HSV feature
            order = np.argsort(-centres[:, bright], kind="stable")  # team "a" = the lighter kit
            centres = centres[order]
            names = ["a", "b"]
    if not valid or centres is None:
        for q in rest:
            put(q, "unknown", "unknown", 0.0)
        return [results[q.tid] for q in preps]

    # ---- x range actually played, for the goal-end rule ---------------------------------------------------------------
    xs = [q.foot_x for q in judged if len(q.foot_x)]
    xs_all = np.concatenate(xs) if xs else np.zeros(0)
    if len(xs_all) >= 10:
        x_lo, x_hi = float(np.percentile(xs_all, 1)), float(np.percentile(xs_all, 99))
    else:
        x_lo, x_hi = 0.0, 0.0
    span = x_hi - x_lo

    assigned: list[tuple[_Prep, str, str, float]] = []
    outliers: list[_Prep] = []
    for q in rest:
        d = np.linalg.norm(centres - q.median, axis=1)
        near = int(d.argmin())
        far = 1 - near
        if d[near] > r_out:
            # far from both team centres. If most of its samples are close to a team centre the track is a mixture
            # (id switch between players of both teams), not a referee/keeper in a different colour: stay unknown.
            sample_near = np.linalg.norm(q.colours[:, None, :] - centres[None, :, :], axis=2).min(axis=1)
            if float(np.mean(sample_near <= r_out)) >= 0.5:
                put(q, "unknown", "unknown", 0.0)
            else:
                outliers.append(q)
            continue
        margin = (d[far] - d[near]) / max(d[far] + d[near], 1e-9)
        sample_d = np.linalg.norm(q.colours[:, None, :] - centres[None, :, :], axis=2)
        vote = float(np.mean(sample_d.argmin(axis=1) == near))
        if margin < p.min_margin or vote < p.min_vote:
            assigned.append((q, "player", "unknown", 0.0))
            continue
        conf = margin * vote * _support(q.n, p)
        assigned.append((q, "player", names[near], conf))
    for q, role, team, conf in assigned:
        put(q, role, team, conf)

    # special tracks: group by colour, then decide per group (a keeper's fragments, the referee's fragments)
    groups: list[dict[str, Any]] = []
    total_weight = sum(q.weight for q in judged)
    for q in sorted(outliers, key=lambda z: (-z.weight, z.tid)):
        if q.in_pitch_frac is not None and q.in_pitch_frac < p.in_pitch_min:
            put(q, "other", "none", 0.5 * _support(q.n, p))
            continue
        best, best_d = None, p.group_radius
        for g in groups:
            dd = float(np.linalg.norm(g["centre"] - q.median))
            if dd <= best_d:
                best, best_d = g, dd
        if best is None:
            groups.append({"centre": q.median.copy(), "members": [q], "w": q.weight})
        else:
            best["members"].append(q)
            best["centre"] = (best["centre"] * best["w"] + q.median * q.weight) / (best["w"] + q.weight)
            best["w"] += q.weight
    for g in groups:
        members: list[_Prep] = g["members"]
        total = sum(m.n for m in members)
        if span > 0 and total > 0:
            rel = np.concatenate([(m.foot_x - x_lo) / span for m in members])
            end_share = float(np.mean((rel <= p.end_zone) | (rel >= 1.0 - p.end_zone)))
            x_std = float(np.std(rel))
            x_mean = float(np.mean(rel))
        else:
            end_share, x_std, x_mean = 0.0, 0.0, 0.5
        if span <= 0 or total < p.min_group_samples:
            kind = "unknown"
        elif end_share >= p.end_frac_min:
            kind = "goalkeeper"
        elif x_std >= p.referee_std_min:
            # covers a wide stretch of the pitch like play does; but a referee (plus linesmen) is only a few people:
            # a colour group with a big share of all the weight is a lighting split or third colour mode of a team
            kind = "referee" if g["w"] / max(total_weight, 1e-9) <= p.max_referee_share else "unknown"
        elif abs(x_mean - 0.5) >= p.half_offset:
            kind = "goalkeeper"  # narrow footprint away from the middle: a keeper
        else:
            kind = "other"  # narrow footprint in the middle: staff or an official standing on the line
        # when unsure the choice leans away from `referee`, because only referee tracks are cut from the statistics
        for q in members:
            near_group = float(np.mean(np.linalg.norm(q.colours - g["centre"], axis=1) <= p.group_radius * 1.5))
            support = _support(q.n, p)
            if kind == "unknown" or near_group < p.min_vote:
                put(q, "unknown", "unknown", 0.0)
            elif kind == "goalkeeper":
                # the keeper's team is only named from a human-picked goalkeeper colour (handled above); a guess from
                # which side the teams play on was no better than chance on a 4-minute clip
                put(q, "goalkeeper", "unknown", 0.7 * support * near_group)
            elif kind == "other":
                put(q, "other", "none", 0.7 * support * near_group)
            elif near_group < p.referee_min_vote:
                put(q, "unknown", "unknown", 0.0)  # partly another colour: id switch to a player, so not cut as a referee
            else:
                put(q, "referee", "none", 0.9 * support * near_group)
    return [results[q.tid] for q in preps]
