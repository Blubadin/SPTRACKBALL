"""Tuning on 117093 only: LAB vs HSV colour feature, end to end on detector tracks of a T13 run.

Visual labels of the 22 GT players of 117093 (Claude looked at crops, see report): white kit -> team a (lighter),
blue kit -> team b, GT ids 2 (red) and 6 (yellow) are goalkeepers. Detector tracks are mapped to GT ids by IoU >= 0.5
on the frames where the colour was sampled; a track whose rows match no GT player on >= 50% of the frames is a
non-GT person (referee, staff, false positive).

usage: python tune_features.py --run <T13-style run dir of 117093> --out <json>
"""

from __future__ import annotations

import argparse
import json
from collections import Counter
from pathlib import Path

import numpy as np

from sptb_cv.eval.detection import compute_iou_matrix
from sptb_cv.eval.mot_io import load_mot_gt
from sptb_cv.team import TeamAccumulator, TeamParams, TrackEvidence, classify_tracks
from common import CLIPS, GT_DIR, load_run, replay, tracks_by_frame

WHITE = {1, 3, 7, 8, 9, 10, 14, 16, 17, 22}
BLUE = {4, 5, 11, 12, 13, 15, 18, 19, 20, 21}
GK = {2, 6}


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", type=Path, required=True)
    ap.add_argument("--clip", default="117093")
    ap.add_argument("--out", type=Path, required=True)
    args = ap.parse_args()
    manifest, tracks = load_run(args.run)
    by_frame = tracks_by_frame(tracks)
    gt = load_mot_gt(GT_DIR / f"{args.clip}.txt")
    acc = TeamAccumulator()  # one set of samples holds both features (decision colour = HSV, output colour = LAB)
    match: dict[int, Counter] = {}
    rows: Counter = Counter()

    def consume(f, img, ids, boxes, ip):
        acc.update(img, ids, boxes, ip)
        if f % 5 == 0 and f in gt and len(ids):
            gids, gboxes = gt[f]
            iou = compute_iou_matrix(boxes, gboxes)
            for i, tid in enumerate(ids.tolist()):
                rows[tid] += 1
                j = int(iou[i].argmax())
                match.setdefault(tid, Counter())[int(gids[j]) if iou[i, j] >= 0.5 else -1] += 1

    replay(CLIPS / f"{args.clip}.mp4", manifest, by_frame, consume)
    import pickle
    pickle.dump({"evidence": acc.evidence(), "match": match, "rows": rows},
                open(args.out.with_suffix(".pkl"), "wb"))
    truth = {}
    for tid, c in match.items():
        gid, n = c.most_common(1)[0]
        tot = sum(c.values())
        if gid != -1 and n / tot >= 0.5:
            truth[tid] = ("gk" if gid in GK else "a" if gid in WHITE else "b", gid)
        else:
            truth[tid] = ("nongt", None)
    report = {}
    for name in ("hsv", "lab"):
        ev = acc.evidence()
        if name == "lab":  # same samples, decision made in CIELAB
            ev = [TrackEvidence(e.track_id, e.lab, e.foot_x, e.in_pitch, e.lab) for e in ev]
        res = {r.track_id: r for r in classify_tracks(ev, TeamParams(space=name))}
        ok = wrong = unk = 0
        okw = wrongw = unkw = 0.0
        roles = Counter()
        wrong_list = []
        for tid, r in res.items():
            kind = truth.get(tid, ("nongt", None))[0]
            w = float(rows.get(tid, 1))
            roles[(kind, r.role)] += 1
            if kind in ("a", "b"):
                if r.team == kind:
                    ok += 1; okw += w
                elif r.team == "unknown":
                    unk += 1; unkw += w
                else:
                    wrong += 1; wrongw += w
                    wrong_list.append(tid)
        tot = max(okw + wrongw + unkw, 1)
        report[name] = {
            "player_tracks_matched_to_gt": ok + wrong + unk, "team_correct": ok, "team_wrong": wrong, "team_unknown": unk,
            "decided_accuracy": round(ok / max(ok + wrong, 1), 4),
            "frame_weighted": {"correct": round(okw / tot, 4), "wrong": round(wrongw / tot, 4), "unknown": round(unkw / tot, 4)},
            "role_confusion": {f"{k[0]}->{k[1]}": v for k, v in sorted(roles.items())},
            "wrong_tracks": wrong_list,
        }
    args.out.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
