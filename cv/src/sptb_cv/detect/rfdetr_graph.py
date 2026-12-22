"""RF-DETR ONNX graph surgery (T38 phase 2b): put the preprocessing inside the graph, optionally in fp16.

`export` of RF-DETR gives `input float32 [batch, 3, 512, 512]` = RGB, resized, `/255`, ImageNet mean/std. On the CPU this
was ~155 ms/frame for 8 tiles (resize + float32 passes in NumPy). `wrap_uint8_nhwc_input` rewires an exported model so
that it takes the raw crop instead: `images uint8 [batch, H, W, 3]` BGR (same layout as the YOLOX dynamic-batch model),
with H and W free; cast, BGR->RGB, transpose, bilinear resize to the model size, `/255` and mean/std run on the GPU.
Needs the `onnx` package (training/export venv only); the runtime never imports this module.

The arithmetic is the same as `onnx_detector.preprocess_rfdetr` (`cv2.resize(INTER_LINEAR)` on the uint8 RGB image, then
`(x / 255 - mean) / std`) except that the resize is done in float32 (ONNX Resize, `half_pixel`, no anti-aliasing: the same
sampling grid as OpenCV's INTER_LINEAR) instead of 8-bit fixed point, so pixels differ by at most about one grey level.
"""

from __future__ import annotations

from collections.abc import Sequence
from typing import Any

import numpy as np

IMAGENET_MEAN = (0.485, 0.456, 0.406)
IMAGENET_STD = (0.229, 0.224, 0.225)
PRE_PREFIX = "sptb_pre/"
UINT8_INPUT_NAME = "images"


def _preprocess_nodes(onnx_mod: Any, in_name: str, out_name: str, size: tuple[int, int]) -> tuple[list[Any], list[Any]]:
    """Nodes and initializers of the preprocessing chain `in_name` (uint8 NHWC BGR) -> `out_name` (float NCHW)."""
    h, helper, numpy_helper = size[0], onnx_mod.helper, onnx_mod.numpy_helper
    w = size[1]
    p = PRE_PREFIX
    inits = [
        numpy_helper.from_array(np.array([2, 1, 0], dtype=np.int64), p + "rgb_idx"),
        numpy_helper.from_array(np.array([0], dtype=np.int64), p + "s0"),
        numpy_helper.from_array(np.array([2], dtype=np.int64), p + "s2"),
        numpy_helper.from_array(np.array([h, w], dtype=np.int64), p + "hw"),
        numpy_helper.from_array(np.array(255.0, dtype=np.float32), p + "k255"),
        numpy_helper.from_array(np.array(IMAGENET_MEAN, dtype=np.float32).reshape(1, 3, 1, 1), p + "mean"),
        numpy_helper.from_array(np.array(IMAGENET_STD, dtype=np.float32).reshape(1, 3, 1, 1), p + "std"),
    ]
    n = [
        helper.make_node("Cast", [in_name], [p + "f"], name=p + "cast", to=onnx_mod.TensorProto.FLOAT),
        helper.make_node("Gather", [p + "f", p + "rgb_idx"], [p + "rgb"], name=p + "bgr2rgb", axis=3),
        helper.make_node("Transpose", [p + "rgb"], [p + "nchw"], name=p + "nchw", perm=[0, 3, 1, 2]),
        helper.make_node("Shape", [p + "nchw"], [p + "shape"], name=p + "shape"),
        helper.make_node("Slice", [p + "shape", p + "s0", p + "s2"], [p + "nc"], name=p + "slice_nc"),
        helper.make_node("Concat", [p + "nc", p + "hw"], [p + "sizes"], name=p + "sizes", axis=0),
        helper.make_node(
            "Resize", [p + "nchw", "", "", p + "sizes"], [p + "resized"], name=p + "resize",
            mode="linear", coordinate_transformation_mode="half_pixel",
        ),
        helper.make_node("Div", [p + "resized", p + "k255"], [p + "unit"], name=p + "div255"),
        helper.make_node("Sub", [p + "unit", p + "mean"], [p + "centred"], name=p + "sub_mean"),
        helper.make_node("Div", [p + "centred", p + "std"], [out_name], name=p + "div_std"),
    ]
    return n, inits


