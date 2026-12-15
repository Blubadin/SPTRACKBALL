"""T17a test evaluation: the new tiled ball detector vs the T16b zero-shot detectors on the TEST split frames.

Run ONCE after the checkpoint and the score threshold were fixed on val (cv\\.venv, DirectML). Detections of every frame are
written to ``<data>/reports/T17a/test_dets.pkl`` as they are produced (resumable); ``--metrics-only`` recomputes the tables
from that file without touching the video. Labels were confirmed by AI (Claude), not by a human (F-41).

  python cv/benchmarks/T17a/eval_test.py --onnx <ball.onnx> --thr <val-selected score threshold> [--device-id 1]
"""

from __future__ import annotations

import argparse
import json
import pickle
import platform
import sys
import time
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "src"))
from sptb_cv import models, paths, runtime  # noqa: E402
from sptb_cv.ball.detector import OnnxBallDetector  # noqa: E402
from sptb_cv.ball.metrics import FrameResult, summarize  # noqa: E402
from sptb_cv.ball.tiled import TiledBallDetector  # noqa: E402
from sptb_cv.detect.tiling import compute_pitch_tiles  # noqa: E402
from sptb_cv.train import ball_data as bd  # noqa: E402

ZERO_SHOT = [("rf-detr-n", "tiled"), ("rf-detr-s", "tiled"), ("rf-detr-m", "tiled"), ("yolox-s", "tiled"),
             ("yolox-m", "tiled"), ("rf-detr-s", "full_frame"), ("yolox-m", "full_frame")]
GRID = (0.05, 0.1, 0.2, 0.3, 0.5)  # the T16b thresholds, used for both detectors
TOLS = (5.0, 10.0, 20.0)
DATA = paths.get_data_dir()
VIDEO = DATA / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4"
OUT = DATA / "reports" / "T17a"


def session(path: Path, device_id: int, require_dml: bool = False):
    ort = runtime.import_onnxruntime()
    so = ort.SessionOptions()
    so.add_session_config_entry("session.intra_op.allow_spinning", "0")
    so.add_session_config_entry("session.inter_op.allow_spinning", "0")
    sess = ort.InferenceSession(str(path), sess_options=so,
                                providers=[("DmlExecutionProvider", {"device_id": device_id}), "CPUExecutionProvider"])
    active = list(sess.get_providers())
    print(f"[onnx] {path.name} providers={active}", flush=True)
    if "DmlExecutionProvider" not in active:
        msg = f"DmlExecutionProvider not active for {path.name}; active providers={active}"
        if require_dml:
            raise RuntimeError(msg)
        print(f"WARNING: {msg}", file=sys.stderr, flush=True)
    return sess


def zs_session(name: str, device_id: int, require_dml: bool = False):
    reg = models.load_registry()[name]
    return session(paths.get_models_dir() / "onnx" / reg["onnx_filename"], device_id, require_dml=require_dml)


def run_detection(args) -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    pkl = OUT / "test_dets.pkl"
    rows = bd.read_label_rows(DATA / "labels" / "ball" / "117093_1st.csv", split="test")
    frames = sorted(r["frame"] for r in rows)
    store = pickle.loads(pkl.read_bytes()) if pkl.is_file() else {"ours": {}, "zs": {}, "ms": {"ours": {}}}
    cap = cv2.VideoCapture(str(VIDEO))
    w, h = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    ours_sess = session(args.onnx, args.device_id, require_dml=args.require_dml)
    ours = TiledBallDetector(ours_sess, batch=args.batch)
    store.setdefault("providers", {})["ours"] = list(ours_sess.get_providers())
    tiles = compute_pitch_tiles(w, h)
    zs = {}
    if not args.no_zero_shot:
        for m, strat in ZERO_SHOT:
            s_zs = zs_session(m, args.device_id, require_dml=args.require_dml)
            zs[(m, strat)] = OnnxBallDetector(m, s_zs)
            store["providers"][f"{m}/{strat}"] = list(s_zs.get_providers())
            store["zs"].setdefault(f"{m}/{strat}", {})
            store["ms"].setdefault(f"{m}/{strat}", {})
    warm = np.zeros((h, w, 3), np.uint8)
    ours.detect_frame(warm)
    for (m, strat), d in zs.items():
        d.detect_frame(warm, strategy=strat, score_threshold=0.05, tiles=tiles if strat == "tiled" else None)
    last = -2
    for n, f in enumerate(frames):
        todo_ours = f not in store["ours"]
        todo_zs = [k for k in zs if f not in store["zs"][f"{k[0]}/{k[1]}"]]
        if not todo_ours and not todo_zs:
            continue
        if f != last + 1:
            cap.set(cv2.CAP_PROP_POS_FRAMES, f)
        ok, img = cap.read()
        last = f
        if not ok:
            raise RuntimeError(f"cannot decode frame {f}")
        if todo_ours:
            t = time.perf_counter()
            store["ours"][f] = ours.detect_frame(img, score_threshold=0.01)
            store["ms"]["ours"][f] = (time.perf_counter() - t) * 1000
        for k in todo_zs:
            t = time.perf_counter()
            store["zs"][f"{k[0]}/{k[1]}"][f] = zs[k].detect_frame(
                img, strategy=k[1], score_threshold=0.05, tiles=tiles if k[1] == "tiled" else None)
            store["ms"][f"{k[0]}/{k[1]}"][f] = (time.perf_counter() - t) * 1000
        if n % 20 == 0:
            pkl.write_bytes(pickle.dumps(store))
            print(f"{n + 1}/{len(frames)} frames", flush=True)
    cap.release()
    pkl.write_bytes(pickle.dumps(store))


