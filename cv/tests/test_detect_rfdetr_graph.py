"""T38 phase 2b: RF-DETR preprocessing inside the ONNX graph (uint8 BGR crops in, same tensor as `preprocess_rfdetr` out).

Needs the `onnx` package (export venv `cv/.venv-cuda`); skipped in the runtime venv, which has no `onnx`.
"""

from __future__ import annotations

import numpy as np
import pytest

onnx = pytest.importorskip("onnx")
ort = pytest.importorskip("onnxruntime")

from sptb_cv.detect import rfdetr_graph as rg  # noqa: E402
from sptb_cv.detect.onnx_detector import preprocess_rfdetr  # noqa: E402


def _identity_model(size=(512, 512)):
    """`input [batch, 3, H, W]` -> `dets` (Identity): the output is exactly what the model body would receive."""
    inp = onnx.helper.make_tensor_value_info("input", onnx.TensorProto.FLOAT, ["batch", 3, size[0], size[1]])
    out = onnx.helper.make_tensor_value_info("dets", onnx.TensorProto.FLOAT, ["batch", 3, size[0], size[1]])
    node = onnx.helper.make_node("Identity", ["input"], ["dets"], name="body")
    graph = onnx.helper.make_graph([node], "g", [inp], [out])
    model = onnx.helper.make_model(graph, opset_imports=[onnx.helper.make_opsetid("", 17)])
    model.ir_version = 8
    return model


def _run(model, x):
    sess = ort.InferenceSession(model.SerializeToString(), providers=["CPUExecutionProvider"])
    return sess.run(None, {sess.get_inputs()[0].name: x})[0]


def _crops(shape, n=2, seed=0):
    rng = np.random.default_rng(seed)
    # smooth + noisy so resampling differences would show
    base = rng.integers(0, 256, size=(n, shape[0] // 8 + 1, shape[1] // 8 + 1, 3)).astype(np.float32)
    import cv2

    return np.stack([np.clip(cv2.resize(b, (shape[1], shape[0]), interpolation=cv2.INTER_CUBIC), 0, 255).astype(np.uint8) for b in base])


def test_wrapped_model_takes_uint8_nhwc_with_free_height_and_width():
    wrapped = rg.wrap_uint8_nhwc_input(_identity_model())
    inp = wrapped.graph.input[0]
    assert inp.name == "images" and inp.type.tensor_type.elem_type == onnx.TensorProto.UINT8
    dims = [d.dim_param or d.dim_value for d in inp.type.tensor_type.shape.dim]
    assert dims == ["batch", "height", "width", 3]
    pre = [n.name for n in wrapped.graph.node if n.name.startswith(rg.PRE_PREFIX)]
    assert [n.name for n in wrapped.graph.node][: len(pre)] == pre and pre  # the chain comes first
    assert [n.name for n in wrapped.graph.node][-1] == "body"


@pytest.mark.parametrize("shape", [(779, 608), (570, 570), (512, 512), (300, 700)])
def test_graph_preprocessing_matches_numpy_preprocessing(shape):
    crops = _crops(shape)
    got = _run(rg.wrap_uint8_nhwc_input(_identity_model()), crops)
    ref = np.concatenate([preprocess_rfdetr(c, 512, 512) for c in crops], axis=0)
    assert got.shape == ref.shape == (2, 3, 512, 512) and got.dtype == np.float32
    # cv2 resizes 8-bit and rounds back to uint8, the graph stays in float32: up to one grey level (1 / (255 * 0.224) = 0.018)
    # apart, and about 0.25 grey level (0.0046) on average for noisy test crops
    assert np.abs(got - ref).max() < 0.02
    assert np.abs(got - ref).mean() < 0.007


def test_graph_preprocessing_swaps_bgr_to_rgb_and_applies_mean_std():
    crop = np.zeros((1, 512, 512, 3), dtype=np.uint8)
    crop[..., 0] = 255  # blue in BGR
    got = _run(rg.wrap_uint8_nhwc_input(_identity_model()), crop)
    mean, std = np.array(rg.IMAGENET_MEAN), np.array(rg.IMAGENET_STD)
    np.testing.assert_allclose(got[0, 2, 7, 7], (1.0 - mean[2]) / std[2], rtol=1e-6)  # blue lands in the RGB channel 2
    np.testing.assert_allclose(got[0, 0, 7, 7], (0.0 - mean[0]) / std[0], rtol=1e-6)


def test_wrap_rejects_models_that_are_not_float_batch_3_hw():
    bad = _identity_model((384, 384))
    with pytest.raises(ValueError):
        rg.wrap_uint8_nhwc_input(bad, size=(512, 512))


def test_fp16_body_wrapped_keeps_float32_io_and_float32_preprocessing():
    wrapped32 = rg.wrap_uint8_nhwc_input(_identity_model())
    half = rg.wrap_uint8_nhwc_input(rg.to_float16(_identity_model()))  # convert the body first, wrap afterwards
    assert half.graph.input[0].type.tensor_type.elem_type == onnx.TensorProto.UINT8
    assert half.graph.output[0].type.tensor_type.elem_type == onnx.TensorProto.FLOAT
    # the only float32 -> float16 cast sits right after the preprocessing chain (its last node writes "input")
    to_half = [n for n in half.graph.node
               if n.op_type == "Cast" and any(a.name == "to" and a.i == onnx.TensorProto.FLOAT16 for a in n.attribute)]
    assert [n.input[0] for n in to_half] == ["input"]
    crops = _crops((570, 570))
    np.testing.assert_allclose(_run(half, crops), _run(wrapped32, crops), atol=5e-3)  # body is an Identity in fp16: rounding only
