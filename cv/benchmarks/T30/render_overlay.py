"""Check videos of a moving-camera run (T30 acceptance 4): H.264 / yuv420p MP4 via PyAV, local report use only.

    python cv/benchmarks/T30/render_overlay.py --run-out <out dir> --name fra-usa_010 [--step 2] [--kinds detected,before_after]

Covers the same time span as the run (the whole clip when the run did), at the clip's fps divided by `--step` (a clean
integer step, so the duration equals the original). Writes under %SPTB_DATA_DIR%\\reports\\T30\\<name>\\:
  <name>_detected.mp4     picture with projected pitch lines, boxes + track ids in team colours | pitch plan with the players
  <name>_before_after.mp4 untouched original | the detected picture, with the pitch plan underneath
Frames whose camera state is lost / not_pitch_view show no lines and no dots (UNKNOWN). Only libx264 for these local
report videos; nothing is written into git.
"""

from __future__ import annotations

import argparse
from fractions import Fraction
from pathlib import Path

import av
import cv2
import numpy as np

from common import TEAM_BGR, draw_model_on_frame, draw_pitch, homography_rows, load_run, report_dir, spec_of, team_of
from sptb_cv.cvio.video import FrameReader, build_frame_index


class Mp4Writer:
    """H.264 (yuv420p) writer; frame size is forced even."""

    def __init__(self, path: Path, size_wh: tuple[int, int], rate: Fraction) -> None:
        self.container = av.open(str(path), "w")
        w, h = size_wh[0] // 2 * 2, size_wh[1] // 2 * 2
        self.size = (w, h)
        self.stream = self.container.add_stream("libx264", rate=rate)
        self.stream.width, self.stream.height, self.stream.pix_fmt = w, h, "yuv420p"
        self.stream.options = {"crf": "22", "preset": "veryfast"}
        self.n = 0

    def write(self, bgr: np.ndarray) -> None:
        if (bgr.shape[1], bgr.shape[0]) != self.size:
            bgr = bgr[: self.size[1], : self.size[0]]
        frame = av.VideoFrame.from_ndarray(np.ascontiguousarray(bgr), format="bgr24").reformat(format="yuv420p")
        for pkt in self.stream.encode(frame):
            self.container.mux(pkt)
        self.n += 1

    def close(self) -> None:
        for pkt in self.stream.encode():
            self.container.mux(pkt)
        self.container.close()


def annotate(img: np.ndarray, spec, h, boxes, teams, label: str) -> np.ndarray:
    out = img.copy()
    if h is not None:
        draw_model_on_frame(out, spec, h)
    for tid, x1, y1, x2, y2, px, py in boxes:
        col = TEAM_BGR.get(teams.get(tid, "unknown"), TEAM_BGR["unknown"])
        cv2.rectangle(out, (int(x1), int(y1)), (int(x2), int(y2)), col, 2)
        cv2.putText(out, str(tid), (int(x1), max(12, int(y1) - 4)), cv2.FONT_HERSHEY_SIMPLEX, 0.5, col, 1, cv2.LINE_AA)
    cv2.putText(out, label, (10, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (0, 255, 255), 2, cv2.LINE_AA)
    return out


def minimap(plan: np.ndarray, to_px, boxes, teams) -> np.ndarray:
    m = plan.copy()
    for tid, x1, y1, x2, y2, px, py in boxes:
        if px is None or py is None:
            continue
        col = TEAM_BGR.get(teams.get(tid, "unknown"), TEAM_BGR["unknown"])
        c = to_px((px, py))
        cv2.circle(m, c, 6, col, -1)
        cv2.circle(m, c, 6, (255, 255, 255), 1)
        cv2.putText(m, str(tid), (c[0] + 7, c[1] - 7), cv2.FONT_HERSHEY_SIMPLEX, 0.45, (255, 255, 255), 1, cv2.LINE_AA)
    return m


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--run-out", type=Path, required=True)
    ap.add_argument("--name", required=True)
    ap.add_argument("--start", type=int, default=None)
    ap.add_argument("--end", type=int, default=None)
    ap.add_argument("--step", type=int, default=2, help="write every N-th frame (output fps = clip fps / N)")
    ap.add_argument("--kinds", default="detected,before_after")
    args = ap.parse_args(argv)
    kinds = set(args.kinds.split(","))
    run = load_run(args.run_out)
    man = run["manifest"]
    spec = spec_of(man)
    done = man["frames_done"]
    start = done["start"] if args.start is None else max(args.start, done["start"])
    end = done["end"] if args.end is None else min(args.end, done["end"])
    hs = homography_rows(run["camera"])
    teams = team_of(run["teams"])
    tr = run["tracks"]
    by_frame: dict[int, list[tuple]] = {}
    if tr is not None:
        cols = {n: tr.column(n).to_pylist() for n in ("track_id", "frame", "x1", "y1", "x2", "y2", "pitch_x", "pitch_y")}
        for i in range(tr.num_rows):
            by_frame.setdefault(cols["frame"][i], []).append(tuple(cols[n][i] for n in ("track_id", "x1", "y1", "x2", "y2", "pitch_x", "pitch_y")))
    plan, to_px = draw_pitch(spec, scale=5.0)
    video = Path(run["video"])
    index = build_frame_index(video)
    v = man["video"]
    rate = Fraction(v["fps_num"], v["fps_den"] * args.step)
    out_dir = report_dir(args.name)
    W, H = index.width, index.height
    writers: dict[str, Mp4Writer] = {}
    if "detected" in kinds:
        pw = int(540 * plan.shape[1] / plan.shape[0])
        writers["detected"] = Mp4Writer(out_dir / f"{args.name}_detected.mp4", (960 + pw, 540), rate)
    if "before_after" in kinds:
        pw2 = int(400 * plan.shape[1] / plan.shape[0])
        writers["before_after"] = Mp4Writer(out_dir / f"{args.name}_before_after.mp4", (1280, 360 + 400), rate)
    n = 0
    for f, img in FrameReader(video, index, start, end, to_bgr=True, want=lambda k: (k - start) % args.step == 0):
        if img is None:
            continue
        h = hs.get(f)
        boxes = by_frame.get(f, [])
        state = "pitch lines: UNKNOWN" if h is None else "pitch lines projected"
        mm = minimap(plan, to_px, boxes, teams)
        det = annotate(img, spec, h, boxes, teams, f"frame {f}  {state}")
        if "detected" in writers:
            left = cv2.resize(det, (960, 540), interpolation=cv2.INTER_AREA)
            right = cv2.resize(mm, (writers["detected"].size[0] - 960, 540))
            writers["detected"].write(np.hstack((left, right)))
        if "before_after" in writers:
            a = cv2.resize(img, (640, 360), interpolation=cv2.INTER_AREA)
            cv2.putText(a, "original", (10, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (255, 255, 255), 2, cv2.LINE_AA)
            b = cv2.resize(det, (640, 360), interpolation=cv2.INTER_AREA)
            m = cv2.resize(mm, (pw2, 400))
            bottom = np.zeros((400, 1280, 3), np.uint8)
            x0 = (1280 - pw2) // 2
            bottom[:, x0 : x0 + pw2] = m
            writers["before_after"].write(np.vstack((np.hstack((a, b)), bottom)))
        n += 1
    for k, w in writers.items():
        w.close()
        print(f"wrote {out_dir / (args.name + '_' + k + '.mp4')} ({w.n} frames at {float(rate):.3f} fps; frames {start}..{end})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
