"""T38 phase 2a: class map (player/referee) for RF-DETR person detectors, multi-class decode and export helpers."""

from __future__ import annotations

import numpy as np
import pytest

from sptb_cv.detect import onnx_detector as od
from sptb_cv.detect.batched import TileDetector
from sptb_cv.detect.cache import (
    load_detections_parquet,
    load_detections_parquet_classes,
    save_detections_parquet,
)
from sptb_cv.train import person_export as px


def _logits_boxes(rows, n_cols=3, n_q=6):
    """rows: [(query, column, prob, (cx, cy, w, h))] -> (boxes (Q,4), logits (Q,C)) with everything else near 0."""
    boxes = np.tile(np.array([[0.5, 0.5, 0.1, 0.2]], dtype=np.float32), (n_q, 1))
    logits = np.full((n_q, n_cols), -8.0, dtype=np.float32)
    for q, c, p, box in rows:
        logits[q, c] = np.log(p / (1.0 - p))
        boxes[q] = box
    return boxes, logits


def test_existing_single_class_decode_is_unchanged_by_the_multiclass_core():
    boxes, logits = _logits_boxes([(0, 1, 0.9, (0.25, 0.5, 0.1, 0.2)), (1, 1, 0.3, (0.75, 0.5, 0.1, 0.2)),
                                   (2, 0, 0.95, (0.5, 0.5, 0.1, 0.2))])
    xyxy, scores = od.decode_rfdetr(boxes, logits, 1000, 500, score_threshold=0.2, person_class_id=1)
    assert xyxy.shape == (2, 4) and list(np.round(scores, 3)) == [0.9, 0.3]
    assert xyxy[0].tolist() == pytest.approx([200.0, 200.0, 300.0, 300.0])


def test_multiclass_decode_returns_class_per_box_and_player_subset_equals_single_class_decode():
    boxes, logits = _logits_boxes([(0, 0, 0.9, (0.25, 0.5, 0.1, 0.2)), (1, 1, 0.8, (0.75, 0.5, 0.1, 0.2)),
                                   (2, 0, 0.4, (0.5, 0.5, 0.1, 0.2)), (3, 2, 0.99, (0.1, 0.1, 0.1, 0.1))])
    xyxy, scores, cls = od.decode_rfdetr_classes(boxes, logits, 1000, 500, score_threshold=0.2, class_ids=(0, 1))
    assert sorted(cls.tolist()) == [0, 0, 1]  # column 2 (not a class) is dropped
    only0 = od.decode_rfdetr(boxes, logits, 1000, 500, score_threshold=0.2, person_class_id=0)
    m = cls == 0
    assert np.array_equal(xyxy[m], only0[0]) and np.array_equal(scores[m], only0[1])


def test_multiclass_decode_empty_result_has_three_empty_arrays():
    boxes, logits = _logits_boxes([])
    xyxy, scores, cls = od.decode_rfdetr_classes(boxes, logits, 100, 100, 0.5, (0, 1))
    assert xyxy.shape == (0, 4) and scores.shape == (0,) and cls.shape == (0,) and cls.dtype == np.int64


def test_t38_spec_registered_with_player_referee_class_map_and_existing_specs_unchanged():
    spec = od.DETECTOR_SPECS["person-rfdetr-s-t38"]
    assert spec.family == "rfdetr" and (spec.input_height, spec.input_width) == (512, 512)
    assert dict(spec.class_map) == {0: "player", 1: "referee"} and spec.person_class_id == 0
    for name in ("rf-detr-n", "rf-detr-s", "rf-detr-m", "yolox-s", "yolox-m"):
        assert od.DETECTOR_SPECS[name].class_map == ()
    assert od.DETECTOR_SPECS["rf-detr-s"].person_class_id == 1 and od.DETECTOR_SPECS["yolox-m"].person_class_id == 0


