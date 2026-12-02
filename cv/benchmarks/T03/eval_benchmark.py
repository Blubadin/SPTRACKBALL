"""Evaluate cached detections & ByteTrack/BoT-SORT tracking on SoccerTrack v2 clips."""

from __future__ import annotations

import argparse
from concurrent.futures import ProcessPoolExecutor, as_completed
import csv
import json
from pathlib import Path
from typing import Any

import cv2
import numpy as np

from sptb_cv import paths
from sptb_cv.detect.cache import get_cache_path, load_detections_parquet
from sptb_cv.eval.detection import compute_iou_matrix, evaluate_detection
from sptb_cv.eval.mot_io import load_mot_gt, read_video_metadata
from sptb_cv.eval.pitch import (
    filter_detections_by_pitch,
    filter_tracks_by_pitch,
    load_pitch_masks,
)
from sptb_cv.eval.tracking import evaluate_tracking
from sptb_cv.track.runners import TrackerConfig, track_from_detections

_EVAL_CACHE: dict[str, Any] = {}


def _save_error_visualizations(
    clip_id: str,
    model_name: str,
    strategy: str,
    gt_pitch: dict[int, tuple[np.ndarray, np.ndarray]],
    dets_pitch: dict[int, tuple[np.ndarray, np.ndarray]],
    score_thr: float,
    poly: list[list[float]],
) -> None:
    """Save sample error-analysis image (TP green, FP red, FN yellow) outside git."""
    mot_dir = paths.get_data_dir() / "soccertrack-v2" / "mot"
    vpath = mot_dir / "clips" / f"{clip_id}.mp4"
    out_dir = paths.get_data_dir() / "reports" / "T03"
    out_dir.mkdir(parents=True, exist_ok=True)

    worst_frame = 0
    worst_err = -1
    for f in range(min(600, max(gt_pitch.keys()) + 1)):
        _, gb = gt_pitch.get(f, (np.empty((0,), dtype=np.int64), np.empty((0, 4))))
        pb, ps = dets_pitch.get(f, (np.empty((0, 4)), np.empty((0,))))
        keep = ps >= score_thr
        pb = pb[keep]
        if len(gb) == 0:
            continue
        if len(pb) == 0:
            err = len(gb)
        else:
            ious = compute_iou_matrix(gb, pb)
            fn = int(np.sum(ious.max(axis=1) < 0.5))
            fp = int(np.sum(ious.max(axis=0) < 0.5))
            err = fn * 2 + fp
        if err > worst_err:
            worst_err = err
            worst_frame = f

    cap = cv2.VideoCapture(str(vpath))
    cap.set(cv2.CAP_PROP_POS_FRAMES, worst_frame)
    ok, frame = cap.read()
    cap.release()
    if not ok:
        return

    vis = frame.copy()
    cv2.polylines(vis, [np.asarray(poly, dtype=np.int32)], True, (255, 255, 0), 2)
    _, gb = gt_pitch.get(worst_frame, (np.empty((0,), dtype=np.int64), np.empty((0, 4))))
    pb, ps = dets_pitch.get(worst_frame, (np.empty((0, 4)), np.empty((0,))))
    keep = ps >= score_thr
    pb = pb[keep]
    ps = ps[keep]

    matched_gt = set()
    if len(gb) > 0 and len(pb) > 0:
        ious = compute_iou_matrix(pb, gb)
        for pi in range(len(pb)):
            gi = int(np.argmax(ious[pi]))
            x1, y1, x2, y2 = [int(round(v)) for v in pb[pi]]
            if ious[pi, gi] >= 0.5 and gi not in matched_gt:
                matched_gt.add(gi)
                cv2.rectangle(vis, (x1, y1), (x2, y2), (0, 220, 0), 2)
            else:
                cv2.rectangle(vis, (x1, y1), (x2, y2), (0, 0, 255), 2)
                cv2.putText(
                    vis,
                    f"FP {ps[pi]:.2f}",
                    (x1, max(12, y1 - 4)),
                    cv2.FONT_HERSHEY_SIMPLEX,
                    0.45,
                    (0, 0, 255),
                    1,
                )
    for gi in range(len(gb)):
        if gi not in matched_gt:
            x1, y1, x2, y2 = [int(round(v)) for v in gb[gi]]
            cv2.rectangle(vis, (x1, y1), (x2, y2), (0, 215, 255), 2)
            cv2.putText(
                vis,
                "FN",
                (x1, max(12, y1 - 4)),
                cv2.FONT_HERSHEY_SIMPLEX,
                0.45,
                (0, 215, 255),
                1,
            )

    cv2.putText(
        vis,
        f"{clip_id} | {model_name} | {strategy} | f={worst_frame} | thr={score_thr:.2f}",
        (20, 40),
        cv2.FONT_HERSHEY_SIMPLEX,
        1.0,
        (255, 255, 255),
        2,
    )
    out_img = out_dir / f"err_{clip_id}_{model_name}_{strategy}_f{worst_frame}.png"
    cv2.imwrite(str(out_img), vis)


