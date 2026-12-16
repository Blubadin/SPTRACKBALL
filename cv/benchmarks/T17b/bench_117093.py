"""T17b benchmark on SoccerTrack v2 clip 117093: continuous tracker runs, val-only selection, one-shot test.

What is measured (R1 rewrite; the first version built a fresh tracker over a 5-frame window per labelled frame and
therefore never measured the continuous tracker):

* The labelled frames of a split are grouped into SEGMENTS (labelled frames closer than ``--join`` frames belong to
  the same segment). Every segment is run CONTINUOUSLY, frame by frame (detect stride 1), from ``--warmup`` frames
  before its first labelled frame to its last labelled frame, with ONE ``BallTracker`` that lives for the whole
  segment. Every frame goes through ``sptb_cv.ball.pipeline.ball_step``, the very function the CV runner calls
  (tile selection -> Kalman ROI / pitch strip -> tiled RF-DETR-N -> blob assist -> tracker). The tracker restarts
  at every segment (a whole 45-minute half cannot be run per parameter set): this is pessimistic at segment starts,
  which the warm-up only partly removes.
* Anti-leakage: parameters are chosen on ``val`` only (coordinate sweep: ``low_conf_threshold`` then
  ``op_threshold``, criterion = F1@10px, ties keep the default and are reported as ties); ``test`` is evaluated
  ONCE with the chosen parameters.
* Raw per-tile detections are cached per (frame, tile) so that sweep passes do not repeat inference for tiles the
  first pass already ran (missing tiles are computed on demand). ms/frame is reported only for passes that ran with
  an empty cache (every tile really inferred): the first val pass and the single test pass.

F-41 caveat (applies to EVERY number here): the ground-truth labels in ``117093_1st.csv`` were confirmed by AI
(Claude), NOT by a human, and carry ~10-20 px of position error. Precision/recall/FP are against those labels.
"""

from __future__ import annotations

import argparse
import json
import pickle
import sys
import time
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "src"))
from sptb_cv import models, paths, runtime  # noqa: E402
from sptb_cv.ball.metrics import FrameResult, summarize  # noqa: E402
from sptb_cv.ball.pipeline import BallStepParams, ball_step  # noqa: E402
from sptb_cv.ball.tiled import TiledBallDetector  # noqa: E402
from sptb_cv.ball.tracker import BallFrame, BallTracker, BallTrackerParams  # noqa: E402
from sptb_cv.train import ball_data as bd  # noqa: E402

DATA = paths.get_data_dir()
VIDEO = DATA / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4"
LABELS_CSV = DATA / "labels" / "ball" / "117093_1st.csv"
PITCH_MASKS = Path(__file__).resolve().parents[1] / "T03" / "pitch_masks.json"
OUT_DIR = paths.get_data_dir() / "reports" / "T17b"

T17A_RAW_FP_PER_FRAME = 0.217
T17A_RAW_MS_PER_FRAME = 2092.0
T17A_RAW_RECALL_10 = 0.671
CACHE_FLOOR = 0.15  # raw per-tile detections are cached at this score floor; sweep values must be >= it
DEFAULT_LOW = 0.35
DEFAULT_OP = 0.55
LOW_GRID = (0.20, 0.25, 0.35, 0.45)
OP_GRID = (0.45, 0.55, 0.65)
CAVEAT = "F-41: ground-truth labels in 117093_1st.csv were confirmed by AI (Claude), NOT by a human (~10-20 px error)."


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


def make_segments(frames: list[int], join: int, warmup: int) -> list[tuple[int, int, int]]:
    """``(run_start, first_labelled, last_labelled)`` per segment of labelled frames closer than ``join`` frames."""
    fr = sorted(set(frames))
    segs: list[list[int]] = []
    for f in fr:
        if segs and f - segs[-1][-1] <= join:
            segs[-1].append(f)
        else:
            segs.append([f])
    return [(max(0, s[0] - warmup), s[0], s[-1]) for s in segs]


