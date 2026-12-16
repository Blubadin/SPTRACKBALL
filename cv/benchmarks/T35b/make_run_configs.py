"""T35b: write one ``sptb_cv run`` config per clip that still needs CV proposals (the clips in run_folders.json without a run).

Same detector and tracker block as the T14 base config (YOLOX-M, tiled, min_score 0.1, ByteTrack, team off). The pitch
polygon is a proposal from the grass mask (T28 ``extract_pitch_polygon``) on the middle frame of the clip; a static
camera keeps it valid for the whole clip. If the mask finds no polygon, or the polygon was rejected by eye
(``NULL_POLYGON_CLIPS``), the config uses
``pitch_polygon: null`` and the clip is reported as such. No detection is run here.

  python cv/benchmarks/T35b/make_run_configs.py [--clips 117092 ...]   ->  %SPTB_DATA_DIR%\\runs\\T35b\\cfg_<clip>.json
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import cv2

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "src"))
from sptb_cv import paths  # noqa: E402
from sptb_cv.ailabel import packets  # noqa: E402
from sptb_cv.camera.grass import extract_pitch_polygon  # noqa: E402

CONFIG = {
    "contract": "cv-io-v1",
    "detector": {"model": "yolox-m", "strategy": "tiled", "tiles": "auto", "min_score": 0.1, "batch": "auto",
                 "detect_stride": 1},
    "tracker": {"name": "bytetrack", "op_threshold": 0.75, "low_conf_threshold": 0.35, "lost_buffer": 60,
                "min_consec": 2},
    "pitch_polygon": None,
    "team": {"enabled": False, "references": None},
    "frames": {"start": 0, "end": None},
    "checkpoint_every": 500,
}


# Checked by eye (grass-mask polygon drawn over the middle frame): the proposal cuts away about half of the pitch for
# 132831 (low grass coverage, 0.28), so that clip runs without a polygon. Wider false-positive list, no missed players.
NULL_POLYGON_CLIPS = {"132831": "grass-mask polygon covers only the right half of the pitch"}


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--clips", nargs="+", default=None, help="default: clips of run_folders.json under runs\\T35b")
    args = ap.parse_args(argv)
    folders = json.loads((HERE / "run_folders.json").read_text(encoding="utf-8"))["runs"]
    clips = args.clips or [c for c, d in folders.items() if "T35b" in d]
    out_dir = paths.get_data_dir() / "runs" / "T35b"
    out_dir.mkdir(parents=True, exist_ok=True)
    report = []
    for clip in clips:
        cap = cv2.VideoCapture(str(packets.default_video_path(clip)))
        cap.set(cv2.CAP_PROP_POS_FRAMES, int(cap.get(cv2.CAP_PROP_FRAME_COUNT)) // 2)
        ok, frame = cap.read()
        cap.release()
        if not ok:
            raise RuntimeError(f"cannot read the middle frame of {clip}")
        prop = extract_pitch_polygon(frame)
        cfg = json.loads(json.dumps(CONFIG))
        if prop.polygon is not None and clip not in NULL_POLYGON_CLIPS:
            cfg["pitch_polygon"] = [[round(float(x), 1), round(float(y), 1)] for x, y in prop.polygon]
        path = out_dir / f"cfg_{clip}.json"
        path.write_text(json.dumps(cfg), encoding="utf-8")
        report.append({"clip": clip, "config": str(path), "polygon_points": len(cfg["pitch_polygon"] or []),
                       "grass_ratio": round(prop.grass_ratio, 3), "coverage_ratio": round(prop.coverage_ratio, 3),
                       "is_wide_shot": prop.is_wide_shot, "reason": NULL_POLYGON_CLIPS.get(clip, prop.reason)})
    sys.stdout.write(json.dumps(report, indent=1) + "\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
