"""Acceptance 2: precision / recall inside the pitch before and after removing the tracks classified as referee.

Prediction = the in-pitch rows of `tracks/` (each row is one box with its detection score; tracks were already filtered
by the tracker's op_threshold). Ground truth = SoccerTrack v2 MOT players inside the same T03 pitch polygon (the GT has
no referees, so every kept referee box is a false positive). "after" drops every row of a track whose `teams/` role is
`referee`; "after_ref_other" also drops `other`. Scored with the same IoU-0.5 greedy matcher as T03/T13.

usage: python referee_effect.py --run <run dir with teams/> --clip 118578 [--out <json>]
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np

from sptb_cv.cvio.outputs import read_parts
from sptb_cv.eval.detection import evaluate_detection
from sptb_cv.eval.mot_io import load_mot_gt
from sptb_cv.eval.pitch import filter_tracks_by_pitch, load_pitch_masks
from common import GT_DIR, T03_MASKS, load_run


def _pred(f, ids, boxes, conf, keep):
    out = {}
    f, boxes, conf = f[keep], boxes[keep], conf[keep]
    for fr in np.unique(f):
        s = f == fr
        out[int(fr)] = (boxes[s], conf[s])
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", type=Path, required=True)
    ap.add_argument("--clip", required=True)
    ap.add_argument("--out", type=Path, default=None)
    ap.add_argument("--reclassify", action="store_true",
                    help="ignore teams/ and classify again from the shirt-colour samples in the final checkpoint with the "
                         "current default TeamParams (for tuning without re-running the detector)")
    ap.add_argument("--param", action="append", default=[], help="with --reclassify: TeamParams override, key=value")
    args = ap.parse_args()
    manifest, tracks = load_run(args.run)
    if args.reclassify:
        import pickle

        from sptb_cv.team import TeamParams, classify_tracks

        ckpt = args.run / "checkpoint" / manifest["checkpoint"]["file"]
        state = pickle.loads(ckpt.read_bytes())
        import dataclasses

        over = {k: type(getattr(TeamParams(), k))(v) for k, v in (kv.split("=", 1) for kv in args.param)}
        res = classify_tracks(state.team.evidence(), dataclasses.replace(TeamParams(), **over),
                              manifest["config_effective"]["team"]["references"])
        role = {r.track_id: r.role for r in res}
    else:
        teams = read_parts(args.run, manifest, "teams")
        role = dict(zip(teams.column("track_id").to_pylist(), teams.column("role").to_pylist()))
    poly = load_pitch_masks(T03_MASKS)[args.clip]
    gt_pitch = filter_tracks_by_pitch(load_mot_gt(GT_DIR / f"{args.clip}.txt"), poly)
    gt_boxes = {f: b for f, (_, b) in gt_pitch.items()}
    f = np.asarray(tracks.column("frame").to_pylist(), dtype=np.int64)
    ids = np.asarray(tracks.column("track_id").to_pylist(), dtype=np.int64)
    boxes = np.column_stack([np.asarray(tracks.column(c).to_pylist(), dtype=np.float64) for c in ("x1", "y1", "x2", "y2")])
    conf = np.asarray(tracks.column("confidence").to_pylist(), dtype=np.float64)
    ip = np.asarray(tracks.column("in_pitch").to_pylist(), dtype=bool)
    r = np.array([role.get(int(t), "unknown") for t in ids], dtype=object)
    rows = {}
    for name, keep in (
        ("before", ip),
        ("after_referee_removed", ip & (r != "referee")),
        ("after_referee_and_other_removed", ip & (r != "referee") & (r != "other")),
    ):
        m = evaluate_detection(gt_boxes, _pred(f, ids, boxes, conf, keep), iou_threshold=0.5, score_threshold=0.0)
        rows[name] = {"precision": round(m.precision, 6), "recall": round(m.recall, 6), "tp": m.tp, "fp": m.fp, "fn": m.fn,
                      "boxes": int(keep.sum())}
    b, a = rows["before"], rows["after_referee_removed"]
    rows["delta_precision"] = round(a["precision"] - b["precision"], 6)
    rows["delta_recall"] = round(a["recall"] - b["recall"], 6)
    rows["referee_tracks"] = int(sum(1 for v in role.values() if v == "referee"))
    rows["roles"] = {k: sum(1 for v in role.values() if v == k) for k in ("player", "goalkeeper", "referee", "other", "unknown")}
    rows["clip"] = args.clip
    print(json.dumps(rows, indent=2))
    if args.out:
        args.out.write_text(json.dumps(rows, indent=2), encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
