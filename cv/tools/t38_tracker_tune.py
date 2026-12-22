"""T38 phase 2b: tune the tracker settings of a detector on a clip that is NOT one of the 3 measurement clips.

    python cv/tools/t38_tracker_tune.py detect --model person-rfdetr-s-t38 --onnx <file> --clip 132831          # GPU: cache the detections
    python cv/tools/t38_tracker_tune.py grid --model person-rfdetr-s-t38 --onnx <file> --clip 132831 --tag stage1 \
        --op 0.7 0.8 --low 0.35 0.5 --lost 60 --min-consec 2                                                      # CPU only
    python cv/tools/t38_tracker_tune.py show --tag stage1 --model person-rfdetr-s-t38 --clip 132831

`grid` runs ByteTrack (the runtime `trackers` implementation, same code path as `sptb_cv run`) on the cached player
detections of the clip, scores HOTA / IDF1 / IDsw against the human MOT of that clip (all frames, all_frame scope) and
appends one JSON line per configuration to SPTB_DATA_DIR/reports/T38/<tag>/tune_<model>_<clip>.jsonl (a configuration that
is already in the file is skipped, so a stage can be resumed). The measurement clips 117093 / 118578 / 132877 are refused.
"""

from __future__ import annotations

import argparse
import json
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import t38_eval as ev  # noqa: E402

from sptb_cv.eval.mot_io import load_mot_gt  # noqa: E402
from sptb_cv.eval.tracking import evaluate_tracking  # noqa: E402
from sptb_cv.train import person_eval as pe  # noqa: E402

DEFAULT_IOU = 0.1  # trackers.ByteTrackTracker minimum_iou_threshold used by TrackerConfig


def _refuse_eval(clip: str) -> None:
    if clip in ev.CLIPS:
        raise SystemExit(f"{clip} is a measurement clip; tuning must use a clip that is not one of {ev.CLIPS}")


def cfg_key(c: dict) -> str:
    return json.dumps({k: c[k] for k in sorted(c)}, sort_keys=True)


def load_player_dets(model: str, onnx: str | None, clip: str, device: str, max_frames: int = 0):
    """Player detections of a clip (all frames, or the first `max_frames` frames: a cheaper check on a second clip)."""
    live = ev.LiveDetector(model, device, Path(onnx) if onnx else None)
    if not max_frames:
        dets, n_frames, info = ev.load_clip_dets(model, clip, "live", live, False, 1)
    else:
        path = ev.CACHE_DIR / f"{model}_tiled_{clip}_first{max_frames}_{live.onnx_sha[:12]}.parquet"
        n_frames = min(max_frames, ev.video_info(clip)["frame_count"])
        if path.is_file():
            dets = ev.load_detections_parquet_classes(path)
            info = {"source": f"T38 cache (first {n_frames} frames)", "path": str(path)}
        else:
            dets, _ = ev.detect_frames(live, clip, 0, n_frames)
            meta = {"clip_id": clip, "model_name": model, "strategy": "tiled", "frame_count": n_frames, "stride": 1,
                    "onnx_sha256_local": live.onnx_sha, "first_frames_only": n_frames}
            ev.save_detections_parquet(path, {f: (b, s) for f, (b, s, _) in dets.items()}, meta,
                                       class_ids_by_frame={f: c for f, (_, _, c) in dets.items()})
            info = {"source": f"live run (first {n_frames} frames)", "path": str(path)}
    return ev.track_inputs(ev.DETECTOR_SPECS[model], dets, n_frames), n_frames, info, live


def cut_gt(gt_tracks, n_frames: int):
    return {f: v for f, v in gt_tracks.items() if f < n_frames}


def run_bytetrack(player_dets, n_frames: int, fps: float, c: dict):
    from sptb_cv.track.runners import TrackerConfig, track_from_detections

    op = c["op"]
    tcfg = TrackerConfig("bytetrack", fps, low_conf_threshold=c["low"], max_dets_per_frame=100, operating_score_threshold=op,
                         lost_track_buffer=c["lost"], track_activation_threshold=c.get("act", op),
                         high_conf_det_threshold=c.get("high", op), minimum_consecutive_frames=c["min_consec"],
                         minimum_iou_threshold=c.get("iou", DEFAULT_IOU))
    return track_from_detections(player_dets, n_frames, tcfg)


def run_v2(player_dets, cols, n_frames: int, fps: float, c: dict):
    """v2 exactly as t38_eval runs it (`params_from_run_config` + shirt colours); only the shared keys are tuned."""
    from sptb_cv.track.v2 import params_from_run_config

    _, run_eval = ev._t29()
    params = params_from_run_config(fps, c["op"], c["low"], c["lost"], c["min_consec"])
    tracks, _ = run_eval.run_v2(player_dets, cols, n_frames, params)
    return tracks


def score_all_frame(tracks, gt_tracks, vi, n_frames: int, label: str) -> dict:
    m = evaluate_tracking(gt_tracks, tracks, num_frames=n_frames, width=vi["width"], height=vi["height"], fps=vi["fps"],
                          seq_name=label, tracker_name="t38tune")
    return {"hota": float(m.hota), "deta": float(m.deta), "assa": float(m.assa), "idf1": float(m.idf1), "idsw": int(m.idsw), "mota": float(m.mota)}


