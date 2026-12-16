"""Red-first tests for sptb_cv.ball.blob_filter (white-on-grass assist; must NOT reject airborne balls)."""

from __future__ import annotations

import cv2
import numpy as np

from sptb_cv.ball.blob_filter import (
    confirm_low_score_detection,
    is_above_pitch_polygon,
    propose_recovery_tiles,
    white_on_grass_candidates,
)


def _make_pitch_frame(w: int = 800, h: int = 600) -> np.ndarray:
    """Dark stands on top (y < 150), green grass below (y >= 150)."""
    frame = np.full((h, w, 3), (35, 35, 45), dtype=np.uint8)
    frame[150:, :] = (40, 135, 45)  # BGR green grass
    return frame


def test_white_on_grass_finds_white_ball_on_green_grass() -> None:
    frame = _make_pitch_frame()
    cv2.circle(frame, (400, 320), 4, (245, 245, 245), -1)
    cands = white_on_grass_candidates(frame, pitch_polygon=[[50, 150], [750, 150], [780, 580], [20, 580]])
    assert len(cands) >= 1
    dists = np.hypot(cands[:, 0] - 400.0, cands[:, 1] - 320.0)
    assert dists.min() <= 4.0


def test_airborne_ball_above_pitch_polygon_is_not_rejected() -> None:
    frame = _make_pitch_frame()
    poly = [[50.0, 200.0], [750.0, 200.0], [780.0, 580.0], [20.0, 580.0]]
    # Airborne ball at y=90, well above pitch polygon top (y=200) against dark stands
    cv2.circle(frame, (420, 90), 4, (245, 245, 245), -1)
    assert is_above_pitch_polygon(420.0, 90.0, poly)
    assert not is_above_pitch_polygon(420.0, 320.0, poly)

    cands = white_on_grass_candidates(frame, pitch_polygon=poly)
    assert len(cands) >= 1
    dists = np.hypot(cands[:, 0] - 420.0, cands[:, 1] - 90.0)
    assert dists.min() <= 4.0

    # Confirming a low-score detection for an airborne ball must return True
    assert confirm_low_score_detection(frame, 420.0, 90.0, score=0.30, pitch_polygon=poly)


def test_confirm_low_score_rejects_flat_grass_without_blob() -> None:
    frame = _make_pitch_frame()
    poly = [[50.0, 150.0], [750.0, 150.0], [780.0, 580.0], [20.0, 580.0]]
    assert not confirm_low_score_detection(frame, 400.0, 320.0, score=0.30, pitch_polygon=poly)


def test_propose_recovery_tiles_ranks_tile_with_ball_first() -> None:
    frame = _make_pitch_frame(1200, 800)
    cv2.circle(frame, (950, 420), 5, (245, 245, 245), -1)
    tiles = [(0, 150), (384, 150), (768, 150)]
    ranked = propose_recovery_tiles(frame, tiles, tile=384, top_k=1)
    assert ranked == [(768, 150)]


def test_confirm_low_score_without_pitch_polygon_skips_the_grass_check() -> None:
    """Consistent with white_on_grass_candidates: no polygon -> no grass-surround requirement."""
    frame = np.full((600, 800, 3), (60, 50, 50), dtype=np.uint8)  # no grass anywhere
    cv2.circle(frame, (400, 320), 4, (245, 245, 245), -1)
    assert len(white_on_grass_candidates(frame, pitch_polygon=None)) >= 1
    assert confirm_low_score_detection(frame, 400.0, 320.0, score=0.30, pitch_polygon=None)
    # with a polygon the grass check still applies to a ball inside it
    poly = [[50.0, 150.0], [750.0, 150.0], [780.0, 580.0], [20.0, 580.0]]
    assert not confirm_low_score_detection(frame, 400.0, 320.0, score=0.30, pitch_polygon=poly)


def test_confirm_low_score_non_finite_inputs_return_false_instead_of_raising() -> None:
    frame = _make_pitch_frame()
    nan, inf = float("nan"), float("inf")
    assert not confirm_low_score_detection(frame, nan, 320.0, score=0.30)
    assert not confirm_low_score_detection(frame, 400.0, nan, score=0.30)
    assert not confirm_low_score_detection(frame, inf, 320.0, score=0.30)
    assert not confirm_low_score_detection(frame, 400.0, 320.0, score=nan)