def wrap_uint8_nhwc_input(model: Any, size: tuple[int, int] = (512, 512), input_name: str = UINT8_INPUT_NAME) -> Any:
    """Return a copy of an RF-DETR ONNX model whose input is `uint8 [batch, H, W, 3]` BGR (H, W free).

    The model must have one input `[batch, 3, size_h, size_w]` float32; its consumers are left untouched (the chain
    ends in a tensor of the old input name).
    """
    import onnx

    out = onnx.ModelProto()
    out.CopyFrom(model)
    g = out.graph
    if len(g.input) != 1:
        raise ValueError(f"expected one graph input, found {[i.name for i in g.input]}")
    old = g.input[0]
    dims = [d.dim_value or d.dim_param for d in old.type.tensor_type.shape.dim]
    if len(dims) != 4 or dims[1] != 3 or old.type.tensor_type.elem_type != onnx.TensorProto.FLOAT:
        raise ValueError(f"expected a float32 [batch, 3, H, W] input, found {old.name} {dims}")
    if tuple(dims[2:]) != tuple(size):
        raise ValueError(f"model input is {dims[2:]}, expected {list(size)}")
    batch_dim = dims[0]
    old_name = old.name
    pre_nodes, pre_inits = _preprocess_nodes(onnx, input_name, old_name, size)
    new_input = onnx.helper.make_tensor_value_info(input_name, onnx.TensorProto.UINT8, [batch_dim, "height", "width", 3])
    del g.input[:]
    g.input.append(new_input)
    nodes = pre_nodes + list(g.node)
    del g.node[:]
    g.node.extend(_topological_order(nodes, [input_name] + [i.name for i in g.initializer] + [i.name for i in pre_inits]))
    g.initializer.extend(pre_inits)
    onnx.checker.check_model(out)
    return out


def _topological_order(nodes: list[Any], available: list[str]) -> list[Any]:
    """Stable topological order (the fp16 converter appends its input cast after the nodes that use it)."""
    known = set(available) | {""}
    pending = list(nodes)
    ordered: list[Any] = []
    while pending:
        rest = []
        for n in pending:
            if all(i in known for i in n.input):
                ordered.append(n)
                known.update(n.output)
            else:
                rest.append(n)
        if len(rest) == len(pending):
            raise ValueError(f"graph is not a DAG or has an undefined input: {[n.name for n in rest[:3]]}")
        pending = rest
    return ordered


def preprocessing_only_model(size: tuple[int, int] = (512, 512)) -> Any:
    """The preprocessing chain alone: `images uint8 [batch, H, W, 3]` -> `dets float32 [batch, 3, h, w]`.

    Running it on real tiles gives the exact tensor the wrapped model hands to its body, which is what a PyTorch
    reference needs to be fed to compare the *body* of an export without the input-pipeline difference to OpenCV.
    """
    import onnx

    inp = onnx.helper.make_tensor_value_info("input", onnx.TensorProto.FLOAT, ["batch", 3, size[0], size[1]])
    out = onnx.helper.make_tensor_value_info("dets", onnx.TensorProto.FLOAT, ["batch", 3, size[0], size[1]])
    graph = onnx.helper.make_graph([onnx.helper.make_node("Identity", ["input"], ["dets"], name="body")], "pre", [inp], [out])
    model = onnx.helper.make_model(graph, opset_imports=[onnx.helper.make_opsetid("", 17)])
    model.ir_version = 8
    return wrap_uint8_nhwc_input(model, size)


def to_float16(model: Any, op_block_list: Sequence[str] = ()) -> Any:
    """fp16 copy of `model` with float32 inputs and outputs (casts at the boundary).

    Uses onnxruntime's converter (`onnxruntime.transformers.float16`, MIT). Convert the *body* first and wrap it
    with `wrap_uint8_nhwc_input` afterwards: the preprocessing chain then stays float32 and the only float32 -> float16
    cast sits right behind it. (Blocking the chain's nodes inside the converter leaves a cast pair around every one.)
    `op_block_list` names op types that stay float32 on top of the converter's own default list (mixed precision).
    """
    from onnxruntime.transformers.float16 import DEFAULT_OP_BLOCK_LIST, convert_float_to_float16

    blocked = list(DEFAULT_OP_BLOCK_LIST) + [o for o in op_block_list if o not in DEFAULT_OP_BLOCK_LIST]
    return convert_float_to_float16(model, keep_io_types=True, op_block_list=blocked)


def numpy_reference_preprocess(bgr_u8: np.ndarray, size: tuple[int, int] = (512, 512)) -> np.ndarray:
    """The same chain in NumPy/OpenCV for one uint8 BGR crop (`preprocess_rfdetr`), shape `(1, 3, H, W)`."""
    from sptb_cv.detect.onnx_detector import preprocess_rfdetr

    return preprocess_rfdetr(bgr_u8, size[0], size[1])
