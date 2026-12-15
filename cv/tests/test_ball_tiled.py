"""T17a: full-frame tiled ball detection on top of an ONNX session (fake session, no model)."""

from __future__ import annotations

import os
import subprocess
import sys
from pathlib import Path

import numpy as np
import pytest

from sptb_cv.ball.tiled import TiledBallDetector
from sptb_cv.ball.tiling import TILE, grid_tiles, merge_detections, tile_dets_to_full


class FakeSession:
    """Pretends to be the exported ball model: finds the brightest pixel of each tile and reports it as the ball."""

    class _In:
        name = "input"

    class _Out:
        def __init__(self, name: str) -> None:
            self.name = name

    def __init__(self, out_names: tuple[str, str] = ("dets", "labels")) -> None:
        self._out_names = out_names
        self.get_outputs_calls = 0

    def get_inputs(self):
        return [self._In()]

    def get_outputs(self):
        self.get_outputs_calls += 1
        return [self._Out(self._out_names[0]), self._Out(self._out_names[1])]

    def run(self, _names, feed):
        x = feed["input"]  # (B, 3, 384, 384) normalised: brightness survives as the largest value
        b, _, h, w = x.shape
        dets = np.zeros((b, 300, 4), np.float32)
        labels = np.full((b, 300, 2), -10.0, np.float32)
        for i in range(b):
            lum = x[i].sum(0)
            y, xx = np.unravel_index(np.argmax(lum), lum.shape)
            if lum.max() > 1.0:  # a bright dot: report it
                dets[i, 0] = [(xx + 0.5) / w, (y + 0.5) / h, 14 / w, 14 / h]
                labels[i, 0, 1] = 4.0
        return [dets, labels]


class MultiQuerySession(FakeSession):
    """Emits multiple queries on the same tile to exercise intra-tile NMS."""

    def __init__(self, queries: list[tuple[float, float, float]]) -> None:
        super().__init__()
        self._queries = queries  # (cx_norm, cy_norm, logit_ball)

    def run(self, _names, feed):
        b = feed["input"].shape[0]
        dets = np.zeros((b, 300, 4), np.float32)
        labels = np.full((b, 300, 2), -10.0, np.float32)
        for i in range(b):
            for q, (cx, cy, logit) in enumerate(self._queries):
                dets[i, q] = [cx, cy, 14 / 384, 14 / 384]
                labels[i, q, 1] = logit
        return [dets, labels]


def test_tiled_detector_finds_a_ball_in_full_frame_coordinates_and_merges_tile_overlaps() -> None:
    frame = np.zeros((1080, 4096, 3), np.uint8)
    frame[700:706, 1000:1006] = 255  # sits in the overlap of two tiles
    frame[300:306, 3000:3006] = 255
    sess = FakeSession()
    det = TiledBallDetector(sess, tile=384, overlap=64, batch=8)
    d = det.detect_frame(frame, score_threshold=0.05)
    assert d.shape == (2, 3)
    got = sorted((round(r[0]), round(r[1])) for r in d)
    assert got[0][0] in range(999, 1008) and got[0][1] in range(699, 708)
    assert got[1][0] in range(2999, 3008) and got[1][1] in range(299, 308)
    assert (d[:, 2] > 0.9).all()  # sigmoid(4) = 0.982
    assert sess.get_outputs_calls == 1  # cached in __init__, not re-queried per batch


def test_tiled_detector_reports_nothing_on_an_empty_frame_and_respects_the_threshold() -> None:
    frame = np.zeros((1080, 4096, 3), np.uint8)
    det = TiledBallDetector(FakeSession(), tile=384, overlap=64, batch=13)
    assert det.detect_frame(frame).shape == (0, 3)
    frame[100:106, 100:106] = 255
    assert det.detect_frame(frame, score_threshold=0.99).shape == (0, 3)
    assert det.n_tiles(4096, 1080) == len(det.tiles(4096, 1080)) == 52


def test_tiled_detector_y_band_filtering_only_scans_requested_rows() -> None:
    frame = np.zeros((1080, 4096, 3), np.uint8)
    frame[40:46, 500:506] = 255       # above y_min=300
    frame[500:506, 1500:1506] = 255   # inside [300, 700)
    frame[1020:1026, 2500:2506] = 255 # below y_max=700 (tile ends at 684)
    full = TiledBallDetector(FakeSession(), tile=384, overlap=64, batch=13)
    band = TiledBallDetector(FakeSession(), tile=384, overlap=64, batch=13, y_min=300, y_max=680)
    assert band.n_tiles(4096, 1080) < full.n_tiles(4096, 1080)
    d = band.detect_frame(frame, score_threshold=0.05)
    assert d.shape == (1, 3)
    assert round(d[0, 0]) in range(1499, 1508) and round(d[0, 1]) in range(499, 508)


def test_tiled_detector_intra_tile_multi_query_nms_merges_close_queries_and_keeps_far() -> None:
    frame = np.zeros((384, 384, 3), np.uint8)
    # Two queries 2 px apart inside the same tile (best logit 4.0 vs weaker 2.0) + one far query 100 px away
    sess = MultiQuerySession([
        (100.0 / 384, 150.0 / 384, 2.0),
        (102.0 / 384, 150.0 / 384, 4.0),
        (220.0 / 384, 150.0 / 384, 3.0),
    ])
    det = TiledBallDetector(sess, tile=384, overlap=64, batch=4)
    d = det.detect_frame(frame, score_threshold=0.1)
    assert d.shape == (2, 3)
    # Highest-score query wins within 6 px merge radius, far query survives
    assert d[0, 0] == pytest.approx(102.0, abs=1e-3) and d[0, 1] == pytest.approx(150.0, abs=1e-3)
    assert d[0, 2] > d[1, 2]
    assert d[1, 0] == pytest.approx(220.0, abs=1e-3) and d[1, 1] == pytest.approx(150.0, abs=1e-3)


