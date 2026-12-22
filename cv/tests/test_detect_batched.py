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
    from sptb_cv.detect.batched import session_layout

    batch, metas = prepare_batch(frame, spec, REGIONS)
    b1, s1 = TileDetector(static, spec, REGIONS, batch_size=1, min_score=0.1).run(batch, metas)
    batch2, metas2 = prepare_batch(frame, spec, REGIONS, layout=session_layout(dynamic))
    b2, s2 = TileDetector(dynamic, spec, REGIONS, batch_size=2, min_score=0.1).run(batch2, metas2)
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

    out8 = export_yolox_onnx("yolox-s", src, tmp_path / "yolox-s-u8.onnx", dynamic_batch=True, uint8_nhwc_input=True)
    sess8 = create_inference_session(out8, device="cpu")
    assert sess8.get_inputs()[0].type == "tensor(uint8)"
    x8 = np.random.default_rng(1).integers(0, 256, size=(2, 640, 640, 3), dtype=np.uint8)
    y8 = sess8.run(None, {"images": x8})[0]
    yf = sess.run(None, {"images": x8.transpose(0, 3, 1, 2).astype(np.float32)})[0]
    np.testing.assert_array_equal(y8, yf)


# ---- speed rewrites must give exactly the T03 results -------------------------------------------------------------


def _nms_reference(boxes, scores, iou_threshold=0.5):
    """T03 nms_xyxy, verbatim logic (row-by-row IoU)."""
    from sptb_cv.eval.detection import compute_iou_matrix

    arr_boxes = np.asarray(boxes, dtype=np.float64)
    arr_scores = np.asarray(scores, dtype=np.float64)
    if arr_boxes.size == 0 or arr_scores.size == 0:
        return np.empty((0, 4)), np.empty((0,))
    order = np.argsort(-arr_scores, kind="mergesort")
    keep = []
    while order.size > 0:
        best = int(order[0])
        keep.append(best)
        if order.size == 1:
            break
        ious = compute_iou_matrix(arr_boxes[best : best + 1], arr_boxes[order[1:]])[0]
        order = order[1:][ious < iou_threshold]
    idx = np.asarray(keep, dtype=np.int64)
    return arr_boxes[idx], arr_scores[idx]


def _decode_yolox_reference(output, ratio, orig_w, orig_h, score_threshold=0.05, nms_iou=0.45, person_class_id=0):
    """T03 decode_yolox, verbatim logic."""
    arr = np.asarray(output, dtype=np.float32)
    if arr.ndim == 3:
        arr = arr[0]
    cls_probs = arr[:, 5:]
    best_cls = np.argmax(cls_probs, axis=1)
    scores = arr[:, 4] * cls_probs[np.arange(arr.shape[0]), best_cls]
    keep = (best_cls == person_class_id) & (scores >= score_threshold)
    if not np.any(keep):
        return np.empty((0, 4)), np.empty((0,))
    cand = arr[keep]
    cand_scores = scores[keep].astype(np.float64)
    inv_r = 1.0 / float(ratio)
    cx, cy, bw, bh = cand[:, 0], cand[:, 1], cand[:, 2], cand[:, 3]
    x1 = np.clip((cx - bw * 0.5) * inv_r, 0.0, float(orig_w))
    y1 = np.clip((cy - bh * 0.5) * inv_r, 0.0, float(orig_h))
    x2 = np.clip((cx + bw * 0.5) * inv_r, 0.0, float(orig_w))
    y2 = np.clip((cy + bh * 0.5) * inv_r, 0.0, float(orig_h))
    return _nms_reference(np.column_stack((x1, y1, x2, y2)).astype(np.float64), cand_scores, nms_iou)