def _eval_combo(
    job: tuple[str, str, int, int, int, float, str, str, str, float, float, int, int, bool],
) -> list[dict[str, object]]:
    (
        cid,
        split,
        width,
        height,
        frame_count,
        fps,
        model_name,
        strategy,
        trk_type,
        low_conf_thr,
        op_thr,
        lost_buf,
        min_consec,
        save_vis,
    ) = job

    clip_key = f"clip:{cid}"
    if clip_key not in _EVAL_CACHE:
        mot_dir = paths.get_data_dir() / "soccertrack-v2" / "mot"
        gt_tracks = load_mot_gt(mot_dir / f"{cid}.txt")
        poly = load_pitch_masks(
            paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "pitch_masks.json"
        )[cid]
        gt_pitch = filter_tracks_by_pitch(gt_tracks, poly)
        _EVAL_CACHE[clip_key] = (
            poly,
            gt_tracks,
            gt_pitch,
            {f: boxes for f, (_, boxes) in gt_tracks.items()},
            {f: boxes for f, (_, boxes) in gt_pitch.items()},
        )
    poly, gt_tracks, gt_pitch, gt_det_all, gt_det_pitch = _EVAL_CACHE[clip_key]

    det_key = f"det:{cid}:{model_name}:{strategy}"
    if det_key not in _EVAL_CACHE:
        cpath = get_cache_path(cid, model_name, strategy)
        dets_all, _ = load_detections_parquet(cpath)
        dets_pitch = filter_detections_by_pitch(dets_all, poly)
        _EVAL_CACHE[det_key] = (dets_all, dets_pitch)
    dets_all, dets_pitch = _EVAL_CACHE[det_key]

    if save_vis and cid in {"118578", "132877"}:
        _save_error_visualizations(
            cid, model_name, strategy, gt_pitch, dets_pitch, op_thr, poly
        )

    cfg = TrackerConfig(
        tracker_type=trk_type,  # type: ignore[arg-type]
        fps=fps,
        low_conf_threshold=low_conf_thr,
        operating_score_threshold=op_thr,
        lost_track_buffer=lost_buf,
        track_activation_threshold=op_thr,
        high_conf_det_threshold=op_thr,
        minimum_consecutive_frames=min_consec,
    )
    tracks_all_1 = track_from_detections(dets_all, num_frames=frame_count, config=cfg)
    tracks_all_2 = track_from_detections(dets_all, num_frames=frame_count, config=cfg)
    if sorted(tracks_all_1.keys()) != sorted(tracks_all_2.keys()):
        raise RuntimeError(
            f"Determinism failure (frame keys) for {cid} {model_name} {strategy} {trk_type}"
        )
    for f_idx in tracks_all_1:
        id1, b1, s1 = tracks_all_1[f_idx]
        id2, b2, s2 = tracks_all_2[f_idx]
        if not (np.array_equal(id1, id2) and np.array_equal(b1, b2) and np.array_equal(s1, s2)):
            raise RuntimeError(
                f"Determinism failure (track arrays) for {cid} {model_name} {strategy} {trk_type} frame {f_idx}"
            )
    tracks_pitch_1 = filter_tracks_by_pitch(tracks_all_1, poly)

    out_rows: list[dict[str, object]] = []
    for scope, gt_d, det_d, gt_t, tr_1 in (
        ("all_frame", gt_det_all, dets_all, gt_tracks, tracks_all_1),
        ("in_pitch", gt_det_pitch, dets_pitch, gt_pitch, tracks_pitch_1),
    ):
        dm_key = f"dm:{cid}:{model_name}:{strategy}:{scope}:{op_thr:.4f}"
        if dm_key not in _EVAL_CACHE:
            _EVAL_CACHE[dm_key] = evaluate_detection(
                gt_d, det_d, iou_threshold=0.5, score_threshold=op_thr
            )
        dm = _EVAL_CACHE[dm_key]

        tm1 = evaluate_tracking(
            gt_t,
            tr_1,
            num_frames=frame_count,
            width=width,
            height=height,
            fps=fps,
            seq_name=f"{cid}_{scope}",
            tracker_name=f"{model_name}_{strategy}_{trk_type}",
        )
        if model_name == "rf-detr-s" and strategy == "tiled" and trk_type == "bytetrack":
            tracks_pitch_2 = filter_tracks_by_pitch(tracks_all_2, poly)
            tr_2 = tracks_all_2 if scope == "all_frame" else tracks_pitch_2
            tm2 = evaluate_tracking(
                gt_t,
                tr_2,
                num_frames=frame_count,
                width=width,
                height=height,
                fps=fps,
                seq_name=f"{cid}_{scope}",
                tracker_name=f"{model_name}_{strategy}_{trk_type}_r2",
            )
            exact = (tm1.hota == tm2.hota) and (tm1.idf1 == tm2.idf1) and (tm1.idsw == tm2.idsw)
            if not exact:
                raise RuntimeError(
                    f"Determinism failure for {cid} {model_name} {strategy} {trk_type} {scope}: "
                    f"{tm1} vs {tm2}"
                )
        else:
            exact = True
        out_rows.append(
            {
                "clip_id": cid,
                "split": split,
                "width": width,
                "height": height,
                "frames": frame_count,
                "model": model_name,
                "strategy": strategy,
                "tracker": trk_type,
                "scope": scope,
                "low_conf_threshold": low_conf_thr,
                "op_threshold": op_thr,
                "lost_buffer": lost_buf,
                "ap50": round(dm.ap50, 6),
                "precision": round(dm.precision, 6),
                "recall": round(dm.recall, 6),
                "hota": round(tm1.hota, 6),
                "deta": round(tm1.deta, 6),
                "assa": round(tm1.assa, 6),
                "idf1": round(tm1.idf1, 6),
                "idsw": tm1.idsw,
                "mota": round(tm1.mota, 6),
                "repeat_exact": exact,
                "status": "OK",
            }
        )
    return out_rows


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Evaluate T03 cached detections and trackers.")
    parser.add_argument("--clips", nargs="+", default=["117093", "118578", "132877"])
    parser.add_argument(
        "--models",
        nargs="+",
        default=["rf-detr-n", "rf-detr-s", "rf-detr-m", "yolox-s", "yolox-m"],
    )
    parser.add_argument("--strategies", nargs="+", default=["full_frame", "tiled"])
    parser.add_argument("--trackers", nargs="+", default=["bytetrack", "botsort"])
    parser.add_argument("--low-conf-threshold", type=float, default=0.15)
    parser.add_argument("--op-threshold", type=float, default=0.35)
    parser.add_argument("--lost-buffer", type=int, default=60)
    parser.add_argument("--min-consec", type=int, default=2)
    parser.add_argument("--config-json", type=Path, default=None)
    parser.add_argument("--workers", type=int, default=8)
    args = parser.parse_args(argv)

    overrides: dict[str, dict[str, float | int]] = {}
    if args.config_json is not None and args.config_json.is_file():
        overrides = json.loads(args.config_json.read_text(encoding="utf-8"))

    mot_dir = paths.get_data_dir() / "soccertrack-v2" / "mot"
    csv_path = paths.get_repo_root() / "cv" / "benchmarks" / "T03" / "results.csv"
    fieldnames = [
        "clip_id",
        "split",
        "width",
        "height",
        "frames",
        "model",
        "strategy",
        "tracker",
        "scope",
        "low_conf_threshold",
        "op_threshold",
        "lost_buffer",
        "ap50",
        "precision",
        "recall",
        "hota",
        "deta",
        "assa",
        "idf1",
        "idsw",
        "mota",
        "repeat_exact",
        "status",
    ]
    rows: list[dict[str, object]] = []
    jobs: list[tuple[int, tuple[str, str, int, int, int, float, str, str, str, float, float, int, int, bool]]] = []
    order_counter = 0

    for cid in args.clips:
        split = "tuning" if cid == "117093" else "test"
        vmeta = read_video_metadata(mot_dir / "clips" / f"{cid}.mp4")

        for model_name in args.models:
            for strategy in args.strategies:
                cpath = get_cache_path(cid, model_name, strategy)
                if not cpath.is_file():
                    for trk_type in args.trackers:
                        for scope in ("all_frame", "in_pitch"):
                            rows.append(
                                {
                                    "clip_id": cid,
                                    "split": split,
                                    "width": vmeta.width,
                                    "height": vmeta.height,
                                    "frames": vmeta.frame_count,
                                    "model": model_name,
                                    "strategy": strategy,
                                    "tracker": trk_type,
                                    "scope": scope,
                                    "low_conf_threshold": "",
                                    "op_threshold": "",
                                    "lost_buffer": "",
                                    "ap50": "",
                                    "precision": "",
                                    "recall": "",
                                    "hota": "",
                                    "deta": "",
                                    "assa": "",
                                    "idf1": "",
                                    "idsw": "",
                                    "mota": "",
                                    "repeat_exact": "",
                                    "status": f"NOT RUN (missing cache {cpath.name})",
                                }
                            )
                    continue

                for idx, trk_type in enumerate(args.trackers):
                    key = f"{model_name}:{strategy}:{trk_type}"
                    ovr = overrides.get(key) or overrides.get(trk_type, {})
                    low_conf_thr = float(ovr.get("low_conf_threshold", args.low_conf_threshold))
                    op_thr = float(ovr.get("op_threshold", args.op_threshold))
                    lost_buf = int(ovr.get("lost_buffer", args.lost_buffer))
                    min_consec = int(ovr.get("min_consec", args.min_consec))
                    jobs.append(
                        (
                            order_counter,
                            (
                                cid,
                                split,
                                vmeta.width,
                                vmeta.height,
                                vmeta.frame_count,
                                vmeta.fps,
                                model_name,
                                strategy,
                                trk_type,
                                low_conf_thr,
                                op_thr,
                                lost_buf,
                                min_consec,
                                idx == 0,
                            ),
                        )
                    )
                    order_counter += 1

    ordered_results: dict[int, list[dict[str, object]]] = {}
    with ProcessPoolExecutor(max_workers=max(1, args.workers)) as pool:
        future_map = {pool.submit(_eval_combo, job): ord_idx for ord_idx, job in jobs}
        for fut in as_completed(future_map):
            ord_idx = future_map[fut]
            res_rows = fut.result()
            ordered_results[ord_idx] = res_rows
            for r in res_rows:
                print(
                    f"[{r['clip_id']} | {r['model']:9s} | {r['strategy']:10s} | {r['tracker']:9s} | {r['scope']:9s}] "
                    f"AP50={r['ap50']:.4f} P={r['precision']:.4f} R={r['recall']:.4f} | "
                    f"HOTA={r['hota']:.4f} DetA={r['deta']:.4f} AssA={r['assa']:.4f} IDF1={r['idf1']:.4f} IDsw={r['idsw']}",
                    flush=True,
                )

    for ord_idx in sorted(ordered_results):
        rows.extend(ordered_results[ord_idx])

    with csv_path.open("w", encoding="utf-8", newline="") as fh:
        writer = csv.DictWriter(fh, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)
    print(f"Wrote {len(rows)} rows to {csv_path}", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
