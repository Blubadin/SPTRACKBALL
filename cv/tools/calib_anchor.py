"""Human anchor tool for the moving-camera calibration (T30): click pitch landmarks on video frames.

The tool never proposes a point. A person picks a frame, picks a landmark in the list (or on the pitch plan), then
clicks where that landmark is in the picture. With >= 4 landmarks (not all on one line) the projected pitch lines are
drawn over the frame so you can judge the fit. Results are written to JSON after every click.

Axes (domain-v1 section 3): X runs from the goal line of G1 (X = 0) to G2 (X = L). T1 is the touchline on the LEFT
when you stand at G1 looking at G2; Y runs from T1 (Y = 0) to the other touchline. G1 is the goal defended by the home
team at the start of the first half. The plan on the right shows which landmark is which; the tool does not know
which goal in the picture is G1, you do (put it in --orientation-note so it is recorded with the file).

Modes (PYTHONPATH=cv/src):
  anchors  : python cv/tools/calib_anchor.py --video <clip.mp4> [--anchors <json>] [--frames 0,1800,3600]
  check    : python cv/tools/calib_anchor.py --video <clip.mp4> --check [--checks <json>] [--n 20] [--seed 7]
             (accuracy check frames: fixed-seed random frames; click >= 4 landmarks per frame, k = skip a frame that
             is not a pitch view; do NOT use the same clicks as an anchor)
  orient   : python cv/tools/calib_anchor.py --video <clip.mp4> --orient --frame 1800 [--orientation-out <json>]
             (one-time per video: the automatic fit is shown twice with G1 marked at a different goal; press 1 or 2)
  score    : python cv/tools/calib_anchor.py --score --checks <json> --run-out <sptb_cv run output dir> [--anchors <json>]
             (metres of error of the run's per-frame homographies against the check clicks, median / p90)
  selftest : python cv/tools/calib_anchor.py --selftest   (synthetic frame, simulated clicks, no files outside temp)

Keys: click = place the selected landmark | right click = remove the nearest point | click a dot on the plan or a
      row in the list = select landmark | . / , = next / previous frame | l / j = +10 / -10 frames | L / J = +60 / -60
      | g = go to frame number | n / p = next / previous frame of the list | k = skip (check mode) | q = quit.
"""

from __future__ import annotations

import argparse
import base64
import json
import sys
import tempfile
from collections.abc import Callable
from pathlib import Path

import cv2
import numpy as np

from sptb_cv import paths
from sptb_cv.camera.anchor_session import AnchorSession, CheckSession, sample_check_frames, score_checks
from sptb_cv.camera.anchors import AnchorError, load_anchors
from sptb_cv.camera.homography import apply_h
from sptb_cv.camera.pitch_model import PitchSpec, landmarks, model_polylines

MAP_W, MAP_H = 440, 290
LENS = 21  # magnifier source size (px); shown at 9x
LENS_SCALE = 9
CLIP_ROOT_DEFAULT = paths.get_data_dir() / "tactical-cam" / "wwc2019-fra-usa"


# ---------------------------------------------------------------------------------------------- frame access


def video_frame_source(video: Path) -> tuple[Callable[[int], np.ndarray], int, tuple[int, int]]:
    """Exact frame N (cv-io-v1 section 3 numbering) via the same PyAV reader and index the CV run uses."""
    from sptb_cv.cvio.video import FrameReader, build_frame_index

    index = build_frame_index(video)
    n = index.index_frame_count
    cache: dict[int, np.ndarray] = {}

    def get(f: int) -> np.ndarray:
        if f in cache:
            return cache[f]
        for fi, img in FrameReader(video, index, f, f, to_bgr=True):
            if len(cache) > 12:
                cache.pop(next(iter(cache)))
            cache[f] = img
            return img
        raise RuntimeError(f"cannot decode frame {f}")

    return get, n, (index.width, index.height)


def _png_data(img_bgr: np.ndarray) -> str:
    ok, buf = cv2.imencode(".png", img_bgr, [cv2.IMWRITE_PNG_COMPRESSION, 1])
    if not ok:
        raise RuntimeError("PNG encode failed")
    return base64.b64encode(buf.tobytes()).decode("ascii")


