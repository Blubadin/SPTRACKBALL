"""T17a: tile sampling and tile <-> full-frame conversions for the single-class ball detector."""

from __future__ import annotations

import numpy as np
import pytest

from sptb_cv.ball import review as rv
from sptb_cv.train import ball_tiles as bt


def test_window_with_point_keeps_the_point_inside_with_margin_and_the_window_inside_the_context() -> None:
    rng = np.random.default_rng(0)
    for px, py in ((512, 384), (30, 30), (1000, 700), (5, 760)):
        for _ in range(200):
            wx, wy = bt.window_with_point(rng, px, py, 1024, 768, tile=384, margin=24)
            assert 0 <= wx <= 1024 - 384 and 0 <= wy <= 768 - 384
            assert wx + 24 <= px <= wx + 384 - 24 or px < 24 or px > 1000  # edge points cannot keep the margin
            assert wx <= px <= wx + 384 and wy <= py <= wy + 384


def test_window_with_point_is_random_but_seeded() -> None:
    a = [bt.window_with_point(np.random.default_rng(1), 500, 400, 1024, 768) for _ in range(2)]
    assert a[0] == a[1]
    xs = {bt.window_with_point(np.random.default_rng(i), 500, 400, 1024, 768)[0] for i in range(20)}
    assert len(xs) > 5  # the ball lands at different places in the tile


def test_window_without_point_never_touches_the_ball_box() -> None:
    rng = np.random.default_rng(2)
    for _ in range(300):
        w = bt.window_without_point(rng, 512, 384, 1024, 768, tile=384, clearance=24)
        assert w is not None
        wx, wy = w
        assert not (wx - 24 <= 512 <= wx + 384 + 24 and wy - 24 <= 384 <= wy + 384 + 24)
        assert 0 <= wx <= 1024 - 384 and 0 <= wy <= 768 - 384


def test_window_without_point_returns_none_when_every_window_contains_the_point() -> None:
    assert bt.window_without_point(np.random.default_rng(0), 320, 320, 640, 640, tile=384, clearance=24) is None


def test_window_covering_box_contains_the_whole_region() -> None:
    rng = np.random.default_rng(3)
    for _ in range(100):
        wx, wy = bt.window_covering_box(rng, 300, 250, 460, 410, 1024, 768, tile=384)
        assert wx <= 300 and wy <= 250 and wx + 384 >= 460 and wy + 384 >= 410
    with pytest.raises(ValueError):
        bt.window_covering_box(rng, 0, 0, 500, 100, 1024, 768, tile=384)  # region wider than the tile


def test_extract_tile_scale_and_box_conversion_roundtrip() -> None:
    ctx = np.zeros((768, 1024, 3), np.uint8)
    ctx[400:406, 500:506] = 255
    tile, s = bt.extract_tile(ctx, 400, 300, 192, 384)  # a 192 px window shown at 384 (2x)
    assert tile.shape == (384, 384, 3) and s == 2.0
    cx, cy = rv.full_to_tile(503.0, 403.0, 400, 300, s)
    assert (cx, cy) == (206.0, 206.0)
    assert tile[206, 206].max() > 100  # the white ball patch is where the conversion says
    assert rv.tile_to_full(cx, cy, 400, 300, s) == (503.0, 403.0)


def test_ball_box_norm_is_a_fixed_size_box_clipped_to_the_tile() -> None:
    cx, cy, w, h = bt.ball_box_norm(192.0, 192.0, tile=384, box=14.0)
    assert (cx, cy) == (0.5, 0.5) and w == pytest.approx(14 / 384) and h == pytest.approx(14 / 384)
    cx, cy, w, h = bt.ball_box_norm(2.0, 380.0, tile=384, box=14.0)  # near the corner: box is clipped, centre follows
    assert 0 < cx < 0.02 and cy > 0.98 and w < 14 / 384 and h < 14 / 384
    assert 0.0 <= cx - w / 2 and cy + h / 2 <= 1.0 + 1e-9


def test_hflip_mirrors_the_image_and_the_ball_x() -> None:
    img = np.zeros((10, 20, 3), np.uint8)
    img[:, 2] = 200
    out, cx = bt.hflip(img, 2.5)
    assert out[:, 17].max() == 200 and out[:, 2].max() == 0
    assert cx == 20 - 2.5


def test_jitter_colour_is_deterministic_and_keeps_uint8_range() -> None:
    img = np.random.default_rng(0).integers(0, 255, (16, 16, 3), dtype=np.uint8)
    a = bt.jitter_colour(np.random.default_rng(5), img)
    b = bt.jitter_colour(np.random.default_rng(5), img)
    assert a.dtype == np.uint8 and np.array_equal(a, b) and not np.array_equal(a, img)


def test_grid_tiles_cover_the_whole_frame_with_the_overlap() -> None:
    tiles = bt.grid_tiles(4096, 1080, tile=384, overlap=64)
    cover = np.zeros((1080, 4096), bool)
    for x0, y0 in tiles:
        assert 0 <= x0 <= 4096 - 384 and 0 <= y0 <= 1080 - 384
        cover[y0 : y0 + 384, x0 : x0 + 384] = True
    assert cover.all()
    xs = sorted({x for x, _ in tiles})
    assert all(b - a <= 384 - 64 for a, b in zip(xs[:-1], xs[1:]))
    assert len(tiles) == len(set(tiles))


def test_grid_tiles_band_only_covers_the_requested_rows() -> None:
    band = bt.grid_tiles(4096, 1080, tile=384, overlap=64, y_min=100, y_max=700)
    assert band, "expected at least one tile covering [100, 700)"
    assert all(0 <= x0 <= 4096 - 384 and 0 <= y0 <= 1080 - 384 for x0, y0 in band)
    assert all(y0 < 700 and y0 + 384 > 100 for _, y0 in band)
    ys = sorted({y0 for _, y0 in band})
    assert ys[0] <= 100 and ys[-1] + 384 >= 700
    cover = np.zeros((1080, 4096), bool)
    for x0, y0 in band:
        cover[y0 : y0 + 384, x0 : x0 + 384] = True
    assert cover[100:700].all()
    assert not cover[:100].any() and not cover[ys[-1] + 384 :].any()
    assert len(band) < len(bt.grid_tiles(4096, 1080, 384, 64))


def test_tile_detections_to_full_frame_and_merge_overlaps() -> None:
    d = np.array([[100.0, 50.0, 0.9], [10.0, 20.0, 0.4]])
    full = bt.tile_dets_to_full(d, 1000, 300)
    assert full.tolist() == [[1100.0, 350.0, 0.9], [1010.0, 320.0, 0.4]]
    scaled = bt.tile_dets_to_full(np.array([[100.0, 50.0, 0.9]]), 1000, 300, scale=2.0)
    assert scaled.tolist() == [[1050.0, 325.0, 0.9]]
    # the same ball seen by two overlapping tiles -> one detection (best score), a far one stays
    dets = np.array([[1100.0, 350.0, 0.9], [1103.0, 351.0, 0.6], [2000.0, 500.0, 0.5]])
    merged = bt.merge_detections(dets, radius_px=8.0)
    assert merged.shape == (2, 3) and merged[0].tolist() == [1100.0, 350.0, 0.9]
    assert bt.merge_detections(np.empty((0, 3)), 8.0).shape == (0, 3)
