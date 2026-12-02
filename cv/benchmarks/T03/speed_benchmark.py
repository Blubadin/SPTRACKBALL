"""Speed benchmark on first 300 frames of 132877.mp4 separating decode / infer / track."""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from typing import Any

import cv2
import numpy as np

from sptb_cv import models, paths, runtime
from sptb_cv.detect.onnx_detector import OnnxPersonDetector
from sptb_cv.detect.tiling import compute_pitch_tiles
from sptb_cv.eval.mot_io import read_video_metadata
from sptb_cv.track.runners import TrackerConfig, track_from_detections


def _create_session(model_name: str, backend: str) -> Any:
    if backend == "cuda":
        return models.load_onnx(model_name, device="cuda")
    if backend == "cpu":
        return models.load_onnx(model_name, device="cpu")
    if backend in {"dml_dev0", "dml_dev1"}:
        dev_id = 0 if backend == "dml_dev0" else 1
        ort = runtime.import_onnxruntime()
        so = ort.SessionOptions()
        so.add_session_config_entry("session.intra_op.allow_spinning", "0")
        so.add_session_config_entry("session.inter_op.allow_spinning", "0")
        reg = models.load_registry()[model_name]
        onnx_path = paths.get_models_dir() / "onnx" / reg["onnx_filename"]
        return ort.InferenceSession(
            str(onnx_path),
            sess_options=so,
            providers=[("DmlExecutionProvider", {"device_id": dev_id}), "CPUExecutionProvider"],
        )
    raise ValueError(f"Unknown backend: {backend}")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Benchmark 300 frames of 132877.mp4.")
    parser.add_argument(
        "--backend",
        required=True,
        choices=["cuda", "dml_dev0", "dml_dev1", "cpu"],
    )
    parser.add_argument(
        "--models",
        nargs="+",
        default=["rf-detr-n", "rf-detr-s", "rf-detr-m", "yolox-s", "yolox-m"],
    )
    parser.add_argument(
        "--strategies",
        nargs="+",
        default=["full_frame", "tiled"],
        choices=["full_frame", "tiled"],
    )
    parser.add_argument("--num-frames", type=int, default=300)
    parser.add_argument("--low-conf-threshold", type=float, default=0.15)
    parser.add_argument("--op-threshold", type=float, default=0.35)
    parser.add_argument("--lost-buffer", type=int, default=30)
    parser.add_argument("--config-json", type=Path, default=None)
    parser.add_argument("--in-process", action="store_true")
    parser.add_argument("--out-json", type=Path, required=True)
    args = parser.parse_args(argv)

    if not args.in_process and (len(args.models) > 1 or len(args.strategies) > 1):
        results: list[dict[str, object]] = []
        with tempfile.TemporaryDirectory(prefix="sptb_spd_") as td:
            tmp_dir = Path(td)
            for model_name in args.models:
                for strategy in args.strategies:
                    sub_json = tmp_dir / f"{args.backend}_{model_name}_{strategy}.json"
                    cmd = [
                        sys.executable,
                        str(Path(__file__).resolve()),
                        "--backend",
                        args.backend,
                        "--models",
                        model_name,
                        "--strategies",
                        strategy,
                        "--num-frames",
                        str(args.num_frames),
                        "--low-conf-threshold",
                        str(args.low_conf_threshold),
                        "--op-threshold",
                        str(args.op_threshold),
                        "--lost-buffer",
                        str(args.lost_buffer),
                        "--in-process",
                        "--out-json",
                        str(sub_json),
                    ]
                    if args.config_json is not None:
                        cmd.extend(["--config-json", str(args.config_json)])
                    proc = subprocess.run(cmd, check=False)
                    if sub_json.is_file():
                        sub_recs = json.loads(sub_json.read_text(encoding="utf-8"))
                        results.extend(sub_recs)
                    else:
                        results.append(
                            {
                                "backend": args.backend,
                                "model": model_name,
                                "strategy": strategy,
                                "frames": args.num_frames,
                                "status": f"FAILED: subprocess exited with code {proc.returncode}",
                            }
                        )
        args.out_json.parent.mkdir(parents=True, exist_ok=True)
        args.out_json.write_text(json.dumps(results, indent=2), encoding="utf-8")
        return 0

    overrides: dict[str, dict[str, float | int]] = {}
    if args.config_json is not None and args.config_json.is_file():
        overrides = json.loads(args.config_json.read_text(encoding="utf-8"))

    vpath = paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips" / "132877.mp4"
    vmeta = read_video_metadata(vpath)
    n_frames = min(args.num_frames, vmeta.frame_count)
    tiles = compute_pitch_tiles(vmeta.width, vmeta.height, rows=1, cols=8)

    # Measure sequential video decode for n_frames cleanly
    cap = cv2.VideoCapture(str(vpath))
    frames: list[np.ndarray] = []
    t0_dec = time.perf_counter()
    for _ in range(n_frames):
        ok, frame = cap.read()
        if not ok:
            break
        frames.append(frame)
    decode_s = time.perf_counter() - t0_dec
    cap.release()
    decode_ms = (decode_s / len(frames)) * 1000.0
    print(f"[{args.backend}] Decode {len(frames)}f: {decode_s:.3f}s ({decode_ms:.2f} ms/f)", flush=True)

    results: list[dict[str, object]] = []
    for model_name in args.models:
        for strategy in args.strategies:
            rec: dict[str, object] = {
                "backend": args.backend,
                "model": model_name,
                "strategy": strategy,
                "frames": len(frames),
                "decode_ms": round(decode_ms, 3),
            }
            try:
                sess = _create_session(model_name, args.backend)
                det = OnnxPersonDetector(model_name, session=sess)
                # Warmup 5 frames
                for wf in frames[: min(5, len(frames))]:
                    det.detect_frame(
                        wf,
                        strategy=strategy,
                        score_threshold=0.05,
                        tiles=tiles if strategy == "tiled" else None,
                    )

                det_by_frame: dict[int, tuple[np.ndarray, np.ndarray]] = {}
                t0_inf = time.perf_counter()
                for idx, frame in enumerate(frames):
                    det_by_frame[idx] = det.detect_frame(
                        frame,
                        strategy=strategy,
                        score_threshold=0.05,
                        tiles=tiles if strategy == "tiled" else None,
                    )
                infer_s = time.perf_counter() - t0_inf
                infer_ms = (infer_s / len(frames)) * 1000.0

                bt_ovr = overrides.get(f"{model_name}:{strategy}:bytetrack", {})
                bt_low = float(bt_ovr.get("low_conf_threshold", args.low_conf_threshold))
                bt_op = float(bt_ovr.get("op_threshold", args.op_threshold))
                bt_buf = int(bt_ovr.get("lost_buffer", args.lost_buffer))
                bt_con = int(bt_ovr.get("min_consec", 2))

                t0_bt = time.perf_counter()
                track_from_detections(
                    det_by_frame,
                    num_frames=len(frames),
                    config=TrackerConfig(
                        tracker_type="bytetrack",
                        fps=vmeta.fps,
                        low_conf_threshold=bt_low,
                        operating_score_threshold=bt_op,
                        lost_track_buffer=bt_buf,
                        track_activation_threshold=bt_op,
                        high_conf_det_threshold=bt_op,
                        minimum_consecutive_frames=bt_con,
                    ),
                )
                bt_ms = ((time.perf_counter() - t0_bt) / len(frames)) * 1000.0

                bs_ovr = overrides.get(f"{model_name}:{strategy}:botsort", {})
                bs_low = float(bs_ovr.get("low_conf_threshold", args.low_conf_threshold))
                bs_op = float(bs_ovr.get("op_threshold", args.op_threshold))
                bs_buf = int(bs_ovr.get("lost_buffer", args.lost_buffer))
                bs_con = int(bs_ovr.get("min_consec", 2))

                t0_bs = time.perf_counter()
                track_from_detections(
                    det_by_frame,
                    num_frames=len(frames),
                    config=TrackerConfig(
                        tracker_type="botsort",
                        fps=vmeta.fps,
                        low_conf_threshold=bs_low,
                        operating_score_threshold=bs_op,
                        lost_track_buffer=bs_buf,
                        track_activation_threshold=bs_op,
                        high_conf_det_threshold=bs_op,
                        minimum_consecutive_frames=bs_con,
                    ),
                )
                bs_ms = ((time.perf_counter() - t0_bs) / len(frames)) * 1000.0

                total_bt_ms = decode_ms + infer_ms + bt_ms
                total_bs_ms = decode_ms + infer_ms + bs_ms
                rec.update(
                    {
                        "infer_ms": round(infer_ms, 3),
                        "infer_fps": round(1000.0 / infer_ms, 2),
                        "track_bytetrack_ms": round(bt_ms, 3),
                        "track_botsort_ms": round(bs_ms, 3),
                        "total_bytetrack_ms": round(total_bt_ms, 3),
                        "total_bytetrack_fps": round(1000.0 / total_bt_ms, 2),
                        "total_botsort_ms": round(total_bs_ms, 3),
                        "total_botsort_fps": round(1000.0 / total_bs_ms, 2),
                        "providers": sess.get_providers(),
                        "status": "OK",
                    }
                )
                del sess
                print(
                    f"[{args.backend} | {model_name:9s} | {strategy:10s}] "
                    f"dec={decode_ms:.1f}ms inf={infer_ms:.1f}ms trk={bt_ms:.2f}/{bs_ms:.2f}ms "
                    f"total_FPS={1000.0/total_bt_ms:.2f}",
                    flush=True,
                )
            except Exception as exc:
                rec["status"] = f"FAILED: {type(exc).__name__}: {exc}"
                print(f"[{args.backend} | {model_name} | {strategy}] FAILED: {exc}", flush=True)
            results.append(rec)

    args.out_json.parent.mkdir(parents=True, exist_ok=True)
    args.out_json.write_text(json.dumps(results, indent=2), encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