def cmd_detect(a) -> int:
    _refuse_eval(a.clip)
    t0 = time.perf_counter()
    pdets, n_frames, info, live = load_player_dets(a.model, a.onnx, a.clip, a.device, a.max_frames)
    print(f"{a.model} {a.clip}: {n_frames} frames, source {info['source']}, {sum(len(v[1]) for v in pdets.values())} player boxes at the floor, "
          f"{time.perf_counter() - t0:.0f} s; cache {info['path']}")
    return 0


def _rows(path: Path) -> list[dict]:
    if not path.is_file():
        return []
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]


def cmd_grid(a) -> int:
    _refuse_eval(a.clip)
    out = ev.REPORT_DIR / a.tag / f"tune_{a.model}_{a.clip}.jsonl"
    out.parent.mkdir(parents=True, exist_ok=True)
    done = {cfg_key(r["config"]) for r in _rows(out)}
    pdets, n_frames, info, live = load_player_dets(a.model, a.onnx, a.clip, a.device, a.max_frames)
    vi = ev.video_info(a.clip)
    gt_tracks = cut_gt(load_mot_gt(ev.MOT_DIR / f"{a.clip}.txt"), n_frames)
    axes = {"op": a.op, "low": a.low, "lost": a.lost, "min_consec": a.min_consec}
    if a.iou:
        axes["iou"] = a.iou
    grid = pe.expand_grid(axes, valid=lambda c: c["low"] <= c["op"])
    cols = None
    if a.tracker == "v2":
        if a.max_frames:
            raise SystemExit("--tracker v2 needs the full clip (shirt colours are cached per full clip)")
        cols, cols_src = ev.colours_for(a.model, a.clip, info, pdets)
        print("shirt colours:", cols_src, flush=True)
    print(f"{len(grid)} configurations, {len(done)} already done; dets from {info['source']} ({info['path']})", flush=True)
    for i, c in enumerate(grid):
        if cfg_key(c) in done:
            continue
        t0 = time.perf_counter()
        if a.tracker == "v2":
            tracks = run_v2(pdets, cols, n_frames, vi["fps"], c)
        else:
            tracks = run_bytetrack(pdets, n_frames, vi["fps"], c)
        t1 = time.perf_counter()
        sc = score_all_frame(tracks, gt_tracks, vi, n_frames, f"{a.model}_{a.clip}_{i}")
        row = {"tracker": a.tracker, "config": c, "model": a.model, "clip": a.clip, "frames": n_frames, "onnx_sha256": live.onnx_sha, **sc,
               "seconds_track": round(t1 - t0, 1), "seconds_score": round(time.perf_counter() - t1, 1)}
        with out.open("a", encoding="utf-8") as fh:
            fh.write(json.dumps(row) + "\n")
        print(f"[{i + 1}/{len(grid)}] {c} -> HOTA {sc['hota']:.4f} IDF1 {sc['idf1']:.4f} IDsw {sc['idsw']} ({row['seconds_track']} s + {row['seconds_score']} s)", flush=True)
    return 0


def cmd_show(a) -> int:
    rows = []
    for tag in a.tag:
        rows += _rows(ev.REPORT_DIR / tag / f"tune_{a.model}_{a.clip}.jsonl")
    rows.sort(key=lambda r: (-r["hota"], r["idsw"]))
    for r in rows[: a.top]:
        print(f"HOTA {r['hota']:.4f} IDF1 {r['idf1']:.4f} IDsw {r['idsw']:4d} DetA {r['deta']:.4f} AssA {r['assa']:.4f}  {r['config']}")
    best = pe.best_run(rows, "hota")
    print("best:", best["config"] if best else None, f"({len(rows)} runs)")
    return 0


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    sub = ap.add_subparsers(dest="cmd", required=True)
    for name in ("detect", "grid"):
        p = sub.add_parser(name)
        p.add_argument("--model", default="person-rfdetr-s-t38")
        p.add_argument("--onnx", help="ONNX file to use instead of the registry entry")
        p.add_argument("--clip", default=ev.VAL_CLIP)
        p.add_argument("--device", default="dml", choices=("dml", "cuda", "cpu"))
        p.add_argument("--max-frames", type=int, default=0, help="only the first N frames of the clip (0 = all)")
        if name == "grid":
            p.add_argument("--tag", required=True)
            p.add_argument("--tracker", choices=("bytetrack", "v2"), default="bytetrack")
            p.add_argument("--op", nargs="+", type=float, default=[0.75])
            p.add_argument("--low", nargs="+", type=float, default=[0.35])
            p.add_argument("--lost", nargs="+", type=int, default=[60])
            p.add_argument("--min-consec", nargs="+", type=int, default=[2])
            p.add_argument("--iou", nargs="*", type=float, default=[], help="ByteTrack minimum_iou_threshold (default 0.1, not a config key)")
    s = sub.add_parser("show")
    s.add_argument("--tag", nargs="+", required=True)
    s.add_argument("--model", default="person-rfdetr-s-t38")
    s.add_argument("--clip", default=ev.VAL_CLIP)
    s.add_argument("--top", type=int, default=15)
    a = ap.parse_args(argv)
    return {"detect": cmd_detect, "grid": cmd_grid, "show": cmd_show}[a.cmd](a)


if __name__ == "__main__":
    raise SystemExit(main())