def test_tiled_detector_fallback_positional_output_names() -> None:
    frame = np.zeros((384, 384, 3), np.uint8)
    frame[120:126, 200:206] = 255
    sess = FakeSession(out_names=("out_0", "out_1"))
    det = TiledBallDetector(sess, tile=384, overlap=64, batch=4)
    d = det.detect_frame(frame, score_threshold=0.05)
    assert d.shape == (1, 3)
    assert round(d[0, 0]) in range(199, 208) and round(d[0, 1]) in range(119, 128)
    assert sess.get_outputs_calls == 1


def test_grid_tiles_clamps_y_bounds_and_handles_y_max_exceeds_frame_h() -> None:
    full = grid_tiles(4096, 1080, tile=384, overlap=64)
    assert grid_tiles(4096, 1080, tile=384, overlap=64, y_min=-50, y_max=2000) == full
    assert grid_tiles(4096, 1080, tile=384, overlap=64, y_min=1080, y_max=1200) == []
    assert grid_tiles(4096, 1080, tile=384, overlap=64, y_min=500, y_max=500) == []
    assert grid_tiles(4096, 1080, tile=384, overlap=64, y_min=600, y_max=400) == []


@pytest.mark.parametrize(
    "kwargs",
    [
        dict(frame_w=0, frame_h=1080, tile=384, overlap=64),
        dict(frame_w=4096, frame_h=0, tile=384, overlap=64),
        dict(frame_w=-10, frame_h=1080, tile=384, overlap=64),
        dict(frame_w=4096, frame_h=1080, tile=0, overlap=0),
        dict(frame_w=4096, frame_h=1080, tile=-384, overlap=0),
        dict(frame_w=4096, frame_h=1080, tile=384, overlap=-1),
        dict(frame_w=4096, frame_h=1080, tile=384, overlap=384),
        dict(frame_w=4096, frame_h=1080, tile=384, overlap=400),
    ],
)
def test_grid_tiles_rejects_invalid_inputs_including_overlap_ge_tile(kwargs: dict) -> None:
    with pytest.raises(ValueError):
        grid_tiles(**kwargs)


def test_grid_tiles_and_detector_handle_frame_smaller_than_tile() -> None:
    assert grid_tiles(200, 150, tile=384, overlap=64) == [(0, 0)]
    xs_only = grid_tiles(200, 600, tile=384, overlap=64)
    assert all(x == 0 and y >= 0 for x, y in xs_only) and len(xs_only) == 2
    ys_only = grid_tiles(600, 150, tile=384, overlap=64)
    assert all(y == 0 and x >= 0 for x, y in ys_only) and len(ys_only) == 2

    # Small frame: padding preserves native 1:1 coordinates (no stretch distortion)
    frame = np.zeros((150, 200, 3), np.uint8)
    frame[80:86, 120:126] = 255
    det = TiledBallDetector(FakeSession(), tile=384, overlap=64, batch=4)
    d = det.detect_frame(frame, score_threshold=0.05)
    assert d.shape == (1, 3)
    assert round(d[0, 0]) in range(119, 128) and round(d[0, 1]) in range(79, 88)

    # Detections falling in the padded region outside (frame_w, frame_h) are discarded
    pad_sess = MultiQuerySession([
        (120.0 / 384, 80.0 / 384, 3.0),
        (300.0 / 384, 250.0 / 384, 5.0),
    ])
    d_pad = TiledBallDetector(pad_sess, tile=384, overlap=64, batch=4).detect_frame(frame, score_threshold=0.1)
    assert d_pad.shape == (1, 3)
    assert d_pad[0, 0] == pytest.approx(120.0, abs=1e-3) and d_pad[0, 1] == pytest.approx(80.0, abs=1e-3)

    # Empty band returns (0, 3) cleanly and invalid constructor args raise ValueError
    empty_band = TiledBallDetector(FakeSession(), tile=384, overlap=64, y_min=1080, y_max=1200)
    assert empty_band.detect_frame(frame).shape == (0, 3)
    with pytest.raises(ValueError):
        TiledBallDetector(FakeSession(), tile=384, overlap=384)


def test_ball_tiled_imports_cleanly_without_sptb_cv_train() -> None:
    cv_src = Path(__file__).resolve().parents[1] / "src"
    code = (
        "import sys\n"
        "class _BlockTrain:\n"
        "    def find_spec(self, fullname, path=None, target=None):\n"
        "        if fullname == 'sptb_cv.train' or fullname.startswith('sptb_cv.train.'):\n"
        "            raise ModuleNotFoundError(f'blocked runtime import of {fullname}')\n"
        "sys.meta_path.insert(0, _BlockTrain())\n"
        "import sptb_cv.ball.tiled as tiled\n"
        "import sptb_cv.ball.tiling as tiling\n"
        "assert tiled.TiledBallDetector is not None\n"
        "assert tiling.TILE == 384\n"
        "assert not any(m == 'sptb_cv.train' or m.startswith('sptb_cv.train.') for m in sys.modules)\n"
    )
    env = dict(os.environ, PYTHONPATH=str(cv_src))
    proc = subprocess.run([sys.executable, "-c", code], env=env, capture_output=True, text=True, check=False)
    assert proc.returncode == 0, f"stdout={proc.stdout}\nstderr={proc.stderr}"


def test_tiling_symbols_are_reexported_by_train_ball_tiles() -> None:
    from sptb_cv.train import ball_tiles as bt

    assert bt.TILE == TILE
    assert bt.grid_tiles is grid_tiles
    assert bt.tile_dets_to_full is tile_dets_to_full
    assert bt.merge_detections is merge_detections