class CachedTileDetector(TiledBallDetector):
    """TiledBallDetector that caches raw per-tile detections by (frame, tile origin) at ``CACHE_FLOOR``."""

    def __init__(self, *args, **kwargs) -> None:
        super().__init__(*args, **kwargs)
        self.cache: dict[tuple[int, int, int], np.ndarray] = {}
        self.cur_frame = -1
        self.hits = 0
        self.misses = 0

    def raw_tile_dets(self, frame_bgr, origins, score_threshold=0.01):  # noqa: ARG002 - always cached at the floor
        found: list[np.ndarray | None] = [self.cache.get((self.cur_frame, x, y)) for x, y in origins]
        miss = [o for o, d in zip(origins, found) if d is None]
        self.hits += len(origins) - len(miss)
        self.misses += len(miss)
        if miss:
            fresh = iter(super().raw_tile_dets(frame_bgr, miss, CACHE_FLOOR))
            for i, o in enumerate(origins):
                if found[i] is None:
                    d = next(fresh)
                    self.cache[(self.cur_frame, o[0], o[1])] = d
                    found[i] = d
        return found  # type: ignore[return-value]


def _f1(m: dict) -> float:
    p, r = m["precision_10px"], m["recall_10px"]
    return (2 * p * r / (p + r)) if (p + r) > 0 else 0.0


def _mean(v: list[float]) -> float | None:
    return round(float(np.mean(v)), 2) if v else None


def run_pass(
    cap: cv2.VideoCapture,
    det: CachedTileDetector,
    rows: list[dict],
    poly: np.ndarray | None,
    low: float,
    op: float,
    join: int,
    warmup: int,
    label: str,
    fps: float = 25.0,
    max_segments: int = 0,
) -> dict:
    """One continuous pass over every segment of ``rows`` with the given parameters."""
    by_frame = {int(r["frame"]): r for r in rows}
    segs = make_segments(list(by_frame), join, warmup)
    if max_segments:  # smoke runs only
        segs = segs[:max_segments]
        by_frame = {f: r for f, r in by_frame.items() if any(a <= f <= b for _, a, b in segs)}
    sp = BallStepParams(op_threshold=op, low_conf_threshold=low, roi_lost_frames=3, blob_assist=True)
    tp = BallTrackerParams(fps=fps, op_threshold=op, low_conf_threshold=low, max_speed_px_s=2500.0, max_interp_gap=6, min_consec=2)
    det.hits = det.misses = 0

    emitted: dict[int, BallFrame] = {}
    eval_frames: set[int] = set()  # every frame of every segment after its warm-up
    step_ms_all: list[float] = []
    step_ms_roi: list[float] = []
    step_ms_acq: list[float] = []
    tiles_all: list[int] = []
    loop_t0 = time.perf_counter()
    n_run = 0
    for si, (start, first, last) in enumerate(segs):
        tracker = BallTracker(tp)
        cap.set(cv2.CAP_PROP_POS_FRAMES, start)
        for f in range(start, last + 1):
            ok, img = cap.read()
            if not ok:
                raise RuntimeError(f"cannot decode frame {f}")
            det.cur_frame = f
            t0 = time.perf_counter()
            rows_out, info = ball_step(tracker, det, img, f, sp, poly)
            ms = (time.perf_counter() - t0) * 1000.0
            n_run += 1
            step_ms_all.append(ms)
            (step_ms_roi if info.roi_mode else step_ms_acq).append(ms)
            tiles_all.append(info.n_tiles)
            for bf in rows_out:
                emitted[bf.frame] = bf
            if f >= first:
                eval_frames.add(f)
        for bf in tracker.flush():
            emitted[bf.frame] = bf
        print(f"  [{label}] segment {si + 1}/{len(segs)} frames {start}-{last} done "
              f"(elapsed {time.perf_counter() - loop_t0:.0f}s, cache hit/miss {det.hits}/{det.misses})", flush=True)
    loop_s = time.perf_counter() - loop_t0

    results: list[FrameResult] = []
    for f in sorted(by_frame):
        r = by_frame[f]
        bf = emitted[f]
        d = np.array([[bf.x, bf.y, bf.confidence]]) if bf.state == "visible" and bf.x is not None else np.empty((0, 3))
        results.append(FrameResult((r["x"], r["y"]) if r["visible"] else None, d))
    s10, s20 = summarize(results, 10.0, 0.0), summarize(results, 20.0, 0.0)
    h10, fp10, h20, fp20 = s10["hits"], s10["false_positives"], s20["hits"], s20["false_positives"]

    ev_rows = [emitted[f] for f in sorted(eval_frames)]
    vis = [b for b in ev_rows if b.state == "visible"]
    interp = [b for b in vis if b.source == "interpolated"]
    timing_valid = det.hits == 0  # every tile of this pass was really inferred
    return {
        "label": label,
        "low_conf_threshold": low,
        "op_threshold": op,
        "n_segments": len(segs),
        "n_labelled_frames": len(by_frame),
        "n_gt_visible": int(s10["n_gt_frames"]),
        "frames_run_incl_warmup": n_run,
        "frames_evaluated": len(ev_rows),
        "recall_10px": round(float(s10["recall"]), 4),
        "precision_10px": round(h10 / (h10 + fp10), 4) if (h10 + fp10) else 0.0,
        "fp_per_frame_10px": round(float(s10["fp_per_frame"]), 4),
        "recall_20px": round(float(s20["recall"]), 4),
        "precision_20px": round(h20 / (h20 + fp20), 4) if (h20 + fp20) else 0.0,
        "fp_per_frame_20px": round(float(s20["fp_per_frame"]), 4),
        "coverage_pct_all_frames": round(100.0 * len(vis) / len(ev_rows), 2) if ev_rows else None,
        "interpolated_share_of_visible_pct": round(100.0 * len(interp) / len(vis), 2) if vis else None,
        "mean_tiles_per_frame": _mean(tiles_all),
        "roi_frames": len(step_ms_roi),
        "acq_frames": len(step_ms_acq),
        "cache_tiles_hit": det.hits,
        "cache_tiles_miss": det.misses,
        "timing_valid": timing_valid,
        "step_ms_mean": _mean(step_ms_all) if timing_valid else None,
        "step_ms_roi": _mean(step_ms_roi) if timing_valid else None,
        "step_ms_acq": _mean(step_ms_acq) if timing_valid else None,
        "loop_ms_per_frame_incl_decode": round(1000.0 * loop_s / max(1, n_run), 2) if timing_valid else None,
        "speedup_vs_t17a_2092ms": round(T17A_RAW_MS_PER_FRAME / float(np.mean(step_ms_all)), 2) if timing_valid and step_ms_all else None,
    }