class _FakeSession:
    def __init__(self, boxes, logits):
        self._o = (boxes[None], logits[None])

    class _I:
        name = "input"
        type = "tensor(float)"

    class _O:
        def __init__(self, name):
            self.name = name

    def get_inputs(self):
        return [self._I()]

    def get_outputs(self):
        return [self._O("dets"), self._O("labels")]

    def run(self, _names, feed):
        n = next(iter(feed.values())).shape[0]
        return [np.repeat(self._o[0], n, axis=0), np.repeat(self._o[1], n, axis=0)]


def test_tile_detector_run_classes_matches_run_for_one_class_and_nms_is_per_class():
    boxes, logits = _logits_boxes([(0, 0, 0.9, (0.25, 0.5, 0.1, 0.2)), (1, 1, 0.8, (0.25, 0.5, 0.1, 0.2))])
    spec = od.DETECTOR_SPECS["person-rfdetr-s-t38"]
    det = TileDetector(_FakeSession(boxes, logits), spec, [(0, 0, 1000, 500)], 1, 0.2)
    batch = np.zeros((1, 3, 512, 512), dtype=np.float32)
    metas = [(0, 0, 1000, 500, 1.0)]
    b, s, c = det.run_classes(batch, metas)
    # same box under two classes: per-class NMS keeps both (a player box and a referee box)
    assert sorted(c.tolist()) == [0, 1] and len(b) == 2 and s[0] >= s[1]
    b1, s1 = det.run(batch, metas)  # the plain path keeps the player class only
    assert len(b1) == 1 and np.array_equal(b1[0], b[c == 0][0])

    spec_plain = od.DETECTOR_SPECS["rf-detr-s"]
    boxes2, logits2 = _logits_boxes([(0, 1, 0.9, (0.25, 0.5, 0.1, 0.2))], n_cols=91)
    det2 = TileDetector(_FakeSession(boxes2, logits2), spec_plain, [(0, 0, 1000, 500)], 1, 0.2)
    b2, s2, c2 = det2.run_classes(batch, metas)
    pb, ps = det2.run(batch, metas)
    assert np.array_equal(b2, pb) and np.array_equal(s2, ps) and c2.tolist() == [1]


def test_parquet_cache_roundtrip_keeps_class_ids_and_stays_compatible(tmp_path):
    dets = {0: (np.array([[1, 2, 3, 4], [5, 6, 7, 8]], dtype=float), np.array([0.9, 0.8]))}
    p = tmp_path / "a.parquet"
    save_detections_parquet(p, dets, {"k": 1}, person_class_id=1, class_ids_by_frame={0: np.array([0, 1])})
    got = load_detections_parquet_classes(p)[0]
    boxes, scores, cls = got
    assert cls.tolist() == [0, 1] and np.allclose(boxes, [[1, 2, 3, 4], [5, 6, 7, 8]], atol=1e-4)
    plain, _ = load_detections_parquet(p)  # old loader still works
    assert len(plain[0][0]) == 2
    q = tmp_path / "b.parquet"
    save_detections_parquet(q, dets, {}, person_class_id=7)  # old call: uniform class id
    assert load_detections_parquet_classes(q)[0][2].tolist() == [7, 7]


def test_class_names_from_checkpoint_dict_and_namespace_forms():
    assert px.class_names_from_checkpoint({"args": {"class_names": ["player", "referee"]}}) == ["player", "referee"]

    class NS:
        class_names = ["player", "referee"]

    assert px.class_names_from_checkpoint({"args": NS()}) == ["player", "referee"]
    assert px.class_names_from_checkpoint({"args": {}}) is None
    assert px.class_names_from_checkpoint({}) is None


def test_head_columns_from_state_dict_shape():
    class T:  # stand-in for a tensor: only .shape is read
        def __init__(self, *shape):
            self.shape = shape

    sd = {"class_embed.weight": T(3, 256), "other": T(5)}
    assert px.head_columns({"model": sd}) == 3
    assert px.head_columns({"model": {"model.class_embed.weight": T(91, 256)}}) == 91
    assert px.head_columns({"model": {"x": T(1)}}) is None


