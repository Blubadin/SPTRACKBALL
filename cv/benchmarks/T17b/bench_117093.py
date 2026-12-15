"""T17b benchmark on SoccerTrack v2 clip 117093 (val threshold selection -> one-shot test evaluation).

Strict anti-leakage: operating threshold is selected ONLY on `val` (112 frames); `test` (267 frames) is
evaluated once with the val-selected parameters.

F-41 caveat: Ground-truth labels in `117093_1st.csv` were confirmed by AI (Claude), NOT by a human.
"""

from __future__ import annotations

import argparse
import json
import sys
import time
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "src"))
from sptb_cv import models, paths, runtime  # noqa: E402
from sptb_cv.ball.blob_filter import confirm_low_score_detection  # noqa: E402
from sptb_cv.ball.metrics import FrameResult, summarize  # noqa: E402
from sptb_cv.ball.roi import select_tiles  # noqa: E402
from sptb_cv.ball.tiled import TiledBallDetector  # noqa: E402
from sptb_cv.ball.tracker import BallTracker, BallTrackerParams  # noqa: E402
from sptb_cv.train import ball_data as bd  # noqa: E402

DATA = paths.get_data_dir()
VIDEO = DATA / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4"
LABELS_CSV = DATA / "labels" / "ball" / "117093_1st.csv"
PITCH_MASKS = Path(r"C:\SPTRACKBALL\cv\benchmarks\T03\pitch_masks.json")
OUT_DIR = DATA / "reports" / "T17b"

T17A_RAW_FP_PER_FRAME = 0.217
T17A_RAW_MS_PER_FRAME = 2092.0
VAL_OP_GRID = (0.45, 0.55, 0.65)
WINDOW_PRE = 4  # frames before each sampled labelled frame so Kalman acquires & locks


def _create_dml_session(onnx_path: Path, device_id: int | None):
    ort = runtime.import_onnxruntime()
    so = ort.SessionOptions()
    so.log_severity_level = 3
    so.enable_mem_pattern = False
    so.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
    so.add_session_config_entry("session.intra_op.allow_spinning", "0")
    so.add_session_config_entry("session.inter_op.allow_spinning", "0")
    opts = {"device_id": device_id} if device_id is not None else {"performance_preference": "high_performance", "device_filter": "gpu"}
    sess = ort.InferenceSession(str(onnx_path), sess_options=so, providers=[("DmlExecutionProvider", opts), "CPUExecutionProvider"])
    active = list(sess.get_providers())
    if "DmlExecutionProvider" not in active:
        raise RuntimeError(f"DmlExecutionProvider not active: {active}")
    return sess, active


def _load_pitch_polygon() -> np.ndarray | None:
    if not PITCH_MASKS.is_file():
        return None
    data = json.loads(PITCH_MASKS.read_text(encoding="utf-8"))
    poly = data.get("clips", {}).get("117093", {}).get("polygon")
    return np.asarray(poly, dtype=np.float64) if poly else None


