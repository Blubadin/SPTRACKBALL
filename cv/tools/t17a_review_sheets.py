"""T17a step 2-3: seed ball positions from SoccerTrack v2 ``ball/``, split by time, write anonymous review sheets.

Output (outside git): ``<SPTB_DATA_DIR>/labels/ball/review/`` with ``S001.png ...``, ``INSTRUCTIONS.md``,
``answers.csv`` (template) and ``key/`` (key.csv, frame_list.json, alignment.json - NOT for the reviewer).

The video is never decoded whole: each chosen frame is fetched by ``CAP_PROP_POS_FRAMES`` seeking (T16b
``seekcheck``: pixel-exact on this video), in ascending order, one crop kept per frame.

  python -I cv/tools/t17a_review_sheets.py [--n 800] [--seed 17] [--cols 3 --rows 4 --scale 2] [--limit-sheets K]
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

CLIP = "117093_1st"
EDGE_PX = 100  # "near the image border" stratum
NEAR_PLAYER_M = 2.0
EDGE_M = 3.0  # "edge" stratum: seed within 3 m of a pitch line (or outside it) or 100 px from the picture border


def clip_paths(data: Path) -> dict[str, Path]:
    return {
        "video": data / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4",
        "ball": data / "soccertrack-v2" / "ball" / f"{CLIP}_ball.npz",
        "bas": data / "soccertrack-v2" / "bas" / "117093" / "117093_12_class_events.json",
        "players": data / "derived" / "t16p" / f"{CLIP}_step5.npz",
        "model": data / "reports" / "t16p" / "phaseA_S19.json",
    }


def persons_by_frame(pl: np.ndarray) -> dict[int, np.ndarray]:
    """GSR person rows -> {video frame index: (n, 2) pitch foot points}, one sort instead of a scan per frame."""
    o = np.argsort(pl[:, 0], kind="stable")
    pl = pl[o]
    cut = np.flatnonzero(np.diff(pl[:, 0])) + 1
    return {int(g[0, 0]): g[:, 7:9] for g in np.split(pl, cut)}


def alignment_report(p: dict[str, Path], n_video_frames: int, fps: float, ball: dict) -> dict:
    """Numeric alignment of the ball track with the video timeline.

    1. frame counts: ``ball/`` file length vs video frame count; 1-based numbering assumed (video index = npz - 1).
    2. at pass/shot/throw events (``bas/``) the reconstructed ball should be close to the nearest GSR person (GSR
       frame numbering was aligned to the video by T16b, offset 0): median distance vs npz shift k = -12..12.
    """
    out: dict = {
        "video_frames": n_video_frames, "ball_rows": int(len(ball["frame"])), "ball_first_frame": int(ball["frame"][0]),
        "ball_last_frame": int(ball["frame"][-1]), "video_fps": fps,
    }
    out["counts_match"] = bool(n_video_frames == len(ball["frame"]) and ball["frame"][0] == 1)
    if not (p["players"].is_file() and p["bas"].is_file()):
        out["event_check"] = "NOT RUN (players subset or bas file missing)"
        return out
    bx = dict(zip(ball["frame"].tolist(), zip(ball["x"].tolist(), ball["y"].tolist())))
    ev = json.loads(p["bas"].read_text(encoding="utf-8"))["actions"]
    ev = [a for a in ev if a["label"] in ("PASS", "HIGH PASS", "DRIVE", "SHOT", "CROSS", "THROW IN", "FREE KICK")]
    pl = np.load(p["players"])["players"]
    pl = pl[np.isin(pl[:, 1], (1, 2, 3))]
    by = persons_by_frame(pl)
    med: dict[str, float] = {}
    n_used = 0
    for k in range(-12, 13):
        ds = []
        for a in ev:
            vi = a["frame"] - 1  # event frame numbers are 1-based like the ball file
            if vi not in by or (a["frame"] + k) not in bx:
                continue
            x, y = bx[a["frame"] + k]
            ds.append(float(np.hypot(by[vi][:, 0] - x, by[vi][:, 1] - y).min()))
        med[str(k)] = float(np.median(ds))
        n_used = len(ds)
    best = min(med, key=lambda s: med[s])
    out["event_check"] = {"n_events": n_used, "median_ball_to_nearest_person_m_by_shift": med, "best_shift": int(best),
                          "note": "grid of the ball track is ~1 m and it is interpolated between events, so the "
                                  "minimum is flat over about +-1 frame; shifts beyond +-3 are clearly worse"}
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--n", type=int, default=800)
    ap.add_argument("--seed", type=int, default=17)
    ap.add_argument("--cols", type=int, default=3, help="frame pairs per sheet row")
    ap.add_argument("--rows", type=int, default=4)
    ap.add_argument("--scale", type=int, default=2)
    ap.add_argument("--limit-sheets", type=int, default=0, help="only write the first K sheets (debug)")
    ap.add_argument("--out", type=Path, default=None)
    ap.add_argument("--only-alignment", action="store_true")
    a = ap.parse_args()

    data = paths.get_data_dir()
    p = clip_paths(data)
    out = a.out or data / "labels" / "ball" / "review"
    key_dir = out / "key"
    cap = cv2.VideoCapture(str(p["video"]))
    n_video = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    fps = float(cap.get(cv2.CAP_PROP_FPS))
    w, h = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    b = np.load(p["ball"])
    ball = {k: b[k] for k in b.files}
    key_dir.mkdir(parents=True, exist_ok=True)
    align = alignment_report(p, n_video, fps, ball)
    (key_dir / "alignment.json").write_text(json.dumps(align, indent=1), encoding="utf-8")
    print(json.dumps({k: v for k, v in align.items() if k != "event_check"}), "best shift:",
          align["event_check"]["best_shift"] if isinstance(align["event_check"], dict) else align["event_check"])
    if a.only_alignment:
        return 0
    if not align["counts_match"]:
        print("ABORT: ball file and video do not line up", file=sys.stderr)
        return 2

    # ---- seeds (video index vi = npz frame - 1)
    params = rv.load_cylinder_params(p["model"])
    pitch = np.c_[ball["x"], ball["y"]].astype(np.float64)
    px = rv.project_cylinder(params, (w, h), pitch)
    status = ball["status"].astype(np.int16)
    placeholder = (ball["x"] == 0) & (ball["y"] == 0) & (status == 0)  # file default before the first event
    inside = (px[:, 0] >= 0) & (px[:, 0] < w) & (px[:, 1] >= 0) & (px[:, 1] < h)
    ok_seed = inside & ~placeholder
    img_edge = (px[:, 0] < EDGE_PX) | (px[:, 0] > w - EDGE_PX) | (px[:, 1] < EDGE_PX) | (px[:, 1] > h - EDGE_PX)
    pitch_edge = (np.abs(pitch[:, 0]) >= 52.5 - EDGE_M) | (np.abs(pitch[:, 1]) >= 34.0 - EDGE_M)  # near a line / out
    edge = ok_seed & (img_edge | pitch_edge)

    near = np.zeros(n_video, bool)
    if p["players"].is_file():
        pl = np.load(p["players"])["players"]
        pl = pl[np.isin(pl[:, 1], (1, 2, 3))]
        for fr, q in persons_by_frame(pl).items():
            if fr < n_video:
                d = np.hypot(q[:, 0] - pitch[fr, 0], q[:, 1] - pitch[fr, 1]).min()
                near[fr] = bool(d <= NEAR_PLAYER_M)

    split = rv.split_by_time(n_video, fps, seed=a.seed)
    strata = {"uniform": np.ones(n_video, bool), "status3": status == 3, "edge": edge, "near_player": near}
    chosen = rv.stratified_sample(ok_seed & (split >= 0), split, strata, a.n, (0.55, 0.15, 0.30), a.seed)
    frames = [f for f, _ in chosen]
    rv.check_split_gap(frames, split[frames], fps, 10.0)
    stratum_of = dict(chosen)

    # ---- anonymous sheets: random order so ids reveal neither time nor split
    per_sheet = a.cols * a.rows
    order = np.random.default_rng(a.seed + 1).permutation(frames).tolist()
    n_sheets = (len(order) + per_sheet - 1) // per_sheet
    ids = rv.sheet_ids(n_sheets)
    # ---- crops, ascending seek order
    crops: dict[int, np.ndarray] = {}
    origin: dict[int, tuple[int, int]] = {}
    cap.set(cv2.CAP_PROP_POS_FRAMES, 0)
    need = order if not a.limit_sheets else order[: a.limit_sheets * per_sheet]
    for vi in sorted(need):
        cap.set(cv2.CAP_PROP_POS_FRAMES, vi)
        ok, img = cap.read()
        if not ok or img.shape[1] != w or img.shape[0] != h:
            print(f"ABORT: cannot read frame {vi}", file=sys.stderr)
            return 3
        x0, y0 = rv.crop_origin(px[vi, 0], px[vi, 1], w, h)
        origin[vi] = (x0, y0)
        crops[vi] = img[y0 : y0 + rv.CROP, x0 : x0 + rv.CROP].copy()
    cap.release()

    out.mkdir(parents=True, exist_ok=True)
    key_rows, answer_rows = [], []
    for si in range(n_sheets):
        if a.limit_sheets and si >= a.limit_sheets:
            break
        chunk = order[si * per_sheet : (si + 1) * per_sheet]
        pairs, caps = [], []
        for slot, vi in enumerate(chunk, start=1):
            x0, y0 = origin[vi]
            scx, scy = rv.full_to_tile(px[vi, 0], px[vi, 1], x0, y0)
            pairs.append(rv.render_pair(crops[vi], scx, scy, a.scale))
            caps.append(f"{ids[si]}-{slot}")
            key_rows.append(dict(
                sheet_id=ids[si], slot=slot, video_frame=vi, npz_frame=vi + 1, crop_x0=x0, crop_y0=y0,
                crop_size=rv.CROP, seed_x=f"{px[vi, 0]:.2f}", seed_y=f"{px[vi, 1]:.2f}", seed_cx=f"{scx:.2f}",
                seed_cy=f"{scy:.2f}", split=rv.SPLITS[int(split[vi])], stratum=stratum_of[vi], ball_status=int(status[vi])))
            answer_rows.append((ids[si], slot))
        cv2.imwrite(str(out / f"{ids[si]}.png"), rv.render_sheet(pairs, caps, cols=a.cols))
    rv.write_key(key_dir / "key.csv", key_rows)
    rv.write_answer_template(out / "answers.csv", answer_rows)
    rv.write_instructions(out / "INSTRUCTIONS.md", per_sheet, a.scale)

    counts = {s: int((split[frames] == i).sum()) for i, s in enumerate(rv.SPLITS)}
    strata_counts: dict[str, int] = {}
    for _, s in chosen:
        strata_counts[s] = strata_counts.get(s, 0) + 1
    listing = {
        "clip": CLIP, "seed": a.seed, "n_frames": len(frames), "per_split": counts, "per_stratum": strata_counts,
        "min_gap_between_splits_s": rv.check_split_gap(frames, split[frames], fps, 10.0),
        "frames": [{"video_frame": f, "split": rv.SPLITS[int(split[f])]} for f in frames],
        "seed_excluded_outside_image_or_placeholder": int((~ok_seed).sum()),
    }
    text = json.dumps(listing, indent=1)
    (key_dir / "frame_list.json").write_text(text, encoding="utf-8")
    print(json.dumps({k: v for k, v in listing.items() if k != "frames"}))
    print("frame_list sha256", hashlib.sha256(text.encode()).hexdigest())
    print("sheets", min(n_sheets, a.limit_sheets or n_sheets), "->", out)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
