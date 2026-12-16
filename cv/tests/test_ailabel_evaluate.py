"""T35a: evaluator on hand-computed synthetic cases (IoU, precision/recall, Cohen's kappa, landmark distance)."""

from __future__ import annotations

import json
import math
from pathlib import Path

import numpy as np
import pytest

pytest.importorskip("cv2")

from sptb_cv.ailabel import evaluate, packets, schema  # noqa: E402

W, H = 400, 200


def test_iou_hand_computed():
    assert evaluate.iou((0, 0, 10, 10), (0, 0, 10, 10)) == 1.0
    assert evaluate.iou((0, 0, 10, 10), (21, 0, 31, 10)) == 0.0
    # intersection 9*10 = 90, union 100 + 100 - 90 = 110
    assert evaluate.iou((20, 0, 30, 10), (21, 0, 31, 10)) == pytest.approx(90 / 110)
    # intersection 5*10 = 50, union 150
    assert evaluate.iou((0, 0, 10, 10), (5, 0, 15, 10)) == pytest.approx(1 / 3)


def test_match_boxes_greedy_one_to_one_threshold():
    gt = [(0, 0, 10, 10), (20, 0, 30, 10)]
    pred = [(21, 0, 31, 10), (0, 0, 10, 10), (50, 50, 60, 60), (0, 0, 10, 10)]
    m = evaluate.match_boxes(gt, pred, 0.5)
    assert sorted((g, p) for g, p, _ in m) == [(0, 1), (1, 0)]  # duplicate pred (index 3) is not matched twice
    assert evaluate.match_boxes([(0, 0, 10, 10)], [(5, 0, 15, 10)], 0.5) == []  # IoU 0.333 < 0.5


def test_precision_recall_hand_computed():
    # frame A: 2 GT; preds: exact, IoU 0.818, one false positive -> TP 2, FP 1, FN 0
    # frame B: 1 GT; one pred with IoU 0.333 -> TP 0, FP 1, FN 1
    per_frame = [
        ([(0, 0, 10, 10), (20, 0, 30, 10)], [(0, 0, 10, 10), (21, 0, 31, 10), (50, 50, 60, 60)]),
        ([(0, 0, 10, 10)], [(5, 0, 15, 10)]),
    ]
    r = evaluate.score_boxes(per_frame, 0.5)
    assert (r["tp"], r["fp"], r["fn"]) == (2, 2, 1)
    assert r["precision"] == pytest.approx(0.5)
    assert r["recall"] == pytest.approx(2 / 3)
    assert r["mean_iou"] == pytest.approx((1.0 + 90 / 110) / 2)
    assert r["f1"] == pytest.approx(2 * 2 / (2 * 2 + 2 + 1))  # 2TP / (2TP + FP + FN)
    empty = evaluate.score_boxes([([], [])], 0.5)
    assert empty["precision"] is None and empty["recall"] is None and empty["mean_iou"] is None


def test_cohen_kappa_hand_computed():
    # (P,P)=5 (P,R)=1 (R,P)=1 (R,R)=3 : po = 0.8, pe = 0.6*0.6 + 0.4*0.4 = 0.52, kappa = 0.28 / 0.48
    pairs = [("P", "P")] * 5 + [("P", "R")] + [("R", "P")] + [("R", "R")] * 3
    k = evaluate.cohen_kappa(pairs)
    assert k["n"] == 10
    assert k["observed_agreement"] == pytest.approx(0.8)
    assert k["kappa"] == pytest.approx(0.28 / 0.48)
    assert evaluate.cohen_kappa([("P", "P")] * 4)["kappa"] is None  # pe = 1: undefined, not 1.0
    assert evaluate.cohen_kappa([])["kappa"] is None


# --------------------------------------------------------------------------------------------- end to end
def _packet(tmp_path, frame_idx, proposals):
    frame = np.full((H, W, 3), 90, np.uint8)
    cfg = packets.PacketConfig(zoom_cols=2, overview_width=200, cell_w=48, cell_h=72, sheet_cols=2, sheet_rows=1)
    return packets.build_packet(
        frame, frame_idx, "synth", "r", tmp_path / "labels" / "ai" / "synth" / "r" / f"f{frame_idx:06d}",
        proposals, cfg, video_info={"name": "x.avi", "sha256": "0"},
    )


def _prop(i, x1, y1, x2, y2):
    return {"id": i, "x1": float(x1), "y1": float(y1), "x2": float(x2), "y2": float(y2), "score": 0.9}


