"""Prepare the hand-labelling material for acceptance 3 (blind: the sheets and the label CSV carry no prediction).

Picks N tracks of a run with >= MIN_ROWS tracker rows (random, seed 14, independent of the teams/ result), cuts 6 crops
per track from evenly spaced frames, and writes under <reports>/<clip>/:
  sheet_01.png ...   8 tracks per page: track id + 6 crops (box + a little margin, enlarged 3x)
  labels_<clip>.csv  track_id,label  (label left empty: a person fills one of  a | b | gk | ref | other | unclear)
  selection_<clip>.csv  which frames are shown for each track
  private/pred_<clip>.csv  the CV prediction (role, team, confidence); do not look before labelling

usage: python make_label_sheets.py --run <run dir> --clip 118578 --reports <dir> [--n 80]
"""

from __future__ import annotations

import argparse
import csv
from pathlib import Path

import cv2
import numpy as np

from sptb_cv.cvio.outputs import read_parts
from common import CLIPS, load_run, replay

SEED = 14
MIN_ROWS = 25
CROPS = 6
PER_PAGE = 8
SCALE = 3
CELL_W, CELL_H = 60, 130  # one crop cell before scaling


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", type=Path, required=True)
    ap.add_argument("--clip", required=True)
    ap.add_argument("--reports", type=Path, required=True)
    ap.add_argument("--n", type=int, default=80)
    args = ap.parse_args()
    manifest, tracks = load_run(args.run)
    f = np.asarray(tracks.column("frame").to_pylist(), dtype=np.int64)
    tid = np.asarray(tracks.column("track_id").to_pylist(), dtype=np.int64)
    src = np.asarray(tracks.column("source").to_pylist(), dtype=object)
    boxes = np.column_stack([np.asarray(tracks.column(c).to_pylist(), dtype=np.float64) for c in ("x1", "y1", "x2", "y2")])
    cv_rows = src == "cv"
    ids, counts = np.unique(tid[cv_rows], return_counts=True)
    eligible = ids[counts >= MIN_ROWS]
    rng = np.random.default_rng(SEED)
    chosen = sorted(rng.choice(eligible, size=min(args.n, len(eligible)), replace=False).tolist())

    shown: dict[int, list[tuple[int, np.ndarray]]] = {}
    want: dict[int, list[tuple[int, int]]] = {}
    for t in chosen:
        sel = np.flatnonzero((tid == t) & cv_rows)
        sel = sel[np.argsort(f[sel], kind="stable")]
        pick = sel[np.linspace(0, len(sel) - 1, CROPS).round().astype(int)]
        shown[t] = [(int(f[i]), boxes[i]) for i in pick]
        for i in pick:
            want.setdefault(int(f[i]), []).append((t, int(i)))
    cells: dict[tuple[int, int], np.ndarray] = {}

    def consume(frame, img, *_):
        for t, i in want[frame]:
            x1, y1, x2, y2 = boxes[i]
            mw, mh = 0.15 * (x2 - x1), 0.08 * (y2 - y1)
            xa, ya = int(max(x1 - mw, 0)), int(max(y1 - mh, 0))
            xb, yb = int(min(x2 + mw, img.shape[1])), int(min(y2 + mh, img.shape[0]))
            crop = img[ya:yb, xa:xb]
            if crop.size == 0:
                continue
            scale = min(CELL_W / crop.shape[1], CELL_H / crop.shape[0])
            small = cv2.resize(crop, (max(int(crop.shape[1] * scale), 1), max(int(crop.shape[0] * scale), 1)), interpolation=cv2.INTER_CUBIC)
            cell = np.full((CELL_H, CELL_W, 3), 40, np.uint8)
            cell[: small.shape[0], : small.shape[1]] = small
            cells[(t, frame)] = cv2.resize(cell, None, fx=SCALE / 2, fy=SCALE / 2, interpolation=cv2.INTER_CUBIC)

    by_frame = {fr: (np.zeros(0, np.int64), np.zeros((0, 4)), np.zeros(0, bool)) for fr in want}
    replay(CLIPS / f"{args.clip}.mp4", manifest, by_frame, consume)

    out = args.reports / args.clip
    (out / "private").mkdir(parents=True, exist_ok=True)
    blank = np.full_like(next(iter(cells.values())), 40)
    pages = [chosen[i : i + PER_PAGE] for i in range(0, len(chosen), PER_PAGE)]
    for pi, page in enumerate(pages, 1):
        rows = []
        for t in page:
            label = np.full((blank.shape[0], 110, 3), 255, np.uint8)
            cv2.putText(label, f"T{t}", (8, blank.shape[0] // 2), cv2.FONT_HERSHEY_SIMPLEX, 0.9, (0, 0, 0), 2)
            rows.append(np.hstack([label] + [cells.get((t, fr), blank) for fr, _ in shown[t]]))
        cv2.imwrite(str(out / f"sheet_{pi:02d}.png"), np.vstack(rows))
    with (out / f"labels_{args.clip}.csv").open("w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["track_id", "label"])
        for t in chosen:
            w.writerow([t, ""])
    with (out / f"selection_{args.clip}.csv").open("w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["track_id", "tracker_rows", "frames_shown"])
        for t in chosen:
            w.writerow([t, int(counts[list(ids).index(t)]), " ".join(str(fr) for fr, _ in shown[t])])
    try:
        teams = read_parts(args.run, manifest, "teams")
        with (out / "private" / f"pred_{args.clip}.csv").open("w", newline="", encoding="utf-8") as fh:
            w = csv.writer(fh)
            w.writerow(["track_id", "role", "team", "team_confidence"])
            tt = {r["track_id"]: r for r in teams.to_pylist()}
            for t in chosen:
                r = tt.get(t)
                w.writerow([t, r["role"], r["team"], round(r["team_confidence"], 3)] if r else [t, "", "", ""])
    except (ValueError, KeyError):
        pass
    print(f"{args.clip}: {len(chosen)} tracks, {len(pages)} sheets -> {out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
