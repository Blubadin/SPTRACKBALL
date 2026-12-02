"""Tune ByteTrack and BoT-SORT thresholds strictly on tuning clip 117093."""

from __future__ import annotations

import argparse
from concurrent.futures import ProcessPoolExecutor, as_completed
import json
from pathlib import Path
from typing import Any

from sptb_cv import paths
from sptb_cv.detect.cache import get_cache_path, load_detections_parquet
from sptb_cv.eval.detection import evaluate_detection
from sptb_cv.eval.mot_io import load_mot_gt, read_video_metadata
from sptb_cv.eval.pitch import filter_detections_by_pitch, filter_tracks_by_pitch, load_pitch_masks
from sptb_cv.eval.tracking import evaluate_tracking
from sptb_cv.track.runners import TrackerConfig, track_from_detections

_WORKER_CACHE: dict[str, Any] = {}


def _eval_one_candidate(
    task: tuple[str, str, str, str, float, float, int, int, float, int, int, int],
) -> dict[str, Any]:
    (
        clip_id,
        strategy,
        model_name,
        trk_type,
        low_conf,
        thr,
        buf,
        min_consec,
        fps,
        frame_count,
        width,
        height,
    ) = task
    if "gt_pitch" not in _WORKER_CACHE:
        mot_dir = paths.get_data_dir() / "soccertrack-v2" / "mot"
        gt_tracks = {f: v for f, v in load_mot_gt(mot_dir / f"{clip_id}.txt").items() if f < frame_count}
        poly = load_pitch_masks(
            paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "pitch_masks.json"
        )[clip_id]
        _WORKER_CACHE["poly"] = poly
        _WORKER_CACHE["gt_pitch"] = filter_tracks_by_pitch(gt_tracks, poly)

    poly = _WORKER_CACHE["poly"]
    gt_pitch = _WORKER_CACHE["gt_pitch"]

    det_key = f"{model_name}:{strategy}"
    if det_key not in _WORKER_CACHE:
        cpath = get_cache_path(clip_id, model_name, strategy)
        dets, _ = load_detections_parquet(cpath)
        _WORKER_CACHE[det_key] = {f: v for f, v in dets.items() if f < frame_count}
    dets = _WORKER_CACHE[det_key]

    cfg = TrackerConfig(
        tracker_type=trk_type,  # type: ignore[arg-type]
        fps=float(fps),
        low_conf_threshold=low_conf,
        operating_score_threshold=thr,
        lost_track_buffer=buf,
        track_activation_threshold=thr,
        high_conf_det_threshold=thr,
        minimum_consecutive_frames=min_consec,
    )
    tracks = track_from_detections(dets, num_frames=frame_count, config=cfg)
    tracks_pitch = filter_tracks_by_pitch(tracks, poly)
    tm = evaluate_tracking(
        gt_pitch,
        tracks_pitch,
        num_frames=frame_count,
        width=width,
        height=height,
        fps=float(fps),
        seq_name=f"{clip_id}_tune",
        tracker_name=f"{model_name}_{strategy}_{trk_type}_{low_conf}_{thr}_{buf}",
    )
    return {
        "model": model_name,
        "trk_type": trk_type,
        "low_conf": low_conf,
        "thr": thr,
        "buf": buf,
        "min_consec": min_consec,
        "hota": round(tm.hota, 5),
        "deta": round(tm.deta, 5),
        "assa": round(tm.assa, 5),
        "idf1": round(tm.idf1, 5),
        "idsw": tm.idsw,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Tune tracker thresholds on 117093 ONLY.")
    parser.add_argument("--clip", default="117093")
    parser.add_argument(
        "--models",
        nargs="+",
        default=["rf-detr-n", "rf-detr-s", "rf-detr-m", "yolox-s", "yolox-m"],
    )
    parser.add_argument("--strategy", default="tiled")
    parser.add_argument("--thrs", type=float, nargs="+", default=None)
    parser.add_argument("--low-confs", type=float, nargs="+", default=None)
    parser.add_argument("--bufs", type=int, nargs="+", default=[30, 60])
    parser.add_argument("--max-frames", type=int, default=1500)
    parser.add_argument("--workers", type=int, default=8)
    parser.add_argument("--out-json", type=Path, default=None)
    parser.add_argument("--config-out", type=Path, default=None)
    args = parser.parse_args(argv)

    if args.clip in {"118578", "132877"}:
        raise ValueError(f"Tuning on test clip {args.clip} is strictly forbidden!")

    mot_dir = paths.get_data_dir() / "soccertrack-v2" / "mot"
    vmeta = read_video_metadata(mot_dir / "clips" / f"{args.clip}.mp4")
    eval_frames = min(vmeta.frame_count, args.max_frames) if args.max_frames > 0 else vmeta.frame_count
    gt_tracks = {f: v for f, v in load_mot_gt(mot_dir / f"{args.clip}.txt").items() if f < eval_frames}
    poly = load_pitch_masks(
        paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "pitch_masks.json"
    )[args.clip]
    gt_pitch = filter_tracks_by_pitch(gt_tracks, poly)
    gt_det_pitch = {f: boxes for f, (_, boxes) in gt_pitch.items()}

    thrs = tuple(args.thrs) if args.thrs else ((0.45, 0.50, 0.55, 0.60, 0.65) if args.strategy == "tiled" else (0.20, 0.25, 0.30, 0.35))
    low_confs = tuple(args.low_confs) if args.low_confs else (0.15,)
    bufs = tuple(args.bufs)

    available_models: list[str] = []
    det_metrics_by_model_thr: dict[tuple[str, float], dict[str, float]] = {}
    for model_name in args.models:
        cpath = get_cache_path(args.clip, model_name, args.strategy)
        if not cpath.is_file():
            print(f"[SKIP] Cache missing: {cpath}", flush=True)
            continue
        available_models.append(model_name)
        dets, _ = load_detections_parquet(cpath)
        dets_sub = {f: v for f, v in dets.items() if f < eval_frames}
        dets_pitch = filter_detections_by_pitch(dets_sub, poly)
        for thr in thrs:
            dm = evaluate_detection(
                gt_det_pitch, dets_pitch, iou_threshold=0.5, score_threshold=thr
            )
            det_metrics_by_model_thr[(model_name, thr)] = {
                "ap50": round(dm.ap50, 5),
                "p": round(dm.precision, 5),
                "r": round(dm.recall, 5),
            }

    tasks = [
        (
            args.clip,
            args.strategy,
            model_name,
            trk_type,
            low_conf,
            thr,
            buf,
            2,
            vmeta.fps,
            eval_frames,
            vmeta.width,
            vmeta.height,
        )
        for model_name in available_models
        for trk_type in ("bytetrack", "botsort")
        for low_conf in low_confs
        for thr in thrs
        for buf in bufs
    ]

    grouped: dict[str, dict[str, list[dict[str, Any]]]] = {
        m: {"bytetrack": [], "botsort": []} for m in available_models
    }
    with ProcessPoolExecutor(max_workers=max(1, args.workers)) as pool:
        futures = [pool.submit(_eval_one_candidate, t) for t in tasks]  # type: ignore[arg-type]
        for fut in as_completed(futures):
            r = fut.result()
            dm_info = det_metrics_by_model_thr[(r["model"], r["thr"])]
            grouped[r["model"]][r["trk_type"]].append(
                {
                    "low_conf": r["low_conf"],
                    "thr": r["thr"],
                    "buf": r["buf"],
                    "min_consec": r["min_consec"],
                    "ap50": dm_info["ap50"],
                    "p": dm_info["p"],
                    "r": dm_info["r"],
                    "hota": r["hota"],
                    "deta": r["deta"],
                    "assa": r["assa"],
                    "idf1": r["idf1"],
                    "idsw": r["idsw"],
                }
            )

    summary: dict[str, dict[str, list[dict[str, Any]]]] = {}
    config_out_data: dict[str, dict[str, float | int]] = {}
    if args.config_out is not None and args.config_out.is_file():
        config_out_data = json.loads(args.config_out.read_text(encoding="utf-8"))
    for model_name in available_models:
        summary[model_name] = {}
        for trk_type in ("bytetrack", "botsort"):
            rows = grouped[model_name][trk_type]
            rows.sort(key=lambda r: (r["hota"], r["idf1"]), reverse=True)
            summary[model_name][trk_type] = rows
            best = rows[0]
            config_out_data[f"{model_name}:{args.strategy}:{trk_type}"] = {
                "low_conf_threshold": best["low_conf"],
                "op_threshold": best["thr"],
                "lost_buffer": best["buf"],
                "min_consec": best["min_consec"],
            }
            print(
                f"{model_name} | {args.strategy} | {trk_type}: best thr={best['thr']} low={best['low_conf']} buf={best['buf']} -> "
                f"HOTA={best['hota']:.4f} IDF1={best['idf1']:.4f} IDsw={best['idsw']} P={best['p']:.4f} R={best['r']:.4f}",
                flush=True,
            )

    out_json = args.out_json or (
        paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "tuning_117093.json"
    )
    out_json.write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(f"Saved tuning summary to {out_json}", flush=True)
    if args.config_out is not None:
        args.config_out.write_text(json.dumps(config_out_data, indent=2), encoding="utf-8")
        print(f"Saved eval config to {args.config_out}", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