def _answer(packet, labeler, proposals, missed=(), landmarks="unknown", wide="unknown"):
    return {
        "schema": schema.ANSWER_SCHEMA, "packet_hash": packet["packet_hash"], "labeler": labeler,
        "prompt_version": schema.PROMPT_VERSION, "labeled_at": "2026-12-16T10:00:00Z", "frame": packet["frame"],
        "status": "done", "image_sha256": packet["image_sha256"], "image_width": packet["image_width"],
        "image_height": packet["image_height"], "is_wide_shot": wide, "pitch_orientation": "unknown", "proposals": proposals, "missed": list(missed),
        "ball": {"state": "unknown"}, "landmarks": landmarks, "notes": "",
    }


def _write_mot(path: Path, rows):
    path.write_text("\n".join(",".join(str(v) for v in (f, i, x, y, w, h, -1, -1, -1, -1)) for f, i, x, y, w, h in rows) + "\n")


def test_evaluate_end_to_end_synthetic(tmp_path, monkeypatch):
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    # GT (MOT is x,y,w,h, 0-based frames): frame 3 has players at (0,0,10,10) and (20,0,10,10) [w=10,h=10];
    # frame 5 has one player at (100,100,10,10); frame 9 has one player (never answered)
    mot = tmp_path / "gt.txt"
    _write_mot(mot, [(3, 1, 0, 0, 10, 10), (3, 2, 20, 0, 10, 10), (5, 1, 100, 100, 10, 10), (9, 1, 0, 0, 10, 10)])

    # frame 3 CV proposals: exact player 1, shifted player 2 (IoU 0.667), referee-looking false positive far away
    p3 = _packet(tmp_path, 3, [_prop(0, 0, 0, 10, 10), _prop(1, 22, 0, 32, 10), _prop(2, 50, 50, 60, 60)])
    # frame 5 CV proposals: one box on a non-player (IoU 0.333 with GT) -> FP in raw, "wrong" for the AI
    p5 = _packet(tmp_path, 5, [_prop(0, 105, 100, 115, 110)])
    p9 = _packet(tmp_path, 9, [_prop(0, 0, 0, 10, 10)])  # no answer at all -> UNKNOWN frame
    p11 = _packet(tmp_path, 11, [_prop(0, 0, 0, 10, 10)])  # answer is malformed -> rejected -> UNKNOWN

    lab = "AI (Claude Sonnet 5.5)"
    a3 = _answer(
        p3, lab,
        [
            {"id": 0, "verdict": "ok", "role": "player", "team": "A", "confidence": "high"},
            {"id": 1, "verdict": "adjust", "role": "player", "team": "B", "confidence": "low",
             "box": {"x1": 20.0, "y1": 0.0, "x2": 30.0, "y2": 10.0}},
            {"id": 2, "verdict": "ok", "role": "referee", "team": "unknown", "confidence": "high"},
        ],
        landmarks=[{"name": "centre_spot", "x": 200.0, "y": 100.0}], wide=True,
    )
    a5 = _answer(
        p5, lab,
        [{"id": 0, "verdict": "wrong"}],
        missed=[{"box": {"x1": 100.0, "y1": 100.0, "x2": 110.0, "y2": 110.0}, "role": "player", "team": "A",
                  "confidence": "high"}],
    )
    # second labeler (blind) on frame 3: same boxes, disagrees on proposal 1's role/team, 3 more landmark px off
    b3 = _answer(
        p3, "AI (second)",
        [
            {"id": 0, "verdict": "ok", "role": "player", "team": "A", "confidence": "high"},
            {"id": 1, "verdict": "ok", "role": "referee", "team": "unknown", "confidence": "low"},
            {"id": 2, "verdict": "ok", "role": "referee", "team": "unknown", "confidence": "high"},
        ],
        landmarks=[{"name": "centre_spot", "x": 203.0, "y": 104.0}], wide=True,
    )
    for pk, ans, name in ((p3, a3, "answer.json"), (p5, a5, "answer.json"), (p3, b3, "answer.second.json")):
        (Path(pk["answer_path"]).parent / name).write_text(json.dumps(ans), encoding="utf-8")
    (Path(p11["answer_path"]).parent / "answer.json").write_text('{"broken":', encoding="utf-8")

    root = Path(p3["answer_path"]).parent.parent
    rep = evaluate.evaluate_run(root, mot, out_dir=tmp_path / "rep")

    fr = rep["frames"]
    assert fr["total"] == 4 and fr["valid"] == 2 and fr["rejected"] == 1 and fr["missing"] == 1
    assert sorted(fr["unknown_frames"]) == [9, 11]  # neither right nor wrong

    # Only frames 3 and 5 count. GT: f3 two boxes, f5 one box -> 3 GT.
    bx = rep["boxes_vs_mot"]
    assert bx["iou_thresholds"] == [0.5, 0.75]
    # raw CV @0.5: f3 TP2 (IoU 1.0 and 0.667) FP1 ; f5: FP1 FN1 -> TP2 FP2 FN1
    raw = bx["cv_raw"]["0.50"]
    assert (raw["tp"], raw["fp"], raw["fn"]) == (2, 2, 1)
    assert raw["precision"] == pytest.approx(0.5) and raw["recall"] == pytest.approx(2 / 3)
    assert raw["mean_iou"] == pytest.approx((1.0 + 2 / 3) / 2)
    # raw CV @0.75: only the exact box matches -> TP1 FP3 FN2, F1 = 2/7
    raw75 = bx["cv_raw"]["0.75"]
    assert (raw75["tp"], raw75["fp"], raw75["fn"]) == (1, 3, 2)
    assert raw75["f1"] == pytest.approx(2 / 7)

    # AI players-only: f3 keeps box0 (exact) and adjusted box1 (exact now), drops referee; f5 drops wrong, adds missed
    # -> TP 3, FP 0, FN 0, mean IoU 1.0 at both thresholds
    for k in ("0.50", "0.75"):
        ai = bx["ai_adjudicated_players"][k]["all"]
        assert (ai["tp"], ai["fp"], ai["fn"]) == (3, 0, 0)
        assert ai["f1"] == pytest.approx(1.0) and ai["mean_iou"] == pytest.approx(1.0)
    # split by confidence: high = box0 + missed (TP2, FN1); low = adjusted box1 (TP1, FN2)
    hi = bx["ai_adjudicated_players"]["0.50"]["high"]
    lo = bx["ai_adjudicated_players"]["0.50"]["low"]
    assert (hi["tp"], hi["fp"], hi["fn"]) == (2, 0, 1) and hi["recall"] == pytest.approx(2 / 3)
    assert (lo["tp"], lo["fp"], lo["fn"]) == (1, 0, 2) and lo["precision"] == pytest.approx(1.0)
    # all roles: the referee box (50,50,60,60) has no GT -> one extra FP
    ai_all = bx["ai_adjudicated_all"]["0.50"]["all"]
    assert (ai_all["tp"], ai_all["fp"], ai_all["fn"]) == (3, 1, 0)
    assert bx["delta_players_vs_raw"]["0.75"]["f1"] == pytest.approx(1.0 - 2 / 7)

    # per-frame table (one row per frame that has an answer and GT) and worst-frame overlay images
    assert [r["frame"] for r in rep["per_frame"]] == [3, 5]
    r3 = rep["per_frame"][0]
    assert r3["ai_players@0.50"]["f1"] == pytest.approx(1.0) and r3["cv_raw@0.75"]["tp"] == 1
    assert sorted(rep["worst_frames"]["frames"]) == [3, 5]
    assert rep["worst_frames"]["files"] and all(Path(f).is_file() for f in rep["worst_frames"]["files"])
    assert all(str(tmp_path / "rep") in f for f in rep["worst_frames"]["files"])

    c = rep["ai_counts"]
    assert c["verdict"] == {"ok": 2, "adjust": 1, "wrong": 1, "unknown": 0}
    assert c["missed"] == 1
    assert c["confidence"] == {"high": 3, "low": 1}  # ok/adjust boxes + missed; "wrong" boxes carry none

    # inter-labeler on the single common frame (3): role pairs on proposals 0,1,2 =
    # (player,player), (player,referee), (referee,referee) -> po 2/3
    il = rep["inter_labeler"]
    assert il["frames_both_valid"] == 1
    assert il["role"]["n"] == 3 and il["role"]["observed_agreement"] == pytest.approx(2 / 3)
    # kappa: marginals labeler1 player 2/3 referee 1/3 ; labeler2 player 1/3 referee 2/3 -> pe = 4/9
    assert il["role"]["kappa"] == pytest.approx((2 / 3 - 4 / 9) / (1 - 4 / 9))
    assert il["landmark"]["n"] == 1 and il["landmark"]["median_px"] == pytest.approx(5.0)  # 3-4-5 triangle
    assert il["is_wide_shot"]["observed_agreement"] == 1.0

    assert any("AI" in s for s in rep["limitations"])  # F-41 style limitation always present
    for fname in ("pilot.json", "pilot.md"):
        assert (tmp_path / "rep" / fname).is_file()
    again = json.loads((tmp_path / "rep" / "pilot.json").read_text(encoding="utf-8"))
    assert again["boxes_vs_mot"]["cv_raw"]["0.50"]["tp"] == 2
    assert math.isfinite(again["boxes_vs_mot"]["cv_raw"]["0.50"]["precision"])
    assert any("99%" in s and "คุณภาพ" in s for s in rep["limitations"])  # acceptance rate is not accuracy


