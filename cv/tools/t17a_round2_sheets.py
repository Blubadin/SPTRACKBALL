"""T17a round 2 review sheets: every round-1 ``unclear`` frame again with a 320 px crop, plus fresh test-weighted frames.

Reads round-1 answers/key from ``<SPTB_DATA_DIR>/labels/ball/review`` and writes ``review/round2/`` (R001.png ...,
INSTRUCTIONS.md, answers_r2.csv, key/key.csv + key/frame_list.json). Frames are shuffled across anonymous sheets, so
ids reveal neither time, split nor origin (reshow / fresh). Video is seeked frame by frame, never decoded whole.

  python -I cv/tools/t17a_round2_sheets.py [--fresh 300] [--seed 29] [--limit-sheets K] [--out DIR]
"""

from __future__ import annotations

import argparse
import hashlib
import json
import sys
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from sptb_cv import paths  # noqa: E402
from sptb_cv.ball import review as rv  # noqa: E402

CROP2 = 320
SPLIT_SEED = 17  # round 1 used --seed 17 for the time split: the same segments are reused here
FRACTIONS = (0.34, 0.13, 0.53)  # test-weighted (round 1: 0.55 / 0.15 / 0.30)
SHARES = {"uniform": 0.45, "near_player": 0.35, "status3": 0.15, "edge": 0.05}  # round 1: edge 33 %, status 0 32 % yield
KEY2_HEADER = rv.KEY_HEADER + ("origin", "round")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--fresh", type=int, default=300)
    ap.add_argument("--seed", type=int, default=29)
    ap.add_argument("--cols", type=int, default=2)
    ap.add_argument("--rows", type=int, default=3)
    ap.add_argument("--scale", type=int, default=2)
    ap.add_argument("--limit-sheets", type=int, default=0)
    ap.add_argument("--out", type=Path, default=None)
    a = ap.parse_args()

    data = paths.get_data_dir()
    base = data / "labels" / "ball" / "review"
    out = a.out or base / "round2"
    video = data / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4"
    key1 = rv.read_csv_rows(base / "key" / "key.csv")
    ans1 = rv.read_csv_rows(base / "answers_part1.csv") + rv.read_csv_rows(base / "answers_part2.csv")
    k1 = {(k["sheet_id"], k["slot"]): k for k in key1}
    unclear = []
    for r in ans1:
        k = k1[(r["sheet_id"], str(r["frame_slot"]))]
        if r["answer"].strip().lower() in ("unclear", ""):
            unclear.append(k)

    cap = cv2.VideoCapture(str(video))
    n_video = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    fps = float(cap.get(cv2.CAP_PROP_FPS))
    w, h = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    b = np.load(data / "soccertrack-v2" / "ball" / "117093_1st_ball.npz")
    ball = {k: b[k] for k in b.files}
    params = rv.load_cylinder_params(data / "reports" / "t16p" / "phaseA_S19.json")
    pl_path = data / "derived" / "t16p" / "117093_1st_step5.npz"
    ctx = rv.seed_context(ball, params, (w, h), np.load(pl_path)["players"] if pl_path.is_file() else None)
    px = ctx["px"]
    split = rv.split_by_time(n_video, fps, seed=SPLIT_SEED)

    # consistency with round 1: same segments, same projection
    for k in key1:
        f = int(k["video_frame"])
        assert rv.SPLITS[int(split[f])] == k["split"], f"split mismatch at frame {f}"
        assert abs(px[f, 0] - float(k["seed_x"])) < 0.02 and abs(px[f, 1] - float(k["seed_y"])) < 0.02, f"seed {f}"

    items: list[dict] = []  # frame, origin, stratum
    for k in unclear:
        items.append({"frame": int(k["video_frame"]), "origin": "reshow", "stratum": k["stratum"]})
    used = [int(k["video_frame"]) for k in key1]
    strata = {n: ctx[n] for n in ("uniform", "near_player", "status3", "edge")}
    fresh = rv.stratified_sample(ctx["ok_seed"] & (split >= 0), split, strata, a.fresh, FRACTIONS, a.seed,
                                 exclude=used, shares=SHARES)
    items += [{"frame": f, "origin": "fresh", "stratum": s} for f, s in fresh]
    frames = [i["frame"] for i in items]
    assert len(set(frames)) == len(frames)
    rv.check_split_gap(frames, split[frames], fps, 10.0)

    per_sheet = a.cols * a.rows
    order = [items[i] for i in np.random.default_rng(a.seed + 1).permutation(len(items))]
    n_sheets = (len(order) + per_sheet - 1) // per_sheet
    ids = [f"R{i + 1:03d}" for i in range(n_sheets)]
    need = order if not a.limit_sheets else order[: a.limit_sheets * per_sheet]
    crops: dict[int, np.ndarray] = {}
    origin: dict[int, tuple[int, int]] = {}
    for it in sorted(need, key=lambda i: i["frame"]):
        vi = it["frame"]
        cap.set(cv2.CAP_PROP_POS_FRAMES, vi)
        ok, img = cap.read()
        if not ok or img.shape[1] != w or img.shape[0] != h:
            print(f"ABORT: cannot read frame {vi}", file=sys.stderr)
            return 3
        x0, y0 = rv.crop_origin(px[vi, 0], px[vi, 1], w, h, CROP2)
        origin[vi] = (x0, y0)
        crops[vi] = img[y0 : y0 + CROP2, x0 : x0 + CROP2].copy()
    cap.release()

    out.mkdir(parents=True, exist_ok=True)
    key_rows, answer_rows = [], []
    for si in range(n_sheets):
        if a.limit_sheets and si >= a.limit_sheets:
            break
        pairs, caps = [], []
        for slot, it in enumerate(order[si * per_sheet : (si + 1) * per_sheet], start=1):
            vi = it["frame"]
            x0, y0 = origin[vi]
            scx, scy = rv.full_to_tile(px[vi, 0], px[vi, 1], x0, y0)
            pairs.append(rv.render_pair(crops[vi], scx, scy, a.scale))
            caps.append(f"{ids[si]}-{slot}")
            key_rows.append(dict(
                sheet_id=ids[si], slot=slot, video_frame=vi, npz_frame=vi + 1, crop_x0=x0, crop_y0=y0, crop_size=CROP2,
                seed_x=f"{px[vi, 0]:.2f}", seed_y=f"{px[vi, 1]:.2f}", seed_cx=f"{scx:.2f}", seed_cy=f"{scy:.2f}",
                split=rv.SPLITS[int(split[vi])], stratum=it["stratum"], ball_status=int(ctx["status"][vi]),
                origin=it["origin"], round=2))
            answer_rows.append((ids[si], slot))
        cv2.imwrite(str(out / f"{ids[si]}.png"), rv.render_sheet(pairs, caps, cols=a.cols))
    rv.write_key(out / "key" / "key.csv", key_rows, KEY2_HEADER)
    rv.write_answer_template(out / "answers_r2.csv", answer_rows)
    rv.write_instructions(out / "INSTRUCTIONS.md", per_sheet, a.scale, CROP2, round2=True)

    def counts(sel):
        return {s: int(sum(1 for i in sel if split[i["frame"]] == n)) for n, s in enumerate(rv.SPLITS)}

    listing = {
        "n_frames": len(items), "reshow": counts([i for i in items if i["origin"] == "reshow"]),
        "fresh": counts([i for i in items if i["origin"] == "fresh"]), "sheets": n_sheets,
        "fresh_per_stratum": {s: sum(1 for i in items if i["origin"] == "fresh" and i["stratum"] == s)
                              for s in ("uniform", "near_player", "status3", "edge")},
        "seed": a.seed, "frames": [{"video_frame": i["frame"], "origin": i["origin"],
                                    "split": rv.SPLITS[int(split[i["frame"]])]} for i in sorted(items, key=lambda i: i["frame"])],
    }
    text = json.dumps(listing, indent=1)
    (out / "key" / "frame_list.json").write_text(text, encoding="utf-8")
    print(json.dumps({k: v for k, v in listing.items() if k != "frames"}))
    print("frame_list sha256", hashlib.sha256(text.encode()).hexdigest())
    print("sheets", min(n_sheets, a.limit_sheets or n_sheets), "->", out)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