def test_build_class_map_positions_and_validation():
    assert px.build_class_map(["player", "referee"], 3) == {0: "player", 1: "referee"}
    assert px.build_class_map(["", "player", "referee"], 4) == {1: "player", 2: "referee"}
    with pytest.raises(ValueError):
        px.build_class_map(["player", "referee"], 2)  # no spare column: unknown layout
    with pytest.raises(ValueError):
        px.build_class_map(["player", "referee"], 5)


def test_expected_map_must_match_the_spec():
    px.require_spec_map({0: "player", 1: "referee"}, od.DETECTOR_SPECS["person-rfdetr-s-t38"])
    with pytest.raises(ValueError):
        px.require_spec_map({0: "referee", 1: "player"}, od.DETECTOR_SPECS["person-rfdetr-s-t38"])


def test_infer_class_columns_from_ground_truth_boxes():
    # 2 tiles, 4 queries, 3 columns. Query 0 sits on the player GT and fires on column 0, query 1 on the referee GT / column 1.
    n_q = 4
    boxes = np.zeros((2, n_q, 4), dtype=np.float32)
    logits = np.full((2, n_q, 3), -6.0, dtype=np.float32)
    for t in range(2):
        boxes[t, 0] = (0.25, 0.5, 0.1, 0.2)
        logits[t, 0, 0] = 4.0
        boxes[t, 1] = (0.75, 0.5, 0.1, 0.2)
        logits[t, 1, 1] = 4.0
        boxes[t, 2:] = (0.5, 0.9, 0.05, 0.05)
    gt = [  # per tile: [(name, normalised xyxy)]
        [("player", (0.2, 0.4, 0.3, 0.6)), ("referee", (0.7, 0.4, 0.8, 0.6))],
        [("player", (0.2, 0.4, 0.3, 0.6))],
    ]
    got = px.infer_class_columns(boxes, logits, gt, min_iou=0.5)
    assert got["player"]["column"] == 0 and got["player"]["n"] == 2 and got["player"]["share"] == 1.0
    assert got["referee"]["column"] == 1 and got["referee"]["n"] == 1


def test_registry_entry_has_placeholders_and_provenance():
    entry = px.registry_entry(
        name="person-rfdetr-s-t38", class_map={0: "player", 1: "referee"}, base_sha="d" * 64, packages={"rfdetr": "1.12.1"},
        opset=17, dynamic_batch=True, labels_sha="e" * 64, bundle_sha="f" * 64,
    )
    assert entry["name"] == "person-rfdetr-s-t38" and entry["weights_license"] == "Apache-2.0"
    assert entry["source_sha256"] == "<CHECKPOINT_SHA256>" and entry["onnx_sha256_local"] == "<ONNX_SHA256>"
    assert entry["class_map"] == {"0": "player", "1": "referee"}
    assert entry["base_source_sha256"] == "d" * 64 and "AI" in entry["training_data"]
    assert entry["export"]["dynamic_batch"] is True


