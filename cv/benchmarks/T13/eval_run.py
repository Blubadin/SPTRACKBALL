"""Score a `sptb_cv run` output folder against SoccerTrack v2 MOT ground truth, like T03 eval_benchmark.py.

Reads only the parts listed in manifest.json. `in_pitch` scope keeps rows whose `in_pitch` column is true (the CLI
computes it from the config pitch polygon, which must be the T03 polygon of the clip); GT is filtered with the same
polygon. Prints one JSON object (and appends it to --results-jsonl) with the T03 row of the same
model/strategy/tracker/scope for comparison.
"""

from __future__ import annotations

import argparse
import csv
import json
from pathlib import Path

import numpy as np

from sptb_cv import paths
from sptb_cv.cvio.outputs import read_parts
from sptb_cv.eval.detection import evaluate_detection
from sptb_cv.eval.mot_io import load_mot_gt
from sptb_cv.eval.pitch import filter_tracks_by_pitch, load_pitch_masks
from sptb_cv.eval.tracking import evaluate_tracking

T03_DIR = paths.get_repo_root() / "cv" / "benchmarks" / "T03"


def _by_frame_tracks(table, mask=None):
    f = np.asarray(table.column("frame").to_numpy(zero_copy_only=False), dtype=np.int64)
    ids = np.asarray(table.column("track_id").to_numpy(zero_copy_only=False), dtype=np.int64)
    boxes = np.column_stack([np.asarray(table.column(c).to_numpy(zero_copy_only=False), dtype=np.float64) for c in ("x1", "y1", "x2", "y2")])
    conf = np.asarray(table.column("confidence").to_numpy(zero_copy_only=False), dtype=np.float64)
    if mask is not None:
        f, ids, boxes, conf = f[mask], ids[mask], boxes[mask], conf[mask]
    out = {}
    for fr in np.unique(f):
        sel = f == fr
        out[int(fr)] = (ids[sel], boxes[sel], conf[sel])
    return out


def _by_frame_dets(table, mask=None):
    f = np.asarray(table.column("frame").to_numpy(zero_copy_only=False), dtype=np.int64)
    boxes = np.column_stack([np.asarray(table.column(c).to_numpy(zero_copy_only=False), dtype=np.float64) for c in ("x1", "y1", "x2", "y2")])
    s = np.asarray(table.column("score").to_numpy(zero_copy_only=False), dtype=np.float64)
    if mask is not None:
        f, boxes, s = f[mask], boxes[mask], s[mask]
    return {int(fr): (boxes[f == fr], s[f == fr]) for fr in np.unique(f)}


def _t03_row(clip, model, strategy, tracker, scope):
    with (T03_DIR / "results.csv").open(encoding="utf-8") as fh:
        for row in csv.DictReader(fh):
            if (row["clip_id"], row["model"], row["strategy"], row["tracker"], row["scope"]) == (clip, model, strategy, tracker, scope):
                return {k: row[k] for k in ("ap50", "precision", "recall", "hota", "deta", "assa", "idf1", "idsw", "mota")}
    return None


def main(argv=None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--clip", required=True)
    ap.add_argument("--label", default="")
    ap.add_argument("--results-jsonl", type=Path, default=None)
    args = ap.parse_args(argv)

    m = json.loads((args.out / "manifest.json").read_text(encoding="utf-8"))
    ce = m["config_effective"]
    poly = load_pitch_masks(T03_DIR / "pitch_masks.json")[args.clip]
    if ce["pitch_polygon"] != poly:
        raise SystemExit("config pitch_polygon is not the T03 polygon of this clip")
    v = m["video"]
    n = v["index_frame_count"]
    fps = v["fps_num"] / v["fps_den"]
    if m["frames_done"] != {"start": 0, "end": n - 1}:
        raise SystemExit(f"run did not cover the whole clip: {m['frames_done']}")
    gt = load_mot_gt(paths.get_data_dir() / "soccertrack-v2" / "mot" / f"{args.clip}.txt")
    gt_pitch = filter_tracks_by_pitch(gt, poly)
    trks = read_parts(args.out, m, "tracks")
    dets = read_parts(args.out, m, "detections")
    op = ce["tracker"]["op_threshold"]
    trk_ip = np.asarray(trks.column("in_pitch").to_pylist(), dtype=bool)
    det_ip = np.asarray(dets.column("in_pitch").to_pylist(), dtype=bool)
    all_tracks = _by_frame_tracks(trks)
    pitch_tracks = _by_frame_tracks(trks, trk_ip)
    # cross-check: the CLI in_pitch flag equals the T03 foot-point filter
    ref = filter_tracks_by_pitch(all_tracks, poly)
    assert sum(len(x[0]) for x in ref.values()) == int(trk_ip.sum())

    results = []
    for scope, gt_t, tr, dd in (
        ("all_frame", gt, all_tracks, _by_frame_dets(dets)),
        ("in_pitch", gt_pitch, pitch_tracks, _by_frame_dets(dets, det_ip)),
    ):
        # with detect_stride k the detector only ran on frames 0, k, 2k, ... and the last frame: AP50 is scored on
        # those frames only (skipped frames have no detections by design, see manifest detection_coverage)
        k = ce["detector"]["detect_stride"]
        detected = set(range(0, n, k)) | {n - 1}
        dm = evaluate_detection({f: b for f, (_, b) in gt_t.items() if f in detected}, dd, iou_threshold=0.5,
                                score_threshold=op)
        tm = evaluate_tracking(gt_t, tr, num_frames=n, width=v["width"], height=v["height"], fps=fps,
                               seq_name=f"{args.clip}_{scope}", tracker_name=f"t13_{args.label or 'run'}")
        row = {
            "label": args.label, "clip_id": args.clip, "scope": scope,
            "model": ce["detector"]["model"], "strategy": ce["detector"]["strategy"], "tracker": ce["tracker"]["name"],
            "detect_stride": ce["detector"]["detect_stride"], "batch_size": ce["detector"]["batch"]["batch_size"],
            "device": m["runtime"]["device"], "elapsed_s": m["timing"]["elapsed_s"],
            "ap50_frames": "detected frames only" if k > 1 else "all frames",
            "ap50": round(dm.ap50, 6), "precision": round(dm.precision, 6), "recall": round(dm.recall, 6),
            "hota": round(tm.hota, 6), "deta": round(tm.deta, 6), "assa": round(tm.assa, 6), "idf1": round(tm.idf1, 6),
            "idsw": tm.idsw, "mota": round(tm.mota, 6),
            "t03": _t03_row(args.clip, ce["detector"]["model"], ce["detector"]["strategy"], ce["tracker"]["name"], scope),
        }
        if row["t03"]:
            row["delta_hota"] = round(row["hota"] - float(row["t03"]["hota"]), 6)
            row["delta_idf1"] = round(row["idf1"] - float(row["t03"]["idf1"]), 6)
            row["delta_ap50"] = round(row["ap50"] - float(row["t03"]["ap50"]), 6)
        results.append(row)
        print(json.dumps(row), flush=True)
    if args.results_jsonl:
        with args.results_jsonl.open("a", encoding="utf-8") as fh:
            for r in results:
                fh.write(json.dumps(r) + "\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
