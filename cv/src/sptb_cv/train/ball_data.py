"""T17a data side of the ball detector: label CSV -> context cache (one big crop per labelled frame) -> tile samples.

Each labelled frame is decoded once (seek) into a ``ctx_w`` x ``ctx_h`` context crop centred on the ball (or, for
``not_visible``, on the reviewed region). Training and validation tiles are cut from these crops, so training never
touches the video again and RAM stays small (crops live in a ``np.memmap``). All paths come from ``sptb_cv.paths``.

Label semantics (MASTER invariant 1): only rows that are in the CSV are used; ``visible=1`` gives a ball centre,
``visible=0`` means "looked at, no ball in the reviewed region" (a negative). Labels were confirmed by AI (F-41).
"""

from __future__ import annotations

import csv
import json
from pathlib import Path
from typing import Sequence

import cv2
import numpy as np
from numpy.lib.format import open_memmap

from sptb_cv.ball import review as rv
from sptb_cv.train import ball_tiles as bt

CTX_W, CTX_H = 1024, 768


def read_label_rows(path: Path | str, split: str | None = None) -> list[dict]:
    """Typed rows of the T17a label CSV (``frame`` int, ``visible`` bool, x/y float or None, crop ints)."""
    out = []
    with Path(path).open("r", newline="", encoding="utf-8") as fh:
        for r in csv.DictReader(fh):
            if split is not None and r["split"] != split:
                continue
            vis = r["visible"].strip() == "1"
            out.append({
                "frame": int(r["frame"]), "visible": vis,
                "x": float(r["x"]) if vis else None, "y": float(r["y"]) if vis else None,
                "split": r["split"], "tag": r.get("tag", ""), "answer": r.get("answer", ""),
                "review_round": int(r["review_round"]) if r.get("review_round") else 0,
                "crop_x0": int(r["crop_x0"]), "crop_y0": int(r["crop_y0"]), "crop_size": int(r["crop_size"]),
            })
    return out


def context_origin(cx: float, cy: float, frame_w: int, frame_h: int, ctx_w: int = CTX_W, ctx_h: int = CTX_H) -> tuple[int, int]:
    """Top-left of a ``ctx_w`` x ``ctx_h`` crop centred on ``(cx, cy)``, clamped inside the frame."""
    x0 = min(max(0, int(round(cx - ctx_w / 2))), max(0, frame_w - ctx_w))
    y0 = min(max(0, int(round(cy - ctx_h / 2))), max(0, frame_h - ctx_h))
    return x0, y0


def build_context_cache(
    rows: Sequence[dict], video: Path, out_dir: Path, split: str, ctx_size: tuple[int, int] = (CTX_W, CTX_H)
) -> dict:
    """Decode each labelled frame (ascending seek, one capture) into ``ctx_<split>.npy`` + ``ctx_<split>.json``.

    ``items`` in the JSON follow the order of the array. Ball positions are stored in context pixels
    (``ball_x``/``ball_y``) and in full-frame pixels (``full_x``/``full_y``); ``region`` is the reviewed crop in context pixels.
    """
    ctx_w, ctx_h = ctx_size
    rows = sorted(rows, key=lambda r: r["frame"])
    out_dir.mkdir(parents=True, exist_ok=True)
    cap = cv2.VideoCapture(str(video))
    fw, fh = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    arr = open_memmap(out_dir / f"ctx_{split}.npy", mode="w+", dtype=np.uint8, shape=(len(rows), ctx_h, ctx_w, 3))
    items = []
    try:
        for i, r in enumerate(rows):
            cap.set(cv2.CAP_PROP_POS_FRAMES, r["frame"])
            ok, img = cap.read()
            if not ok or img.shape[1] != fw or img.shape[0] != fh:
                raise RuntimeError(f"cannot read frame {r['frame']}")
            if r["visible"]:
                cx, cy = r["x"], r["y"]
            else:
                cx, cy = r["crop_x0"] + r["crop_size"] / 2, r["crop_y0"] + r["crop_size"] / 2
            x0, y0 = context_origin(cx, cy, fw, fh, ctx_w, ctx_h)
            arr[i] = img[y0 : y0 + ctx_h, x0 : x0 + ctx_w]
            c0, c1 = r["crop_x0"], r["crop_y0"]
            items.append({
                "frame": r["frame"], "visible": r["visible"], "split": split, "tag": r["tag"], "answer": r["answer"],
                "review_round": r["review_round"], "ctx_x0": x0, "ctx_y0": y0,
                "ball_x": r["x"] - x0 if r["visible"] else None, "ball_y": r["y"] - y0 if r["visible"] else None,
                "full_x": r["x"], "full_y": r["y"],
                "region": [c0 - x0, c1 - y0, c0 + r["crop_size"] - x0, c1 + r["crop_size"] - y0],
            })
        arr.flush()
    finally:
        cap.release()
        del arr
    meta = {"split": split, "ctx_w": ctx_w, "ctx_h": ctx_h, "frame_w": fw, "frame_h": fh, "items": items}
    (out_dir / f"ctx_{split}.json").write_text(json.dumps(meta), encoding="utf-8")
    return {"n": len(items), "path": str(out_dir / f"ctx_{split}.npy")}


