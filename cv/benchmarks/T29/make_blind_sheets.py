"""T29 acceptance 4: build BLIND contact sheets of tracks (ByteTrack and tracker v2 mixed together) plus a hidden key.

For each detector (yolox-m, rf-detr-s) and each tracker (bytetrack baseline, v2 with offline merge) on 132877 (seed-1 noise),
tracks with >= 15 rows are selected:
  * "suspect": GT hints say the track may involve a non-player (see blind_tracks.is_suspect: switches between GT-player and
    non-GT rows, or >= 8 in-pitch rows on no GT player box). If there are more suspects than TARGET - ORD_MIN, those with both GT-matched and
    unmatched rows come first (random tie-break, fixed seed), and the rest are dropped (counted in the key's `selection`).
  * "random": ordinary tracks sampled at random to fill up to TARGET, so the labeller cannot infer the answer from selection.
Tracks that are identical in both trackers (same frames and boxes) share one sheet; the key lists every (tracker, detector,
track_id) the sheet stands for. Each sheet gets an anonymous random name; all sheets are shuffled together.

Outputs (under <SPTB_DATA_DIR>/reports/T29/blind/):
  sheets/sheet_NNN.png, sheets/INSTRUCTIONS.md, sheets/labels.csv (sheet,label,note; labels blank)
  key/key.json  (the labeller must not open this folder)
Usage: python make_blind_sheets.py [--target 60] [--ord-min 10] [--detectors yolox-m rf-detr-s] [--dry]
"""

from __future__ import annotations

import argparse
import csv
import json
import shutil
from pathlib import Path

import cv2
import numpy as np

from sptb_cv import paths
from sptb_cv.cvio.video import FrameReader, build_frame_index

from blind_tracks import CLIP, DETECTORS, MIN_ROWS, NOISE_SEED, TRACKERS, is_suspect, rows_for

SELECT_SEED = 29042
SHUFFLE_SEED = 7351
CROPS = 12
COLS = 6
CELL_H = 200
CELL_W = 110
PAD_X = 0.25
PAD_Y = 0.12

INSTRUCTIONS = """# Instructions: labelling track contact sheets

Each `sheet_NNN.png` shows ONE tracker track: 12 crops of the same track taken evenly over its life, in time order (left to
right, top to bottom). Each crop has only a frame number as caption. The tracker is supposed to follow ONE person; the
magenta outline marks the tracked box in the crop (other people may also be visible in the padding).

For each sheet decide who the box follows, using only what you see on the sheet:

| label | meaning |
|---|---|
| `player_only` | all crops show the same football player (outfield or goalkeeper) |
| `referee_only` | all crops show the referee or an assistant referee |
| `other_only` | all crops show the same non-player, non-referee person (staff, substitute on the line, ball boy, spectator) or a non-person false detection |
| `mixed_player_referee` | at least one crop shows a player and at least one crop shows a referee or assistant |
| `mixed_player_other` | at least one crop shows a player and at least one a staff member / substitute / spectator / non-person |
| `mixed_player_player` | all crops show players, but at least two DIFFERENT players (the identity changed along the track) |
| `unclear` | too small or too blurry to decide |

Hints: the referee wears a different colour from both teams (often one solid bright or black kit) and the assistants carry
flags near the touchline. Two players of the same team are told apart by build, hair, number, boots, position relative to
neighbours. If a crop is too poor to judge, decide from the others; use `unclear` only when most of the crops are unusable.
If the sheet mixes a referee AND a different player pair, use `mixed_player_referee`.

Write the answers in `labels.csv` (columns `sheet,label,note`; the sheet column is already filled, the label must be one of
the exact words above, the note is optional). Do not open any other folder (in particular `key/`), and do not guess which
tracker made a sheet: the sheets are anonymous and shuffled.
"""


def pick(rows: dict, rng: np.random.Generator, target: int, ord_min: int):
    sus = [t for t, r in rows.items() if is_suspect(r)]
    ordn = [t for t, r in rows.items() if not is_suspect(r)]
    room = max(target - ord_min, 0)
    n_sus_all = len(sus)
    if len(sus) > room:
        tie = {t: rng.random() for t in sus}
        mix = {t: min(int(rows[t]["gt"].sum()), int((~rows[t]["gt"]).sum())) for t in sus}
        sus = sorted(sus, key=lambda t: (-mix[t], tie[t]))[:room]
    n_ord = min(max(target - len(sus), ord_min), len(ordn))
    rnd = rng.choice(np.array(sorted(ordn)), size=n_ord, replace=False).tolist() if n_ord else []
    sel = [(int(t), "suspect") for t in sorted(sus)] + [(int(t), "random") for t in sorted(rnd)]
    return sel, {"suspects_available": n_sus_all, "suspects_selected": len(sus), "random_selected": len(rnd),
                 "ordinary_available": len(ordn), "tracks_ge15_rows": len(rows)}


def pick_rows(r: dict):
    idx = np.linspace(0, len(r["frames"]) - 1, CROPS).round().astype(int)
    return idx


def fingerprint(r: dict) -> str:
    return f"{len(r['frames'])}|{r['frames'][0]}|{r['frames'][-1]}|{np.round(r['boxes'], 1).sum():.1f}|{int(r['frames'].sum())}"


