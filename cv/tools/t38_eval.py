"""T38: score person detectors on the 3 measurement clips against the human MOT ground truth.

    python cv/tools/t38_eval.py run --models yolox-m rf-detr-s --tag baseline          # baselines from the T03 caches
    python cv/tools/t38_eval.py run --models person-rfdetr-s-t38 --tag t38             # new model: live run on DirectML
    python cv/tools/t38_eval.py report --tag final --from baseline --from t38          # Thai report + combined JSON

What is measured (per clip, ALL frames unless --stride is given; same frames for every model):
  * box level P / R / F1 at IoU 0.5 and 0.75 for class `player` only and for all classes, vs MOT (players + goalkeepers;
    referees are NOT in the ground truth, so a referee box counts as a false positive in the "all classes" columns),
    scopes `all_frame` (every box counts: people outside the pitch are false positives) and `in_pitch` (T03 foot-point rule);
  * track level HOTA / IDF1 / IDsw with ByteTrack at the runtime defaults and with tracker v2 (runtime parameters + shirt
    colour), on the player class only, both scopes;
  * speed in ms/frame of the detection step (prepare + inference + decode, no video decode) on DirectML on a fixed run of
    frames, same loop for every model.
Score threshold rule (the same for every model; nothing is chosen on the measurement clips): the headline P/R/F1 use the
runtime tracker operating threshold 0.75 (cvio.config default `tracker.op_threshold`, also the T03 operating point); the
detector floor is the runtime `detector.min_score` 0.1. Other thresholds (0.3 / 0.5 / 0.9) and the best-F1 threshold are
printed as information only: the best-F1 value is chosen on the same clips it is scored on, so it is optimistic.
Output: SPTB_DATA_DIR/reports/T38/<tag>/model_<name>.json (+ report.md from `report`). Nothing here is written into git.
"""

from __future__ import annotations

import argparse
import json
import sys
import time
from datetime import date
from pathlib import Path
from typing import Any

import cv2
import numpy as np

from sptb_cv import models as models_mod
from sptb_cv import paths
from sptb_cv.cvio.config import resolve_batch, resolve_tiles
from sptb_cv.detect.batched import TileDetector, prepare_batch, session_layout
from sptb_cv.detect.cache import (
    get_cache_path,
    load_detections_parquet,
    load_detections_parquet_classes,
    save_detections_parquet,
)
from sptb_cv.detect.onnx_detector import DETECTOR_SPECS
from sptb_cv.eval.mot_io import load_mot_gt
from sptb_cv.eval.pitch import filter_tracks_by_pitch, load_pitch_masks
from sptb_cv.eval.tracking import evaluate_tracking
from sptb_cv.train import person_eval as pe
from sptb_cv.train import person_export as px

CLIPS = ("117093", "118578", "132877")
PRIMARY_THR = 0.75  # runtime tracker.op_threshold
THRESHOLDS = (0.3, 0.5, 0.75, 0.9)
IOUS = (0.5, 0.75)
MIN_SCORE = 0.1  # runtime detector.min_score
COLOUR_MIN_SCORE = 0.30  # as T29: shirt colour only for boxes at or above this score
REPO = paths.get_repo_root()
CLIP_DIR = paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips"
MOT_DIR = paths.get_data_dir() / "soccertrack-v2" / "mot"
T29_DIR = REPO / "cv" / "benchmarks" / "T29"
CACHE_DIR = paths.get_data_dir() / "cache" / "T38"
REPORT_DIR = paths.get_data_dir() / "reports" / "T38"
T03_CACHED = {"yolox-m", "rf-detr-s"}  # models with a T03 tiled detection cache for the 3 clips (and a T29 colour cache)


class _Emit:
    def warning(self, code: str, msg: str) -> None:
        print(f"WARNING {code}: {msg}", file=sys.stderr, flush=True)


def _t29():
    """T29 helpers (cached colours, the T29 v2 runner): imported from the benchmark folder, not copied."""
    if str(T29_DIR) not in sys.path:
        sys.path.insert(0, str(T29_DIR))
    import common  # noqa: PLC0415
    import run_eval  # noqa: PLC0415

    return common, run_eval


def class_sets(spec) -> dict[str, tuple[int, ...]]:
    player = tuple(c for c, n in spec.class_map if n == "player") or (spec.person_class_id,)
    return {"player": player, "all": spec.class_ids}


# ------------------------------------------------------------------------------------------------ live detection


class LiveDetector:
    """One ONNX Runtime session of one model, built like `sptb_cv run` builds it (cvio.runner.create_session)."""

    def __init__(self, model: str, device: str, onnx_override: Path | None = None) -> None:
        from sptb_cv.cvio.runner import create_session

        self.model = model
        self.spec = DETECTOR_SPECS[model]
        self.device = device
        if onnx_override is not None:
            self.onnx_path, self.onnx_sha = Path(onnx_override).resolve(), models_mod.sha256_file(Path(onnx_override))
            self.has_dynamic = None  # decided from the session input
            self.variant = "override"
        else:
            entry = models_mod.load_registry()[model]
            self.has_dynamic = "dynamic_batch" in entry
            self.variant = "dynamic_batch" if self.has_dynamic else "static"
            self.onnx_path, self.onnx_sha = models_mod.resolve_onnx_path(model, self.variant)
        self.session, self.device_name, self.providers, _ = create_session(self.onnx_path, device, _Emit())
        if self.has_dynamic is None:
            self.has_dynamic = isinstance(self.session.get_inputs()[0].shape[0], str)
        self.layout = session_layout(self.session)

    def for_clip(self, width: int, height: int) -> tuple[TileDetector, dict[str, Any]]:
        plan = resolve_tiles("auto", "tiled", width, height, (self.spec.input_height, self.spec.input_width))
        batch = resolve_batch("auto", len(plan.boxes), bool(self.has_dynamic), device=self.device_name)
        det = TileDetector(self.session, self.spec, plan.boxes, batch.batch_size, MIN_SCORE)
        return det, {"tiles": len(plan.boxes), "tile_rows": plan.rows, "tile_cols": plan.cols, "batch_size": batch.batch_size,
                     "variant": self.variant, "tile_reason": plan.reason}

    def info(self) -> dict[str, Any]:
        return {"onnx": str(self.onnx_path), "onnx_sha256": self.onnx_sha, "device": self.device_name,
                "providers": list(self.providers) if self.providers else None, "layout": self.layout,
                "ort_providers_active": list(self.session.get_providers())}