def _save_cache(path: Path, det: CachedTileDetector) -> None:
    tmp = path.with_suffix(".tmp")
    with tmp.open("wb") as fh:
        pickle.dump(det.cache, fh, protocol=pickle.HIGHEST_PROTOCOL)
    tmp.replace(path)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--device-id", type=int, default=1, help="DirectML device (the first T17b run used 1)")
    ap.add_argument("--batch", type=int, default=13)
    ap.add_argument("--join", type=int, default=30, help="labelled frames closer than this many frames share one continuous run")
    ap.add_argument("--warmup", type=int, default=10, help="frames run before the first labelled frame of a segment")
    ap.add_argument("--skip-test", action="store_true", help="run only the val sweep (test stays NOT RUN)")
    ap.add_argument("--max-segments", type=int, default=0, help="smoke test: only the first N segments of each split (0 = all)")
    ap.add_argument("--out", type=Path, default=OUT_DIR)
    args = ap.parse_args()
    out_dir: Path = args.out
    out_dir.mkdir(parents=True, exist_ok=True)

    reg = models.load_registry()["ball-rfdetr-n"]
    onnx_path = paths.get_models_dir() / "onnx" / reg["onnx_filename"]
    sess, providers = _create_dml_session(onnx_path, args.device_id)
    poly = _load_pitch_polygon()
    cap = cv2.VideoCapture(str(VIDEO))
    if not cap.isOpened():
        raise RuntimeError(f"Cannot open {VIDEO}")
    w, h = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    fps = float(cap.get(cv2.CAP_PROP_FPS)) or 25.0
    TiledBallDetector(sess, batch=args.batch).raw_tile_dets(np.zeros((h, w, 3), dtype=np.uint8), [(0, 0)], CACHE_FLOOR)  # session warm-up

    val_rows = bd.read_label_rows(LABELS_CSV, split="val")
    test_rows = bd.read_label_rows(LABELS_CSV, split="test")
    report: dict = {
        "caveat": CAVEAT,
        "design": "continuous tracker per segment via sptb_cv.ball.pipeline.ball_step (same code path as the runner); "
                  "tracker restarts at each segment; val-only coordinate sweep, test evaluated once",
        "providers": providers,
        "device_id": args.device_id,
        "video_fps": fps,
        "smoke_max_segments": args.max_segments or None,
        "join_frames": args.join,
        "warmup_frames": args.warmup,
        "t17a_raw_baseline": {"fp_per_frame": T17A_RAW_FP_PER_FRAME, "ms_per_frame": T17A_RAW_MS_PER_FRAME, "recall_10px": T17A_RAW_RECALL_10,
                              "note": "raw detector, all detections >= thr per frame, full 52-tile scan; not directly comparable with <= 1 tracker row per frame"},
        "val_sweep": [],
        "test": "NOT RUN" if args.skip_test else None,
    }
    report_path = out_dir / "bench_117093_continuous.json"

    def dump() -> None:
        report_path.write_text(json.dumps(report, indent=2), encoding="utf-8")

    val_det = CachedTileDetector(sess, batch=args.batch)
    val_cache_path = out_dir / "tile_cache_val.pkl"

    def val_pass(low: float, op: float, label: str) -> dict:
        res = run_pass(cap, val_det, val_rows, poly, low, op, args.join, args.warmup, label, fps, args.max_segments)
        report["val_sweep"].append(res)
        _save_cache(val_cache_path, val_det)
        dump()
        print(f"[val {label}] low={low} op={op} R@10={res['recall_10px']} P@10={res['precision_10px']} "
              f"FP/f@10={res['fp_per_frame_10px']} cov={res['coverage_pct_all_frames']}% interp={res['interpolated_share_of_visible_pct']}% "
              f"step_ms={res['step_ms_mean']} F1={_f1(res):.4f}", flush=True)
        return res

    # 1. default parameters first, with an empty cache (timing valid)
    base = val_pass(DEFAULT_LOW, DEFAULT_OP, "default")
    # 2. low_conf_threshold sweep at the default op_threshold
    low_results = {DEFAULT_LOW: base}
    for low in LOW_GRID:
        if low != DEFAULT_LOW:
            low_results[low] = val_pass(low, DEFAULT_OP, f"low={low}")
    best_low = DEFAULT_LOW
    for low, r in low_results.items():
        if _f1(r) > _f1(low_results[best_low]) + 1e-9:
            best_low = low
    report["low_conf_sweep_summary"] = {
        "f1_at_10px": {str(k): round(_f1(v), 4) for k, v in low_results.items()},
        "chosen": best_low,
        "tie": len({round(_f1(r), 6) for r in low_results.values()}) < len(low_results),
        "note": "ties keep the default (DEFAULT_LOW = 0.35, F-47); identical F1 for several values = the parameter has no effect on val",
    }
    # 3. op_threshold sweep at the chosen low_conf_threshold
    op_results = {DEFAULT_OP: low_results[best_low]}
    for op in OP_GRID:
        if op != DEFAULT_OP:
            op_results[op] = val_pass(best_low, op, f"op={op}")
    best_op = DEFAULT_OP
    for op, r in op_results.items():
        if _f1(r) > _f1(op_results[best_op]) + 1e-9:
            best_op = op
    report["op_sweep_summary"] = {
        "f1_at_10px": {str(k): round(_f1(v), 4) for k, v in op_results.items()},
        "chosen": best_op,
        "tie": len({round(_f1(r), 6) for r in op_results.values()}) < len(op_results),
        "note": "ties keep the default (0.55)",
    }
    report["val_selected"] = {"low_conf_threshold": best_low, "op_threshold": best_op, "criterion": "F1@10px on val"}
    dump()
    print(f"[val selected] low={best_low} op={best_op}", flush=True)

    # 4. test, ONCE, fresh cache (so ms/frame is a real measurement)
    if not args.skip_test:
        test_det = CachedTileDetector(sess, batch=args.batch)
        test_res = run_pass(cap, test_det, test_rows, poly, best_low, best_op, args.join, args.warmup, "TEST one-shot", fps, args.max_segments)
        report["test"] = test_res
        dump()
        print(f"[TEST one-shot] {json.dumps(test_res)}", flush=True)
    cap.release()
    print(f"Saved report to {report_path}", flush=True)


if __name__ == "__main__":
    main()