def test_inter_labeler_boxes_scratch_arm_and_missed(tmp_path, monkeypatch):
    """Scratch arm: no proposals, every person is a `missed` box. Agreement is by greedy IoU matching of final boxes."""
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    mot = tmp_path / "gt.txt"
    _write_mot(mot, [(4, 1, 0, 0, 10, 10)])
    pk = _packet(tmp_path, 4, [])
    a = _answer(pk, "AI (first)", [], missed=[
        {"box": {"x1": 0.0, "y1": 0.0, "x2": 10.0, "y2": 10.0}, "role": "player", "team": "A", "confidence": "high"},
        {"box": {"x1": 20.0, "y1": 0.0, "x2": 30.0, "y2": 10.0}, "role": "referee", "team": "unknown", "confidence": "low"},
    ])
    b = _answer(pk, "AI (second)", [], missed=[
        {"box": {"x1": 0.0, "y1": 0.0, "x2": 10.0, "y2": 10.0}, "role": "player", "team": "A", "confidence": "high"},
        {"box": {"x1": 22.0, "y1": 0.0, "x2": 32.0, "y2": 10.0}, "role": "player", "team": "B", "confidence": "high"},
        {"box": {"x1": 60.0, "y1": 60.0, "x2": 70.0, "y2": 70.0}, "role": "player", "team": "B", "confidence": "low"},
    ])
    d = Path(pk["answer_path"]).parent
    (d / "answer.json").write_text(json.dumps(a), encoding="utf-8")
    (d / "answer.second.json").write_text(json.dumps(b), encoding="utf-8")
    rep = evaluate.evaluate_run(d.parent, mot, out_dir=tmp_path / "rep", worst_n=0)
    il = rep["inter_labeler"]
    assert il["frames_both_valid"] == 1
    assert il["role"]["n"] == 0  # proposal-id pairing sees nothing in the scratch arm...
    bx = il["boxes"]  # ...the box matching does. A = first labeler (reference side), B = second
    assert bx["iou_thresholds"] == [0.5, 0.75]
    m50, m75 = bx["by_iou"]["0.50"], bx["by_iou"]["0.75"]
    # @0.5: A2~B2 IoU 2/3 matches; A1~B1 exact; B3 unmatched -> TP2 FP1 FN0, F1 = 0.8
    assert (m50["tp"], m50["fp"], m50["fn"]) == (2, 1, 0) and m50["f1"] == pytest.approx(0.8)
    assert m50["mean_iou"] == pytest.approx((1.0 + 2 / 3) / 2)
    # @0.75: only the exact pair -> TP1 FP2 FN1, F1 = 2/5
    assert (m75["tp"], m75["fp"], m75["fn"]) == (1, 2, 1) and m75["f1"] == pytest.approx(0.4)
    # role on matched pairs (player,player) (referee,player): po 0.5, pe 0.5 -> kappa 0
    assert bx["role"]["n"] == 2 and bx["role"]["observed_agreement"] == pytest.approx(0.5)
    assert bx["role"]["kappa"] == pytest.approx(0.0)
    # team on matched pairs: (A,A) only (unknown excluded)
    assert bx["team"]["n"] == 1 and bx["team"]["observed_agreement"] == 1.0