def _frames_iter(video: Path, start: int, stop: int):
    cap = cv2.VideoCapture(str(video))
    if not cap.isOpened():
        raise RuntimeError(f"cannot open {video}")
    try:
        for f in range(stop):
            ok, img = cap.read()
            if not ok:
                raise RuntimeError(f"decode failed at frame {f} of {video}")
            if f >= start:
                yield f, img
    finally:
        cap.release()


def video_info(clip: str) -> dict[str, Any]:
    cap = cv2.VideoCapture(str(CLIP_DIR / f"{clip}.mp4"))
    try:
        return {"width": int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), "height": int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT)),
                "frame_count": int(round(cap.get(cv2.CAP_PROP_FRAME_COUNT))), "fps": float(cap.get(cv2.CAP_PROP_FPS)) or 25.0}
    finally:
        cap.release()


def detect_frames(live: LiveDetector, clip: str, start: int, stop: int, every: int = 1, timing: bool = False):
    """Run the model on frames start..stop-1 (every `every`-th). Returns (dets {frame: (boxes, scores, classes)}, timing)."""
    vi = video_info(clip)
    det, plan = live.for_clip(vi["width"], vi["height"])
    regions = det.regions
    out: dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]] = {}
    t_prep = t_inf = t_dec = 0.0
    n_t = 0
    for f, img in _frames_iter(CLIP_DIR / f"{clip}.mp4", start, stop):
        if (f - start) % every:
            continue
        t0 = time.perf_counter()
        batch, metas = prepare_batch(img, live.spec, regions, layout=live.layout)
        t1 = time.perf_counter()
        outputs = det.infer(batch)
        t2 = time.perf_counter()
        res = det.decode_classes(outputs, metas)
        t3 = time.perf_counter()
        out[f] = res
        if timing and f - start >= WARMUP:
            t_prep += t1 - t0
            t_inf += t2 - t1
            t_dec += t3 - t2
            n_t += 1
        if f % 1000 == 0:
            print(f"  {live.model} {clip} frame {f}", flush=True)
    tim = None
    if timing and n_t:
        tot = t_prep + t_inf + t_dec
        tim = {"frames_timed": n_t, "ms_per_frame": 1000 * tot / n_t, "prepare_ms": 1000 * t_prep / n_t,
               "infer_ms": 1000 * t_inf / n_t, "decode_ms": 1000 * t_dec / n_t, **plan}
    return out, tim


WARMUP = 10


def load_clip_dets(model: str, clip: str, source: str, live: LiveDetector | None, refresh: bool, stride: int):
    """`(dets {frame: (boxes, scores, classes)}, frame_count, info)` for one model and clip."""
    spec = DETECTOR_SPECS[model]
    vi = video_info(clip)
    use_cache = source == "cache" or (source == "auto" and model in T03_CACHED)
    if use_cache:
        path = get_cache_path(clip, model, "tiled")
        raw, meta = load_detections_parquet(path)
        dets = {f: (b, s, np.full((len(s),), spec.person_class_id, dtype=np.int64)) for f, (b, s) in raw.items()}
        return dets, int(meta["frame_count"]), {"source": "T03 cache", "path": str(path), "cache_meta": meta}
    assert live is not None
    stem = f"{model}_tiled_{clip}{'' if stride == 1 else f'_stride{stride}'}"
    path = CACHE_DIR / f"{stem}_{live.onnx_sha[:12]}.parquet"  # phase 2b: one file per ONNX (phase 2a files have no suffix)
    legacy = CACHE_DIR / f"{stem}.parquet"
    for cand in ((path, legacy) if not refresh else ()):
        if not cand.is_file():
            continue
        import pyarrow.parquet as pq

        meta = json.loads((pq.read_schema(cand).metadata or {}).get(b"sptb_meta", b"{}").decode("utf-8"))
        if meta.get("onnx_sha256_local") == live.onnx_sha:
            return load_detections_parquet_classes(cand), vi["frame_count"], {"source": "T38 cache (live run reused)",
                                                                              "path": str(cand), "cache_meta": meta}
    t0 = time.perf_counter()
    dets, _ = detect_frames(live, clip, 0, vi["frame_count"], every=stride)
    elapsed = time.perf_counter() - t0
    meta = {"clip_id": clip, "model_name": model, "strategy": "tiled", "min_score": MIN_SCORE, "frame_count": vi["frame_count"],
            "stride": stride, "onnx_sha256_local": live.onnx_sha, "device": live.device_name, "elapsed_s": elapsed,
            "frames_processed": len(dets)}
    save_detections_parquet(path, {f: (b, s) for f, (b, s, _) in dets.items()}, meta,
                            class_ids_by_frame={f: c for f, (_, _, c) in dets.items()})
    return dets, vi["frame_count"], {"source": "live run", "path": str(path), "cache_meta": meta}


# ------------------------------------------------------------------------------------------------ scoring


def gt_for(clip: str) -> pe.Gt:
    return pe.gt_boxes_only(load_mot_gt(MOT_DIR / f"{clip}.txt"))


def pitch_for(clip: str):
    return load_pitch_masks(REPO / "cv" / "benchmarks" / "T03" / "pitch_masks.json")[clip]


def detection_block(spec, dets, gt, polygon, frames, thresholds=THRESHOLDS) -> dict[str, Any]:
    out: dict[str, Any] = {}
    sets = class_sets(spec)
    scopes = {"all_frame": (gt, dets), "in_pitch": (pe.filter_gt_in_pitch(gt, polygon), pe.filter_dets_in_pitch(dets, polygon))}
    for scope, (g, d) in scopes.items():
        out[scope] = {}
        for name, ids in sets.items():
            res = pe.evaluate(g, d, ids, IOUS, thresholds, frames=frames)
            out[scope][name] = {
                f"iou_{iou}": {f"thr_{t}": v for t, v in by_t.items()} for iou, by_t in res.items()
            }
            out[scope][name]["best_f1_threshold_optimistic"] = {
                f"iou_{iou}": pe.best_threshold(by_t) for iou, by_t in res.items()
            }
    return out


