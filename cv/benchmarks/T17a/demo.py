"""T17a demo: ~30 s video from a TEST-split segment of 117093 plus three stills (hit, miss, false detection).

Detector circles (with score) = new tiled ball detector at the val-selected threshold; green cross = AI-confirmed label
(F-41: not human), shown on its own frame and held for HOLD frames so it can be seen. The view is a 1280x720 window of
the 4096x1080 panorama that follows the strongest detection (no down-scaling, so the 14 px ball stays visible).
Output is outside git: <data>/reports/demos/. Throwaway script; run in cv\\.venv (DirectML).

  python cv/benchmarks/T17a/demo.py --onnx <ball.onnx> --thr 0.3 [--stills-only]
"""

from __future__ import annotations

import argparse
import pickle
import sys
from pathlib import Path

import av
import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "src"))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from eval_test import DATA, OUT, VIDEO, session  # noqa: E402
from sptb_cv.ball import review as rv  # noqa: E402
from sptb_cv.ball.tiled import TiledBallDetector  # noqa: E402
from sptb_cv.train import ball_data as bd  # noqa: E402

DEMO_DIR = DATA / "reports" / "demos"
WIN = 600  # frames of the running segment (24 s); label holds add ~5 s
HOLD = 12
VW, VH = 1280, 720
GREEN, RED, WHITE = (0, 230, 0), (0, 0, 255), (255, 255, 255)


def pick_window(labels: dict[int, dict], n_frames: int, fps: float) -> int:
    """Start frame of the WIN-frame window fully inside ONE test segment with the most labelled frames."""
    split = rv.split_by_time(n_frames, fps, seed=17)
    test = (split == 2).astype(np.int8)
    best, best_n = None, -1
    for start in range(0, n_frames - WIN, 25):
        if test[start : start + WIN].all():
            n = sum(1 for f in labels if start <= f < start + WIN)
            if n > best_n:
                best, best_n = start, n
    assert best is not None
    return best


def draw(img, dets, thr, label, cx0, cy0, caption):
    view = img[cy0 : cy0 + VH, cx0 : cx0 + VW].copy()
    for x, y, s in dets:
        if s >= thr:
            p = (int(round(x - cx0)), int(round(y - cy0)))
            cv2.circle(view, p, 14, RED, 2, cv2.LINE_AA)
            cv2.putText(view, f"{s:.2f}", (p[0] + 16, p[1] - 12), cv2.FONT_HERSHEY_SIMPLEX, 0.6, RED, 2, cv2.LINE_AA)
    if label is not None:
        p = (int(round(label[0] - cx0)), int(round(label[1] - cy0)))
        cv2.drawMarker(view, p, GREEN, cv2.MARKER_CROSS, 14, 1, cv2.LINE_AA)
    cv2.rectangle(view, (0, 0), (VW, 30), (0, 0, 0), -1)
    cv2.putText(view, caption, (8, 21), cv2.FONT_HERSHEY_SIMPLEX, 0.6, WHITE, 1, cv2.LINE_AA)
    return view


def window_origin(cx, cy, fw, fh):
    return int(min(max(0, cx - VW / 2), fw - VW)), int(min(max(0, cy - VH / 2), fh - VH))