def test_parity_on_confident_queries_ignores_order_of_unconfident_ties():
    import numpy as np

    rng = np.random.default_rng(0)
    boxes_a = rng.uniform(0.1, 0.9, (2, 6, 4))
    logits_a = np.full((2, 6, 3), -6.0)
    logits_a[0, 1, 0] = 2.0
    logits_a[0, 4, 1] = 1.0
    logits_a[1, 2, 0] = 3.0
    boxes_b = boxes_a.copy()
    logits_b = logits_a.copy()
    # unconfident queries come out in another order / with other values: must not matter
    boxes_b[:, [0, 3, 5]] = boxes_b[:, [5, 0, 3]] + 0.3
    logits_b[:, [0, 3, 5]] = -5.5
    got = px.parity_on_confident(boxes_a, logits_a, boxes_b, logits_b, min_prob=0.1)
    assert got["n_compared"] == 3 and got["max_box_diff"] < 1e-9 and got["max_logit_diff"] < 1e-9 and got["unmatched"] == 0
    # a confident query moved elsewhere in the output is still matched by its box
    boxes_b2, logits_b2 = boxes_a.copy(), logits_a.copy()
    boxes_b2[0, [1, 2]] = boxes_a[0, [2, 1]]
    logits_b2[0, [1, 2]] = logits_a[0, [2, 1]]
    assert px.parity_on_confident(boxes_a, logits_a, boxes_b2, logits_b2, 0.1)["max_box_diff"] < 1e-9
    # a confident query that is wrong in B is reported
    logits_b3 = logits_b.copy()
    logits_b3[0, 1, 0] = 0.5
    assert px.parity_on_confident(boxes_a, logits_a, boxes_b, logits_b3, 0.1)["max_logit_diff"] == pytest.approx(1.5)
    # a confident query missing from B is counted as unmatched
    logits_b4 = logits_b.copy()
    logits_b4[1, 2, 0] = -6.0
    assert px.parity_on_confident(boxes_a, logits_a, boxes_b, logits_b4, 0.1)["unmatched"] == 1


def _two_tile_outputs():
    import numpy as np

    rng = np.random.default_rng(1)
    boxes = rng.uniform(0.1, 0.9, (2, 6, 4))
    logits = np.full((2, 6, 3), -6.0)
    logits[0, 1, 0] = 2.0
    logits[0, 4, 1] = 1.0
    logits[1, 2, 0] = 3.0
    return boxes, logits


def test_parity_checks_both_directions_a_confident_query_only_in_b_is_unmatched():
    boxes_a, logits_a = _two_tile_outputs()
    boxes_b, logits_b = boxes_a.copy(), logits_a.copy()
    logits_b[1, 5, 0] = 2.5  # B reports a confident box that A does not have
    got = px.parity_on_confident(boxes_a, logits_a, boxes_b, logits_b, min_prob=0.1)
    assert got["unmatched_a"] == 0 and got["unmatched_b"] == 1 and got["unmatched"] == 1
    assert got["n_a"] == 3 and got["n_b"] == 4


def test_parity_pairing_is_one_to_one_two_a_queries_cannot_share_one_b_query():
    import numpy as np

    boxes_a = np.zeros((1, 4, 4))
    boxes_a[0, 0] = boxes_a[0, 1] = [0.5, 0.5, 0.2, 0.2]  # duplicate confident query in A
    logits_a = np.full((1, 4, 3), -6.0)
    logits_a[0, 0, 0] = logits_a[0, 1, 0] = 2.0
    boxes_b, logits_b = boxes_a.copy(), np.full((1, 4, 3), -6.0)
    logits_b[0, 0, 0] = 2.0  # only one such box in B
    got = px.parity_on_confident(boxes_a, logits_a, boxes_b, logits_b, min_prob=0.1)
    assert got["n_a"] == 2 and got["n_b"] == 1 and got["n_pairs"] == 1
    assert got["unmatched_a"] == 1 and got["unmatched_b"] == 0


def test_parity_partner_floor_lets_a_borderline_query_pair_with_a_slightly_weaker_partner():
    import numpy as np

    boxes_a = np.zeros((1, 3, 4))
    boxes_a[0, 0] = [0.5, 0.5, 0.2, 0.2]
    logits_a = np.full((1, 3, 3), -6.0)
    logits_a[0, 0, 0] = -1.8  # probability 0.14, confident for min_prob 0.1
    boxes_b, logits_b = boxes_a.copy(), np.full((1, 3, 3), -6.0)
    logits_b[0, 0, 0] = -2.6  # probability 0.07: under min_prob, a legitimate fp16 wobble
    strict = px.parity_on_confident(boxes_a, logits_a, boxes_b, logits_b, min_prob=0.1)
    assert strict["unmatched_a"] == 1
    soft = px.parity_on_confident(boxes_a, logits_a, boxes_b, logits_b, min_prob=0.1, partner_min_prob=0.05)
    assert soft["unmatched"] == 0 and soft["n_pairs"] == 1 and soft["max_logit_diff"] == pytest.approx(0.8)


