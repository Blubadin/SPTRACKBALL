"""Zero-shot COCO "sports ball" baseline: 5 models x {full_frame, tiled 1x8}.

Two modes:
  * with ``--labels <csv>``   : recall@10/20 px, false detections per frame and fps on the labelled frames
                                (frames absent from the CSV are UNKNOWN and skipped).
  * without ``--labels``      : label-free run on a fixed-seed sample of frames: fps and detections per
                                frame only. NO recall/FP can be computed without ball labels.

Usage (PYTHONPATH=cv/src), device ids as in T03 (DirectML device_id=1 = RTX 4050):
    python run_baseline.py --video V.mp4 --sample 200 --seed 7 --backend dml_dev1 --out speed_dml_dev1.json
    python run_baseline.py --video V.mp4 --labels L.csv --backend dml_dev1 --out baseline_dml_dev1.json
"""

from __future__ import annotations

import argparse
import json
import platform
from pathlib import Path

import cv2
import numpy as np

from sptb_cv import models, paths, runtime
from sptb_cv.ball.baseline import DEFAULT_THRESHOLDS, RunResult, baseline_row, candidate_stats, run_detector
from sptb_cv.ball.detector import OnnxBallDetector
from sptb_cv.ball.labels import read_labels_csv, sample_frames
from sptb_cv.detect.tiling import compute_pitch_tiles

MODELS = ["rf-detr-n", "rf-detr-s", "rf-detr-m", "yolox-s", "yolox-m"]
STRATEGIES = ["full_frame", "tiled"]


def create_session(model: str, backend: str):
    if backend in ("cuda", "cpu"):
        return models.load_onnx(model, device=backend)
    dev = {"dml_dev0": 0, "dml_dev1": 1}[backend]
    ort = runtime.import_onnxruntime()
    so = ort.SessionOptions()
    so.add_session_config_entry("session.intra_op.allow_spinning", "0")
    so.add_session_config_entry("session.inter_op.allow_spinning", "0")
    reg = models.load_registry()[model]
    path = paths.get_models_dir() / "onnx" / reg["onnx_filename"]
    return ort.InferenceSession(
        str(path),
        sess_options=so,
        providers=[("DmlExecutionProvider", {"device_id": dev}), "CPUExecutionProvider"],
    )


def load_frames(video: Path, frames: list[int]) -> list[tuple[int, np.ndarray]]:
    """Decode the requested frames (ascending). Held in RAM: 4096x1080x3 = 13 MB each, so keep N <= ~300."""
    cap = cv2.VideoCapture(str(video))
    out = []
    last = -2
    for f in sorted(frames):
        if f != last + 1:
            cap.set(cv2.CAP_PROP_POS_FRAMES, f)
        ok, img = cap.read()
        if not ok:
            raise RuntimeError(f"cannot decode frame {f}")
        out.append((f, img))
        last = f
    cap.release()
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--video", type=Path, required=True)
    ap.add_argument("--labels", type=Path, default=None)
    ap.add_argument("--sample", type=int, default=200, help="label-free mode: number of sampled frames")
    ap.add_argument("--seed", type=int, default=7)
    ap.add_argument("--backend", choices=["cuda", "dml_dev0", "dml_dev1", "cpu"], default="dml_dev1")
    ap.add_argument("--models", nargs="+", default=MODELS)
    ap.add_argument("--strategies", nargs="+", default=STRATEGIES)
    ap.add_argument("--out", type=Path, required=True)
    args = ap.parse_args()

    cap = cv2.VideoCapture(str(args.video))
    n_frames = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    w, h = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    cap.release()
    labels = read_labels_csv(args.labels) if args.labels else None
    frames = sorted(labels) if labels is not None else sample_frames(n_frames, args.sample, args.seed)
    tiles = compute_pitch_tiles(w, h)
    report = {
        "video": str(args.video),
        "mode": "labelled" if labels is not None else "label_free_speed_and_candidates",
        "backend": args.backend,
        "n_frames_evaluated": len(frames),
        "frame_size": [w, h],
        "tiles_1x8": [[t.x0, t.y0, t.x1, t.y1] for t in tiles],
        "thresholds": list(DEFAULT_THRESHOLDS),
        "python": platform.python_version(),
        "rows": [],
    }
    cache: dict = {"frames": None}
    for model in args.models:
        det = OnnxBallDetector(model, create_session(model, args.backend))
        for strategy in args.strategies:
            tiles_arg = tiles if strategy == "tiled" else None
            fn = lambda img: det.detect_frame(img, strategy=strategy, score_threshold=0.05, tiles=tiles_arg)  # noqa: E731
            # decode once and keep in RAM (<= ~300 frames of 13 MB) so every config sees identical pixels
            if cache["frames"] is None:
                cache["frames"] = load_frames(args.video, frames)
            runs = [run_detector(iter(cache["frames"]), fn, warmup=fn)]
            merged = RunResult(
                [f for r in runs for f in r.frames],
                [d for r in runs for d in r.dets],
                sum(r.infer_seconds for r in runs),
                [t for r in runs for t in r.per_frame_ms],
            )
            row = {"model": model, "strategy": strategy, "fps": merged.fps, "ms_per_frame": float(np.mean(merged.per_frame_ms))}
            row["candidates"] = candidate_stats(merged)
            if labels is not None:
                row.update(baseline_row(merged, labels))
            report["rows"].append(row)
            print(model, strategy, f"fps={merged.fps:.2f}", flush=True)
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(report, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
