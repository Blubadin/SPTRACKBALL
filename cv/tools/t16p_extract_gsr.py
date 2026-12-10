"""T16p: one-time streaming extract of a compact subset of a SoccerTrack v2 GSR file (never loaded whole).

Keeps every STEP-th frame: the labelled pitch lines (normalised 0-1 image coordinates) and, for each person, the
image box and the metric foot point. Writes ``<SPTB_DATA_DIR>/derived/t16p/<clip>_step<N>.npz`` (outside git).

  python -I cv/tools/t16p_extract_gsr.py [--clip 117093_1st] [--step 5]
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from sptb_cv import paths  # noqa: E402
from sptb_cv.ball.gsr import GsrStream  # noqa: E402


def extract(json_path: Path, step: int) -> dict[str, np.ndarray]:
    stream = GsrStream(json_path)
    info = stream.read_info()
    img_frame: dict[str, int] = {}
    for i, im in enumerate(stream.iter_array("images")):
        img_frame[str(im["image_id"])] = i
        w, h = int(im["width"]), int(im["height"])
    keep = {k for k, f in img_frame.items() if f % step == 0}
    lines: dict[int, dict] = {}
    rows: list[tuple] = []
    for a in stream.iter_array("annotations"):
        iid = str(a["image_id"])
        if iid not in keep:
            continue
        f = img_frame[iid]
        if a["supercategory"] == "pitch":
            lines[f] = a["lines"]
        elif a["supercategory"] == "object":
            b, p, r = a["bbox_image"], a["bbox_pitch"], a["bbox_pitch_raw"]
            rows.append((f, a["category_id"], a["track_id"], b["x"], b["y"], b["w"], b["h"],
                         p["x_bottom_middle"], p["y_bottom_middle"], r["x_bottom_middle"], r["y_bottom_middle"]))
    arr = np.asarray(rows, dtype=np.float64)
    return {
        "w_h": np.asarray([w, h]),
        "frame_rate": np.asarray(float(info["frame_rate"])),
        "n_frames": np.asarray(len(img_frame)),
        "players": arr,  # frame, cat, track, bx, by, bw, bh, px, py, rawx, rawy
        "lines_json": np.asarray(json.dumps({str(k): v for k, v in sorted(lines.items())})),
    }


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--clip", default="117093_1st")
    ap.add_argument("--step", type=int, default=5)
    a = ap.parse_args()
    data = paths.get_data_dir()
    src = data / "soccertrack-v2" / "gsr" / a.clip.split("_")[0] / f"{a.clip}.json"
    out = data / "derived" / "t16p" / f"{a.clip}_step{a.step}.npz"
    out.parent.mkdir(parents=True, exist_ok=True)
    d = extract(src, a.step)
    np.savez_compressed(out, **d)
    print(out, d["players"].shape)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