def track_inputs(spec, dets, n_frames):
    ids = class_sets(spec)["player"]
    return pe.select_classes(dets, ids)


def compute_colours(clip: str, player_dets) -> dict[int, np.ndarray]:
    """Shirt colour of every player box with score >= 0.30 (same rule as cv/benchmarks/T29/colours.py)."""
    from sptb_cv.team.features import crop_features

    cols: dict[int, np.ndarray] = {}
    last = max(player_dets) if player_dets else -1
    for f, img in _frames_iter(CLIP_DIR / f"{clip}.mp4", 0, last + 1):
        if f not in player_dets:
            continue
        boxes, scores = player_dets[f]
        arr = np.full((len(boxes), 3), np.nan, dtype=np.float32)
        for i in np.flatnonzero(scores >= COLOUR_MIN_SCORE):
            got = crop_features(img, boxes[i])
            if got is not None:
                arr[i] = got[1]
        cols[f] = arr
    return cols


def colours_for(model: str, clip: str, info: dict, player_dets) -> tuple[dict[int, np.ndarray], str]:
    common, _ = _t29()
    if model in T03_CACHED and info["source"] == "T03 cache":
        _, _, cols = common.load_clip(clip, model)
        return cols, "T29 colour cache"
    path = CACHE_DIR / f"colour_{model}_{clip}_{info['cache_meta'].get('onnx_sha256_local', 'x')[:12]}.npz"
    if path.is_file():
        z = np.load(path)
        flat, off, frames = z["colour"], z["offsets"], z["frames"]
        return {int(f): flat[off[k]:off[k + 1]] for k, f in enumerate(frames.tolist())}, "T38 colour cache"
    cols = compute_colours(clip, player_dets)
    fr = np.array(sorted(cols), dtype=np.int64)
    lens = np.array([len(cols[int(f)]) for f in fr], dtype=np.int64)
    path.parent.mkdir(parents=True, exist_ok=True)
    np.savez(path, frames=fr, offsets=np.concatenate([[0], np.cumsum(lens)]),
             colour=np.vstack([cols[int(f)] for f in fr]) if len(fr) else np.empty((0, 3), dtype=np.float32))
    return cols, "computed now"


TRACKER_KEYS = {"op_threshold": "op", "low_conf_threshold": "low", "lost_buffer": "lost", "min_consec": "min_consec"}


def eval_tracker_cfgs(model: str) -> dict[str, dict[str, float | int]]:
    """Tracker settings of a model in this evaluation: the cv-io-v1 defaults `{op, low, lost, min_consec}` (the same for
    ByteTrack and v2, as in phase 2a so the old numbers stay comparable) with the detector's own profile
    (`DetectorSpec.tracker_profile`, phase 2b) on top. A model without a profile gets exactly the phase 2a values."""
    from sptb_cv.detect.onnx_detector import tracker_profile_for

    base = {"op": 0.75, "low": 0.35, "lost": 60, "min_consec": 2}  # cvio.config DEFAULTS["tracker"]
    out = {}
    for name in ("bytetrack", "v2"):
        out[name] = {**base, **{TRACKER_KEYS[k]: v for k, v in tracker_profile_for(model, name).items()}}
    return out


def run_trackers(player_dets, cols, n_frames: int, fps: float, model: str | None = None) -> dict[str, dict]:
    from sptb_cv.track.runners import TrackerConfig, track_from_detections
    from sptb_cv.track.v2 import params_from_run_config

    _, run_eval = _t29()
    cfg_all = eval_tracker_cfgs(model) if model else eval_tracker_cfgs("")
    cfgs, cfg2 = cfg_all["bytetrack"], cfg_all["v2"]
    tcfg = TrackerConfig("bytetrack", fps, cfgs["low"], 100, cfgs["op"], cfgs["lost"], cfgs["op"], cfgs["op"], cfgs["min_consec"])
    t0 = time.perf_counter()
    byte = track_from_detections(player_dets, n_frames, tcfg)
    t1 = time.perf_counter()
    params = params_from_run_config(fps, cfg2["op"], cfg2["low"], cfg2["lost"], cfg2["min_consec"])
    v2, tr = run_eval.run_v2(player_dets, cols, n_frames, params)
    t2 = time.perf_counter()
    return {"bytetrack": {"tracks": byte, "seconds": t1 - t0, "config": cfgs},
            "v2": {"tracks": v2, "seconds": t2 - t1, "n_tracks": len(tr.tracklets()), "params": params.as_dict(), "config": cfg2}}


def score_tracks(tracks, gt_tracks, polygon, vi, n_frames: int, label: str) -> dict[str, Any]:
    out = {}
    for scope in ("all_frame", "in_pitch"):
        g = gt_tracks if scope == "all_frame" else filter_tracks_by_pitch(gt_tracks, polygon)
        t = tracks if scope == "all_frame" else filter_tracks_by_pitch(tracks, polygon)
        m = evaluate_tracking(g, t, num_frames=n_frames, width=vi["width"], height=vi["height"], fps=vi["fps"],
                              seq_name=f"{label}_{scope}", tracker_name="t38")
        out[scope] = {"hota": m.hota, "deta": m.deta, "assa": m.assa, "idf1": m.idf1, "idsw": int(m.idsw), "mota": m.mota}
    return out


# ------------------------------------------------------------------------------------------------ run


