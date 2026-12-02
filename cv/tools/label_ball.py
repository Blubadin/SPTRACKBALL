"""Simple ball labeller: click the ball centre on a full-resolution panorama frame.

Usage (PYTHONPATH=cv/src):
    python cv/tools/label_ball.py --video <video.mp4> --clip 117093_1st --sample 1000 --seed 7
    python cv/tools/label_ball.py --video <video.mp4> --clip 117093_1st --step 5 --start 0

Labels are saved to %SPTB_DATA_DIR%\\labels\\ball\\<clip>.csv (columns frame,x,y,visible) after every
change; a frame that is not in the CSV is UNKNOWN. The labeller never suggests positions.

The runtime venv ships opencv-python-headless (no cv2.imshow), so the window is plain tkinter (stdlib):
the overview strip (1/3 scale) recentres the detail view (native pixels); cv2 only decodes and encodes.

Keys: click detail view = ball centre | click overview = move view | v = ball NOT visible |
      u = clear (UNKNOWN) | n / Right / Space = next frame in list | p / Left = previous |
      f = +5 frames (jump) | b = -5 frames | a d w s = pan view | q = quit
"""

from __future__ import annotations

import argparse
import base64
import sys
from pathlib import Path

import cv2
import numpy as np

from sptb_cv.ball.labels import (
    LabelStore,
    Viewport,
    clamp_viewport,
    default_label_path,
    sample_frames,
)

VIEW_W, VIEW_H = 1360, 560
OVERVIEW_SCALE = 1 / 3
PAN_STEP = 300


def build_frame_list(n_frames: int, sample: int | None, seed: int, start: int, step: int) -> list[int]:
    if sample:
        return sample_frames(n_frames, sample, seed)
    return list(range(max(0, start), n_frames, max(1, step)))


def read_frame(cap: cv2.VideoCapture, frame: int) -> np.ndarray:
    cap.set(cv2.CAP_PROP_POS_FRAMES, frame)
    ok, img = cap.read()
    if not ok:
        raise RuntimeError(f"Cannot decode frame {frame}")
    return img


def _png_data(img_bgr: np.ndarray) -> str:
    ok, buf = cv2.imencode(".png", img_bgr, [cv2.IMWRITE_PNG_COMPRESSION, 1])
    if not ok:
        raise RuntimeError("PNG encode failed")
    return base64.b64encode(buf.tobytes()).decode("ascii")


def render_detail(frame_bgr: np.ndarray, view: Viewport, label_xy: tuple[float, float] | None) -> np.ndarray:
    crop = frame_bgr[view.y0 : view.y0 + view.height, view.x0 : view.x0 + view.width].copy()
    if label_xy is not None:
        cx, cy = view.to_canvas(*label_xy)
        if 0 <= cx < crop.shape[1] and 0 <= cy < crop.shape[0]:
            c = (int(cx), int(cy))
            cv2.circle(crop, c, 14, (0, 0, 255), 1)
            cv2.drawMarker(crop, c, (0, 0, 255), cv2.MARKER_CROSS, 8, 1)
    return crop


def render_overview(frame_bgr: np.ndarray, view: Viewport, label_xy: tuple[float, float] | None) -> np.ndarray:
    small = cv2.resize(frame_bgr, None, fx=OVERVIEW_SCALE, fy=OVERVIEW_SCALE, interpolation=cv2.INTER_AREA)
    s = OVERVIEW_SCALE
    cv2.rectangle(
        small,
        (int(view.x0 * s), int(view.y0 * s)),
        (int((view.x0 + view.width) * s), int((view.y0 + view.height) * s)),
        (0, 255, 255),
        1,
    )
    if label_xy is not None:
        cv2.circle(small, (int(label_xy[0] * s), int(label_xy[1] * s)), 5, (0, 0, 255), 1)
    return small


