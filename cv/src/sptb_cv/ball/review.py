"""T17a: ball-label seeding, time-based split, review sheets and answer -> label conversion.

Seeds come from the SoccerTrack v2 ``ball/`` track (pitch metres, 1-based frame numbers, reconstructed by
interpolating between events, so NOT a measurement; F-25). They are projected into the panorama with the
T16p cylinder camera model and only used to place a review crop. A seed is a proposal, never a label.

Conventions
-----------
* ``npz_frame`` is the 1-based number in the ``ball/`` file (same numbering as the GSR file); the video frame
  index (0-based, what ``CAP_PROP_POS_FRAMES`` / ``label_ball.py`` use) is ``npz_frame - 1`` (T16b alignment).
* Crop coordinates (``cx``, ``cy``) are in crop pixels *before* up-scaling, origin = top-left corner of the
  crop, so full-frame ``x = x0 + cx``. The same convention is used by the review sheets and the answers.
* ``unclear`` (and any frame without an answer) stays UNKNOWN (MASTER invariant 1).
"""

from __future__ import annotations

import csv
import json
import math
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Sequence

import numpy as np

CROP = 160  # crop edge in source pixels
SCALE = 3  # sheet up-scale
SPLITS = ("train", "val", "test")
CONFIRMED_BY = "AI (Claude)"  # F-41


# ------------------------------------------------------------------------------------------ coordinates


def crop_origin(seed_x: float, seed_y: float, frame_w: int, frame_h: int, size: int = CROP) -> tuple[int, int]:
    """Top-left corner of a ``size`` square crop centred on the seed, clamped to stay inside the frame."""
    x0 = int(round(seed_x - size / 2.0))
    y0 = int(round(seed_y - size / 2.0))
    x0 = min(max(0, x0), max(0, frame_w - size))
    y0 = min(max(0, y0), max(0, frame_h - size))
    return x0, y0


def tile_to_full(cx: float, cy: float, x0: float, y0: float, scale: float = 1.0) -> tuple[float, float]:
    """Point in a tile/crop (pixels of the tile, optionally up-scaled by ``scale``) -> full-frame pixels."""
    return x0 + cx / scale, y0 + cy / scale


def full_to_tile(x: float, y: float, x0: float, y0: float, scale: float = 1.0) -> tuple[float, float]:
    """Full-frame pixel -> tile pixel (times ``scale``)."""
    return (x - x0) * scale, (y - y0) * scale


# ------------------------------------------------------------------------------------------ answers


@dataclass(frozen=True)
class Answer:
    kind: str  # ok | moved | not_visible | unclear
    cx: float | None = None
    cy: float | None = None


@dataclass(frozen=True)
class LabelRow:
    """One reference-label row for the full frame; ``visible=False`` has no position."""

    frame: int
    visible: bool
    x: float | None = None
    y: float | None = None


def parse_answer(text: str, crop_size: int = CROP) -> Answer:
    """Parse ``ok`` | ``moved x y`` | ``not_visible`` | ``unclear`` (case-insensitive; x y in crop pixels).

    Raises ``ValueError`` for anything else (so a typo is never silently turned into a label), including a
    ``moved`` position outside the crop.
    """
    parts = text.strip().replace(",", " ").split()
    if not parts:
        raise ValueError("empty answer")
    kind = parts[0].lower()
    if kind in ("ok", "not_visible", "unclear"):
        if len(parts) != 1:
            raise ValueError(f"'{kind}' takes no coordinates: {text!r}")
        return Answer(kind)
    if kind == "moved":
        if len(parts) != 3:
            raise ValueError(f"'moved' needs exactly x y: {text!r}")
        try:
            cx, cy = float(parts[1]), float(parts[2])
        except ValueError as exc:
            raise ValueError(f"bad coordinates in {text!r}") from exc
        if not (math.isfinite(cx) and math.isfinite(cy)):
            raise ValueError(f"non-finite coordinates in {text!r}")
        if not (0.0 <= cx <= crop_size and 0.0 <= cy <= crop_size):
            raise ValueError(f"moved position outside the {crop_size}px crop: {text!r}")
        return Answer("moved", cx, cy)
    raise ValueError(f"unknown answer {text!r}")