def cmd_run(a) -> int:
    out_dir = REPORT_DIR / a.tag
    out_dir.mkdir(parents=True, exist_ok=True)
    if a.onnx and len(a.models) != 1:
        raise SystemExit("--onnx needs exactly one model")
    thr_list = sorted({*THRESHOLDS, *a.extra_thr})
    for model in a.models:
        spec = DETECTOR_SPECS[model]
        needs_live = a.source == "live" or (a.source == "auto" and model not in T03_CACHED) or not a.no_speed
        live = LiveDetector(model, a.device, Path(a.onnx) if a.onnx else None) if needs_live else None
        res: dict[str, Any] = {"model": model, "date": date.today().isoformat(), "threshold_rule": {
            "primary_score_threshold": PRIMARY_THR, "detector_min_score": MIN_SCORE, "thresholds_listed": thr_list,
            "ious": list(IOUS), "note": "nothing chosen on the measurement clips; best-F1 values are optimistic information only"},
            "class_sets": {k: list(v) for k, v in class_sets(spec).items()}, "stride": a.stride, "clips": {}}
        if live:
            res["runtime"] = live.info()
        for clip in a.clips:
            print(f"== {model} {clip}", flush=True)
            t_clip = time.perf_counter()
            dets, n_frames, info = load_clip_dets(model, clip, a.source, live, a.refresh, a.stride)
            vi = video_info(clip)
            gt = gt_for(clip)
            polygon = pitch_for(clip)
            frames = range(0, n_frames, a.stride)
            block: dict[str, Any] = {"frames": len(frames), "frame_count": n_frames, "dets_source": info,
                                     "n_detections_at_floor": int(sum(len(v[1]) for v in dets.values())),
                                     "detections": detection_block(spec, dets, gt, polygon, frames, thr_list)}
            if a.stride == 1 and not a.no_tracking:
                pdets = track_inputs(spec, dets, n_frames)
                cols, cols_src = colours_for(model, clip, info, pdets)
                trk = run_trackers(pdets, cols, n_frames, vi["fps"], model)
                gt_tracks = load_mot_gt(MOT_DIR / f"{clip}.txt")
                block["tracking"] = {"colour_source": cols_src, "player_class_only": True}
                for name, t in trk.items():
                    block["tracking"][name] = {"scores": score_tracks(t["tracks"], gt_tracks, polygon, vi, n_frames, f"{model}_{clip}_{name}"),
                                               **{k: v for k, v in t.items() if k != "tracks"}}
            else:
                block["tracking"] = "NOT RUN (stride > 1 or --no-tracking)"
            if not a.no_speed and live is not None:
                s_stop = a.speed_start + a.speed_frames + WARMUP
                s_dets, tim = detect_frames(live, clip, a.speed_start, s_stop, timing=True)
                block["speed"] = {"start_frame": a.speed_start, "warmup_frames": WARMUP, **(tim or {})}
                if info["source"] == "T03 cache":  # does the live path reproduce the cache on these frames?
                    cached = {f: (b, s) for f, (b, s, _) in dets.items()}
                    live_pairs = {f: (b, s) for f, (b, s, c) in s_dets.items()}
                    # class `player` only (a COCO model reports one class); the same frames as the live run
                    block["live_vs_cache"] = pe.compare_detections(live_pairs, cached, MIN_SCORE, frames=s_dets.keys())
            else:
                block["speed"] = "NOT RUN (--no-speed)"
            block["seconds"] = time.perf_counter() - t_clip
            if not a.update_detections:
                res["clips"][clip] = block
            print(f"   done in {block['seconds']:.0f} s", flush=True)
            if a.update_detections:
                old_file = out_dir / f"model_{model}.json"
                prev = res if res.get("_updating") else json.loads(old_file.read_text(encoding="utf-8"))
                prev["_updating"] = True
                prev["threshold_rule"]["thresholds_listed"] = thr_list
                prev["clips"][clip]["detections"] = block["detections"]
                prev["clips"][clip]["detections_updated_with_thresholds"] = thr_list
                res = prev
            out_obj = {k: v for k, v in res.items() if k != "_updating"}
            (out_dir / f"model_{model}.json").write_text(json.dumps(out_obj, indent=1, default=float), encoding="utf-8")
        print("wrote", out_dir / f"model_{model}.json")
    return 0


# ------------------------------------------------------------------------------------------------ threshold from the val clip

VAL_CLIP = "132831"  # the validation clip of T38 (never one of the 3 measurement clips)
VAL_GRID = tuple(round(0.30 + 0.05 * i, 2) for i in range(13))  # 0.30 .. 0.90


def pick_threshold(sweep: dict[str, dict]) -> dict[str, Any]:
    """Highest-F1 threshold of `{thr: {"f1": ..}}`; ties go to the higher threshold (fewer boxes)."""
    best = max(sweep.items(), key=lambda kv: (round(kv[1]["f1"], 6), float(kv[0])))
    return {"threshold": float(best[0]), **best[1]}


def cmd_valthr(a) -> int:
    """Score threshold per model chosen on the validation clip only (human MOT of that clip, all frames at --stride,
    class `player`, IoU 0.5, all_frame scope). Nothing here touches the 3 measurement clips."""
    if a.clip in CLIPS:
        raise SystemExit(f"{a.clip} is a measurement clip; the threshold must come from the validation clip")
    overrides = dict(kv.split("=", 1) for kv in (a.onnx or []))
    out_dir = REPORT_DIR / a.tag
    out_dir.mkdir(parents=True, exist_ok=True)
    gt = gt_for(a.clip)
    n_frames = video_info(a.clip)["frame_count"]
    frames = range(0, n_frames, a.stride)
    for model in a.models:
        spec = DETECTOR_SPECS[model]
        live = LiveDetector(model, a.device, Path(overrides[model]) if model in overrides else None)
        dets, _, info = load_clip_dets(model, a.clip, "live", live, a.refresh, a.stride)
        res = pe.evaluate(gt, dets, class_sets(spec)["player"], (0.5,), VAL_GRID, frames=frames)[0.5]
        sweep = {f"{t}": v for t, v in res.items()}
        chosen = pick_threshold(sweep)
        out = {"model": model, "clip": a.clip, "stride": a.stride, "frames": len(frames), "grid": list(VAL_GRID),
               "rule": "max F1 at IoU 0.5, class player, all_frame, human MOT of the validation clip; ties -> higher threshold",
               "chosen": chosen, "sweep": sweep, "dets_source": info["source"], "runtime": live.info()}
        (out_dir / f"valthr_{model}.json").write_text(json.dumps(out, indent=1, default=float), encoding="utf-8")
        print(f"{model}: chosen threshold {chosen['threshold']} (F1 {chosen['f1']:.3f}, P {chosen['precision']:.3f}, R {chosen['recall']:.3f}) on {a.clip}", flush=True)
    return 0


# ------------------------------------------------------------------------------------------------ parity on the runtime EP


def px_parity(ref, outs, min_prob: float, partner: float) -> dict[str, Any]:
    return px.parity_on_confident(ref["ref_boxes"], ref["ref_logits"], outs["dets"], outs["labels"], min_prob=min_prob,
                                  partner_min_prob=partner)