LANDMARK_ORDER_HINT = ("corner", "halfway", "centre", "pen_", "goalarea", "penalty_spot", "goalpost")


def ordered_landmarks(spec: PitchSpec) -> list[str]:
    lm = landmarks(spec)
    return sorted(lm, key=lambda n: (next((i for i, h in enumerate(LANDMARK_ORDER_HINT) if n.startswith(h)), 99), n))


# ---------------------------------------------------------------------------------------------- drawing


def pitch_map(spec: PitchSpec, placed: set[str], selected: str | None, size: tuple[int, int] = (MAP_W, MAP_H)) -> tuple[np.ndarray, dict[str, tuple[int, int]]]:
    """Plan view: X to the right (G1 left), Y downwards (T1 on top). Returns (image, landmark -> pixel)."""
    w, h = size
    pad = 26
    sx = (w - 2 * pad) / spec.length_m
    sy = (h - 2 * pad) / spec.width_m
    img = np.full((h, w, 3), (45, 110, 45), np.uint8)

    def px(p) -> tuple[int, int]:
        return int(round(pad + p[0] * sx)), int(round(pad + p[1] * sy))

    for pl in model_polylines(spec, 0.5).values():
        pts = np.array([px(p) for p in pl], np.int32).reshape(-1, 1, 2)
        cv2.polylines(img, [pts], False, (235, 235, 235), 1, cv2.LINE_AA)
    lm = landmarks(spec)
    where = {}
    for name, p in lm.items():
        c = px(p)
        where[name] = c
        col = (0, 0, 255) if name == selected else ((80, 255, 80) if name in placed else (60, 60, 60))
        cv2.circle(img, c, 5 if name == selected else 4, col, -1)
        cv2.circle(img, c, 5 if name == selected else 4, (255, 255, 255), 1)
    cv2.putText(img, "G1 (X=0)", (2, 14), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (255, 255, 255), 1)
    cv2.putText(img, "G2 (X=L)", (w - 62, 14), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (255, 255, 255), 1)
    cv2.putText(img, "T1 (Y=0)", (w // 2 - 25, 12), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (255, 255, 255), 1)
    cv2.putText(img, "T2 (Y=W)", (w // 2 - 25, h - 5), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (255, 255, 255), 1)
    return img, where


def draw_frame(img: np.ndarray, points: dict[str, tuple[float, float]], overlay: list[np.ndarray], selected: str | None) -> np.ndarray:
    out = img.copy()
    for xy in overlay:
        ok = np.isfinite(xy).all(axis=1)
        for seg in _split_runs(xy, ok):
            if len(seg) >= 2:
                cv2.polylines(out, [np.round(seg).astype(np.int32).reshape(-1, 1, 2)], False, (255, 255, 0), 1, cv2.LINE_AA)
    for name, (x, y) in points.items():
        c = (int(round(x)), int(round(y)))
        cv2.drawMarker(out, c, (0, 0, 255), cv2.MARKER_CROSS, 18, 1)
        cv2.putText(out, name, (c[0] + 8, c[1] - 8), cv2.FONT_HERSHEY_SIMPLEX, 0.45, (0, 255, 255), 1, cv2.LINE_AA)
    return out


def _split_runs(xy: np.ndarray, ok: np.ndarray) -> list[np.ndarray]:
    h, w = 4000, 4000
    runs, cur = [], []
    for p, g in zip(xy, ok):
        if g and abs(p[0]) < w and abs(p[1]) < h:
            cur.append(p)
        else:
            if cur:
                runs.append(np.array(cur))
            cur = []
    if cur:
        runs.append(np.array(cur))
    return runs


# ---------------------------------------------------------------------------------------------- GUI


class App:
    def __init__(self, root, get_frame: Callable[[int], np.ndarray], n_frames: int, frame_size: tuple[int, int],
                 session, frames: list[int], check_mode: bool, spec: PitchSpec) -> None:
        import tkinter as tk
        from tkinter import simpledialog

        self.tk, self.simpledialog = tk, simpledialog
        self.root = root
        self.get_frame = get_frame
        self.n_frames = n_frames
        self.fw, self.fh = frame_size
        self.session = session
        self.frames = frames
        self.check_mode = check_mode
        self.spec = spec
        self.names = ordered_landmarks(spec)
        self.selected: str | None = self.names[0]
        self.idx = 0
        self.cur = frames[0]
        self.img: np.ndarray | None = None
        self.scale = min(1.0, 1180.0 / self.fw, 720.0 / self.fh)
        cw, ch = int(self.fw * self.scale), int(self.fh * self.scale)
        root.title("SPTRACKBALL calib_anchor - " + ("CHECK points" if check_mode else "ANCHORS"))
        left = tk.Frame(root)
        left.pack(side="left")
        right = tk.Frame(root)
        right.pack(side="left", fill="y")
        self.canvas = tk.Canvas(left, width=cw, height=ch, highlightthickness=0, cursor="crosshair")
        self.canvas.pack()
        self.status = tk.Label(left, anchor="w", font=("Consolas", 10), justify="left")
        self.status.pack(fill="x")
        self.listbox = tk.Listbox(right, width=34, height=24, exportselection=False, font=("Consolas", 9))
        for n in self.names:
            self.listbox.insert("end", n)
        self.listbox.pack()
        self.listbox.bind("<<ListboxSelect>>", self.on_list_select)
        self.map_canvas = tk.Canvas(right, width=MAP_W, height=MAP_H, highlightthickness=0)
        self.map_canvas.pack()
        self.map_canvas.bind("<Button-1>", self.on_map_click)
        self.lens = tk.Canvas(right, width=LENS * LENS_SCALE, height=LENS * LENS_SCALE, highlightthickness=0)
        self.lens.pack()
        self.canvas.bind("<Button-1>", self.on_click)
        self.canvas.bind("<Button-3>", self.on_right_click)
        self.canvas.bind("<Motion>", self.on_motion)
        for key, fn in (
            (".", lambda e=None: self.step(1)), (",", lambda e=None: self.step(-1)),
            ("l", lambda e=None: self.step(10)), ("j", lambda e=None: self.step(-10)),
            ("L", lambda e=None: self.step(60)), ("J", lambda e=None: self.step(-60)),
            ("g", self.goto), ("n", self.next_listed), ("p", self.prev_listed), ("k", self.skip), ("q", self.quit),
        ):
            root.bind(key, fn)
        self.load()

    # ---- navigation
    def load(self) -> None:
        self.img = self.get_frame(self.cur)
        self.redraw()

    def step(self, d: int) -> None:
        self.cur = min(max(0, self.cur + d), self.n_frames - 1)
        if self.cur not in self.frames and not self.check_mode:
            self.frames = sorted(set(self.frames) | {self.cur})
        self.idx = self.frames.index(self.cur) if self.cur in self.frames else self.idx
        self.load()

    def goto(self, _e=None) -> None:
        v = self.simpledialog.askinteger("Go to frame", f"frame number (0..{self.n_frames - 1})", parent=self.root)
        if v is not None:
            self.step(v - self.cur)

    def next_listed(self, _e=None) -> None:
        if self.idx + 1 < len(self.frames):
            self.idx += 1
            self.cur = self.frames[self.idx]
            self.load()

    def prev_listed(self, _e=None) -> None:
        if self.idx > 0:
            self.idx -= 1
            self.cur = self.frames[self.idx]
            self.load()

    # ---- editing
    def set_clicked(self, x: float, y: float) -> None:
        if self.selected is None:
            return
        self.session.add_click(self.cur, self.selected, (x, y))
        names = self.names
        placed = self.session.points(self.cur) if not self.check_mode else self.session.clicks.get(self.cur, {})
        for n in names[names.index(self.selected) + 1 :]:  # move on to the next landmark that has no click yet
            if n not in placed:
                self.select(n)
                break
        self.redraw()

    def on_click(self, e) -> None:
        self.set_clicked(e.x / self.scale, e.y / self.scale)

    def on_right_click(self, e) -> None:
        if self.check_mode:
            pts = self.session.clicks.get(self.cur, {})
            if pts:
                name = min(pts, key=lambda n: (pts[n][0] - e.x / self.scale) ** 2 + (pts[n][1] - e.y / self.scale) ** 2)
                pts.pop(name)
                self.session.save()
        else:
            self.session.remove_nearest(self.cur, (e.x / self.scale, e.y / self.scale))
        self.redraw()

    def on_list_select(self, _e=None) -> None:
        sel = self.listbox.curselection()
        if sel:
            self.selected = self.names[sel[0]]
            self.redraw_map()

    def select(self, name: str) -> None:
        self.selected = name
        self.listbox.selection_clear(0, "end")
        self.listbox.selection_set(self.names.index(name))
        self.listbox.see(self.names.index(name))

    def on_map_click(self, e) -> None:
        _, where = pitch_map(self.spec, set(), None)
        best = min(where, key=lambda n: (where[n][0] - e.x) ** 2 + (where[n][1] - e.y) ** 2)
        if (where[best][0] - e.x) ** 2 + (where[best][1] - e.y) ** 2 <= 14 ** 2:
            self.select(best)
            self.redraw_map()

    def skip(self, _e=None) -> None:
        if self.check_mode:
            self.session.skip(self.cur)
            self.frames = self.session.active_candidates()
            if not self.frames:
                return
            self.idx = min(self.idx, len(self.frames) - 1)
            self.cur = self.frames[self.idx]
            self.load()

    def on_motion(self, e) -> None:
        if self.img is None:
            return
        x, y = int(e.x / self.scale), int(e.y / self.scale)
        h = LENS // 2
        x0, y0 = max(0, min(self.fw - LENS, x - h)), max(0, min(self.fh - LENS, y - h))
        crop = self.img[y0 : y0 + LENS, x0 : x0 + LENS]
        big = cv2.resize(crop, None, fx=LENS_SCALE, fy=LENS_SCALE, interpolation=cv2.INTER_NEAREST)
        cx, cy = (x - x0) * LENS_SCALE + LENS_SCALE // 2, (y - y0) * LENS_SCALE + LENS_SCALE // 2
        cv2.drawMarker(big, (cx, cy), (0, 0, 255), cv2.MARKER_CROSS, 20, 1)
        self._lens_photo = self.tk.PhotoImage(data=_png_data(big))
        self.lens.create_image(0, 0, image=self._lens_photo, anchor="nw")

    # ---- drawing
    def redraw_map(self) -> None:
        pts = self.session.clicks.get(self.cur, {})
        m, _ = pitch_map(self.spec, set(pts), self.selected)
        self._map_photo = self.tk.PhotoImage(data=_png_data(m))
        self.map_canvas.create_image(0, 0, image=self._map_photo, anchor="nw")

    def redraw(self) -> None:
        pts = self.session.clicks.get(self.cur, {})
        overlay = [] if self.check_mode else self.session.overlay_lines(self.cur)
        shown = draw_frame(self.img, pts, overlay, self.selected)
        if self.scale != 1.0:
            shown = cv2.resize(shown, None, fx=self.scale, fy=self.scale, interpolation=cv2.INTER_AREA)
        self._photo = self.tk.PhotoImage(data=_png_data(shown))
        self.canvas.create_image(0, 0, image=self._photo, anchor="nw")
        self.redraw_map()
        if self.check_mode:
            done = len(self.session.done_frames())
            txt = (f"CHECK frame {self.cur} [{self.idx + 1}/{len(self.frames)}]  points {len(pts)} (need 4+)   "
                   f"frames with 4+ points: {done}/{self.session.n_wanted}   selected: {self.selected}")
        else:
            h = self.session.homography(self.cur)
            fit = "" if h is None else f"  fit rms {h[1]:.2f} m / {h[2]:.1f} px"
            txt = (f"ANCHOR frame {self.cur} [{self.idx + 1}/{len(self.frames)}]  {self.session.frame_status(self.cur)}{fit}   "
                   f"anchor frames saved: {self.session.valid_frames()}   selected: {self.selected}")
        self.status.config(text=txt)

    def quit(self, _e=None) -> None:
        self.session.save()
        self.root.destroy()


# ---------------------------------------------------------------------------------------------- orientation


def orientation_views(img: np.ndarray, spec: PitchSpec) -> tuple[list[np.ndarray], list[float]] | None:
    """The automatic fit of one frame drawn twice (the fit and its half turn) with G1 / G2 marked, and the headings."""
    from sptb_cv.camera.autoinit import heading_deg
    from sptb_cv.camera.tracker import CameraParams, CameraTracker

    h, w = img.shape[:2]
    tr = CameraTracker(spec, {}, CameraParams(), (w, h))
    cands = tr.auto_candidates(img)
    if len(cands) < 2:
        return None
    work = cv2.resize(img, tr.work_size, interpolation=cv2.INTER_AREA) if tr.scale < 0.999 else img.copy()
    views, heads = [], []
    for c in cands[:2]:
        hinv = np.linalg.inv(c.h_work)
        v = work.copy()
        for xy in [apply_h(hinv, pl) for pl in model_polylines(spec, 0.5).values()]:
            for seg in _split_runs(xy, np.isfinite(xy).all(axis=1)):
                if len(seg) >= 2:
                    cv2.polylines(v, [np.round(seg).astype(np.int32).reshape(-1, 1, 2)], False, (255, 255, 0), 1, cv2.LINE_AA)
        for name, pt in (("G1", (0.0, spec.width_m / 2)), ("G2", (spec.length_m, spec.width_m / 2))):
            q = apply_h(hinv, np.array([pt]))[0]
            x = float(np.clip(q[0], 20, v.shape[1] - 40)) if np.isfinite(q).all() else 20.0
            y = float(np.clip(q[1], 20, v.shape[0] - 10)) if np.isfinite(q).all() else 20.0
            cv2.putText(v, name, (int(x), int(y)), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (0, 0, 255) if name == "G1" else (255, 160, 0), 2)
        views.append(v)
        heads.append(float(heading_deg(c.h_work, tr.work_size)))
    return views, heads


def run_orient(get_frame, video_name: str, frame: int, spec: PitchSpec, out: Path, choice: str | None = None) -> int:
    from sptb_cv.camera.orientation import save_orientation

    got = orientation_views(get_frame(frame), spec)
    if got is None:
        print(f"no automatic fit on frame {frame}; pick another frame with the pitch lines clearly visible", file=sys.stderr)
        return 2
    views, heads = got
    if choice is None:
        import tkinter as tk

        root = tk.Tk()
        root.title(f"{video_name} frame {frame}: where is G1 (red)? press 1 (left) or 2 (right), q = cancel")
        comp = np.hstack(views)
        photo = tk.PhotoImage(data=_png_data(comp))
        cv = tk.Canvas(root, width=comp.shape[1], height=comp.shape[0])
        cv.pack()
        cv.create_image(0, 0, image=photo, anchor="nw")
        picked: list[str] = []
        for key in ("1", "2"):
            root.bind(key, lambda e, k=key: (picked.append(k), root.destroy()))
        root.bind("q", lambda e: root.destroy())
        root.mainloop()
        if not picked:
            print("cancelled, nothing written")
            return 1
        choice = picked[0]
    idx = 0 if choice == "1" else 1
    save_orientation(out, video_name, heads[idx], frame, choice)
    print(f"wrote {out} (heading {heads[idx]:.1f} deg)")
    return 0


# ---------------------------------------------------------------------------------------------- score / selftest


def run_score(checks_path: Path, run_out: Path, anchors: Path | None, out_json: Path | None) -> int:
    from sptb_cv.camera.runio import homographies_from_run

    checks = json.loads(Path(checks_path).read_text(encoding="utf-8"))
    anchor_frames = {a.frame for a in load_anchors(anchors).anchors} if anchors and Path(anchors).is_file() else None
    h_by_frame = homographies_from_run(run_out)
    res = score_checks(checks, h_by_frame, anchor_frames)
    print(json.dumps({k: v for k, v in res.items() if k != "per_frame"}, indent=2))
    if out_json:
        Path(out_json).parent.mkdir(parents=True, exist_ok=True)
        Path(out_json).write_text(json.dumps(res, indent=2), encoding="utf-8")
    return 0


def selftest() -> int:
    """Synthetic frame + simulated clicks: session logic, JSON round trip, scoring; GUI too when a display exists."""
    from sptb_cv.camera.homography import apply_h
    from sptb_cv.camera.synth import camera_h, render_texture, render_view

    spec = PitchSpec()
    tex, ppm = render_texture(spec, ppm=14)
    h_p2i = camera_h(80.0, 0.85, (1280, 720))
    img = render_view(tex, ppm, h_p2i, (1280, 720))
    lm = landmarks(spec)
    h_i2p = np.linalg.inv(h_p2i)
    visible = [n for n in lm if (lambda p: p is not None and 5 < p[0] < 1275 and 5 < p[1] < 715)(apply_h(h_p2i, np.array([lm[n]]))[0])]
    ok = True
    with tempfile.TemporaryDirectory() as tmp:
        path = Path(tmp) / "anchors" / "selftest.json"
        s = AnchorSession(path, "selftest.mp4", (1280, 720), spec)
        for n in visible[:6]:  # "clicks" at the exact projected positions (a real person clicks, this is only a test)
            s.add_click(40, n, tuple(apply_h(h_p2i, np.array([lm[n]]))[0]))
        h = s.homography(40)
        ok &= h is not None and h[1] < 1e-3
        s2 = AnchorSession(path, "selftest.mp4", (1280, 720), spec)
        ok &= s2.valid_frames() == [40] and len(s2.points(40)) == 6
        print("anchor session:", "PASS" if ok else "FAIL", f"{len(visible)} landmarks visible, fit rms {h[1]:.2e} m" if h else "")
        cand = sample_check_frames(0, 99, 5, seed=7)
        ok &= cand == sample_check_frames(0, 99, 5, seed=7) and len(cand) == 10
        chk = CheckSession(Path(tmp) / "checks.json", "selftest.mp4", (1280, 720), spec, 7, cand, 5)
        for n in visible[:5]:
            chk.add_click(40, n, tuple(apply_h(h_p2i, np.array([lm[n]]))[0] + 1.0))  # one pixel off
        res = score_checks(json.loads(chk.path.read_text(encoding="utf-8")), {40: h_i2p})
        good = res["frames_scored"] == 1 and res["error_m"]["median"] is not None and res["error_m"]["median"] < 0.5
        res_unknown = score_checks(json.loads(chk.path.read_text(encoding="utf-8")), {40: None})
        good &= res_unknown["frames_unknown"] == 1 and res_unknown["frames_scored"] == 0
        print("check scoring:", "PASS" if good else "FAIL", res["error_m"])
        ok &= good
        from sptb_cv.camera.orientation import load_orientation

        oimg = render_view(tex, ppm, camera_h(78.0, 0.9, (640, 360)), (640, 360))
        orient_path = Path(tmp) / "orientation" / "selftest.json"
        rc = run_orient(lambda f: oimg, "selftest.mp4", 0, spec, orient_path, choice="1")
        o_ok = rc == 0 and abs(load_orientation(orient_path)) <= 360.0
        print("orientation file:", "PASS" if o_ok else "FAIL")
        ok &= o_ok
        gui = None
        try:
            import tkinter as tk

            root = tk.Tk()
            s3 = AnchorSession(Path(tmp) / "gui.json", "selftest.mp4", (1280, 720), spec)
            app = App(root, lambda f: img, 100, (1280, 720), s3, [40], False, spec)
            root.update()
            app.select(visible[0])
            px = apply_h(h_p2i, np.array([lm[visible[0]]]))[0]
            app.canvas.event_generate("<Button-1>", x=int(px[0] * app.scale), y=int(px[1] * app.scale))
            root.update()
            gui = len(s3.points(40)) == 1
            root.destroy()
        except Exception as exc:  # noqa: BLE001 - headless machine: logic part still counts
            print("GUI selftest NOT RUN:", type(exc).__name__, exc)
        if gui is not None:
            print("GUI click:", "PASS" if gui else "FAIL")
            ok &= gui
    print("SELFTEST", "PASS" if ok else "FAIL")
    return 0 if ok else 1


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--video", type=Path)
    ap.add_argument("--anchors", type=Path, help="anchors JSON (default <video folder>/../anchors/<clip>.json)")
    ap.add_argument("--frames", default="", help="comma separated frame numbers to start with (anchor mode)")
    ap.add_argument("--check", action="store_true", help="collect accuracy-check clicks on fixed-seed random frames")
    ap.add_argument("--checks", type=Path, help="checks JSON (default <video folder>/../checks/<clip>.json)")
    ap.add_argument("--n", type=int, default=20)
    ap.add_argument("--seed", type=int, default=7)
    ap.add_argument("--first", type=int, default=0)
    ap.add_argument("--last", type=int, default=None)
    ap.add_argument("--print-frames", action="store_true", help="print the check candidate frames and exit")
    ap.add_argument("--score", action="store_true")
    ap.add_argument("--run-out", type=Path, help="sptb_cv run output folder (manifest.json + camera/ parts) for --score")
    ap.add_argument("--out-json", type=Path)
    ap.add_argument("--pitch-length", type=float, default=105.0)
    ap.add_argument("--pitch-width", type=float, default=68.0)
    ap.add_argument("--pitch-status", choices=("assumed", "confirmed"), default="assumed")
    ap.add_argument("--orientation-note", default="", help="free text: which goal in the picture is G1 (recorded in the file)")
    ap.add_argument("--orient", action="store_true", help="one-time G1/G2 choice for the automatic fit")
    ap.add_argument("--frame", type=int, default=0, help="frame for --orient")
    ap.add_argument("--orientation-out", type=Path)
    ap.add_argument("--selftest", action="store_true")
    args = ap.parse_args(argv)

    if args.selftest:
        return selftest()
    if args.score:
        if not (args.checks and args.run_out):
            ap.error("--score needs --checks and --run-out")
        return run_score(args.checks, args.run_out, args.anchors, args.out_json)
    if not args.video:
        ap.error("--video is required")
    spec = PitchSpec(args.pitch_length, args.pitch_width, args.pitch_status)
    stem = args.video.stem
    root_dir = args.video.parent.parent
    get_frame, n_frames, size = video_frame_source(args.video)
    if args.orient:
        out = args.orientation_out or root_dir / "orientation" / f"{stem}.json"
        return run_orient(get_frame, args.video.name, args.frame, spec, out)
    last = n_frames - 1 if args.last is None else min(args.last, n_frames - 1)
    if args.check:
        checks_path = args.checks or root_dir / "checks" / f"{stem}.json"
        anchor_frames: set[int] = set()
        a_path = args.anchors or root_dir / "anchors" / f"{stem}.json"
        if Path(a_path).is_file():
            anchor_frames = {a.frame for a in load_anchors(a_path).anchors}
        cands = sample_check_frames(args.first, last, args.n, args.seed, exclude=anchor_frames)
        sess = CheckSession(checks_path, args.video.name, size, spec, args.seed, cands, args.n)
        frames = sess.active_candidates()
        if args.print_frames:
            print(",".join(map(str, cands)))
            return 0
    else:
        a_path = args.anchors or root_dir / "anchors" / f"{stem}.json"
        sess = AnchorSession(a_path, args.video.name, size, spec, args.orientation_note)
        frames = sorted({int(x) for x in args.frames.split(",") if x.strip()} | set(sess.clicks)) or [0]
        if args.print_frames:
            print(",".join(map(str, frames)))
            return 0
    import tkinter as tk

    root = tk.Tk()
    App(root, get_frame, n_frames, size, sess, frames, args.check, spec)
    root.mainloop()
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except AnchorError as exc:
        print(f"error: {exc}", file=sys.stderr)
        raise SystemExit(2)