def answer_to_label(
    answer: Answer, frame: int, seed_x: float, seed_y: float, x0: float, y0: float
) -> LabelRow | None:
    """Reviewer answer -> label row, or ``None`` (UNKNOWN) for ``unclear``.

    ``ok`` keeps the seed point (the reviewer judged it within ~3 px); ``moved`` converts the crop point to
    full-frame pixels; ``not_visible`` is a looked-at frame without a ball.
    """
    if answer.kind == "ok":
        return LabelRow(frame, True, float(seed_x), float(seed_y))
    if answer.kind == "moved":
        assert answer.cx is not None and answer.cy is not None
        x, y = tile_to_full(answer.cx, answer.cy, x0, y0)
        return LabelRow(frame, True, x, y)
    if answer.kind == "not_visible":
        return LabelRow(frame, False)
    if answer.kind == "unclear":
        return None
    raise ValueError(f"unknown answer kind {answer.kind!r}")


# ------------------------------------------------------------------------------------------ time split


def split_by_time(
    n_frames: int,
    fps: float,
    fractions: Sequence[float] = (0.55, 0.15, 0.30),
    n_segments: int = 20,
    gap_seconds: float = 10.0,
    seed: int = 0,
) -> np.ndarray:
    """Per-frame split id (0 train, 1 val, 2 test, -1 gap) from contiguous time segments.

    The timeline is cut into ``n_segments`` equal contiguous segments, each assigned wholly to one split
    (counts follow ``fractions``, order shuffled by ``seed``). Around every boundary between two *different*
    splits ``gap_seconds`` is left unused (half on each side) so frames of different splits are always at
    least ``gap_seconds`` apart. Adjacent consecutive frames therefore never straddle two splits.
    """
    if n_frames <= 0 or n_segments < 3 or abs(sum(fractions) - 1.0) > 1e-9:
        raise ValueError("bad split arguments")
    raw = np.asarray(fractions, dtype=np.float64) * n_segments
    counts = np.floor(raw).astype(int)
    for i in np.argsort(-(raw - counts), kind="stable")[: n_segments - counts.sum()]:
        counts[i] += 1
    if (counts < 1).any():
        raise ValueError("every split needs at least one segment")
    order = np.repeat(np.arange(len(fractions)), counts)
    np.random.default_rng(seed).shuffle(order)
    edges = np.linspace(0, n_frames, n_segments + 1)
    seg = np.minimum((np.arange(n_frames) * n_segments) // n_frames, n_segments - 1)
    out = order[seg].astype(np.int8)
    half = int(math.ceil(gap_seconds * fps / 2.0))
    for k in range(1, n_segments):
        if order[k - 1] != order[k]:
            b = int(round(edges[k]))
            out[max(0, b - half) : min(n_frames, b + half)] = -1
    return out


def check_split_gap(frames: Sequence[int], split_ids: Sequence[int], fps: float, min_gap_seconds: float = 10.0) -> float:
    """Smallest time distance (s) between frames of different splits; ``inf`` with a single split.

    Raises ``AssertionError`` if it is below ``min_gap_seconds``.
    """
    f = np.asarray(frames, dtype=np.int64)
    s = np.asarray(split_ids)
    o = np.argsort(f, kind="stable")
    f, s = f[o], s[o]
    best = math.inf
    # nearest different-split neighbour in time: scan sorted list once per split pair via adjacency of runs
    for sid in np.unique(s):
        mine, other = f[s == sid], f[s != sid]
        if len(mine) == 0 or len(other) == 0:
            continue
        idx = np.searchsorted(other, mine)
        left = np.where(idx > 0, mine - other[np.maximum(idx - 1, 0)], np.iinfo(np.int64).max)
        right = np.where(idx < len(other), other[np.minimum(idx, len(other) - 1)] - mine, np.iinfo(np.int64).max)
        best = min(best, float(np.minimum(left, right).min()) / fps)
    assert best >= min_gap_seconds, f"frames of different splits only {best:.2f}s apart"
    return best


# ------------------------------------------------------------------------------------------ projection


def project_cylinder(params: Sequence[float], size: tuple[int, int], pitch_xy: np.ndarray) -> np.ndarray:
    """Pitch metres (n, 2) -> panorama pixels (n, 2) with the T16p cylinder model.

    ``params`` = 8 homography numbers (row-major, last element fixed at 1) followed by ``[f, cy]``; ``size`` =
    (width, height); ``cx`` is the image centre (``cx = width / 2``). Same maths as ``Model.forward`` in
    ``cv/tools/t16p_panorama.py`` (``phaseA_S19.json`` -> ``models.cylinder.params``).
    """
    p = np.atleast_2d(np.asarray(pitch_xy, dtype=np.float64))
    hm = np.append(np.asarray(params[:8], dtype=np.float64), 1.0).reshape(3, 3)
    f, cy = float(params[8]), float(params[9])
    q = np.c_[p, np.ones(len(p))] @ hm.T
    plane = q[:, :2] / q[:, 2:3]
    x, y = plane[:, 0], plane[:, 1]
    return np.c_[size[0] / 2.0 + f * np.arctan(x / f), cy + f * y / np.hypot(x, f)]


def load_cylinder_params(report_json: Path) -> list[float]:
    d = json.loads(Path(report_json).read_text(encoding="utf-8"))
    return [float(v) for v in d["models"]["cylinder"]["params"]]


# ------------------------------------------------------------------------------------------ sampling


def _spaced_pick(
    cands: np.ndarray, k: int, rng: np.random.Generator, chosen: list[int], min_gap: int
) -> list[int]:
    """Up to ``k`` frames from ``cands`` (random order), at least ``min_gap`` frames from ``chosen`` and each other."""
    taken = np.asarray(sorted(chosen), dtype=np.int64)
    out: list[int] = []
    for f in rng.permutation(cands):
        if len(out) >= k:
            break
        if len(taken):
            i = np.searchsorted(taken, f)
            if (i > 0 and f - taken[i - 1] < min_gap) or (i < len(taken) and taken[i] - f < min_gap):
                continue
        out.append(int(f))
        taken = np.insert(taken, np.searchsorted(taken, f), f)
    return out


STRATUM_SHARE = {"uniform": 0.50, "near_player": 0.20, "edge": 0.15, "status3": 0.15}


def stratified_sample(
    eligible: np.ndarray,
    split_of: np.ndarray,
    strata: dict[str, np.ndarray],
    total: int,
    fractions: Sequence[float],
    seed: int,
    min_gap_frames: int = 25,
    exclude: Iterable[int] = (),
    shares: dict[str, float] | None = None,
) -> list[tuple[int, str]]:
    """Pick about ``total`` frames, split quotas = ``fractions``; returns sorted ``(frame, stratum)``.

    ``eligible``: boolean mask of frames that may be used (split label >= 0, seed inside the picture...).
    ``strata``: name -> boolean mask (``uniform`` should be all True). Within each split each stratum gets its
    share (``shares`` or ``STRATUM_SHARE``); a shortfall is filled from ``uniform``. Chosen frames are
    >= ``min_gap_frames`` apart and from every frame in ``exclude`` (e.g. an earlier review round).
    """
    rng = np.random.default_rng(seed)
    shares = STRATUM_SHARE if shares is None else shares
    excluded = [int(f) for f in exclude]
    out: list[tuple[int, str]] = []
    for sid, frac in enumerate(fractions):
        quota = int(round(total * frac))
        in_split = eligible & (split_of == sid)
        chosen: list[int] = list(excluded)
        picked: list[tuple[int, str]] = []
        for name, share in shares.items():
            if name == "uniform" or name not in strata:
                continue
            cand = np.flatnonzero(in_split & strata[name])
            got = _spaced_pick(cand, int(round(quota * share)), rng, chosen, min_gap_frames)
            chosen += got
            picked += [(f, name) for f in got]
        cand = np.flatnonzero(in_split & strata.get("uniform", np.ones_like(in_split)))
        got = _spaced_pick(cand, quota - len(picked), rng, chosen, min_gap_frames)
        picked += [(f, "uniform") for f in got]
        out += picked
    return sorted(out)


# ------------------------------------------------------------------------------------------ rendering

SHEET_COLS = 2  # pairs per row
SHEET_ROWS = 3
GAP = 12
CAPTION_H = 26


def sheet_ids(n_sheets: int) -> list[str]:
    return [f"S{i + 1:03d}" for i in range(n_sheets)]


def _ticks(img: np.ndarray, crop_size: int, scale: int) -> None:
    """Coordinate ticks every 20 crop px on the top and left border so a position can be read off in crop pixels."""
    import cv2

    for t in range(0, crop_size + 1, 20):
        u = t * scale
        cv2.line(img, (u, 0), (u, 8), (0, 255, 255), 1)
        cv2.line(img, (0, u), (8, u), (0, 255, 255), 1)
        if 0 < t < crop_size:
            cv2.putText(img, str(t), (u + 2, 20), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (0, 255, 255), 1, cv2.LINE_AA)
            cv2.putText(img, str(t), (10, u + 4), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (0, 255, 255), 1, cv2.LINE_AA)


def render_pair(crop_bgr: np.ndarray, seed_cx: float, seed_cy: float, scale: int = SCALE) -> np.ndarray:
    """Marked crop | clean crop, each up-scaled (cubic), coordinate ticks on both.

    The marker is a small ring plus a dot with a gap in the middle (the ball itself stays visible).
    """
    import cv2

    size = crop_bgr.shape[0]
    big = cv2.resize(crop_bgr, (size * scale, size * scale), interpolation=cv2.INTER_CUBIC)
    clean = big.copy()
    marked = big.copy()
    cx, cy = int(round(seed_cx * scale)), int(round(seed_cy * scale))
    r = 7 * scale  # ring radius in sheet pixels (7 source px: larger than the ball, centre stays open)
    cv2.circle(marked, (cx, cy), r, (0, 0, 255), 1, cv2.LINE_AA)
    for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):  # four short ticks outside the ring
        cv2.line(marked, (cx + dx * (r + 2), cy + dy * (r + 2)), (cx + dx * (r + 10), cy + dy * (r + 10)),
                 (0, 0, 255), 1, cv2.LINE_AA)
    _ticks(marked, size, scale)
    _ticks(clean, size, scale)
    return np.hstack([marked, np.full((marked.shape[0], GAP, 3), 40, np.uint8), clean])


