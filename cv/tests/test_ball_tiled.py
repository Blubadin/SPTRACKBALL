"""T17a: full-frame tiled ball detection on top of an ONNX session (fake session, no model)."""

from __future__ import annotations

import numpy as np

from sptb_cv.ball.tiled import TiledBallDetector


class FakeSession:
    """Pretends to be the exported ball model: finds the brightest pixel of each tile and reports it as the ball."""

    class _In:
        name = "input"

    class _Out:
        def __init__(self, name: str) -> None:
            self.name = name

    def get_inputs(self):
        return [self._In()]

    def get_outputs(self):
        return [self._Out("dets"), self._Out("labels")]

    def run(self, _names, feed):
        x = feed["input"]  # (B, 3, 384, 384) normalised: brightness survives as the largest value
        b = x.shape[0]
        dets = np.zeros((b, 300, 4), np.float32)
        labels = np.full((b, 300, 2), -10.0, np.float32)
        for i in range(b):
            lum = x[i].sum(0)
            y, xx = np.unravel_index(np.argmax(lum), lum.shape)
            if lum.max() > 1.0:  # a bright dot: report it
                dets[i, 0] = [(xx + 0.5) / 384, (y + 0.5) / 384, 14 / 384, 14 / 384]
                labels[i, 0, 1] = 4.0
        return [dets, labels]


def test_tiled_detector_finds_a_ball_in_full_frame_coordinates_and_merges_tile_overlaps() -> None:
    frame = np.zeros((1080, 4096, 3), np.uint8)
    frame[700:706, 1000:1006] = 255  # sits in the overlap of two tiles
    frame[300:306, 3000:3006] = 255
    det = TiledBallDetector(FakeSession(), tile=384, overlap=64, batch=8)
    d = det.detect_frame(frame, score_threshold=0.05)
    assert d.shape == (2, 3)
    got = sorted((round(r[0]), round(r[1])) for r in d)
    assert got[0][0] in range(999, 1008) and got[0][1] in range(699, 708)
    assert got[1][0] in range(2999, 3008) and got[1][1] in range(299, 308)
    assert (d[:, 2] > 0.9).all()  # sigmoid(4) = 0.982


def test_tiled_detector_reports_nothing_on_an_empty_frame_and_respects_the_threshold() -> None:
    frame = np.zeros((1080, 4096, 3), np.uint8)
    det = TiledBallDetector(FakeSession(), tile=384, overlap=64, batch=13)
    assert det.detect_frame(frame).shape == (0, 3)
    frame[100:106, 100:106] = 255
    assert det.detect_frame(frame, score_threshold=0.99).shape == (0, 3)
    assert det.n_tiles(4096, 1080) == len(det.tiles(4096, 1080)) == 52