@pytest.mark.parametrize("seed", range(5))
def test_fast_nms_equals_t03_nms(seed: int) -> None:
    from sptb_cv.detect.tiling import nms_xyxy

    rng = np.random.default_rng(seed)
    n = 400
    xy = rng.uniform(0, 300, size=(n, 2))
    wh = rng.uniform(5, 60, size=(n, 2))
    boxes = np.column_stack((xy, xy + wh))
    scores = np.round(rng.uniform(0, 1, size=n), 2)  # ties on purpose
    b1, s1 = nms_xyxy(boxes, scores, 0.5)
    b2, s2 = _nms_reference(boxes, scores, 0.5)
    np.testing.assert_array_equal(b1, b2)
    np.testing.assert_array_equal(s1, s2)


@pytest.mark.parametrize("seed", range(3))
def test_fast_decode_yolox_equals_t03(seed: int) -> None:
    from sptb_cv.detect.onnx_detector import decode_yolox

    rng = np.random.default_rng(seed)
    out = rng.uniform(0, 1, size=(8400, 85)).astype(np.float32)
    out[:, :2] *= 640
    out[:, 2:4] = out[:, 2:4] * 60 + 4
    out[:, 4] = out[:, 4] ** 3
    out[::7, 5] = 1.0  # some exact person probabilities
    b1, s1 = decode_yolox(out, ratio=0.82, orig_w=608, orig_h=781, score_threshold=0.1)
    b2, s2 = _decode_yolox_reference(out, ratio=0.82, orig_w=608, orig_h=781, score_threshold=0.1)
    assert len(b1) > 10
    np.testing.assert_array_equal(b1, b2)
    np.testing.assert_array_equal(s1, s2)


def test_prepare_batch_uint8_nhwc_matches_float_nchw() -> None:
    frame = _frame()
    spec = DETECTOR_SPECS["yolox-m"]
    f32, metas = prepare_batch(frame, spec, REGIONS)
    u8, metas8 = prepare_batch(frame, spec, REGIONS, layout="nhwc_u8")
    assert u8.dtype == np.uint8 and u8.shape == (2, 640, 640, 3)
    assert metas8 == metas
    np.testing.assert_array_equal(u8.transpose(0, 3, 1, 2).astype(np.float32), f32)


def test_prepare_batch_rfdetr_uint8_gives_raw_bgr_crops_when_all_regions_have_the_same_size() -> None:
    frame = _frame()
    regions = [(0, 0, 512, 384), (100, 0, 612, 384)]
    batch, metas = prepare_batch(frame, DETECTOR_SPECS["person-rfdetr-s-t38"], regions, layout="nhwc_u8")
    assert batch.dtype == np.uint8 and batch.shape == (2, 384, 512, 3)
    np.testing.assert_array_equal(batch[1], frame[0:384, 100:612])  # no resize, no colour change: the graph does it
    assert metas == [(0, 0, 512, 384, 1.0), (100, 0, 512, 384, 1.0)]


def test_prepare_batch_rfdetr_uint8_resizes_on_the_cpu_only_when_region_sizes_differ() -> None:
    import cv2

    frame = _frame()
    regions = [(0, 0, 512, 384), (0, 0, 500, 380)]
    batch, metas = prepare_batch(frame, DETECTOR_SPECS["rf-detr-s"], regions, layout="nhwc_u8")
    assert batch.dtype == np.uint8 and batch.shape == (2, 512, 512, 3)
    np.testing.assert_array_equal(batch[1], cv2.resize(frame[0:380, 0:500], (512, 512), interpolation=cv2.INTER_LINEAR))
    assert metas[1] == (0, 0, 500, 380, 1.0)


def test_prepare_batch_float_path_of_rfdetr_is_unchanged_by_the_uint8_option() -> None:
    frame = _frame()
    a, _ = prepare_batch(frame, DETECTOR_SPECS["rf-detr-s"], REGIONS)
    b, _ = prepare_batch(frame, DETECTOR_SPECS["rf-detr-s"], REGIONS, layout="nchw_f32")
    assert a.dtype == np.float32 and np.array_equal(a, b)
