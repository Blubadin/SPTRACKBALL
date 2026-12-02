"""Batched tile detection (one ONNX call for all tiles of a frame) must equal tile-by-tile detection."""

from __future__ import annotations

from types import SimpleNamespace

import numpy as np
import pytest

from sptb_cv.detect.batched import TileDetector, prepare_batch
from sptb_cv.detect.onnx_detector import DETECTOR_SPECS, OnnxPersonDetector
from sptb_cv.detect.tiling import TileBox


class _FakeYoloxSession:
    """Returns one confident person box in the centre of every input image; records batch sizes."""

    def __init__(self) -> None:
        self.calls: list[int] = []

    def get_inputs(self):
        return [SimpleNamespace(name="images", shape=["batch", 3, 640, 640])]

    def get_outputs(self):
        return [SimpleNamespace(name="output")]

    def run(self, _names, feeds):
        x = feeds["images"]
        self.calls.append(x.shape[0])
        out = np.zeros((x.shape[0], 2, 85), dtype=np.float32)
        for i in range(x.shape[0]):
            level = float(x[i].mean())  # differs per tile so boxes differ
            out[i, 0, :4] = [320.0 + level * 0.01, 320.0, 40.0, 100.0]
            out[i, 0, 4] = 0.9
            out[i, 0, 5] = 0.95  # person
            out[i, 1, :4] = [100.0, 100.0, 10.0, 10.0]
            out[i, 1, 4] = 0.9
            out[i, 1, 6] = 0.9  # bicycle -> dropped
        return [out]


def _frame() -> np.ndarray:
    rng = np.random.default_rng(0)
    return rng.integers(0, 255, size=(384, 1280, 3), dtype=np.uint8)


REGIONS = [(0, 0, 704, 384), (576, 0, 1280, 384)]


def test_prepare_batch_shapes_yolox_and_rfdetr() -> None:
    frame = _frame()
    batch, metas = prepare_batch(frame, DETECTOR_SPECS["yolox-m"], REGIONS)
    assert batch.shape == (2, 3, 640, 640) and batch.dtype == np.float32
    assert metas[1][:4] == (576, 0, 704, 384)
    batch_r, _ = prepare_batch(frame, DETECTOR_SPECS["rf-detr-s"], REGIONS)
    assert batch_r.shape == (2, 3, 512, 512)


@pytest.mark.parametrize("batch_size", [1, 2, 8])
def test_batched_equals_tile_by_tile(batch_size: int) -> None:
    frame = _frame()
    spec = DETECTOR_SPECS["yolox-m"]
    session = _FakeYoloxSession()
    det = TileDetector(session, spec, REGIONS, batch_size=batch_size, min_score=0.1)
    batch, metas = prepare_batch(frame, spec, REGIONS)
    boxes, scores = det.run(batch, metas)
    assert session.calls == ([1, 1] if batch_size == 1 else [2])

    ref = OnnxPersonDetector("yolox-m", session=_FakeYoloxSession())
    tiles = [TileBox(*r) for r in REGIONS]
    ref_boxes, ref_scores = ref.detect_frame(frame, strategy="tiled", score_threshold=0.1, tiles=tiles)
    np.testing.assert_allclose(boxes, ref_boxes, rtol=0, atol=1e-6)
    np.testing.assert_allclose(scores, ref_scores, rtol=0, atol=1e-7)


def test_real_dynamic_model_matches_static_on_cpu(small_clip) -> None:
    from sptb_cv import models
    from sptb_cv.cvio.video import FrameReader, build_frame_index

    reg = models.load_registry()
    if "dynamic_batch" not in reg["yolox-m"]:
        pytest.skip("no dynamic-batch yolox-m in registry")
    try:
        static = models.load_onnx("yolox-m", device="cpu")
        dynamic = models.load_onnx("yolox-m", device="cpu", variant="dynamic_batch")
    except FileNotFoundError as exc:
        pytest.skip(str(exc))
    index = build_frame_index(small_clip)
    _, frame = next(iter(FrameReader(small_clip, index, start=10, end=10)))
    spec = DETECTOR_SPECS["yolox-m"]
    batch, metas = prepare_batch(frame, spec, REGIONS)
    b1, s1 = TileDetector(static, spec, REGIONS, batch_size=1, min_score=0.1).run(batch, metas)
    b2, s2 = TileDetector(dynamic, spec, REGIONS, batch_size=2, min_score=0.1).run(batch, metas)
    assert len(b1) > 5
    assert b1.shape == b2.shape
    np.testing.assert_allclose(b1, b2, atol=1e-2)
    np.testing.assert_allclose(s1, s2, atol=1e-4)


def test_yolox_export_with_dynamic_batch(tmp_path) -> None:
    pytest.importorskip("torch")
    from sptb_cv import models
    from sptb_cv.detect.yolox_export import export_yolox_onnx
    from sptb_cv.runtime import create_inference_session

    try:
        src = models.ensure_source("yolox-s")
    except Exception as exc:  # pragma: no cover - no weights on this machine
        pytest.skip(str(exc))
    out = export_yolox_onnx("yolox-s", src, tmp_path / "yolox-s-dyn.onnx", dynamic_batch=True)
    sess = create_inference_session(out, device="cpu")
    assert sess.get_inputs()[0].shape[0] in ("batch", None) or isinstance(sess.get_inputs()[0].shape[0], str)
    y = sess.run(None, {"images": np.zeros((3, 3, 640, 640), dtype=np.float32)})[0]
    assert y.shape == (3, 8400, 85)