def render_sheet(pairs: Sequence[np.ndarray], captions: Sequence[str], cols: int = SHEET_COLS) -> np.ndarray:
    """Grid of ``render_pair`` images, each captioned with its anonymous id only (e.g. ``S007-3``)."""
    import cv2

    ph, pw = pairs[0].shape[:2]
    rows = int(math.ceil(len(pairs) / cols))
    canvas = np.full((rows * (ph + CAPTION_H + GAP), cols * (pw + GAP), 3), 25, np.uint8)
    for i, (pair, cap) in enumerate(zip(pairs, captions)):
        r, c = divmod(i, cols)
        y = r * (ph + CAPTION_H + GAP)
        x = c * (pw + GAP)
        cv2.putText(canvas, cap, (x + 4, y + 19), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (255, 255, 255), 2, cv2.LINE_AA)
        canvas[y + CAPTION_H : y + CAPTION_H + ph, x : x + pw] = pair
    return canvas


KEY_HEADER = (
    "sheet_id", "slot", "video_frame", "npz_frame", "crop_x0", "crop_y0", "crop_size",
    "seed_x", "seed_y", "seed_cx", "seed_cy", "split", "stratum", "ball_status",
)


def write_key(path: Path, rows: Iterable[dict], header: Sequence[str] = KEY_HEADER) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(header))
        w.writeheader()
        for r in rows:
            w.writerow({k: r[k] for k in header})