class App:
    def __init__(self, root, cap: cv2.VideoCapture, store: LabelStore, frames: list[int], jump: int = 5) -> None:
        import tkinter as tk

        self.tk = tk
        self.root = root
        self.cap = cap
        self.store = store
        self.frames = frames
        self.jump = jump
        self.n_frames = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
        self.fw = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))
        self.fh = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
        self.idx = 0
        # resume at the first UNKNOWN frame of the list
        for i, f in enumerate(frames):
            if store.get(f) is None:
                self.idx = i
                break
        self.view = Viewport(*clamp_viewport(self.fw // 2 - VIEW_W // 2, 80, VIEW_W, VIEW_H, self.fw, self.fh), VIEW_W, VIEW_H)
        self.frame_img: np.ndarray | None = None
        self.cur_frame = frames[self.idx]
        root.title("SPTRACKBALL ball labeller")
        ov_w, ov_h = int(self.fw * OVERVIEW_SCALE), int(self.fh * OVERVIEW_SCALE)
        self.overview = tk.Canvas(root, width=ov_w, height=ov_h, highlightthickness=0)
        self.overview.pack()
        self.detail = tk.Canvas(root, width=VIEW_W, height=VIEW_H, highlightthickness=0, cursor="crosshair")
        self.detail.pack()
        self.status = tk.Label(root, anchor="w", font=("Consolas", 11))
        self.status.pack(fill="x")
        self.overview.bind("<Button-1>", self.on_overview_click)
        self.detail.bind("<Button-1>", self.on_detail_click)
        for key, fn in (
            ("n", self.next), ("<Right>", self.next), ("<space>", self.next),
            ("p", self.prev), ("<Left>", self.prev),
            ("f", self.jump_fwd), ("b", self.jump_back),
            ("v", self.mark_invisible), ("u", self.mark_unknown),
            ("a", lambda e=None: self.pan(-PAN_STEP, 0)), ("d", lambda e=None: self.pan(PAN_STEP, 0)),
            ("w", lambda e=None: self.pan(0, -PAN_STEP // 2)), ("s", lambda e=None: self.pan(0, PAN_STEP // 2)),
            ("q", self.quit),
        ):
            root.bind(key, fn)
        self.load_frame()

    # ---- state -------------------------------------------------------------------------------
    def load_frame(self) -> None:
        self.cur_frame = self.frames[self.idx]
        self.frame_img = read_frame(self.cap, self.cur_frame)
        self.redraw()

    def redraw(self) -> None:
        lab = self.store.get(self.cur_frame)
        xy = (lab.x, lab.y) if lab is not None and lab.visible else None
        self._photo_detail = self.tk.PhotoImage(data=_png_data(render_detail(self.frame_img, self.view, xy)))
        self._photo_over = self.tk.PhotoImage(data=_png_data(render_overview(self.frame_img, self.view, xy)))
        self.detail.create_image(0, 0, image=self._photo_detail, anchor="nw")
        self.overview.create_image(0, 0, image=self._photo_over, anchor="nw")
        state = "UNKNOWN" if lab is None else ("NOT VISIBLE" if not lab.visible else f"ball at ({lab.x:.0f}, {lab.y:.0f})")
        c = self.store.counts()
        self.status.config(
            text=f"frame {self.cur_frame}  [{self.idx + 1}/{len(self.frames)}]  {state}   "
            f"labelled {c['labelled']} (visible {c['visible']}, not visible {c['invisible']})"
        )

    # ---- actions -----------------------------------------------------------------------------
    def on_detail_click(self, e) -> None:
        x, y = self.view.to_frame(e.x, e.y)
        self.store.set_visible(self.cur_frame, x, y)
        self.store.save()
        self.redraw()

    def on_overview_click(self, e) -> None:
        fx, fy = e.x / OVERVIEW_SCALE, e.y / OVERVIEW_SCALE
        x0, y0 = clamp_viewport(int(fx - VIEW_W / 2), int(fy - VIEW_H / 2), VIEW_W, VIEW_H, self.fw, self.fh)
        self.view = Viewport(x0, y0, VIEW_W, VIEW_H)
        self.redraw()

    def pan(self, dx: int, dy: int) -> None:
        x0, y0 = clamp_viewport(self.view.x0 + dx, self.view.y0 + dy, VIEW_W, VIEW_H, self.fw, self.fh)
        self.view = Viewport(x0, y0, VIEW_W, VIEW_H)
        self.redraw()

    def mark_invisible(self, _e=None) -> None:
        self.store.set_invisible(self.cur_frame)
        self.store.save()
        self.redraw()

    def mark_unknown(self, _e=None) -> None:
        self.store.clear(self.cur_frame)
        self.store.save()
        self.redraw()

    def next(self, _e=None) -> None:
        if self.idx + 1 < len(self.frames):
            self.idx += 1
            self.load_frame()

    def prev(self, _e=None) -> None:
        if self.idx > 0:
            self.idx -= 1
            self.load_frame()

    def jump_fwd(self, _e=None) -> None:
        self._jump(self.jump)

    def jump_back(self, _e=None) -> None:
        self._jump(-self.jump)

    def _jump(self, delta: int) -> None:
        """Move the list cursor by ``delta`` frames of the video (inserts the frame into the list)."""
        target = min(max(0, self.cur_frame + delta), self.n_frames - 1)
        if target not in self.frames:
            self.frames = sorted(set(self.frames) | {target})
        self.idx = self.frames.index(target)
        self.load_frame()

    def quit(self, _e=None) -> None:
        self.store.save()
        self.root.destroy()


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--video", type=Path, required=True)
    ap.add_argument("--clip", required=True, help="name of the CSV, e.g. 117093_1st")
    ap.add_argument("--out", type=Path, default=None, help="CSV path (default: SPTB_DATA_DIR/labels/ball/<clip>.csv)")
    ap.add_argument("--sample", type=int, default=0, help="label N frames sampled over the video (fixed seed)")
    ap.add_argument("--seed", type=int, default=7)
    ap.add_argument("--start", type=int, default=0)
    ap.add_argument("--step", type=int, default=5)
    ap.add_argument("--print-frames", action="store_true", help="only print the frame list and exit")
    ap.add_argument("--check-seek", type=int, default=0, metavar="N",
                    help="compare seeked vs sequentially decoded pixels (SHA-256) on N random frames and exit")
    ap.add_argument("--check-max-frame", type=int, default=None, help="restrict --check-seek frames to [0, M)")
    ap.add_argument("--selftest", action="store_true", help="open the window, simulate a click, exit (no label saved)")
    args = ap.parse_args(argv)

    cap = cv2.VideoCapture(str(args.video))
    if not cap.isOpened():
        print(f"Cannot open {args.video}", file=sys.stderr)
        return 2
    n_frames = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    if args.check_seek:
        import json

        from sptb_cv.ball.seekcheck import check_seek, pick_frames

        res = check_seek(args.video, pick_frames(n_frames, args.check_seek, args.seed, args.check_max_frame))
        print(json.dumps(res, indent=1))
        ok = all(r["match"] for r in res)
        print("SEEK CHECK", "PASS" if ok else "FAIL", f"{sum(r['match'] for r in res)}/{len(res)} frames identical")
        return 0 if ok else 1
    frames = build_frame_list(n_frames, args.sample, args.seed, args.start, args.step)
    if args.print_frames:
        print(",".join(map(str, frames)))
        return 0

    import tkinter as tk

    out = args.out or default_label_path(args.clip)
    store = LabelStore(out if not args.selftest else Path(out).with_suffix(".selftest.csv"))
    root = tk.Tk()
    app = App(root, cap, store, frames)
    if args.selftest:
        root.update()
        app.detail.event_generate("<Button-1>", x=100, y=100)
        root.update()
        c = store.counts()
        root.destroy()
        Path(store.path).unlink(missing_ok=True)
        print("selftest ok", c)
        return 0 if c["visible"] == 1 else 1
    root.mainloop()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
