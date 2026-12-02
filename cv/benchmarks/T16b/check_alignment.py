"""Check how GSR annotation frames map onto the half-match video frames.

Two checks per anchor frame A (video frame index, 0-based):
  1. numeric: run the tiled RF-DETR person detector on frames A..A+N-1 and compare to the GSR person boxes
     taken from file number (frame + 1 + k); report mean IoU for shifts k in -2..2. The best k is the offset.
  2. visual: draw the GSR boxes of file number A+1 on video frame A, crop and save PNG (outside git).

Usage (PYTHONPATH=cv/src): python check_alignment.py --model rf-detr-n --device-id 1
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import cv2
import numpy as np

from sptb_cv import models, paths, runtime
from sptb_cv.detect.onnx_detector import OnnxPersonDetector
from sptb_cv.detect.tiling import compute_pitch_tiles
from sptb_cv.eval.detection import compute_iou_matrix

DATA = paths.get_data_dir()
VIDEO = DATA / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4"
BOXES = DATA / "cache" / "T16b" / "117093_1st_boxes.npz"
OUT = DATA / "reports" / "T16b"


def make_session(name: str, device_id: int):
    ort = runtime.import_onnxruntime()
    so = ort.SessionOptions()
    reg = models.load_registry()[name]
    onnx_path = paths.get_models_dir() / "onnx" / reg["onnx_filename"]
    return ort.InferenceSession(
        str(onnx_path),
        sess_options=so,
        providers=[("DmlExecutionProvider", {"device_id": device_id}), "CPUExecutionProvider"],
    )


def gt_boxes(rows: np.ndarray, frame0: int) -> np.ndarray:
    sel = rows[(rows[:, 0] == frame0) & np.isin(rows[:, 1], (1, 2, 3))]
    cx, cy, w, h = sel[:, 3], sel[:, 4], sel[:, 5], sel[:, 6]
    return np.column_stack((cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2))


def mean_iou(det: np.ndarray, gt: np.ndarray) -> tuple[float, int]:
    if len(det) == 0 or len(gt) == 0:
        return 0.0, 0
    iou = compute_iou_matrix(det, gt)
    best = iou.max(axis=1)
    ok = best >= 0.3
    return (float(best[ok].mean()) if ok.any() else 0.0), int(ok.sum())


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", default="rf-detr-n")
    ap.add_argument("--device-id", type=int, default=1)
    ap.add_argument("--anchors", type=int, nargs="+", default=[100, 12000, 30000, 48000, 66000])
    ap.add_argument("--seq-anchor", type=int, default=3000, help="reach this anchor by sequential grab() from 0")
    ap.add_argument("--n", type=int, default=7)
    args = ap.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)

    rows = np.load(BOXES)["rows"]
    det = OnnxPersonDetector(args.model, session=make_session(args.model, args.device_id))
    tiles = None
    cap = cv2.VideoCapture(str(VIDEO))
    n_frames = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    fps = cap.get(cv2.CAP_PROP_FPS)
    w, h = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    tiles = compute_pitch_tiles(w, h)
    result = {"video": str(VIDEO), "frames": n_frames, "fps": fps, "size": [w, h], "model": args.model, "anchors": []}

    def run_anchor(anchor: int, mode: str) -> None:
        frames = []
        for _ in range(args.n):
            ok, fr = cap.read()
            if not ok:
                break
            frames.append(fr)
        dets = [det.detect_frame(fr, strategy="tiled", score_threshold=0.5, tiles=tiles)[0] for fr in frames]
        per_k = {}
        for k in range(-2, 3):
            vals, tps = [], 0
            for i in range(2, len(frames) - 2):
                m, tp = mean_iou(dets[i], gt_boxes(rows, anchor + i + k))
                vals.append(m)
                tps += tp
            per_k[k] = {"mean_iou": float(np.mean(vals)), "tp": tps}
        best = max(per_k, key=lambda k: per_k[k]["mean_iou"])
        result["anchors"].append({"anchor": anchor, "mode": mode, "per_shift": per_k, "best_shift": best})
        print(anchor, mode, {k: round(v["mean_iou"], 4) for k, v in per_k.items()}, "best", best)
        # overlay: GSR boxes of the same index (shift 0) on the decoded frame; crop around players
        img = frames[0].copy()
        g = gt_boxes(rows, anchor)
        for b in g:
            cv2.rectangle(img, (int(b[0]), int(b[1])), (int(b[2]), int(b[3])), (0, 255, 255), 1)
        cxm = int(np.median((g[:, 0] + g[:, 2]) / 2)) if len(g) else w // 2
        x0 = int(np.clip(cxm - 700, 0, w - 1400))
        crop = img[:, x0 : x0 + 1400]
        cv2.imwrite(str(OUT / f"align_{mode}_{anchor:06d}.png"), crop)

    for a in args.anchors:
        cap.set(cv2.CAP_PROP_POS_FRAMES, a)
        run_anchor(a, "seek")
    cap.release()
    cap = cv2.VideoCapture(str(VIDEO))
    for _ in range(args.seq_anchor):
        cap.grab()
    run_anchor(args.seq_anchor, "sequential")
    cap.release()
    (OUT / "alignment.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
