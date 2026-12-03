"""Side-by-side check video: the picture with the projected pitch lines and track boxes on the left, the pitch plan with
the players' pitch positions on the right (T30 acceptance 4). Frames whose camera state is lost / not_pitch_view show
no lines and no dots (UNKNOWN).

    python cv/benchmarks/T30/render_overlay.py --run-out <out dir> --name fra-usa_010 --start 600 --end 1200 --step 2

Writes <name>/overlay_<start>_<end>.mp4 (mp4v) under %SPTB_DATA_DIR%\\reports\\T30\\ only.
"""

from __future__ import annotations

import argparse
from pathlib import Path

import cv2
import numpy as np

from common import TEAM_BGR, draw_model_on_frame, draw_pitch, homography_rows, load_run, report_dir, spec_of, team_of
from sptb_cv.cvio.video import FrameReader, build_frame_index

LEFT_W, PANEL_H = 960, 540


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--run-out", type=Path, required=True)
    ap.add_argument("--name", required=True)
    ap.add_argument("--start", type=int, default=0)
    ap.add_argument("--end", type=int, default=None)
    ap.add_argument("--step", type=int, default=2, help="write every N-th frame")
    ap.add_argument("--fps", type=float, default=None)
    args = ap.parse_args(argv)
    run = load_run(args.run_out)
    man = run["manifest"]
    spec = spec_of(man)
    done = man["frames_done"]
    end = min(args.end if args.end is not None else done["end"], done["end"])
    start = max(args.start, done["start"])
    hs = homography_rows(run["camera"])
    teams = team_of(run["teams"])
    tr = run["tracks"]
    by_frame: dict[int, list[tuple]] = {}
    if tr is not None:
        cols = {n: tr.column(n).to_pylist() for n in ("track_id", "frame", "x1", "y1", "x2", "y2", "pitch_x", "pitch_y")}
        for i in range(tr.num_rows):
            by_frame.setdefault(cols["frame"][i], []).append(tuple(cols[n][i] for n in ("track_id", "x1", "y1", "x2", "y2", "pitch_x", "pitch_y")))
    plan, to_px = draw_pitch(spec, scale=5.0)
    right_w = int(PANEL_H * plan.shape[1] / plan.shape[0])
    video = Path(run["video"])
    index = build_frame_index(video)
    fps = args.fps or 15.0
    out_dir = report_dir(args.name)
    path = out_dir / f"overlay_{start}_{end}.mp4"
    vw = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"mp4v"), fps, (LEFT_W + right_w, PANEL_H))
    if not vw.isOpened():
        raise SystemExit(f"cannot open a video writer for {path}")
    sx = LEFT_W / index.width
    sy = PANEL_H / index.height
    n = 0
    for f, img in FrameReader(video, index, start, end, to_bgr=True, want=lambda k: (k - start) % args.step == 0):
        if img is None:
            continue
        left = img.copy()
        h = hs.get(f)
        if h is not None:
            draw_model_on_frame(left, spec, h)
        for tid, x1, y1, x2, y2, px, py in by_frame.get(f, []):
            col = TEAM_BGR.get(teams.get(tid, "unknown"), TEAM_BGR["unknown"])
            cv2.rectangle(left, (int(x1), int(y1)), (int(x2), int(y2)), col, 1)
        left = cv2.resize(left, (LEFT_W, PANEL_H), interpolation=cv2.INTER_AREA)
        right = plan.copy()
        for tid, x1, y1, x2, y2, px, py in by_frame.get(f, []):
            if px is None or py is None:
                continue
            col = TEAM_BGR.get(teams.get(tid, "unknown"), TEAM_BGR["unknown"])
            c = to_px((px, py))
            cv2.circle(right, c, 5, col, -1)
            cv2.circle(right, c, 5, (255, 255, 255), 1)
            cv2.putText(right, str(tid), (c[0] + 6, c[1] - 6), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (255, 255, 255), 1, cv2.LINE_AA)
        right = cv2.resize(right, (right_w, PANEL_H))
        state = "UNKNOWN (no homography)" if h is None else "pitch lines projected"
        cv2.putText(left, f"frame {f}  {state}", (10, 24), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 255, 255), 2, cv2.LINE_AA)
        vw.write(np.hstack((left, right)))
        n += 1
    vw.release()
    print(f"wrote {path} ({n} frames)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
