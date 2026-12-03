"""Export a SoccerTrack v2 GSR file to the SPTRACKBALL 3D viewer data format (tools/viewer3d/README.md).

Usage (PYTHONPATH=cv/src):
    python export_gsr.py --gsr <117093_1st.json> --out <out.json> [--minutes 5] [--stride 2]

Streams the (multi-GB) GSR file with sptb_cv.ball.gsr.GsrStream; never json.load()s it.

Coordinate mapping (GSR -> domain-v1 section 3; pitch 105 x 68 m, the SoccerTrack pitch):
    GSR `bbox_pitch.*_bottom_middle` is in metres with the PITCH CENTRE as origin.
    domain x = X_gsr + L/2        (G1 = left goal, X_gsr = -L/2  ->  x = 0)
    domain y = Y_gsr + W/2        (T1 = far touchline, Y_gsr = -W/2 ->  y = 0)
    team left -> "a" (defends G1 in the 1st half), team right -> "b".
Orientation evidence (checked from the file itself, see `orientation_check` in the output
summary): in this fixed 4096x1080 side camera image x grows with GSR X (G1 at the image left)
and image y grows with GSR Y (larger Y = nearer the camera). Standing at G1 facing G2 (image
right), the left-hand touchline is the far one (image top, smallest Y_gsr), so that touchline
is T1 and y = Y_gsr + W/2 is the correct, non-mirrored mapping.

SoccerTrack v2 is CC BY 4.0 (credit in the output "source" field). This file has no referee and no
ball annotations; goalkeepers are exported with role "goalkeeper".
"""

from __future__ import annotations

import argparse
import json
import math
from pathlib import Path
from typing import Any, Iterable, Iterator

from sptb_cv import paths
from sptb_cv.ball.gsr import GsrStream

CREDIT = (
    "SoccerTrack v2 (Scott et al.), CC BY 4.0, https://huggingface.co/datasets/atomscott/soccertrack-v2 "
    "- GSR annotations 117093_1st, converted by SPTRACKBALL T30b"
)
TEAM_MAP = {"left": "a", "right": "b"}
ROLE_MAP = {"player": "player", "goalkeeper": "goalkeeper", "referee": "referee"}
PERSON_CATEGORIES = {1, 2, 3}  # player, goalkeeper, referee (4 = ball, 5 = pitch, 6 = camera)


def _num(v: Any) -> float | None:
    if isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v):
        return float(v)
    return None


def convert_person(ann: dict[str, Any], length: float, width: float) -> dict[str, Any]:
    """Convert one GSR person annotation to a viewer player record. Missing coordinates are omitted."""
    attrs = ann.get("attributes") or {}
    role = ROLE_MAP.get(str(attrs.get("role", "")).lower(), "other")
    team = TEAM_MAP.get(str(attrs.get("team", "")).lower())
    rec: dict[str, Any] = {"id": int(ann["track_id"]), "role": role}
    if team is not None:
        rec["team"] = team
    jersey = attrs.get("jersey")
    if jersey not in (None, ""):
        rec["label"] = str(jersey)
    bp = ann.get("bbox_pitch") or {}
    x = _num(bp.get("x_bottom_middle"))
    y = _num(bp.get("y_bottom_middle"))
    if x is not None and y is not None:
        rec["x"] = round(x + length / 2.0, 3)
        rec["y"] = round(y + width / 2.0, 3)
    return rec


