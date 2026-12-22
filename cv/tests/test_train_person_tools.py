"""T38 phase 2a: the eval report and the exporter's input checks (cv/tools/t38_eval.py, cv/tools/t38_export_onnx.py)."""

from __future__ import annotations

import importlib.util
import json
from pathlib import Path

import cv2
import numpy as np
import pytest

from sptb_cv import paths
from sptb_cv.detect.onnx_detector import DETECTOR_SPECS

TOOLS = paths.get_repo_root() / "cv" / "tools"


def _load(name: str):
    spec = importlib.util.spec_from_file_location(name, TOOLS / f"{name}.py")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


@pytest.fixture(scope="module")
def ev():
    return _load("t38_eval")


@pytest.fixture(scope="module")
def ex():
    return _load("t38_export_onnx")


def test_class_sets_for_single_class_and_two_class_specs(ev):
    assert ev.class_sets(DETECTOR_SPECS["yolox-m"]) == {"player": (0,), "all": (0,)}
    assert ev.class_sets(DETECTOR_SPECS["rf-detr-s"]) == {"player": (1,), "all": (1,)}
    assert ev.class_sets(DETECTOR_SPECS["person-rfdetr-s-t38"]) == {"player": (0,), "all": (0, 1)}


def _clip_block(f1_05, f1_075, hota, ms=None):
    def lvl(f1):
        return {"thr_0.75": {"f1": f1, "precision": f1, "recall": f1, "tp": 1, "fp": 0, "fn": 0, "n_gt": 1}}

    player = {"iou_0.5": lvl(f1_05), "iou_0.75": lvl(f1_075),
              "best_f1_threshold_optimistic": {"iou_0.5": {"threshold": 0.75, "f1": f1_05}, "iou_0.75": {"threshold": 0.75, "f1": f1_075}}}
    scope = {"player": player, "all": player}
    sc = {"hota": hota, "idf1": 0.3, "idsw": 7, "deta": 0.5, "assa": 0.2, "mota": 0.1}
    block = {"frames": 10, "frame_count": 10, "dets_source": {"source": "T03 cache"},
             "detections": {"all_frame": scope, "in_pitch": scope},
             "tracking": {"bytetrack": {"scores": {"all_frame": sc, "in_pitch": sc}},
                          "v2": {"scores": {"all_frame": sc, "in_pitch": sc}}}}
    if ms is not None:
        block["speed"] = {"ms_per_frame": ms, "prepare_ms": 1, "infer_ms": 1, "decode_ms": 1, "tiles": 8, "batch_size": 8, "variant": "static"}
    return block


def test_clip_numbers_reads_the_headline_values(ev):
    n = ev.clip_numbers(_clip_block(0.8, 0.6, 0.4, 100.0))
    assert n == {"f1_05": 0.8, "f1_075": 0.6, "hota_bytetrack": 0.4, "ms_per_frame": 100.0}
    assert ev.clip_numbers(_clip_block(0.8, 0.6, 0.4))["ms_per_frame"] is None


def test_report_has_thai_sections_acceptance_numbers_and_prefers_head_to_head_speed(ev, tmp_path, monkeypatch):
    monkeypatch.setattr(ev, "REPORT_DIR", tmp_path)
    for model, f1, hota in (("yolox-m", 0.80, 0.40), ("person-rfdetr-s-t38", 0.85, 0.40)):
        (tmp_path / "runA").mkdir(exist_ok=True)
        (tmp_path / "runA" / f"model_{model}.json").write_text(json.dumps(
            {"model": model, "clips": {"117093": _clip_block(f1, 0.6 if model == "yolox-m" else 0.65, hota, 50.0)}}), encoding="utf-8")
    (tmp_path / "runA" / "speed.json").write_text(json.dumps({"clips": {"117093": {
        "yolox-m": {"ms_per_frame_median": 100.0, "ms_per_frame_mean": 101.0, "ms_p10": 90, "ms_p90": 110, "prepare_ms": 1.0,
                    "infer_ms": 1.0, "decode_ms": 1.0, "tiles": 8, "batch_size": 8, "variant": "dynamic_batch"},
        "person-rfdetr-s-t38": {"ms_per_frame_median": 140.0, "ms_per_frame_mean": 141.0, "ms_p10": 130, "ms_p90": 150,
                                "prepare_ms": 1.0, "infer_ms": 1.0, "decode_ms": 1.0, "tiles": 8, "batch_size": 8, "variant": "static"}}}}),
        encoding="utf-8")
    class A:
        tag, src, base, new = "final", ["runA"], "yolox-m", "person-rfdetr-s-t38"

    assert ev.cmd_report(A) == 0
    text = (tmp_path / "final" / "report.md").read_text(encoding="utf-8")
    assert "ป้ายที่ใช้เทรนโมเดลใหม่ **ติดโดย AI" in text and "ไม่ใช่การตัดสินว่างานผ่าน" in text
    data = json.loads((tmp_path / "final" / "results.json").read_text(encoding="utf-8"))
    acc = data["acceptance_numbers"]["variants"]["B_both_at_0.75"]
    assert acc["criterion_2"]["ok"] is True and acc["criterion_3"]["ok"] is True
    assert acc["criterion_4"]["ok"] is False  # 140 / 100 = 1.4 > 1.3 with the head-to-head median, not the per-run 50 vs 50