ANSWER_HEADER = ("sheet_id", "frame_slot", "answer", "note")

INSTRUCTIONS = """# Ball review sheets: how to answer

Each sheet image holds up to {per_sheet} numbered frames, captioned `<sheet>-<slot>` (for example `S007-3`).
Every frame shows the same {crop} x {crop} px crop of a football match panorama twice, up-scaled {scale}x:
LEFT has a red ring with a gap in the middle around a *proposed* ball position, RIGHT is the same crop with no
marker. Yellow ticks on the top and left border give crop pixel coordinates every 20 px (numbers are in crop
pixels, before up-scaling; origin = top-left corner of the crop, x to the right, y down).

The proposed position is only a guess made from a reconstructed ball track (it can be several metres off, and
the ball is often outside the ring or even outside the crop). Judge the ball from the picture, not from the marker.

## Answer per frame (one row per `sheet_id,frame_slot` in the answers file)

| answer | meaning |
|---|---|
| `ok` | the ball is at the centre of the red ring (within about 3 px) |
| `moved X Y` | the ball is visible elsewhere in this crop; X Y = its centre in crop pixels (0..{crop}), e.g. `moved 53 71` |
| `not_visible` | the ball is not in the crop because it is hidden (by a player, out of the picture, off the pitch) |
| `unclear` | you cannot tell: no ball-like object found, several candidates, too blurry, or unsure |

Rules: when in doubt use `unclear` (it is ignored, never counted as "no ball"). Use `not_visible` only when you
are sure no ball is in the crop. Do not guess a position. The `note` column is optional free text (keep it
short, no commas or quote them).
{extra}
The `key` folder (frame numbers, crop origins) is not part of the review.
"""