def make_cell(img: np.ndarray, box, frame: int) -> np.ndarray:
    x1, y1, x2, y2 = box
    w, h = x2 - x1, y2 - y1
    xa, ya = int(max(x1 - PAD_X * w, 0)), int(max(y1 - PAD_Y * h, 0))
    xb, yb = int(min(x2 + PAD_X * w, img.shape[1])), int(min(y2 + PAD_Y * h, img.shape[0]))
    crop = img[ya:yb, xa:xb]
    cell = np.full((CELL_H, CELL_W, 3), 40, np.uint8)
    if crop.size:
        s = min(CELL_W / crop.shape[1], CELL_H / crop.shape[0])
        small = cv2.resize(crop, (max(int(crop.shape[1] * s), 1), max(int(crop.shape[0] * s), 1)), interpolation=cv2.INTER_CUBIC)
        # outline of the tracked box, inside the resized crop
        p1 = (int((x1 - xa) * s), int((y1 - ya) * s))
        p2 = (int((x2 - xa) * s), int((y2 - ya) * s))
        cv2.rectangle(small, p1, p2, (255, 0, 255), 1)
        oy = (CELL_H - small.shape[0]) // 2
        ox = (CELL_W - small.shape[1]) // 2
        cell[oy:oy + small.shape[0], ox:ox + small.shape[1]] = small
    cap = np.full((22, CELL_W, 3), 255, np.uint8)
    cv2.putText(cap, f"f {frame}", (4, 16), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (0, 0, 0), 1, cv2.LINE_AA)
    return np.vstack([cell, cap])


def main(argv=None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--target", type=int, default=60)
    ap.add_argument("--ord-min", type=int, default=10)
    ap.add_argument("--detectors", nargs="+", default=list(DETECTORS))
    ap.add_argument("--dry", action="store_true", help="only print the selection counts")
    ap.add_argument("--out", type=Path, default=None)
    a = ap.parse_args(argv)
    root = a.out or (paths.get_data_dir() / "reports" / "T29" / "blind")
    rng = np.random.default_rng(SELECT_SEED)

    sheets: dict[str, dict] = {}  # fingerprint -> {"rows": r, "entries": [...]}
    summary = {}
    for det in a.detectors:
        all_rows = rows_for(det)
        for tk in TRACKERS:
            rows = all_rows[tk]
            sel, info = pick(rows, rng, a.target, a.ord_min)
            summary[f"{det}/{tk}"] = info
            print(det, tk, info, flush=True)
            for tid, why in sel:
                fp = f"{det}|{fingerprint(rows[tid])}"
                s = sheets.setdefault(fp, {"rows": rows[tid], "entries": []})
                s["entries"].append({"tracker": tk, "detector": det, "track_id": tid, "selected_as": why})
    print("sheets (identical tracks of both trackers share one):", len(sheets))
    if a.dry:
        return 0

    order = np.random.default_rng(SHUFFLE_SEED).permutation(len(sheets))
    fps = list(sheets)
    names = {fps[i]: f"sheet_{k + 1:03d}" for k, i in enumerate(order)}  # random assignment of anonymous names

    want: dict[int, list] = {}
    for fp, s in sheets.items():
        r = s["rows"]
        for slot, i in enumerate(pick_rows(r)):
            want.setdefault(int(r["frames"][i]), []).append((fp, slot, r["boxes"][i]))
    cells: dict[tuple[str, int], np.ndarray] = {}
    video = paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips" / f"{CLIP}.mp4"
    index = build_frame_index(video)
    reader = FrameReader(video, index, 0, max(want), to_bgr=True, want=lambda f: f in want)
    for f, img in reader:
        if img is None:
            continue
        for fp, slot, box in want[f]:
            cells[(fp, slot)] = make_cell(img, box, f)
    blank = np.full((CELL_H + 22, CELL_W, 3), 40, np.uint8)

    sdir, kdir = root / "sheets", root / "key"
    for d in (sdir, kdir):
        if d.exists():
            shutil.rmtree(d)
        d.mkdir(parents=True)
    key = {"clip": CLIP, "noise_seed": NOISE_SEED, "labeller": "AI (Claude)", "min_rows": MIN_ROWS, "selection": summary, "sheets": {}}
    for fp, s in sheets.items():
        r = s["rows"]
        idx = pick_rows(r)
        cs = [cells.get((fp, k), blank) for k in range(CROPS)]
        rows_img = [np.hstack(cs[i:i + COLS]) for i in range(0, CROPS, COLS)]
        cv2.imwrite(str(sdir / f"{names[fp]}.png"), np.vstack(rows_img))
        key["sheets"][names[fp]] = {"entries": s["entries"], "rows": int(len(r["frames"])),
                                    "first_frame": int(r["frames"][0]), "last_frame": int(r["frames"][-1]),
                                    "frames_shown": [int(r["frames"][i]) for i in idx],
                                    "gt_rows_matched": int(r["gt"].sum()), "gt_rows_unmatched": int((~r["gt"]).sum()),
                                    "inpitch_unmatched_rows": int(((~r["gt"]) & (r["dist"] > 0)).sum())}
    (kdir / "key.json").write_text(json.dumps(key, indent=1), encoding="utf-8")
    (sdir / "INSTRUCTIONS.md").write_text(INSTRUCTIONS, encoding="utf-8")
    with (sdir / "labels.csv").open("w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["sheet", "label", "note"])
        for name in sorted(names.values()):
            w.writerow([name, "", ""])
    print(f"wrote {len(sheets)} sheets -> {sdir}; key -> {kdir / 'key.json'}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