def _eval_split_with_tracker(
    cap: cv2.VideoCapture,
    detector: TiledBallDetector,
    rows: list[dict],
    poly: np.ndarray | None,
    op_thr: float,
    low_thr: float = 0.25,
    blob_assist: bool = True,
) -> dict:
    by_frame = {int(r["frame"]): r for r in rows}
    target_frames = sorted(by_frame.keys())
    w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))
    h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))

    results_frames: dict[int, np.ndarray] = {}
    coverage_visible = 0
    interp_count = 0
    ms_all: list[float] = []
    ms_roi: list[float] = []
    ms_acq: list[float] = []
    tiles_counts: list[int] = []

    last_pos = -2
    for target in target_frames:
        win_start = max(0, target - WINDOW_PRE)
        tracker = BallTracker(
            BallTrackerParams(
                fps=25.0,
                op_threshold=op_thr,
                low_conf_threshold=low_thr,
                max_speed_px_s=2500.0,
                max_interp_gap=6,
                min_consec=2,
            )
        )
        emitted: dict[int, object] = {}
        for f in range(win_start, target + 1):
            if f != last_pos + 1:
                cap.set(cv2.CAP_PROP_POS_FRAMES, f)
            ok, img = cap.read()
            last_pos = f
            if not ok:
                raise RuntimeError(f"Failed to decode frame {f}")
            pred_xy = tracker.predicted_position(f)
            tiles = select_tiles(w, h, pitch_polygon=poly, pred_xy=pred_xy, lost_frames=tracker.lost_frames, roi_lost_frames=3)
            t0 = time.perf_counter()
            dets = detector.detect_frame(img, score_threshold=low_thr, tiles=tiles)
            dt_ms = (time.perf_counter() - t0) * 1000.0
            ms_all.append(dt_ms)
            tiles_counts.append(len(tiles))
            if pred_xy is not None and tracker.lost_frames <= 3:
                ms_roi.append(dt_ms)
            else:
                ms_acq.append(dt_ms)
            if len(dets) and blob_assist:
                keep = np.ones(len(dets), dtype=bool)
                for i, (cx, cy, sc) in enumerate(dets):
                    if sc < op_thr:
                        keep[i] = confirm_low_score_detection(img, float(cx), float(cy), float(sc), pitch_polygon=poly, min_score=low_thr)
                dets = dets[keep]
            for bf in tracker.step(f, dets):
                emitted[bf.frame] = bf
        for bf in tracker.flush():
            emitted[bf.frame] = bf

        bf_target = emitted[target]
        if bf_target.state == "visible" and bf_target.x is not None and bf_target.y is not None:
            results_frames[target] = np.array([[bf_target.x, bf_target.y, bf_target.confidence]], dtype=np.float64)
            coverage_visible += 1
            if bf_target.source == "interpolated":
                interp_count += 1
        else:
            results_frames[target] = np.empty((0, 3), dtype=np.float64)

    frame_results = [
        FrameResult((by_frame[f]["x"], by_frame[f]["y"]) if by_frame[f]["visible"] else None, results_frames[f])
        for f in target_frames
    ]
    s10 = summarize(frame_results, 10.0, 0.0)
    s20 = summarize(frame_results, 20.0, 0.0)
    hits10, fps10 = s10["hits"], s10["false_positives"]
    hits20, fps20 = s20["hits"], s20["false_positives"]
    n_frames = len(target_frames)
    mean_ms = float(np.mean(ms_all)) if ms_all else 0.0
    return {
        "op_threshold": op_thr,
        "n_frames": n_frames,
        "n_gt_visible": int(s10["n_gt_frames"]),
        "recall_10px": round(float(s10["recall"]), 4),
        "precision_10px": round(hits10 / (hits10 + fps10), 4) if (hits10 + fps10) else 0.0,
        "fp_per_frame_10px": round(float(s10["fp_per_frame"]), 4),
        "recall_20px": round(float(s20["recall"]), 4),
        "precision_20px": round(hits20 / (hits20 + fps20), 4) if (hits20 + fps20) else 0.0,
        "fp_per_frame_20px": round(float(s20["fp_per_frame"]), 4),
        "coverage_pct": round(100.0 * coverage_visible / n_frames, 2) if n_frames else 0.0,
        "interpolated_targets": interp_count,
        "mean_tiles_per_frame": round(float(np.mean(tiles_counts)), 2) if tiles_counts else 0.0,
        "ms_per_frame_mean": round(mean_ms, 2),
        "ms_per_frame_roi": round(float(np.mean(ms_roi)), 2) if ms_roi else None,
        "ms_per_frame_acq": round(float(np.mean(ms_acq)), 2) if ms_acq else None,
        "speedup_vs_t17a": round(T17A_RAW_MS_PER_FRAME / mean_ms, 2) if mean_ms > 0 else None,
    }


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--device-id", type=int, default=None)
    ap.add_argument("--batch", type=int, default=13)
    args = ap.parse_args()

    reg = models.load_registry()["ball-rfdetr-n"]
    onnx_path = paths.get_models_dir() / "onnx" / reg["onnx_filename"]
    sess, providers = _create_dml_session(onnx_path, args.device_id)
    detector = TiledBallDetector(sess, batch=args.batch)
    poly = _load_pitch_polygon()

    cap = cv2.VideoCapture(str(VIDEO))
    if not cap.isOpened():
        raise RuntimeError(f"Cannot open {VIDEO}")
    w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))
    h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    detector.detect_frame(np.zeros((h, w, 3), dtype=np.uint8), tiles=[(0, 0)])

    val_rows = bd.read_label_rows(LABELS_CSV, split="val")
    test_rows = bd.read_label_rows(LABELS_CSV, split="test")

    val_results = []
    for thr in VAL_OP_GRID:
        res = _eval_split_with_tracker(cap, detector, val_rows, poly, op_thr=thr)
        val_results.append(res)
        print(f"[val thr={thr:.2f}] R@10={res['recall_10px']:.4f} P@10={res['precision_10px']:.4f} FP/f={res['fp_per_frame_10px']:.4f} ms/f={res['ms_per_frame_mean']:.1f}", flush=True)

    # Select best threshold on val maximizing F1@10px
    def f1(r: dict) -> float:
        p, rc = r["precision_10px"], r["recall_10px"]
        return (2 * p * rc / (p + rc)) if (p + rc) > 0 else 0.0

    best_val = max(val_results, key=f1)
    chosen_thr = best_val["op_threshold"]
    print(f"[val selected] op_threshold={chosen_thr} (F1@10={f1(best_val):.4f})", flush=True)

    # One-shot evaluation on test
    test_res = _eval_split_with_tracker(cap, detector, test_rows, poly, op_thr=chosen_thr)
    cap.release()
    print(f"[test one-shot thr={chosen_thr:.2f}] {json.dumps(test_res)}", flush=True)

    report = {
        "caveat": "F-41: Ground-truth labels in 117093_1st.csv were confirmed by AI (Claude), NOT by a human.",
        "anti_leakage": "op_threshold selected strictly on val (112 frames); test (267 frames) evaluated once.",
        "providers": providers,
        "t17a_baseline": {"fp_per_frame": T17A_RAW_FP_PER_FRAME, "ms_per_frame": T17A_RAW_MS_PER_FRAME},
        "val_sweep": val_results,
        "val_selected_op_threshold": chosen_thr,
        "test": test_res,
    }
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    out_file = OUT_DIR / "bench_117093.json"
    out_file.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"Saved report to {out_file}", flush=True)


if __name__ == "__main__":
    main()