def load_cache(out_dir: Path, split: str) -> tuple[np.ndarray, dict]:
    """``(memmap array (N, ctx_h, ctx_w, 3), meta)`` of one split."""
    meta = json.loads((out_dir / f"ctx_{split}.json").read_text(encoding="utf-8"))
    return np.load(out_dir / f"ctx_{split}.npy", mmap_mode="r"), meta


def make_tile(
    ctx: np.ndarray,
    item: dict,
    kind: str,
    rng: np.random.Generator,
    tile: int = bt.TILE,
    augment: bool = True,
    scale_range: tuple[float, float] = (0.8, 1.25),
    margin: int = 24,
) -> dict | None:
    """One ``tile`` x ``tile`` sample from a context crop.

    ``kind='pos'``: the ball is inside (needs a visible item). ``kind='neg'``: a window that does not contain the ball
    (visible item) or that covers the reviewed region (``not_visible`` item); ``None`` if no such window exists.
    Returns ``{"img": uint8 BGR, "ball": (cx, cy) in tile px or None, "scale", "flipped", "window": (wx, wy, ws)}``.
    """
    ch, cw = ctx.shape[:2]
    s = float(rng.uniform(*scale_range)) if augment else 1.0
    ws = min(int(round(tile / s)), cw, ch)
    s = tile / float(ws)
    if kind == "pos":
        if not item["visible"]:
            return None
        wx, wy = bt.window_with_point(rng, item["ball_x"], item["ball_y"], cw, ch, tile=ws, margin=min(margin, ws // 4))
    elif kind == "neg":
        if item["visible"]:
            w = bt.window_without_point(rng, item["ball_x"], item["ball_y"], cw, ch, tile=ws, clearance=margin)
            if w is None:
                return None
            wx, wy = w
        else:
            x0, y0, x1, y1 = item["region"]
            try:
                wx, wy = bt.window_covering_box(rng, max(0, x0), max(0, y0), min(cw, x1), min(ch, y1), cw, ch, tile=ws)
            except ValueError:  # region larger than the window (scale jitter): take the centre of the region
                wx, wy = bt.window_covering_box(rng, (x0 + x1) / 2 - 1, (y0 + y1) / 2 - 1, (x0 + x1) / 2 + 1,
                                                (y0 + y1) / 2 + 1, cw, ch, tile=ws)
    else:
        raise ValueError(kind)
    img, s = bt.extract_tile(np.asarray(ctx), wx, wy, ws, tile)
    ball = None
    if kind == "pos":
        ball = rv.full_to_tile(item["ball_x"], item["ball_y"], wx, wy, s)
    flipped = False
    if augment:
        if rng.random() < 0.5:
            img, fx = bt.hflip(img, ball[0] if ball else 0.0)
            flipped = True
            if ball:
                ball = (fx, ball[1])
        img = bt.jitter_colour(rng, img)
    return {"img": img, "ball": ball, "scale": s, "flipped": flipped, "window": (wx, wy, ws)}


def epoch_plan(items: Sequence[dict], seed: int, epoch: int, neg_per_pos: float = 1.0) -> list[tuple[int, str, int]]:
    """Deterministic shuffled list of ``(item_index, kind, sub_seed)`` for one epoch.

    Every visible item gives one positive tile and ``neg_per_pos`` negative tiles (fractional part drawn at random);
    every ``not_visible`` item gives one negative tile.
    """
    rng = np.random.default_rng([seed, epoch])
    plan: list[tuple[int, str, int]] = []
    for i, it in enumerate(items):
        if it["visible"]:
            plan.append((i, "pos", int(rng.integers(2**31))))
            n = int(neg_per_pos) + (1 if rng.random() < neg_per_pos - int(neg_per_pos) else 0)
            plan += [(i, "neg", int(rng.integers(2**31))) for _ in range(n)]
        else:
            plan.append((i, "neg", int(rng.integers(2**31))))
    order = rng.permutation(len(plan))
    return [plan[j] for j in order]


def eval_tiles(ctx: np.ndarray, items: Sequence[dict], seed: int = 12345, tile: int = bt.TILE) -> list[dict]:
    """Fixed validation/test tiles (no augmentation): one positive and one negative per visible item, one negative per not_visible."""
    out = []
    for i, it in enumerate(items):
        for kind in ("pos", "neg"):
            rng = np.random.default_rng([seed, i, 0 if kind == "pos" else 1])
            s = make_tile(ctx[i], it, kind, rng, tile=tile, augment=False)
            if s is not None:
                s.update(item=i, kind=kind, frame=it["frame"])
                out.append(s)
    return out
