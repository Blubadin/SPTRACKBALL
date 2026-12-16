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


# --- shared runner/benchmark step (sptb_cv.ball.pipeline) and the raw/assemble split of TiledBallDetector ---

from sptb_cv.ball.pipeline import BallStepParams, ball_step  # noqa: E402
from sptb_cv.ball.tiled import TiledBallDetector  # noqa: E402
from sptb_cv.ball.tracker import BallTracker, BallTrackerParams  # noqa: E402


class _FakeSession:
    """Emits one ball at the tile centre (score 0.98) in every tile and a weak one (score 0.3) near the corner."""

    class _N:
        def __init__(self, name: str) -> None:
            self.name = name

    def get_inputs(self):
        return [self._N("input")]

    def get_outputs(self):
        return [self._N("dets"), self._N("labels")]

    def run(self, _names, feed):
        b = int(next(iter(feed.values())).shape[0])
        dets = np.zeros((b, 300, 4), dtype=np.float32)
        labels = np.full((b, 300, 2), -10.0, dtype=np.float32)
        dets[:, 0] = [0.5, 0.5, 0.04, 0.04]
        labels[:, 0, 1] = 4.0
        dets[:, 1] = [0.1, 0.1, 0.04, 0.04]
        labels[:, 1, 1] = -0.85  # sigmoid ~ 0.30
        return [dets, labels]


def test_assemble_of_raw_tile_dets_equals_detect_frame_at_every_threshold() -> None:
    det = TiledBallDetector(_FakeSession(), batch=4)
    frame = np.zeros((500, 900, 3), dtype=np.uint8)
    origins = [(0, 0), (320, 0), (516, 116)]
    raws = det.raw_tile_dets(frame, origins, 0.1)  # cached ONCE at a low floor ...
    for thr in (0.1, 0.25, 0.5, 0.9):  # ... re-assembled at any higher threshold, exactly as detect_frame would
        expected = det.detect_frame(frame, score_threshold=thr, tiles=origins)
        np.testing.assert_allclose(det.assemble(origins, raws, thr), expected)


def test_ball_step_uses_roi_when_locked_and_frame_based_loss_and_returns_rows() -> None:
    class _Det:
        def __init__(self) -> None:
            self.tile_calls: list[int] = []

        def detect_frame(self, img, score_threshold=0.0, tiles=None):
            self.tile_calls.append(len(tiles))
            f = len(self.tile_calls) - 1
            return np.array([[1000.0 + 5.0 * f, 400.0, 0.9]])

    tracker = BallTracker(BallTrackerParams(fps=25.0, min_consec=2))
    det = _Det()
    img = np.zeros((1080, 4096, 3), dtype=np.uint8)
    params = BallStepParams(blob_assist=False)
    poly = [[0.0, 100.0], [4096.0, 100.0], [4096.0, 900.0], [0.0, 900.0]]
    infos = []
    rows: list = []
    for f in range(4):
        r, info = ball_step(tracker, det, img, f, params, poly)
        rows.extend(r)
        infos.append(info)
    assert [i.roi_mode for i in infos] == [False, False, True, True]  # acquisition until the lock exists, then ROI
    assert infos[0].n_tiles > 4 and all(1 <= i.n_tiles <= 4 for i in infos[2:])
    assert [r.frame for r in rows] == [0, 1, 2, 3]


def test_ball_step_blob_assist_drops_low_score_detection_without_a_blob() -> None:
    class _Det:
        def detect_frame(self, img, score_threshold=0.0, tiles=None):
            return np.array([[300.0, 300.0, 0.30]])  # below op_threshold, nothing white at that spot

    img = np.full((800, 800, 3), (40, 135, 45), dtype=np.uint8)
    for assist, expect_dets in ((True, 0), (False, 1)):
        tracker = BallTracker()
        _, info = ball_step(tracker, _Det(), img, 0, BallStepParams(blob_assist=assist, op_threshold=0.55, low_conf_threshold=0.25), None)
        assert info.n_dets == expect_dets
