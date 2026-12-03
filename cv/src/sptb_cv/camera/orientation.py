"""One-time, per-video orientation file: which of the two half-turn solutions is G1 (domain-v1 section 3).

The pitch markings look the same after a half turn, so the automatic fit cannot know which goal is G1. A person
looks at one frame, sees the fit drawn twice (G1 marked at a different goal each time) and picks the right one; the
file stores the heading of the picked fit (direction of the image 'up' vector in pitch axes). The camera tracker
then picks, for every later automatic fit, the solution whose heading is within 90 degrees of that reference.
"""

from __future__ import annotations

import json
from pathlib import Path

SCHEMA = "sptb-orientation-v1"


class OrientationError(ValueError):
    pass


def save_orientation(path: str | Path, video: str, heading_deg: float, frame: int, choice: str, note: str = "") -> None:
    p = Path(path)
    p.parent.mkdir(parents=True, exist_ok=True)
    raw = {"schema": SCHEMA, "created_by": "human", "video": video, "heading_deg": float(heading_deg),
           "reference": {"frame": int(frame), "choice": choice, "note": note}}
    tmp = p.with_suffix(".tmp")
    tmp.write_text(json.dumps(raw, indent=2) + "\n", encoding="utf-8")
    tmp.replace(p)


def load_orientation(path: str | Path) -> float:
    try:
        raw = json.loads(Path(path).read_text(encoding="utf-8-sig"))
    except (OSError, json.JSONDecodeError) as exc:
        raise OrientationError(f"cannot read orientation file {path}: {exc}") from exc
    if not isinstance(raw, dict) or raw.get("schema") != SCHEMA:
        raise OrientationError(f"orientation file must have schema {SCHEMA!r}")
    hd = raw.get("heading_deg")
    if isinstance(hd, bool) or not isinstance(hd, (int, float)) or not (-360.0 <= float(hd) <= 360.0):
        raise OrientationError("heading_deg must be a number in [-360, 360]")
    return float(hd)