def _subset_metrics(results: list[FrameResult], tol: float, thr: float) -> dict:
    s = summarize(results, tol, thr)
    hits, fps = s["hits"], s["false_positives"]
    return {"n_frames": s["n_frames"], "n_gt_frames": s["n_gt_frames"], "recall": s["recall"], "hits": hits,
            "fp_per_frame": s["fp_per_frame"], "false_positives": fps,
            "precision": hits / (hits + fps) if hits + fps else float("nan")}


def metrics(thr_ours: float) -> dict:
    rows = bd.read_label_rows(DATA / "labels" / "ball" / "117093_1st.csv", split="test")
    store = pickle.loads((OUT / "test_dets.pkl").read_bytes())
    by = {r["frame"]: r for r in rows}
    frames = sorted(by)

    def detector_table(dets: dict, thresholds) -> list[dict]:
        table = []
        for thr in thresholds:
            groups = {
                "all": frames, "visible": [f for f in frames if by[f]["visible"]],
                "not_visible": [f for f in frames if not by[f]["visible"]],
                "airborne": [f for f in frames if by[f]["tag"] == "airborne"],
                "held": [f for f in frames if by[f]["tag"] == "held"],
            }
            entry = {"score_thr": float(thr)}
            for g, fs in groups.items():
                res = [FrameResult((by[f]["x"], by[f]["y"]) if by[f]["visible"] else None, dets[f]) for f in fs]
                entry[g] = {f"{int(t)}px": _subset_metrics(res, t, thr) for t in TOLS}
                if g == "not_visible":
                    entry[g]["frames_with_any_detection"] = int(sum(1 for f in fs if len(dets[f]) and (dets[f][:, 2] >= thr).any()))
            table.append(entry)
        return table

    thrs = sorted(set(GRID) | {round(thr_ours, 4)})
    out = {"thr_ours_val_selected": thr_ours, "n_test_frames": len(frames),
           "n_visible": sum(1 for f in frames if by[f]["visible"]), "labels": "confirmed by AI (Claude), not human (F-41)",
           "ours": detector_table(store["ours"], thrs), "zero_shot": {}, "ms_per_frame": {}, "python": platform.python_version()}
    out["ms_per_frame"]["ours"] = {"mean": float(np.mean(list(store["ms"]["ours"].values()))),
                                   "median": float(np.median(list(store["ms"]["ours"].values())))}
    for k, d in store["zs"].items():
        if d:
            out["zero_shot"][k] = detector_table(d, GRID)
            v = list(store["ms"][k].values())
            out["ms_per_frame"][k] = {"mean": float(np.mean(v)), "median": float(np.median(v))}
    (OUT / "test_metrics.json").write_text(json.dumps(out, indent=1), encoding="utf-8")
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--onnx", type=Path)
    ap.add_argument("--thr", type=float, required=True, help="score threshold chosen on val")
    ap.add_argument("--device-id", type=int, default=1)
    ap.add_argument("--batch", type=int, default=13)
    ap.add_argument("--no-zero-shot", action="store_true")
    ap.add_argument("--require-dml", action="store_true", help="fail if DmlExecutionProvider is not active")
    ap.add_argument("--metrics-only", action="store_true")
    a = ap.parse_args()
    if not a.metrics_only:
        run_detection(a)
    m = metrics(a.thr)
    print(json.dumps({"ms_per_frame": m["ms_per_frame"]}, indent=1))
    print("written", OUT / "test_metrics.json")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