def cmd_parity(a) -> int:
    """Gate a uint8-input ONNX on the execution provider the program really uses (DirectML) against the PyTorch
    outputs that `t38_export_onnx.py --derive-uint8` saved for the same validation tiles (PyTorch was fed the tensor
    the graph preprocessing itself produces, so only the body is compared)."""
    from sptb_cv.runtime import create_inference_session

    ref = np.load(a.ref)
    tiles = list(ref["tiles"])
    sess = create_inference_session(Path(a.onnx), device=a.device)
    name = sess.get_inputs()[0].name
    outs = {o.name: v for o, v in zip(sess.get_outputs(), sess.run(None, {name: np.stack(tiles)}))}
    prec = a.precision
    loose = px_parity(ref, outs, 0.1, 0.1 if prec == "fp32" else 0.05)
    conf = px_parity(ref, outs, 0.5, 0.25)
    fails = px.gate_body(loose, prec, conf if prec == "fp16" else None)
    res = {"onnx": str(a.onnx), "onnx_sha256": models_mod.sha256_file(Path(a.onnx)), "device": a.device, "providers": sess.get_providers(),
           "precision": prec, "ref_file": str(a.ref), "n_tiles": len(tiles), "body_vs_pytorch_same_input": loose,
           "body_vs_pytorch_same_input_p>=0.5": conf, "gate_failures": fails}
    out = REPORT_DIR / a.tag / f"parity_{Path(a.onnx).stem}_{a.device}.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(res, indent=1), encoding="utf-8")
    print(json.dumps({k: res[k] for k in ("providers", "body_vs_pytorch_same_input", "body_vs_pytorch_same_input_p>=0.5", "gate_failures")}, indent=1))
    return 1 if fails else 0


# ------------------------------------------------------------------------------------------------ speed (head to head)


def cmd_speed(a) -> int:
    """All models on the SAME decoded frames, taking turns frame by frame (the order rotates), so a busy machine or a
    warming GPU affects every model alike. Median and mean of the detection step per frame."""
    overrides = dict(kv.split("=", 1) for kv in (a.onnx or []))
    # an item may be `model@label` (several files of one model side by side, e.g. person-rfdetr-s-t38@u8fp16=path)
    lives = {m: LiveDetector(m.split("@")[0], a.device, Path(overrides[m]) if m in overrides else None) for m in a.models}
    out_dir = REPORT_DIR / a.tag
    out_dir.mkdir(parents=True, exist_ok=True)
    result: dict[str, Any] = {"date": date.today().isoformat(), "device": a.device, "start_frame": a.start, "frames": a.frames,
                              "warmup_frames": WARMUP, "note": "models take turns on the same frames; detection step only (prepare + infer + decode)",
                              "runtime": {m: lv.info() for m, lv in lives.items()}, "clips": {}}
    for clip in a.clips:
        vi = video_info(clip)
        dets = {m: lv.for_clip(vi["width"], vi["height"]) for m, lv in lives.items()}
        times: dict[str, list[float]] = {m: [] for m in lives}
        parts: dict[str, list[tuple[float, float, float]]] = {m: [] for m in lives}
        order = list(lives)
        for f, img in _frames_iter(CLIP_DIR / f"{clip}.mp4", a.start, a.start + WARMUP + a.frames):
            rot = (f - a.start) % len(order)
            for m in order[rot:] + order[:rot]:
                lv, (det, _) = lives[m], dets[m]
                t0 = time.perf_counter()
                batch, metas = prepare_batch(img, lv.spec, det.regions, layout=lv.layout)
                t1 = time.perf_counter()
                outputs = det.infer(batch)
                t2 = time.perf_counter()
                det.decode_classes(outputs, metas)
                t3 = time.perf_counter()
                if f - a.start >= WARMUP:
                    times[m].append(1000 * (t3 - t0))
                    parts[m].append((1000 * (t1 - t0), 1000 * (t2 - t1), 1000 * (t3 - t2)))
        result["clips"][clip] = {}
        for m in lives:
            arr = np.array(times[m])
            pm = np.array(parts[m]).mean(axis=0)
            result["clips"][clip][m] = {"frames_timed": len(arr), "ms_per_frame_median": float(np.median(arr)),
                                        "ms_per_frame_mean": float(arr.mean()), "ms_p10": float(np.percentile(arr, 10)),
                                        "ms_p90": float(np.percentile(arr, 90)), "prepare_ms": float(pm[0]),
                                        "infer_ms": float(pm[1]), "decode_ms": float(pm[2]),
                                        "tiles": dets[m][1]["tiles"], "batch_size": dets[m][1]["batch_size"],
                                        "variant": dets[m][1]["variant"]}
            print(f"{clip} {m}: median {np.median(arr):.1f} ms, mean {arr.mean():.1f} ms (p10 {np.percentile(arr, 10):.1f}, p90 {np.percentile(arr, 90):.1f})", flush=True)
        (out_dir / "speed.json").write_text(json.dumps(result, indent=1), encoding="utf-8")
    print("wrote", out_dir / "speed.json")
    return 0


# ------------------------------------------------------------------------------------------------ report


def _f(x, nd=3):
    return "-" if x is None else f"{x:.{nd}f}"


def clip_numbers(block: dict[str, Any], thr: float = PRIMARY_THR) -> dict[str, Any]:
    d = block["detections"]["all_frame"]
    n: dict[str, Any] = {
        "f1_05": d["player"]["iou_0.5"][f"thr_{thr}"]["f1"],
        "f1_075": d["player"]["iou_0.75"][f"thr_{thr}"]["f1"],
    }
    trk = block.get("tracking")
    n["hota_bytetrack"] = trk["bytetrack"]["scores"]["all_frame"]["hota"] if isinstance(trk, dict) else None
    sp = block.get("speed")
    n["ms_per_frame"] = sp.get("ms_per_frame") if isinstance(sp, dict) else None
    return n


