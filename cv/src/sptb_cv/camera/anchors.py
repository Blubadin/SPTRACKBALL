"""Human anchors: image <-> pitch point correspondences for chosen frames (JSON `sptb-anchors-v1`).

An anchor is a set of >= 4 (not all collinear) clicks, each tied to a named pitch landmark. Everything in the file
comes from a human; no tool or model may create anchors (T30). Image coordinates are pixels of the full-resolution
(display-size) frame, origin top-left.
"""

from __future__ import annotations

import json
import math
from dataclasses import dataclass, field
from pathlib import Path

import numpy as np

from sptb_cv.camera.pitch_model import PitchSpec, landmarks

SCHEMA = "sptb-anchors-v1"
MIN_POINTS = 4
LANDMARK_TOLERANCE_M = 0.01


class AnchorError(ValueError):
    """The anchor file or an anchor is not usable."""


@dataclass
class Anchor:
    frame: int
    landmarks: list[str]
    image: list[tuple[float, float]]
    pitch: list[tuple[float, float]]
    note: str = ""

    def homography(self) -> tuple[np.ndarray, float, float]:
        from sptb_cv.camera.homography import anchor_homography

        return anchor_homography(np.asarray(self.image, dtype=float), np.asarray(self.pitch, dtype=float))


@dataclass
class AnchorSet:
    video: str
    frame_width: int
    frame_height: int
    pitch: PitchSpec
    anchors: list[Anchor] = field(default_factory=list)
    created_by: str = "human"

    def by_frame(self) -> dict[int, Anchor]:
        return {a.frame: a for a in self.anchors}


def _point(name: str, v, what: str) -> tuple[float, float]:
    if not isinstance(v, (list, tuple)) or len(v) != 2 or not all(isinstance(c, (int, float)) and not isinstance(c, bool) and math.isfinite(c) for c in v):
        raise AnchorError(f"{what} of landmark {name!r} must be [x, y] numbers, got {v!r}")
    return float(v[0]), float(v[1])


def parse_anchor_points(
    frame: int, points: list, spec: PitchSpec, width: int, height: int
) -> Anchor:
    lm = landmarks(spec)
    names: list[str] = []
    img: list[tuple[float, float]] = []
    pit: list[tuple[float, float]] = []
    for p in points:
        if not isinstance(p, dict) or "landmark" not in p:
            raise AnchorError(f"frame {frame}: each point needs landmark, image and pitch")
        name = p["landmark"]
        if name not in lm:
            raise AnchorError(f"frame {frame}: unknown landmark {name!r}")
        if name in names:
            raise AnchorError(f"frame {frame}: landmark {name!r} used twice")
        ip = _point(name, p.get("image"), "image")
        pp = _point(name, p.get("pitch"), "pitch")
        if not (0.0 <= ip[0] <= width and 0.0 <= ip[1] <= height):
            raise AnchorError(f"frame {frame}: image point of {name!r} {ip} is outside the {width}x{height} frame")
        if abs(pp[0] - lm[name][0]) > LANDMARK_TOLERANCE_M or abs(pp[1] - lm[name][1]) > LANDMARK_TOLERANCE_M:
            raise AnchorError(
                f"frame {frame}: pitch coordinate {pp} of {name!r} does not match the landmark {lm[name]} "
                f"for a {spec.length_m} x {spec.width_m} pitch"
            )
        names.append(name)
        img.append(ip)
        pit.append(pp)
    return Anchor(frame=frame, landmarks=names, image=img, pitch=pit)


def load_anchors(path: str | Path) -> AnchorSet:
    try:
        raw = json.loads(Path(path).read_text(encoding="utf-8-sig"))
    except (OSError, json.JSONDecodeError) as exc:
        raise AnchorError(f"cannot read anchors {path}: {exc}") from exc
    return parse_anchor_set(raw)


def parse_anchor_set(raw: dict) -> AnchorSet:
    from sptb_cv.camera.homography import HomographyError, homography_from_points

    if not isinstance(raw, dict) or raw.get("schema") != SCHEMA:
        raise AnchorError(f"anchors file must have schema {SCHEMA!r}")
    pit = raw.get("pitch") or {}
    try:
        spec = PitchSpec(float(pit["length_m"]), float(pit["width_m"]), str(pit.get("status", "assumed")))
        width, height = int(raw["frame_width"]), int(raw["frame_height"])
    except (KeyError, TypeError, ValueError) as exc:
        raise AnchorError(f"anchors file lacks pitch size or frame size: {exc}") from exc
    if spec.status not in ("assumed", "confirmed"):
        raise AnchorError("pitch.status must be 'assumed' or 'confirmed'")
    out = AnchorSet(video=str(raw.get("video", "")), frame_width=width, frame_height=height, pitch=spec,
                    created_by=str(raw.get("created_by", "human")))
    seen: set[int] = set()
    for a in raw.get("anchors", []):
        try:
            frame = int(a["frame"])
        except (KeyError, TypeError, ValueError) as exc:
            raise AnchorError(f"anchor without a frame number: {exc}") from exc
        if frame < 0 or frame in seen:
            raise AnchorError(f"anchor frame {frame} is negative or listed twice")
        seen.add(frame)
        anc = parse_anchor_points(frame, a.get("points", []), spec, width, height)
        anc.note = str(a.get("note", ""))
        if len(anc.image) < MIN_POINTS:
            raise AnchorError(f"frame {frame}: need at least {MIN_POINTS} points, got {len(anc.image)}")
        try:
            homography_from_points(np.asarray(anc.image), np.asarray(anc.pitch))
        except HomographyError as exc:
            raise AnchorError(f"frame {frame}: {exc}") from exc
        out.anchors.append(anc)
    out.anchors.sort(key=lambda x: x.frame)
    return out


def anchor_set_to_dict(s: AnchorSet) -> dict:
    return {
        "schema": SCHEMA,
        "created_by": s.created_by,
        "video": s.video,
        "frame_width": s.frame_width,
        "frame_height": s.frame_height,
        "pitch": s.pitch.as_dict(),
        "anchors": [
            {
                "frame": a.frame,
                "note": a.note,
                "points": [
                    {"landmark": n, "image": [float(i[0]), float(i[1])], "pitch": [float(p[0]), float(p[1])]}
                    for n, i, p in zip(a.landmarks, a.image, a.pitch)
                ],
            }
            for a in sorted(s.anchors, key=lambda x: x.frame)
        ],
    }


def save_anchors(path: str | Path, s: AnchorSet) -> None:
    p = Path(path)
    p.parent.mkdir(parents=True, exist_ok=True)
    tmp = p.with_suffix(p.suffix + ".tmp")
    tmp.write_text(json.dumps(anchor_set_to_dict(s), indent=2) + "\n", encoding="utf-8")
    tmp.replace(p)
