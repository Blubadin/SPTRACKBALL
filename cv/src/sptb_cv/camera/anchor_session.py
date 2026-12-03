"""Logic behind `cv/tools/calib_anchor.py` (no GUI): collecting human clicks, saving them, scoring check clicks.

Nothing here creates a point by itself: every image point comes from a click (a call to `add_click`) made by a person.
"""

from __future__ import annotations

import json
from dataclasses import dataclass, field
from pathlib import Path

import numpy as np

from sptb_cv.camera.anchors import (
    MIN_POINTS,
    SCHEMA,
    Anchor,
    AnchorError,
    AnchorSet,
    load_anchors,
    save_anchors,
)
from sptb_cv.camera.homography import HomographyError, apply_h, homography_from_points
from sptb_cv.camera.pitch_model import PitchSpec, landmarks, model_polylines

CHECK_SCHEMA = "sptb-checks-v1"


class AnchorSession:
    """Clicks per frame -> `AnchorSet` JSON (autosaved after every change)."""

    def __init__(self, path: Path, video: str, frame_size: tuple[int, int], spec: PitchSpec, orientation_note: str = "") -> None:
        self.path = Path(path)
        self.spec = spec
        self.landmarks = landmarks(spec)
        self.frame_size = frame_size
        self.orientation_note = orientation_note
        self.video = video
        self.clicks: dict[int, dict[str, tuple[float, float]]] = {}
        self.notes: dict[int, str] = {}
        if self.path.is_file():
            s = load_anchors(self.path)
            if (s.frame_width, s.frame_height) != tuple(frame_size):
                raise AnchorError(f"{self.path} was made for {s.frame_width}x{s.frame_height}, video is {frame_size}")
            if (s.pitch.length_m, s.pitch.width_m) != (spec.length_m, spec.width_m):
                raise AnchorError(f"{self.path} uses a {s.pitch.length_m}x{s.pitch.width_m} pitch, not {spec.length_m}x{spec.width_m}")
            self.spec = s.pitch
            for a in s.anchors:
                self.clicks[a.frame] = dict(zip(a.landmarks, a.image))
                self.notes[a.frame] = a.note

    def add_click(self, frame: int, landmark: str, xy: tuple[float, float]) -> None:
        if landmark not in self.landmarks:
            raise AnchorError(f"unknown landmark {landmark!r}")
        w, h = self.frame_size
        if not (0 <= xy[0] <= w and 0 <= xy[1] <= h):
            raise AnchorError(f"click {xy} is outside the {w}x{h} frame")
        self.clicks.setdefault(frame, {})[landmark] = (float(xy[0]), float(xy[1]))
        self.save()

    def remove_click(self, frame: int, landmark: str) -> None:
        self.clicks.get(frame, {}).pop(landmark, None)
        if frame in self.clicks and not self.clicks[frame]:
            del self.clicks[frame]
        self.save()

    def remove_nearest(self, frame: int, xy: tuple[float, float], max_px: float = 25.0) -> str | None:
        pts = self.clicks.get(frame, {})
        if not pts:
            return None
        name = min(pts, key=lambda n: (pts[n][0] - xy[0]) ** 2 + (pts[n][1] - xy[1]) ** 2)
        if np.hypot(pts[name][0] - xy[0], pts[name][1] - xy[1]) > max_px:
            return None
        self.remove_click(frame, name)
        return name

    def points(self, frame: int) -> dict[str, tuple[float, float]]:
        return dict(self.clicks.get(frame, {}))

    def homography(self, frame: int) -> tuple[np.ndarray, float, float] | None:
        """(H image -> pitch, rms error in metres, rms back-projection in px), or None while < 4 usable points."""
        pts = self.clicks.get(frame, {})
        if len(pts) < MIN_POINTS:
            return None
        names = list(pts)
        a = Anchor(frame, names, [pts[n] for n in names], [self.landmarks[n] for n in names])
        try:
            return a.homography()
        except AnchorError:
            return None

    def frame_status(self, frame: int) -> str:
        n = len(self.clicks.get(frame, {}))
        if n == 0:
            return "no points"
        if n < MIN_POINTS:
            return f"{n} points (need {MIN_POINTS})"
        return "ok" if self.homography(frame) is not None else f"{n} points but collinear"

    def valid_frames(self) -> list[int]:
        return sorted(f for f in self.clicks if self.homography(f) is not None)

    def to_set(self) -> AnchorSet:
        anchors = []
        for f in self.valid_frames():
            pts = self.clicks[f]
            names = list(pts)
            anchors.append(Anchor(f, names, [pts[n] for n in names], [self.landmarks[n] for n in names], self.notes.get(f, "")))
        s = AnchorSet(video=self.video, frame_width=self.frame_size[0], frame_height=self.frame_size[1], pitch=self.spec, anchors=anchors)
        return s

    def save(self) -> None:
        s = self.to_set()
        save_anchors(self.path, s)
        if self.orientation_note:
            raw = json.loads(self.path.read_text(encoding="utf-8"))
            raw["orientation_note"] = self.orientation_note
            self.path.write_text(json.dumps(raw, indent=2) + "\n", encoding="utf-8")

    def overlay_lines(self, frame: int, step_m: float = 0.5) -> list[np.ndarray]:
        """Pitch lines projected into the image with the current clicks (for the human to judge the fit)."""
        h = self.homography(frame)
        if h is None:
            return []
        hinv = np.linalg.inv(h[0])
        out = []
        for pl in model_polylines(self.spec, step_m).values():
            xy = apply_h(hinv, pl)
            out.append(xy)
        return out