def export_frames(
    images: Iterable[dict[str, Any]],
    annotations: Iterable[dict[str, Any]],
    *,
    length: float,
    width: float,
    max_source_frames: int,
    stride: int,
    check: dict[str, list[float]] | None = None,
) -> Iterator[dict[str, Any]]:
    """Yield viewer frames {f, players} for source frames 0..max_source_frames-1 sampled every ``stride``."""
    id_to_frame: dict[str, int] = {}
    for i, img in enumerate(images):
        if i >= max_source_frames:
            break
        id_to_frame[str(img["image_id"])] = i
    current = -1
    players: list[dict[str, Any]] = []
    for ann in annotations:
        if ann.get("category_id") not in PERSON_CATEGORIES:
            continue
        frame = id_to_frame.get(str(ann.get("image_id")))
        if frame is None:
            # annotations are ordered by image: once past the window we can stop
            if current >= 0 and str(ann.get("image_id")) not in id_to_frame:
                break
            continue
        if frame != current:
            if current >= 0 and current % stride == 0:
                yield {"f": current // stride, "players": players}
            current, players = frame, []
        if frame % stride != 0:
            continue
        rec = convert_person(ann, length, width)
        players.append(rec)
        if check is not None and "x" in rec:
            box = ann.get("bbox_image") or {}
            bp = ann["bbox_pitch"]
            if _num(box.get("x_center")) is not None and _num(box.get("y_center")) is not None:
                check["img_x"].append(float(box["x_center"]))
                check["img_y"].append(float(box["y_center"]))
                check["gsr_x"].append(float(bp["x_bottom_middle"]))
                check["gsr_y"].append(float(bp["y_bottom_middle"]))
    if current >= 0 and current % stride == 0:
        yield {"f": current // stride, "players": players}


def _corr(a: list[float], b: list[float]) -> float | None:
    n = len(a)
    if n < 3:
        return None
    ma, mb = sum(a) / n, sum(b) / n
    sa = math.sqrt(sum((v - ma) ** 2 for v in a))
    sb = math.sqrt(sum((v - mb) ** 2 for v in b))
    if sa == 0 or sb == 0:
        return None
    return sum((x - ma) * (y - mb) for x, y in zip(a, b)) / (sa * sb)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--gsr", type=Path, required=True)
    ap.add_argument("--out", type=Path, default=paths.get_data_dir() / "reports" / "T30b" / "gsr_117093_5min.json")
    ap.add_argument("--minutes", type=float, default=5.0)
    ap.add_argument("--stride", type=int, default=2)
    ap.add_argument("--length", type=float, default=105.0)
    ap.add_argument("--width", type=float, default=68.0)
    args = ap.parse_args()

    stream = GsrStream(args.gsr)
    info = stream.read_info()
    src_fps = float(info.get("frame_rate", 25))
    max_src = int(round(args.minutes * 60 * src_fps))
    check: dict[str, list[float]] = {"img_x": [], "img_y": [], "gsr_x": [], "gsr_y": []}
    frames = list(
        export_frames(
            stream.iter_array("images"),
            stream.iter_array("annotations"),
            length=args.length,
            width=args.width,
            max_source_frames=max_src,
            stride=args.stride,
            check=check,
        )
    )
    # annotation order guarantees frames come out sorted; keep a hard check
    assert all(frames[i]["f"] < frames[i + 1]["f"] for i in range(len(frames) - 1))
    out = {
        "format": "sptb-viewer3d-v1",
        "source": CREDIT,
        "fps": src_fps / args.stride,
        "pitch": {"length": args.length, "width": args.width, "status": "assumed"},
        "teams": {"a": {"name": "Left team (GSR 'left')"}, "b": {"name": "Right team (GSR 'right')"}},
        "meta": {
            "video_fps": src_fps,
            "stride": args.stride,
            "source_frame_of_f0": 0,
            "note": "time_s = f / fps; f = source_frame / stride. No ball, no referees, no events in this file.",
            "orientation_check": {
                "corr_image_x_vs_gsr_x": _corr(check["img_x"], check["gsr_x"]),
                "corr_image_y_vs_gsr_y": _corr(check["img_y"], check["gsr_y"]),
                "n": len(check["img_x"]),
            },
        },
        "frames": frames,
    }
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(out, separators=(",", ":")), encoding="utf-8")
    print(f"wrote {args.out} frames={len(frames)} bytes={args.out.stat().st_size}")
    print(json.dumps(out["meta"]["orientation_check"]))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