def test_exporter_checks_the_checkpoint_hash_against_train_summary(ex, tmp_path):
    ckpt = tmp_path / "checkpoint_best_total.pth"
    ckpt.write_bytes(b"x")
    with pytest.raises(SystemExit):
        ex._expected_sha(ckpt, None, allow_unverified=False)  # no summary, no hash: refuse
    assert ex._expected_sha(ckpt, None, allow_unverified=True) is None
    assert ex._expected_sha(ckpt, "ABC", False) == "abc"
    (tmp_path / "train_summary.json").write_text(json.dumps({"files": {"checkpoint_best_total.pth": {"sha256": "DEF", "bytes": 1}}}))
    assert ex._expected_sha(ckpt, None, False) == "def"
    (tmp_path / "train_summary.json").write_text(json.dumps({"files": {"other.pth": {"sha256": "1", "bytes": 1}}}))
    with pytest.raises(SystemExit):
        ex._expected_sha(ckpt, None, False)


def test_exporter_reads_validation_tiles_with_normalised_ground_truth(ex, tmp_path):
    img = np.zeros((100, 200, 3), dtype=np.uint8)
    cv2.imwrite(str(tmp_path / "a.jpg"), img)
    coco = {"images": [{"id": 1, "file_name": "a.jpg"}, {"id": 2, "file_name": "no_labels.jpg"}],
            "categories": [{"id": 1, "name": "player"}, {"id": 2, "name": "referee"}],
            "annotations": [{"id": 1, "image_id": 1, "category_id": 1, "bbox": [20, 10, 40, 50]},
                            {"id": 2, "image_id": 1, "category_id": 2, "bbox": [100, 0, 20, 20]}]}
    (tmp_path / "_annotations.coco.json").write_text(json.dumps(coco))
    tiles = ex._val_tiles(5, tmp_path)
    assert len(tiles) == 1  # the image without boxes is skipped
    _, gts, name = tiles[0]
    assert name == "a.jpg" and gts[0][0] == "player" and gts[1][0] == "referee"
    assert gts[0][1] == pytest.approx((0.1, 0.1, 0.3, 0.6)) and gts[1][1] == pytest.approx((0.5, 0.0, 0.6, 0.2))


def test_registry_entry_written_for_review_has_the_spec_class_map(ex):
    entry = ex._entry(True)
    assert entry["class_map"] == {"0": "player", "1": "referee"}
    assert entry["name"] == "person-rfdetr-s-t38" and entry["source_sha256"] == "<CHECKPOINT_SHA256>"
    assert "dynamic_batch" in entry
    assert ex._entry(False).get("dynamic_batch") is None


def test_pick_threshold_takes_best_f1_and_the_higher_threshold_on_ties(ev):
    sweep = {"0.3": {"f1": 0.7}, "0.5": {"f1": 0.8}, "0.55": {"f1": 0.8}, "0.9": {"f1": 0.1}}
    assert ev.pick_threshold(sweep)["threshold"] == 0.55


def test_valthr_refuses_a_measurement_clip(ev):
    class A:
        clip, models, onnx, tag, device, stride, refresh = "117093", ["yolox-m"], None, "x", "dml", 10, False

    with pytest.raises(SystemExit):
        ev.cmd_valthr(A)