def sample_check_frames(first: int, last: int, n: int, seed: int, exclude: set[int] | None = None, spare: int = 2) -> list[int]:
    """Fixed-seed candidate frames for the accuracy check: `spare` x n candidates (the person may skip non-pitch
    views), sorted. The first n un-skipped ones are the check set."""
    pool = np.arange(first, last + 1)
    if exclude:
        pool = pool[~np.isin(pool, list(exclude))]
    rng = np.random.default_rng(seed)
    k = min(len(pool), n * spare)
    return sorted(int(v) for v in rng.choice(pool, size=k, replace=False))


@dataclass
class CheckSession:
    path: Path
    video: str
    frame_size: tuple[int, int]
    spec: PitchSpec
    seed: int
    candidates: list[int]
    n_wanted: int
    clicks: dict[int, dict[str, tuple[float, float]]] = field(default_factory=dict)
    skipped: set[int] = field(default_factory=set)

    def __post_init__(self) -> None:
        self.landmarks = landmarks(self.spec)
        self.path = Path(self.path)
        if self.path.is_file():
            raw = json.loads(self.path.read_text(encoding="utf-8"))
            if raw.get("schema") != CHECK_SCHEMA:
                raise AnchorError(f"{self.path} is not a {CHECK_SCHEMA} file")
            for c in raw.get("checks", []):
                self.clicks[int(c["frame"])] = {p["landmark"]: (float(p["image"][0]), float(p["image"][1])) for p in c["points"]}
            self.skipped = {int(x) for x in raw.get("skipped_frames", [])}

    def add_click(self, frame: int, landmark: str, xy: tuple[float, float]) -> None:
        if landmark not in self.landmarks:
            raise AnchorError(f"unknown landmark {landmark!r}")
        self.clicks.setdefault(frame, {})[landmark] = (float(xy[0]), float(xy[1]))
        self.skipped.discard(frame)
        self.save()

    def skip(self, frame: int) -> None:
        self.skipped.add(frame)
        self.clicks.pop(frame, None)
        self.save()

    def done_frames(self) -> list[int]:
        return sorted(f for f, p in self.clicks.items() if len(p) >= MIN_POINTS)

    def active_candidates(self) -> list[int]:
        """The first `n_wanted` candidates that were not skipped."""
        return [f for f in self.candidates if f not in self.skipped][: self.n_wanted]

    def save(self) -> None:
        raw = {
            "schema": CHECK_SCHEMA,
            "created_by": "human",
            "video": self.video,
            "frame_width": self.frame_size[0],
            "frame_height": self.frame_size[1],
            "pitch": self.spec.as_dict(),
            "seed": self.seed,
            "candidate_frames": self.candidates,
            "skipped_frames": sorted(self.skipped),
            "checks": [
                {"frame": f, "points": [{"landmark": n, "image": [p[0], p[1]], "pitch": list(self.landmarks[n])} for n, p in self.clicks[f].items()]}
                for f in sorted(self.clicks) if len(self.clicks[f]) >= 1
            ],
        }
        self.path.parent.mkdir(parents=True, exist_ok=True)
        tmp = self.path.with_suffix(".tmp")
        tmp.write_text(json.dumps(raw, indent=2) + "\n", encoding="utf-8")
        tmp.replace(self.path)


def score_checks(checks_raw: dict, h_by_frame: dict[int, np.ndarray | None], anchor_frames: set[int] | None = None) -> dict:
    """Pitch error in metres of the run's homographies against human check clicks.

    `h_by_frame[f]` is the run's image -> pitch H (None = UNKNOWN: lost / not_pitch_view / frame not processed).
    Frames with < 4 points, anchor frames and UNKNOWN frames are not scored (UNKNOWN frames are counted separately).
    """
    if checks_raw.get("schema") != CHECK_SCHEMA:
        raise AnchorError(f"checks file must have schema {CHECK_SCHEMA!r}")
    per_point: list[float] = []
    per_frame: list[dict] = []
    unknown = 0
    skipped_anchor = 0
    short = 0
    for c in checks_raw.get("checks", []):
        f = int(c["frame"])
        pts = c["points"]
        if len(pts) < MIN_POINTS:
            short += 1
            continue
        if anchor_frames and f in anchor_frames:
            skipped_anchor += 1
            continue
        h = h_by_frame.get(f)
        if h is None:
            unknown += 1
            per_frame.append({"frame": f, "unknown": True})
            continue
        img = np.array([p["image"] for p in pts], dtype=np.float64)
        pit = np.array([p["pitch"] for p in pts], dtype=np.float64)
        err = np.linalg.norm(apply_h(h, img) - pit, axis=1)
        per_point.extend(float(e) for e in err)
        per_frame.append({"frame": f, "n_points": len(pts), "mean_m": float(np.mean(err)), "max_m": float(np.max(err))})
    arr = np.asarray(per_point)
    scored = [p for p in per_frame if not p.get("unknown")]
    return {
        "frames_scored": len(scored),
        "frames_unknown": unknown,
        "frames_too_few_points": short,
        "frames_skipped_anchor": skipped_anchor,
        "points": int(len(arr)),
        "error_m": {
            "median": float(np.median(arr)) if len(arr) else None,
            "p90": float(np.percentile(arr, 90)) if len(arr) else None,
            "mean": float(np.mean(arr)) if len(arr) else None,
            "max": float(np.max(arr)) if len(arr) else None,
        },
        "per_frame": per_frame,
    }