def test_inter_labeler_boxes_also_use_kept_proposals(tmp_path, monkeypatch):
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    mot = tmp_path / "gt.txt"
    _write_mot(mot, [(4, 1, 0, 0, 10, 10)])
    pk = _packet(tmp_path, 4, [_prop(0, 0, 0, 10, 10)])
    a = _answer(pk, "A", [{"id": 0, "verdict": "ok", "role": "player", "team": "A", "confidence": "high"}])
    b = _answer(pk, "B", [], missed=[])
    b["proposals"] = [{"id": 0, "verdict": "adjust", "role": "player", "team": "A", "confidence": "high",
                       "box": {"x1": 0.0, "y1": 0.0, "x2": 10.0, "y2": 10.0}}]
    d = Path(pk["answer_path"]).parent
    (d / "answer.json").write_text(json.dumps(a), encoding="utf-8")
    (d / "answer.second.json").write_text(json.dumps(b), encoding="utf-8")
    rep = evaluate.evaluate_run(d.parent, mot, out_dir=tmp_path / "rep", worst_n=0)
    m = rep["inter_labeler"]["boxes"]["by_iou"]["0.75"]
    assert (m["tp"], m["fp"], m["fn"]) == (1, 0, 0)


def test_skip_rate_and_subset_recall_are_flagged_in_report(tmp_path, monkeypatch):
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    mot = tmp_path / "gt.txt"
    _write_mot(mot, [(3, 1, 0, 0, 10, 10), (5, 1, 0, 0, 10, 10)])
    p3 = _packet(tmp_path, 3, [_prop(0, 0, 0, 10, 10)])
    p5 = _packet(tmp_path, 5, [_prop(0, 0, 0, 10, 10)])
    ok = _answer(p3, "AI", [{"id": 0, "verdict": "ok", "role": "player", "team": "A", "confidence": "high"}])
    skip = {k: p5[k] for k in ("packet_hash", "frame", "image_sha256", "image_width", "image_height")}
    skip.update(schema=schema.ANSWER_SCHEMA, labeler="AI", prompt_version=schema.PROMPT_VERSION,
                labeled_at="2026-12-16T10:00:00Z", status="skip_unusable")
    Path(p3["answer_path"]).write_text(json.dumps(ok), encoding="utf-8")
    Path(p5["answer_path"]).write_text(json.dumps(skip), encoding="utf-8")
    rep = evaluate.evaluate_run(Path(p3["answer_path"]).parent.parent, mot, out_dir=tmp_path / "rep", worst_n=0)
    assert rep["frames"]["skipped_unusable_rate"] == pytest.approx(0.5)  # 1 of the 2 frames the AI answered
    assert any("skip_unusable" in s for s in rep["limitations"])
    md = (tmp_path / "rep" / "pilot.md").read_text(encoding="utf-8")
    assert "skip_unusable" in md and "50.0%" in md
    assert "n/a" in md  # recall/F1 of a confidence subset are against all GT: not shown as a number