def make_video(a, labels) -> None:
    cap = cv2.VideoCapture(str(VIDEO))
    fw, fh = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    n_frames, fps = int(cap.get(cv2.CAP_PROP_FRAME_COUNT)), cap.get(cv2.CAP_PROP_FPS)
    start = pick_window(labels, n_frames, fps)
    pkl = DEMO_DIR / "_demo_dets.pkl"
    dets = pickle.loads(pkl.read_bytes()) if pkl.is_file() else {}
    det = TiledBallDetector(session(a.onnx, a.device_id))
    cap.set(cv2.CAP_PROP_POS_FRAMES, start)
    imgs_needed = []
    out_path = DEMO_DIR / "T17a_ball_117093_test.mp4"
    DEMO_DIR.mkdir(parents=True, exist_ok=True)
    container = av.open(str(out_path), "w")  # libx264 only for this local report video (same practice as T30)
    stream = container.add_stream("libx264", rate=int(round(fps)))
    stream.width, stream.height, stream.pix_fmt = VW, VH, "yuv420p"
    stream.options = {"crf": "26", "preset": "veryfast"}

    class _W:
        @staticmethod
        def write(bgr):
            fr = av.VideoFrame.from_ndarray(np.ascontiguousarray(bgr), format="bgr24").reformat(format="yuv420p")
            for pkt in stream.encode(fr):
                container.mux(pkt)

    wr = _W()
    centre = None
    for k in range(WIN):
        f = start + k
        ok, img = cap.read()
        assert ok
        if f not in dets:
            dets[f] = det.detect_frame(img, 0.01)
        d = dets[f]
        top = d[d[:, 2] >= a.thr] if len(d) else d
        if len(top):
            t = top[np.argmax(top[:, 2])]
            centre = (t[0], t[1]) if centre is None else (0.85 * centre[0] + 0.15 * t[0], 0.85 * centre[1] + 0.15 * t[1])
        lab = labels.get(f)
        lab_xy = (lab["x"], lab["y"]) if lab and lab["visible"] else None
        if centre is None:
            centre = lab_xy or (fw / 2, fh / 2)
        cx0, cy0 = window_origin(centre[0], centre[1], fw, fh)
        cap_txt = f"T17a ball detector (RF-DETR-N, tiles) | test segment of 117093 | frame {f} | t={f / fps:6.1f}s | thr {a.thr}"
        wr.write(draw(img, d, a.thr, lab_xy, cx0, cy0, cap_txt))
        if lab is not None:
            msg = "AI label (Claude), not human: " + ("cross = ball position" if lab["visible"] else "ball NOT visible in reviewed region")
            held = draw(img, d, a.thr, lab_xy, cx0, cy0, msg)
            for _ in range(HOLD):
                wr.write(held)
        if k % 100 == 0:
            print("frame", k, flush=True)
    for pkt in stream.encode():
        container.mux(pkt)
    container.close()
    cap.release()
    pkl.write_bytes(pickle.dumps(dets))
    print("video", out_path, f"{out_path.stat().st_size / 1e6:.1f} MB", "start", start, "labels in window",
          sum(1 for f in labels if start <= f < start + WIN))


def make_stills(a, labels) -> None:
    store = pickle.loads((OUT / "test_dets.pkl").read_bytes())["ours"]
    cap = cv2.VideoCapture(str(VIDEO))
    fw, fh = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    hit = miss = false = None
    for f in sorted(labels):
        lab, d = labels[f], store[f]
        d = d[d[:, 2] >= a.thr] if len(d) else d
        if lab["visible"]:
            dist = np.hypot(d[:, 0] - lab["x"], d[:, 1] - lab["y"]) if len(d) else np.array([])
            if len(d) and dist.min() <= 10 and hit is None and d[np.argmin(dist)][2] > 0.6 and not lab["tag"]:
                hit = (f, "HIT: detection within 10 px of the AI label")
            if len(d) == 0 and miss is None and not lab["tag"]:
                miss = (f, "MISS: AI label has no detection above the threshold")
            if len(d) and (dist > 30).any() and false is None and d[dist > 30][:, 2].max() > 0.5:
                false = (f, "FALSE DETECTION: strong circle far from the AI label (could also be a spare ball)")
    for name, pick in (("hit", hit), ("miss", miss), ("false", false)):
        if pick is None:
            print("no still for", name)
            continue
        f, cap_txt = pick
        cap.set(cv2.CAP_PROP_POS_FRAMES, f)
        ok, img = cap.read()
        lab = labels[f]
        d = store[f]
        cx0, cy0 = window_origin(lab["x"], lab["y"], fw, fh)
        v = draw(img, d, a.thr, (lab["x"], lab["y"]), cx0, cy0, f"{cap_txt} | frame {f} | thr {a.thr}")
        cv2.imwrite(str(DEMO_DIR / f"T17a_ball_still_{name}.png"), v)
        print("still", name, f)
    cap.release()


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--onnx", type=Path)
    ap.add_argument("--thr", type=float, required=True)
    ap.add_argument("--device-id", type=int, default=1)
    ap.add_argument("--stills-only", action="store_true")
    a = ap.parse_args()
    labels = {r["frame"]: r for r in bd.read_label_rows(DATA / "labels" / "ball" / "117093_1st.csv", split="test")}
    if not a.stills_only:
        make_video(a, labels)
    make_stills(a, labels)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
