"""T17a: label CSV -> context cache -> tile samples (no torch)."""

from __future__ import annotations

import csv
import json
from pathlib import Path

import cv2
import numpy as np
import pytest

from sptb_cv.ball import review as rv
from sptb_cv.train import ball_data as bd
from sptb_cv.train import ball_tiles as bt

FW, FH = 640, 480
CTX = (256, 192)
TILE = 96


def _video(path: Path, balls: dict[int, tuple[int, int]], n: int = 12) -> None:
    w = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"mp4v"), 25.0, (FW, FH))
    for i in range(n):
        img = np.full((FH, FW, 3), (40, 120, 40), np.uint8)
        cv2.putText(img, str(i), (5, 40), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (255, 255, 255), 2)
        if i in balls:
            x, y = balls[i]
            cv2.circle(img, (x, y), 5, (255, 255, 255), -1)
        w.write(img)
    w.release()


def _labels(path: Path, rows: list[dict]) -> None:
    with path.open("w", newline="", encoding="utf-8") as fh:
        wr = csv.DictWriter(fh, fieldnames=list(rv.LABEL_HEADER))
        wr.writeheader()
        for r in rows:
            wr.writerow({k: r.get(k, "") for k in rv.LABEL_HEADER})


def _row(frame, x, y, vis, split, crop=(100, 100, 80)):
    return dict(frame=frame, x=x, y=y, visible=vis, confirmed_by="AI (Claude)", seed_source="s", answer="moved",
                review_round=1, tag="", split=split, crop_x0=crop[0], crop_y0=crop[1], crop_size=crop[2])


@pytest.fixture()
def clip(tmp_path: Path):
    balls = {2: (300, 200), 5: (20, 30), 8: (600, 470)}
    v = tmp_path / "v.mp4"
    _video(v, balls)
    lab = tmp_path / "labels.csv"
    _labels(lab, [_row(2, 300.0, 200.0, 1, "train"), _row(5, 20.0, 30.0, 1, "train"), _row(8, 600.0, 470.0, 1, "val"),
                  _row(10, "", "", 0, "train", crop=(200, 150, 80))])
    return v, lab


def test_read_label_rows_types_and_split_filter(clip) -> None:
    _, lab = clip
    rows = bd.read_label_rows(lab)
    assert [r["frame"] for r in rows] == [2, 5, 8, 10] and rows[0]["visible"] is True and rows[3]["visible"] is False
    assert rows[3]["x"] is None and rows[0]["x"] == 300.0 and rows[3]["crop_x0"] == 200
    assert [r["frame"] for r in bd.read_label_rows(lab, split="val")] == [8]


def test_context_origin_centres_and_clamps_to_the_frame() -> None:
    assert bd.context_origin(300, 200, FW, FH, *CTX) == (172, 104)
    assert bd.context_origin(20, 30, FW, FH, *CTX) == (0, 0)
    assert bd.context_origin(600, 470, FW, FH, *CTX) == (FW - CTX[0], FH - CTX[1])


def test_context_cache_puts_the_ball_where_the_meta_says(clip, tmp_path) -> None:
    v, lab = clip
    out = tmp_path / "cache"
    info = bd.build_context_cache(bd.read_label_rows(lab, split="train"), v, out, "train", ctx_size=CTX)
    assert info["n"] == 3
    meta = json.loads((out / "ctx_train.json").read_text())
    arr = np.load(out / "ctx_train.npy", mmap_mode="r")
    assert arr.shape == (3, CTX[1], CTX[0], 3)
    for m, img in zip(meta["items"], arr):
        if m["visible"]:
            bx, by = m["ball_x"], m["ball_y"]  # in context pixels
            patch = np.asarray(img[int(by) - 2 : int(by) + 3, int(bx) - 2 : int(bx) + 3])
            assert patch.min() > 200  # white ball pixels (mp4v keeps them bright)
            assert (m["ctx_x0"] + bx, m["ctx_y0"] + by) == (m["full_x"], m["full_y"])
        else:
            assert m["region"] == [200 - m["ctx_x0"], 150 - m["ctx_y0"], 280 - m["ctx_x0"], 230 - m["ctx_y0"]]
    assert [m["frame"] for m in meta["items"]] == [2, 5, 10]  # ascending decode order


def test_make_tile_positive_keeps_the_ball_and_negative_excludes_it() -> None:
    ctx = np.full((192, 256, 3), 50, np.uint8)
    ctx[100:106, 120:126] = 255  # ball centre (123, 103)
    item = dict(visible=True, ball_x=123.0, ball_y=103.0, region=None)
    for seed in range(30):
        s = bd.make_tile(ctx, item, "pos", np.random.default_rng(seed), tile=TILE, augment=False)
        assert s["ball"] is not None
        cx, cy = s["ball"]
        assert 0 <= cx < TILE and 0 <= cy < TILE and s["img"].shape == (TILE, TILE, 3)
        assert s["img"][int(cy) - 2 : int(cy) + 3, int(cx) - 2 : int(cx) + 3].min() > 200
        n = bd.make_tile(ctx, item, "neg", np.random.default_rng(seed), tile=TILE, augment=False)
        assert n is not None and n["ball"] is None and n["img"].max() < 200  # the white patch is not in a negative tile


def test_make_tile_augmentation_moves_the_ball_consistently() -> None:
    ctx = np.full((192, 256, 3), 50, np.uint8)
    ctx[100:106, 120:126] = 255
    item = dict(visible=True, ball_x=123.0, ball_y=103.0, region=None)
    seen_scales, seen_flip = set(), set()
    for seed in range(60):
        s = bd.make_tile(ctx, item, "pos", np.random.default_rng(seed), tile=TILE, augment=True)
        cx, cy = s["ball"]
        seen_scales.add(round(s["scale"], 2))
        seen_flip.add(s["flipped"])
        img = s["img"]
        y, x = np.unravel_index(np.argmax(img.astype(int).sum(2)), img.shape[:2])
        assert abs(x - cx) <= 4 and abs(y - cy) <= 4  # brightest pixel is where the label says
    assert len(seen_scales) > 3 and seen_flip == {True, False}


def test_make_tile_for_not_visible_covers_the_reviewed_region_and_has_no_ball() -> None:
    ctx = np.full((192, 256, 3), 50, np.uint8)
    item = dict(visible=False, ball_x=None, ball_y=None, region=[60, 40, 140, 120])
    s = bd.make_tile(ctx, item, "neg", np.random.default_rng(0), tile=TILE, augment=False)
    assert s["ball"] is None and s["img"].shape == (TILE, TILE, 3)
    assert bd.make_tile(ctx, item, "pos", np.random.default_rng(0), tile=TILE, augment=False) is None  # nothing to show


def test_epoch_samples_are_deterministic_for_a_seed_and_epoch() -> None:
    ctx = np.zeros((4, 192, 256, 3), np.uint8)
    items = [dict(visible=True, ball_x=120.0, ball_y=100.0, region=None, frame=i) for i in range(4)]
    items[3] = dict(visible=False, ball_x=None, ball_y=None, region=[60, 40, 140, 120], frame=3)
    a = bd.epoch_plan(items, seed=7, epoch=1, neg_per_pos=1.0)
    b = bd.epoch_plan(items, seed=7, epoch=1, neg_per_pos=1.0)
    c = bd.epoch_plan(items, seed=7, epoch=2, neg_per_pos=1.0)
    assert a == b and a != c
    kinds = [k for _, k, _ in a]
    assert kinds.count("pos") == 3 and kinds.count("neg") >= 4  # one negative per positive + the not_visible one