def test_default_report_dir_is_under_data_dir(tmp_path, monkeypatch):
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    assert evaluate.default_report_dir() == (tmp_path / "data" / "reports" / "T35a").resolve()


def test_skip_unusable_is_excluded_not_scored_and_arm_names_report(tmp_path, monkeypatch):
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    mot = tmp_path / "gt.txt"
    _write_mot(mot, [(3, 1, 0, 0, 10, 10)])
    p3 = _packet(tmp_path, 3, [_prop(0, 0, 0, 10, 10)])
    skip = {k: p3[k] for k in ("packet_hash", "frame", "image_sha256", "image_width", "image_height")}
    skip.update(schema=schema.ANSWER_SCHEMA, labeler="AI", prompt_version=schema.PROMPT_VERSION,
                labeled_at="2026-12-16T10:00:00Z", status="skip_unusable")
    Path(p3["answer_path"]).write_text(json.dumps(skip), encoding="utf-8")
    p3["arm"] = "scratch"
    root = Path(p3["answer_path"]).parent.parent
    rep = evaluate.evaluate_run(root, mot, out_dir=tmp_path / "rep")
    assert rep["frames"]["skipped_unusable"] == 1 and rep["frames"]["valid"] == 0
    assert rep["frames"]["unknown_frames"] == []  # a deliberate skip is not a missing/rejected frame
    assert rep["boxes_vs_mot"]["n_frames"] == 0
    assert rep["boxes_vs_mot"]["cv_raw"]["0.50"]["precision"] is None  # nothing scored, not 0


def test_compare_reports_side_by_side(tmp_path, monkeypatch):
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    mot = tmp_path / "gt.txt"
    _write_mot(mot, [(3, 1, 0, 0, 10, 10)])
    p3 = _packet(tmp_path, 3, [_prop(0, 0, 0, 10, 10)])
    ans = _answer(p3, "AI", [{"id": 0, "verdict": "ok", "role": "player", "team": "A", "confidence": "high"}])
    Path(p3["answer_path"]).write_text(json.dumps(ans), encoding="utf-8")
    root = Path(p3["answer_path"]).parent.parent
    ra = evaluate.evaluate_run(root, mot, out_dir=tmp_path / "rep", name="pilot")
    rb = evaluate.evaluate_run(root, mot, out_dir=tmp_path / "rep", name="pilot_b", worst_n=0)
    assert rb["worst_frames"]["files"] == []
    cmp = evaluate.compare_reports(ra["files"]["json"], rb["files"]["json"], tmp_path / "cmp.json")
    assert cmp["common_frames"] == [3] and set(cmp["by_iou"]) == {"0.50", "0.75"}
    assert cmp["by_iou"]["0.50"]["a"]["f1"] == pytest.approx(1.0)