def test_registry_entry_can_point_the_dynamic_batch_variant_at_another_file_with_its_input_description():
    entry = px.registry_entry(
        name="person-rfdetr-s-t38", class_map={0: "player", 1: "referee"}, base_sha="d" * 64, packages={"rfdetr": "1.12.1"},
        opset=17, dynamic_batch=True, labels_sha="e" * 64, bundle_sha="f" * 64,
        dynamic_variant={"onnx_filename": "person-rfdetr-s-t38-u8fp16.onnx", "input": "images uint8 [batch, H, W, 3] BGR",
                         "precision": "fp16 body, float32 inputs/outputs of the body"},
    )
    assert entry["onnx_filename"] == "person-rfdetr-s-t38.onnx"  # the float32-input file stays the static/top-level one
    dyn = entry["dynamic_batch"]
    assert dyn["onnx_filename"] == "person-rfdetr-s-t38-u8fp16.onnx" and dyn["onnx_sha256_local"] == "<ONNX_SHA256_U8FP16>"
    assert dyn["export"]["input"].startswith("images uint8") and "fp16" in dyn["export"]["precision"]
    # without dynamic_variant the entry is what phase 2a wrote
    plain = px.registry_entry("person-rfdetr-s-t38", {0: "player"}, "d" * 64, {}, 17, True, "e" * 64, "f" * 64)
    assert plain["dynamic_batch"]["onnx_filename"] == "person-rfdetr-s-t38.onnx" and plain["dynamic_batch"]["onnx_sha256_local"] == "<ONNX_SHA256>"


def test_gate_preprocess_equivalence_allows_about_one_grey_level():
    assert px.gate_preprocess(max_abs=0.0132, mean_abs=0.0036) == []
    assert px.gate_preprocess(max_abs=0.05, mean_abs=0.0036)  # a shifted / mis-ordered resize shows up here
    assert px.gate_preprocess(max_abs=0.0132, mean_abs=0.02)


def test_gate_body_fp32_is_strict_and_counts_both_directions():
    ok = {"unmatched_a": 0, "unmatched_b": 0, "max_box_diff": 3e-5, "max_logit_diff": 6e-3}
    assert px.gate_body(ok, "fp32") == []
    assert px.gate_body({**ok, "unmatched_b": 1}, "fp32")
    assert px.gate_body({**ok, "max_box_diff": 2e-3}, "fp32")
    assert px.gate_body({**ok, "max_logit_diff": 0.5}, "fp32")


def test_gate_body_fp16_needs_two_views_and_tolerates_half_precision_wobble_only():
    loose = {"unmatched_a": 0, "unmatched_b": 0, "max_box_diff": 0.0035, "max_logit_diff": 0.83}
    confident = {"unmatched_a": 0, "unmatched_b": 0, "max_box_diff": 0.0007, "max_logit_diff": 0.28}
    assert px.gate_body(loose, "fp16", confident) == []
    assert px.gate_body({**loose, "unmatched_a": 1}, "fp16", confident)
    assert px.gate_body(loose, "fp16", {**confident, "max_logit_diff": 0.9})  # a confident box must stay put
    assert px.gate_body(loose, "fp16", {**confident, "unmatched_b": 1})
    with pytest.raises(ValueError):
        px.gate_body(loose, "fp16")  # fp16 needs the second (confident) view
    with pytest.raises(ValueError):
        px.gate_body(loose, "int8")