def cmd_report(a) -> int:
    results: dict[str, dict] = {}
    h2h: dict[str, dict[str, dict]] = {}  # clip -> model -> head-to-head speed
    for src_spec in a.src or []:
        # `folder` or `folder=SUFFIX`: models of that folder are listed as `<model>SUFFIX` (phase 2b keeps the 2a rows next to the new ones)
        src, _, suffix = src_spec.partition("=")
        for p in sorted((REPORT_DIR / src).glob("model_*.json")):
            r = json.loads(p.read_text(encoding="utf-8"))
            results[r["model"] + suffix] = r
        sp_file = REPORT_DIR / src / "speed.json"
        if sp_file.is_file():
            for clip, per_model in json.loads(sp_file.read_text(encoding="utf-8"))["clips"].items():
                h2h.setdefault(clip, {}).update({m + suffix: v for m, v in per_model.items()})
    if not results:
        raise SystemExit("no model_*.json found in --from folders")
    valthr: dict[str, dict] = {}
    if getattr(a, "valthr", None):
        for p in sorted((REPORT_DIR / a.valthr).glob("valthr_*.json")):
            v = json.loads(p.read_text(encoding="utf-8"))
            valthr[v["model"]] = v
    out_dir = REPORT_DIR / a.tag
    out_dir.mkdir(parents=True, exist_ok=True)
    clips = sorted({c for r in results.values() for c in r["clips"]})
    L: list[str] = []
    L.append(f"# รายงาน T38: วัดตัวตรวจจับคนบนเฉลยของคน (MOT) ({date.today().isoformat()})\n")
    L.append("**ข้อควรรู้ก่อนอ่านตัวเลข**\n")
    L.append("- ป้ายที่ใช้เทรนโมเดลใหม่ **ติดโดย AI (Antigravity Hydrogen) ไม่ใช่คน** (F-41/F-49) แต่ตัวเลขทั้งหมดในรายงานนี้วัดเทียบ **เฉลย MOT ของคน** (SoccerTrack v2)")
    L.append("- ข้อมูลเทรนน้อย: 6 คลิป 120 เฟรม (+ val 1 คลิป 20 เฟรม) และมาจากสนาม/กล้องชุดเดียว (SoccerTrack) จึงอาจไม่ทั่วไปกับกล้องอื่น · คลาส referee มีน้อยมากในข้อมูลเทรน")
    L.append("- เฉลย MOT มีเฉพาะผู้เล่น+ผู้รักษาประตู ไม่มีกรรมการ: กล่อง referee ที่ตรวจเจอจึงนับเป็นกล่องเกิน (FP) ในคอลัมน์ \"ทุกคลาส\"")
    L.append(f"- เกณฑ์คะแนน (ใช้เหมือนกันทุกโมเดล, ไม่ได้เลือกจากคลิปวัดผล): **ตัวเลขหลักที่ score >= {PRIMARY_THR}** (ค่า `tracker.op_threshold` ตั้งต้นของโปรแกรม) · พื้นตัวตรวจจับ {MIN_SCORE} (`detector.min_score`) · ค่า threshold อื่นและค่า F1 สูงสุดเป็นข้อมูลประกอบเท่านั้น (F1 สูงสุดเลือกจากคลิปเดียวกับที่วัด จึงมองโลกในแง่ดี)")
    L.append("- ทุกเฟรมของแต่ละคลิป (ยกเว้นระบุ stride) · แทร็กทำเฉพาะคลาส player · ByteTrack = ค่าตั้งต้นของโปรแกรม (low 0.35, op 0.75, lost 60, min_consec 2) · v2 = ค่าที่โปรแกรมส่งให้ v2 + สีเสื้อ\n")
    for scope, title in (("all_frame", "ทุกกล่อง (all_frame: คนนอกสนามนับเป็นกล่องเกิน)"), ("in_pitch", "เฉพาะในสนาม (in_pitch: จุดเท้าอยู่ในโพลิกอนสนาม)")):
        L.append(f"## ระดับกล่อง: {title}\n")
        for clip in clips:
            L.append(f"### คลิป {clip}\n")
            L.append("| โมเดล | เฟรม | P (player,0.5) | R (player,0.5) | **F1 player @0.5** | F1 player @0.75 | F1 ทุกคลาส @0.5 | F1 ทุกคลาส @0.75 | F1 สูงสุด@0.5 (ข้อมูลประกอบ) |")
            L.append("|---|---|---|---|---|---|---|---|---|")
            for m, r in results.items():
                b = r["clips"].get(clip)
                if not b:
                    continue
                d = b["detections"][scope]
                t = f"thr_{PRIMARY_THR}"
                p05 = d["player"]["iou_0.5"][t]
                best = d["player"]["best_f1_threshold_optimistic"]["iou_0.5"]
                L.append(f"| {m} | {b['frames']} | {_f(p05['precision'])} | {_f(p05['recall'])} | **{_f(p05['f1'])}** | {_f(d['player']['iou_0.75'][t]['f1'])} | "
                         f"{_f(d['all']['iou_0.5'][t]['f1'])} | {_f(d['all']['iou_0.75'][t]['f1'])} | {_f(best['f1'])} (thr {best['threshold']}) |")
            L.append("")
    if valthr:
        L.append("## threshold ที่เลือกจากคลิป val เท่านั้น (" + ", ".join(sorted({v["clip"] for v in valthr.values()})) + ")\n")
        L.append("กติกา: F1 สูงสุดที่ IoU 0.5 ของคลาส player เทียบ MOT ของคลิป val (ทุกเฟรมที่ stride "
                 + str(next(iter(valthr.values()))["stride"]) + ") · เสมอกันเลือกค่าสูงกว่า · ไม่ได้ดูคลิปวัดผลเลย\n")
        L.append("| โมเดล | threshold ที่เลือก | F1 บน val | P | R |")
        L.append("|---|---|---|---|---|")
        for m, v in valthr.items():
            c = v["chosen"]
            L.append(f"| {m} | **{c['threshold']}** | {_f(c['f1'])} | {_f(c['precision'])} | {_f(c['recall'])} |")
        L.append("")
        L.append("### F1 player @0.5 บนคลิปวัดผล ที่ threshold ของแต่ละโมเดลซึ่งเลือกจาก val (all_frame)\n")
        L.append("| คลิป | โมเดล | thr | P | R | F1@0.5 | F1@0.75 |")
        L.append("|---|---|---|---|---|---|---|")
        for clip in clips:
            for m, r in results.items():
                b = r["clips"].get(clip)
                if not b or m not in valthr:
                    continue
                t = f"thr_{valthr[m]['chosen']['threshold']}"
                pl = b["detections"]["all_frame"]["player"]
                if t not in pl["iou_0.5"]:
                    continue
                x = pl["iou_0.5"][t]
                L.append(f"| {clip} | {m} | {valthr[m]['chosen']['threshold']} | {_f(x['precision'])} | {_f(x['recall'])} | {_f(x['f1'])} | {_f(pl['iou_0.75'][t]['f1'])} |")
        L.append("")
    L.append("## ระดับแทร็ก (HOTA / IDF1 / IDsw)\n")
    for scope in ("all_frame", "in_pitch"):
        L.append(f"### scope = {scope}\n")
        L.append("| คลิป | โมเดล | ByteTrack HOTA | IDF1 | IDsw | v2 HOTA | IDF1 | IDsw |")
        L.append("|---|---|---|---|---|---|---|---|")
        for clip in clips:
            for m, r in results.items():
                b = r["clips"].get(clip)
                trk = b.get("tracking") if b else None
                if not isinstance(trk, dict):
                    continue
                bt, v2 = trk["bytetrack"]["scores"][scope], trk["v2"]["scores"][scope]
                L.append(f"| {clip} | {m} | {_f(bt['hota'], 4)} | {_f(bt['idf1'], 4)} | {bt['idsw']} | {_f(v2['hota'], 4)} | {_f(v2['idf1'], 4)} | {v2['idsw']} |")
        L.append("")
    if h2h:
        L.append("## ความเร็วแบบสลับเฟรม (DirectML, โมเดลผลัดกันรันบนเฟรมเดียวกัน, ขั้นตอนตรวจจับอย่างเดียว) - ใช้กับข้อ 4\n")
        L.append("| คลิป | โมเดล | median ms/เฟรม | mean | p10-p90 | prepare | infer | decode | tile x batch | ONNX |")
        L.append("|---|---|---|---|---|---|---|---|---|---|")
        for clip in sorted(h2h):
            for m, v in h2h[clip].items():
                L.append(f"| {clip} | {m} | {v['ms_per_frame_median']:.1f} | {v['ms_per_frame_mean']:.1f} | {v['ms_p10']:.0f}-{v['ms_p90']:.0f} | "
                         f"{v['prepare_ms']:.1f} | {v['infer_ms']:.1f} | {v['decode_ms']:.1f} | {v['tiles']} x {v['batch_size']} | {v['variant']} |")
        L.append("")
    L.append("## ความเร็วระหว่างรันวัดผล (DirectML, แต่ละโมเดลรันแยกกัน จึงไวต่อโหลดเครื่อง: ใช้เป็นข้อมูลประกอบ)\n")
    L.append("| คลิป | โมเดล | ms/เฟรม | prepare | infer | decode | tile x batch | ONNX |")
    L.append("|---|---|---|---|---|---|---|---|")
    for clip in clips:
        for m, r in results.items():
            sp = (r["clips"].get(clip) or {}).get("speed")
            if isinstance(sp, dict) and "ms_per_frame" in sp:
                L.append(f"| {clip} | {m} | {sp['ms_per_frame']:.1f} | {sp['prepare_ms']:.1f} | {sp['infer_ms']:.1f} | {sp['decode_ms']:.1f} | "
                         f"{sp['tiles']} x {sp['batch_size']} | {sp['variant']} |")
    L.append("")
    base_name, new_name = a.base, a.new
    acc = None
    if base_name in results and new_name in results:
        base = {c: clip_numbers(b) for c, b in results[base_name]["clips"].items()}
        new = {c: clip_numbers(b) for c, b in results[new_name]["clips"].items()}
        for numbers, name in ((base, base_name), (new, new_name)):  # head-to-head speed (median) wins over the per-run number
            for c in numbers:
                v = h2h.get(c, {}).get(name)
                if v:
                    numbers[c]["ms_per_frame"] = v["ms_per_frame_median"]
        acc = pe.acceptance(new, base)
        variants = {"A_new_at_val_thr_vs_base_at_0.75": None, "B_both_at_0.75": acc}
        if new_name in valthr:
            tn = valthr[new_name]["chosen"]["threshold"]
            new_v = {c: clip_numbers(b, tn) for c, b in results[new_name]["clips"].items() if f"thr_{tn}" in b["detections"]["all_frame"]["player"]["iou_0.5"]}
            for c in new_v:
                new_v[c]["hota_bytetrack"] = new[c]["hota_bytetrack"]
                new_v[c]["ms_per_frame"] = new[c]["ms_per_frame"]
            if len(new_v) == len(new):
                variants["A_new_at_val_thr_vs_base_at_0.75"] = pe.acceptance(new_v, base)
            if base_name in valthr:
                tb = valthr[base_name]["chosen"]["threshold"]
                base_v = {c: clip_numbers(b, tb) for c, b in results[base_name]["clips"].items() if f"thr_{tb}" in b["detections"]["all_frame"]["player"]["iou_0.5"]}
                for c in base_v:
                    base_v[c]["hota_bytetrack"] = base[c]["hota_bytetrack"]
                    base_v[c]["ms_per_frame"] = base[c]["ms_per_frame"]
                if len(base_v) == len(base) and len(new_v) == len(new):
                    variants["C_each_at_own_val_thr"] = pe.acceptance(new_v, base_v)
        acc = {"primary": variants.get("A_new_at_val_thr_vs_base_at_0.75") or variants["B_both_at_0.75"], "variants": variants}
        L.append(f"## ตัวเลขเทียบเกณฑ์แคปซูล T38 ข้อ 2-4 ({new_name} เทียบ {base_name})\n")
        L.append("ตารางนี้รายงานผลคำนวณจากตัวเลขเท่านั้น **ไม่ใช่การตัดสินว่างานผ่าน** (บลู/Claude เป็นผู้ตัดสิน) · None = ไม่มีตัวเลข (ไม่นับเป็นผ่าน)\n")
        names = {"A_new_at_val_thr_vs_base_at_0.75": "A: โมเดลใหม่ที่ threshold จาก val เทียบ yolox-m ที่ 0.75 (จุดทำงานเดิมของโปรแกรม)",
                 "B_both_at_0.75": "B: ทั้งคู่ที่ 0.75", "C_each_at_own_val_thr": "C: ต่างตัวต่างใช้ threshold ที่เลือกจาก val ของตัวเอง"}
        for vk, vv in variants.items():
            if vv is None:
                continue
            L.append(f"### แบบ {names[vk]}\n")
            for k, title in (("criterion_2", "ข้อ 2: F1 player @0.5 เพิ่ม >= +0.03 ทุกคลิป และ @0.75 ไม่ลดทุกคลิป"),
                             ("criterion_3", "ข้อ 3: HOTA (ByteTrack, all_frame) ไม่ลดเกิน 0.005 ทุกคลิป"),
                             ("criterion_4", "ข้อ 4: ความเร็ว (median ms/เฟรมแบบสลับเฟรม ถ้ามี) <= 1.3 เท่าของ baseline ทุกคลิป")):
                L.append(f"- {title}: **{vv[k]['ok']}**")
            L.append("")
            L.append("```")
            L.append(json.dumps({k: vv[k] for k in ("criterion_2", "criterion_3", "criterion_4")}, indent=1, default=float))
            L.append("```\n")
    L.append("## รายละเอียดการวัด\n")
    for m, r in results.items():
        rt = r.get("runtime")
        L.append(f"- **{m}**: ข้อมูลตรวจจับจาก " + ", ".join(sorted({b['dets_source']['source'] for b in r['clips'].values()}))
                 + (f" · ONNX {rt['onnx_sha256'][:16]}… บน {rt['device']}" if rt else ""))
        for clip, b in r["clips"].items():
            trk = b.get("tracking")
            if isinstance(trk, dict) and clip == next(iter(r["clips"])):
                L.append(f"  - ค่า tracker ที่ใช้ (ByteTrack): {trk['bytetrack'].get('config')} · v2: {(trk['v2'].get('config') or trk['v2'].get('params'))}")
            lv = b.get("live_vs_cache")
            if lv:
                L.append(f"  - {clip}: รันสดเทียบแคช T03 บน {lv['frames']} เฟรม: กล่องจับคู่ได้ {lv['matched']}/{lv['boxes_b']} (ไม่มีคู่: สด {lv['unmatched_a']}, แคช {lv['unmatched_b']}; "
                         f"เฉพาะ score >= 0.75: สด {lv['unmatched_a_high']}, แคช {lv['unmatched_b_high']}), ต่างสูงสุด box {lv['max_box_diff']:.3f} px / score {lv['max_score_diff']:.4f}")
    (out_dir / "report.md").write_text("\n".join(L) + "\n", encoding="utf-8")
    (out_dir / "results.json").write_text(json.dumps({"models": results, "acceptance_numbers": acc}, indent=1, default=float), encoding="utf-8")
    print("wrote", out_dir / "report.md")
    return 0


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    sub = ap.add_subparsers(dest="cmd", required=True)
    r = sub.add_parser("run")
    r.add_argument("--models", nargs="+", required=True)
    r.add_argument("--clips", nargs="+", default=list(CLIPS))
    r.add_argument("--tag", required=True)
    r.add_argument("--source", choices=("auto", "cache", "live"), default="auto",
                   help="auto: T03 cache for yolox-m / rf-detr-s, a live DirectML run (cached in SPTB_DATA_DIR/cache/T38) otherwise")
    r.add_argument("--onnx", help="ONNX file to use instead of the registry (stand-in / pre-registration runs); one model only")
    r.add_argument("--device", default="dml", choices=("dml", "cuda", "cpu"))
    r.add_argument("--stride", type=int, default=1, help="evaluate every k-th frame (live runs only; tracking is skipped when > 1)")
    r.add_argument("--speed-frames", type=int, default=300)
    r.add_argument("--speed-start", type=int, default=600)
    r.add_argument("--no-speed", action="store_true")
    r.add_argument("--no-tracking", action="store_true")
    r.add_argument("--refresh", action="store_true", help="ignore a cached live run")
    r.add_argument("--update-detections", action="store_true",
                   help="keep tracking/speed already in <tag>/model_<m>.json and only recompute the box-level numbers (e.g. for more thresholds)")
    r.add_argument("--extra-thr", nargs="*", type=float, default=[], help="more score thresholds to list (e.g. the one chosen on the val clip)")
    sp = sub.add_parser("speed", help="head-to-head ms/frame: models take turns on the same frames")
    sp.add_argument("--models", nargs="+", required=True)
    sp.add_argument("--onnx", nargs="*", help="MODEL=path.onnx overrides (stand-in / pre-registration runs)")
    sp.add_argument("--clips", nargs="+", default=list(CLIPS))
    sp.add_argument("--tag", required=True)
    sp.add_argument("--device", default="dml", choices=("dml", "cuda", "cpu"))
    sp.add_argument("--start", type=int, default=600)
    sp.add_argument("--frames", type=int, default=300)
    pr = sub.add_parser("parity", help="gate a uint8-input ONNX against the PyTorch reference of t38_export_onnx.py --derive-uint8")
    pr.add_argument("--onnx", required=True)
    pr.add_argument("--precision", choices=("fp32", "fp16"), required=True)
    pr.add_argument("--ref", default=str(REPORT_DIR / "parity_ref.npz"))
    pr.add_argument("--device", default="dml", choices=("dml", "cuda", "cpu"))
    pr.add_argument("--tag", default="parity")
    vt = sub.add_parser("valthr", help="score threshold per model from the validation clip only")
    vt.add_argument("--models", nargs="+", required=True)
    vt.add_argument("--onnx", nargs="*", help="MODEL=path.onnx overrides")
    vt.add_argument("--clip", default=VAL_CLIP)
    vt.add_argument("--tag", required=True)
    vt.add_argument("--device", default="dml", choices=("dml", "cuda", "cpu"))
    vt.add_argument("--stride", type=int, default=10)
    vt.add_argument("--refresh", action="store_true")
    p = sub.add_parser("report")
    p.add_argument("--tag", required=True)
    p.add_argument("--valthr", help="folder under reports/T38 holding valthr_*.json")
    p.add_argument("--from", dest="src", action="append", help="folder(s) under reports/T38 holding model_*.json (later wins)")
    p.add_argument("--base", default="yolox-m")
    p.add_argument("--new", default="person-rfdetr-s-t38")
    a = ap.parse_args(argv)
    return {"run": cmd_run, "speed": cmd_speed, "valthr": cmd_valthr, "report": cmd_report, "parity": cmd_parity}[a.cmd](a)


if __name__ == "__main__":
    raise SystemExit(main())
