"""Red-first tests for sptb_cv.ball.roi (pitch-polygon/band acquisition + 1-4 tile Kalman ROI)."""

from __future__ import annotations

import numpy as np

from sptb_cv.ball.roi import acquisition_tiles, kalman_roi_tiles, select_tiles, tile_intersects_polygon
from sptb_cv.ball.tiling import TILE, grid_tiles


def test_acquisition_tiles_uses_panorama_band_without_polygon() -> None:
    tiles = acquisition_tiles(4096, 1080, pitch_polygon=None)
    all_tiles = grid_tiles(4096, 1080, tile=TILE, overlap=64, y_min=0, y_max=1080)
    assert 0 < len(tiles) < len(all_tiles)
    # No tile should start completely below 78% height or end completely above 6% height
    y_min = int(round(1080 * 0.06))
    y_max = int(round(1080 * 0.78))
    for _, y0 in tiles:
        assert y0 + TILE > y_min
        assert y0 < y_max


def test_acquisition_tiles_restricts_to_pitch_polygon() -> None:
    # A polygon covering only the middle-right region of a 4096x1080 frame
    poly = np.array([[1800.0, 200.0], [3200.0, 200.0], [3400.0, 650.0], [1600.0, 650.0]])
    tiles = acquisition_tiles(4096, 1080, pitch_polygon=poly)
    assert len(tiles) > 0
    # Leftmost tiles (x0=0..1000) must be excluded
    assert all(x0 + TILE >= 1600 for x0, _ in tiles)
    # Every returned tile must intersect the polygon
    for x0, y0 in tiles:
        assert tile_intersects_polygon(x0, y0, TILE, poly)


def test_kalman_roi_tiles_returns_one_to_four_tiles_within_bounds() -> None:
    for px, py in [(2000.0, 400.0), (50.0, 50.0), (4050.0, 1050.0)]:
        tiles = kalman_roi_tiles(px, py, 4096, 1080, radius_px=80.0)
        assert 1 <= len(tiles) <= 4
        for x0, y0 in tiles:
            assert 0 <= x0 <= 4096 - TILE
            assert 0 <= y0 <= 1080 - TILE


def test_kalman_roi_tiles_expands_up_to_four_with_larger_radius() -> None:
    tight = kalman_roi_tiles(2000.0, 500.0, 4096, 1080, radius_px=60.0)
    wide = kalman_roi_tiles(2000.0, 500.0, 4096, 1080, radius_px=260.0)
    assert len(tight) == 1
    assert 2 <= len(wide) <= 4


def test_select_tiles_switches_between_roi_and_acquisition() -> None:
    poly = [[1000.0, 150.0], [3000.0, 150.0], [3200.0, 700.0], [800.0, 700.0]]
    # Locked or short lost (<= 3 frames) -> 1-4 ROI tiles
    roi = select_tiles(4096, 1080, pitch_polygon=poly, pred_xy=(2000.0, 400.0), lost_frames=2, roi_lost_frames=3)
    assert 1 <= len(roi) <= 4
    # Lost > roi_lost_frames -> full acquisition scan over pitch polygon
    acq = select_tiles(4096, 1080, pitch_polygon=poly, pred_xy=(2000.0, 400.0), lost_frames=4, roi_lost_frames=3)
    assert len(acq) > 4
    assert acq == acquisition_tiles(4096, 1080, pitch_polygon=poly)