ROUND2_EXTRA = """
## Extra notes for this round

* A **spare ball** that is not the ball in play (lying beside the pitch, near a goal, in a bag): answer
  `unclear` with note `spare`. Never give a position for it.
* An **airborne ball** (in the air, above players): answer `moved X Y` with its centre and note `airborne`.
* A **held ball** (in a player's hands for a throw-in, being picked up or carried): answer `moved X Y` with its
  centre and note `held`.
* The crops are larger now ({crop} x {crop}); some frames are shown again because the first, smaller crop did not
  contain a clear ball. Answer each one on its own merits.
"""


def write_instructions(path: Path, per_sheet: int, scale: int = SCALE, crop: int = CROP, round2: bool = False) -> None:
    extra = ROUND2_EXTRA.format(crop=crop) if round2 else ""
    path.write_text(INSTRUCTIONS.format(per_sheet=per_sheet, scale=scale, crop=crop, extra=extra), encoding="utf-8")


def write_answer_template(path: Path, rows: Iterable[tuple[str, int]]) -> None:
    with path.open("w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(ANSWER_HEADER)
        for sheet, slot in rows:
            w.writerow([sheet, slot, "", ""])


# ------------------------------------------------------------------------------------------ answers -> label CSV

LABEL_HEADER = (
    "frame", "x", "y", "visible", "confirmed_by", "seed_source", "answer", "review_round", "tag", "split",
    "crop_x0", "crop_y0", "crop_size",  # the region the reviewer looked at (needed for not_visible rows: no x,y)
)
SEED_SOURCE = "soccertrack-v2 ball/117093_1st_ball.npz seed (T16p S19 cylinder projection); position set by reviewer"
TAGS = ("airborne", "held", "spare")


def tag_from_note(note: str) -> str:
    """``airborne`` / ``held`` / ``spare`` if the reviewer's free-text note says so (``in air`` counts as airborne), else empty."""
    low = (note or "").lower()
    for t in TAGS:
        if t in low:
            return t
    return "airborne" if "in air" in low or "in the air" in low else ""


def read_csv_rows(path: Path | str) -> list[dict]:
    with Path(path).open("r", newline="", encoding="utf-8-sig") as fh:
        return list(csv.DictReader(fh))


def build_label_rows(
    answers: Iterable[dict], key_rows: Iterable[dict], review_round: int
) -> tuple[list[dict], dict[tuple[str, str], int]]:
    """Reviewer answers + key -> reference-label rows (full-frame pixels) and counts ``{(split, kind): n}``.

    ``unclear`` and blank answers produce NO row (UNKNOWN, MASTER invariant 1) but are counted (``unclear`` /
    ``blank``); so is any confirmed answer whose note says ``spare`` (``excluded_spare_note``: ambiguous which ball). A malformed answer, an answer without a key row, or a duplicated (sheet, slot) raises
    ``ValueError``: nothing is guessed. ``confirmed_by`` is always ``AI (Claude)`` (F-41).
    """
    key = {(k["sheet_id"], str(k["slot"])): k for k in key_rows}
    seen: set[tuple[str, str]] = set()
    rows: list[dict] = []
    stats: dict[tuple[str, str], int] = {}
    for a in answers:
        ident = (a["sheet_id"].strip(), str(a["frame_slot"]).strip())
        if ident in seen:
            raise ValueError(f"duplicate answer for {ident}")
        seen.add(ident)
        if ident not in key:
            raise ValueError(f"answer for {ident} has no key row")
        k = key[ident]
        split = k["split"]
        text = (a.get("answer") or "").strip()
        if not text:
            stats[(split, "blank")] = stats.get((split, "blank"), 0) + 1
            continue
        try:
            ans = parse_answer(text, crop_size=int(k["crop_size"]))
        except ValueError as exc:
            raise ValueError(f"{ident}: {exc}") from exc
        stats[(split, ans.kind)] = stats.get((split, ans.kind), 0) + 1
        lab = answer_to_label(ans, int(k["video_frame"]), float(k["seed_x"]), float(k["seed_y"]),
                              int(k["crop_x0"]), int(k["crop_y0"]))
        if lab is None:
            continue
        if tag_from_note(a.get("note", "")) == "spare":
            # the reviewer mentions a spare ball: the point may be the spare, not the ball in play -> UNKNOWN
            stats[(split, "excluded_spare_note")] = stats.get((split, "excluded_spare_note"), 0) + 1
            continue
        rows.append({
            "frame": lab.frame, "x": lab.x, "y": lab.y, "visible": int(lab.visible), "confirmed_by": CONFIRMED_BY,
            "seed_source": SEED_SOURCE, "answer": ans.kind, "review_round": review_round,
            "tag": tag_from_note(a.get("note", "")) if lab.visible else "", "split": split,
            "crop_x0": int(k["crop_x0"]), "crop_y0": int(k["crop_y0"]), "crop_size": int(k["crop_size"]),
        })
    return rows, stats


def merge_label_rounds(rounds: Sequence[Sequence[dict]]) -> list[dict]:
    """Merge label rows of several review rounds, sorted by frame; a later round's confirmed answer replaces an earlier one.

    A frame that is ``unclear`` in a later round has no row there, so an earlier confirmed answer stays.
    """
    by: dict[int, dict] = {}
    for rows in rounds:
        for r in rows:
            by[int(r["frame"])] = r
    return [by[f] for f in sorted(by)]


def write_label_csv(path: Path, rows: Sequence[dict]) -> None:
    """Atomic write of the label CSV (``frame,x,y,visible`` first, so ``LabelStore`` / ``read_labels_csv`` read it)."""
    import os

    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(path.suffix + ".tmp")
    with tmp.open("w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(LABEL_HEADER)
        for r in rows:
            vis = int(r["visible"])
            w.writerow([
                r["frame"], f"{r['x']:.2f}" if vis else "", f"{r['y']:.2f}" if vis else "", vis, r["confirmed_by"],
                r["seed_source"], r["answer"], r["review_round"], r["tag"], r["split"],
                r["crop_x0"], r["crop_y0"], r["crop_size"],
            ])
    os.replace(tmp, path)


# ------------------------------------------------------------------------------------------ seed context (shared by sheet tools)

EDGE_PX = 100  # "edge" stratum: seed within 100 px of the picture border ...
EDGE_M = 3.0  # ... or within 3 m of a pitch line (or outside it)
NEAR_PLAYER_M = 2.0


def persons_by_frame(pl: np.ndarray) -> dict[int, np.ndarray]:
    """GSR person rows -> {video frame index: (n, 2) pitch foot points}, one sort instead of a scan per frame."""
    o = np.argsort(pl[:, 0], kind="stable")
    pl = pl[o]
    cut = np.flatnonzero(np.diff(pl[:, 0])) + 1
    return {int(g[0, 0]): g[:, 7:9] for g in np.split(pl, cut)}


def seed_context(
    ball: dict, params: Sequence[float], size: tuple[int, int], players: np.ndarray | None
) -> dict[str, np.ndarray]:
    """Seed pixels (``px``), ball ``status``, validity and stratum masks for every video frame (index = npz frame - 1).

    Identical rules to ``cv/tools/t17a_review_sheets.py`` (round 1): placeholder rows (x = y = 0, status 0) and seeds
    outside the picture are not usable; ``edge`` / ``near_player`` / ``status3`` are the sampling strata.
    """
    w, h = size
    n = len(ball["frame"])
    pitch = np.c_[ball["x"], ball["y"]].astype(np.float64)
    px = project_cylinder(params, size, pitch)
    status = np.asarray(ball["status"]).astype(np.int16)
    placeholder = (ball["x"] == 0) & (ball["y"] == 0) & (status == 0)
    inside = (px[:, 0] >= 0) & (px[:, 0] < w) & (px[:, 1] >= 0) & (px[:, 1] < h)
    ok_seed = inside & ~placeholder
    img_edge = (px[:, 0] < EDGE_PX) | (px[:, 0] > w - EDGE_PX) | (px[:, 1] < EDGE_PX) | (px[:, 1] > h - EDGE_PX)
    pitch_edge = (np.abs(pitch[:, 0]) >= 52.5 - EDGE_M) | (np.abs(pitch[:, 1]) >= 34.0 - EDGE_M)
    near = np.zeros(n, bool)
    if players is not None:
        pl = players[np.isin(players[:, 1], (1, 2, 3))]
        for fr, q in persons_by_frame(pl).items():
            if fr < n:
                near[fr] = bool(np.hypot(q[:, 0] - pitch[fr, 0], q[:, 1] - pitch[fr, 1]).min() <= NEAR_PLAYER_M)
    return {"px": px, "status": status, "ok_seed": ok_seed, "edge": ok_seed & (img_edge | pitch_edge),
            "near_player": near, "status3": status == 3, "uniform": np.ones(n, bool)}
