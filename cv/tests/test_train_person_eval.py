"""T38 phase 2a: box-level P/R/F1 matching used to score person detectors against the human MOT ground truth."""

from __future__ import annotations

import numpy as np
import pytest

from sptb_cv.train import person_eval as pe


def _box(x, y=0.0, w=10.0, h=20.0):
    return [x, y, x + w, y + h]


def _dets(rows):
    """rows: {frame: [(box, score, class_id), ...]} -> Dets dict of arrays."""
    out = {}
    for f, items in rows.items():
        out[f] = (
            np.array([b for b, _, _ in items], dtype=float).reshape(-1, 4),
            np.array([s for _, s, _ in items], dtype=float),
            np.array([c for _, _, c in items], dtype=np.int64),
        )
    return out


def test_perfect_match_gives_f1_one():
    gt = {0: np.array([_box(0), _box(100)])}
    dets = _dets({0: [(_box(0), 0.9, 0), (_box(100), 0.8, 0)]})
    res = pe.evaluate(gt, dets, class_ids=(0,), ious=(0.5,), thresholds=(0.5,))
    r = res[0.5][0.5]
    assert (r["tp"], r["fp"], r["fn"]) == (2, 0, 0)
    assert r["precision"] == 1.0 and r["recall"] == 1.0 and r["f1"] == 1.0


def test_duplicate_prediction_is_a_false_positive_and_missed_gt_a_false_negative():
    gt = {0: np.array([_box(0), _box(100)])}
    dets = _dets({0: [(_box(0), 0.9, 0), (_box(0.5), 0.8, 0)]})  # second box duplicates the first GT
    r = pe.evaluate(gt, dets, (0,), (0.5,), (0.5,))[0.5][0.5]
    assert (r["tp"], r["fp"], r["fn"]) == (1, 1, 1)
    assert r["precision"] == pytest.approx(0.5) and r["recall"] == pytest.approx(0.5)
    assert r["f1"] == pytest.approx(0.5)


def test_iou_threshold_is_inclusive_and_separates_05_from_075():
    # GT 10x20; prediction shifted by 3.33 px in x -> IoU = 6.67/13.33 = 0.5 exactly (inclusive)
    gt = {0: np.array([[0.0, 0.0, 10.0, 20.0]])}
    half = {0: [([10.0 / 3.0, 0.0, 10.0 + 10.0 / 3.0, 20.0], 0.9, 0)]}
    iou = 200.0 * (2.0 / 3.0) / (400.0 - 200.0 * (2.0 / 3.0))
    assert iou == pytest.approx(0.5)
    res = pe.evaluate(gt, _dets(half), (0,), (0.5, 0.75), (0.5,))
    assert res[0.75][0.5]["tp"] == 0 and res[0.75][0.5]["fp"] == 1
    near = {0: [([1.0, 0.0, 11.0, 20.0], 0.9, 0)]}  # IoU 0.818
    res = pe.evaluate(gt, _dets(near), (0,), (0.5, 0.75), (0.5,))
    assert res[0.5][0.5]["tp"] == 1 and res[0.75][0.5]["tp"] == 1


def test_score_threshold_filters_predictions():
    gt = {0: np.array([_box(0)])}
    dets = _dets({0: [(_box(0), 0.6, 0)]})
    res = pe.evaluate(gt, dets, (0,), (0.5,), (0.5, 0.75))
    assert res[0.5][0.5]["tp"] == 1
    assert (res[0.5][0.75]["tp"], res[0.5][0.75]["fp"], res[0.5][0.75]["fn"]) == (0, 0, 1)
    assert res[0.5][0.75]["precision"] == 0.0 and res[0.5][0.75]["f1"] == 0.0


def test_class_selection_player_only_vs_all_classes():
    gt = {0: np.array([_box(0)])}
    dets = _dets({0: [(_box(0), 0.9, 0), (_box(200), 0.9, 1)]})  # a referee box far from every GT
    only_player = pe.evaluate(gt, dets, (0,), (0.5,), (0.5,))[0.5][0.5]
    all_classes = pe.evaluate(gt, dets, (0, 1), (0.5,), (0.5,))[0.5][0.5]
    assert only_player["fp"] == 0 and all_classes["fp"] == 1
    assert only_player["tp"] == all_classes["tp"] == 1


def test_frames_without_predictions_count_as_false_negatives_and_extra_frames_as_false_positives():
    gt = {0: np.array([_box(0)]), 5: np.array([_box(0), _box(50)])}
    dets = _dets({0: [(_box(0), 0.9, 0)], 7: [(_box(0), 0.9, 0)]})
    r = pe.evaluate(gt, dets, (0,), (0.5,), (0.5,))[0.5][0.5]
    assert (r["tp"], r["fp"], r["fn"]) == (1, 1, 2)


def test_frame_restriction_ignores_everything_outside_the_listed_frames():
    gt = {0: np.array([_box(0)]), 5: np.array([_box(0)])}
    dets = _dets({0: [(_box(0), 0.9, 0)], 5: [(_box(300), 0.9, 0)]})
    r = pe.evaluate(gt, dets, (0,), (0.5,), (0.5,), frames=[0])[0.5][0.5]
    assert (r["tp"], r["fp"], r["fn"]) == (1, 0, 0)


def test_matching_once_equals_filtering_first_for_every_threshold():
    rng = np.random.default_rng(3)
    gt, rows = {}, {}
    for f in range(40):
        n = int(rng.integers(0, 6))
        g = np.column_stack([rng.uniform(0, 300, n), rng.uniform(0, 100, n)] * 1)
        boxes = np.column_stack([g[:, 0], g[:, 1], g[:, 0] + 10, g[:, 1] + 20]) if n else np.empty((0, 4))
        gt[f] = boxes
        items = []
        for b in boxes:  # jittered detections of the GT plus clutter
            if rng.random() < 0.8:
                items.append((list(b + rng.normal(0, 1.5, 4)), float(rng.uniform(0.1, 1.0)), 0))
        for _ in range(int(rng.integers(0, 4))):
            x = float(rng.uniform(0, 300))
            items.append(([x, 10.0, x + 10, 30.0], float(rng.uniform(0.1, 1.0)), 0))
        if items:
            rows[f] = items
    dets = _dets(rows)
    thrs = (0.2, 0.5, 0.75, 0.9)
    res = pe.evaluate(gt, dets, (0,), (0.5, 0.75), thrs)
    for iou in (0.5, 0.75):
        for t in thrs:
            # reference: drop low scores first, then match
            pre = {f: (b[s >= t], s[s >= t], c[s >= t]) for f, (b, s, c) in dets.items()}
            ref = pe.evaluate(gt, pre, (0,), (iou,), (t,))[iou][t]
            assert res[iou][t]["tp"] == ref["tp"] and res[iou][t]["fp"] == ref["fp"] and res[iou][t]["fn"] == ref["fn"]


def test_best_f1_over_thresholds_is_reported_with_its_threshold():
    gt = {0: np.array([_box(0), _box(100)])}
    dets = _dets({0: [(_box(0), 0.9, 0), (_box(100), 0.4, 0), (_box(300), 0.45, 0)]})
    res = pe.evaluate(gt, dets, (0,), (0.5,), (0.3, 0.5, 0.75))
    best = pe.best_threshold(res[0.5])
    assert best["threshold"] == 0.3 or best["threshold"] == 0.5
    assert best["f1"] == max(v["f1"] for v in res[0.5].values())


def test_prf_handles_zero_denominators():
    assert pe.prf(0, 0, 0) == {"precision": 0.0, "recall": 0.0, "f1": 0.0}
    assert pe.prf(0, 3, 0)["precision"] == 0.0


def test_in_pitch_scope_drops_boxes_whose_foot_point_is_outside_the_polygon():
    poly = [[0, 0], [100, 0], [100, 100], [0, 100]]
    dets = _dets({0: [([10, 10, 20, 50], 0.9, 0), ([200, 10, 210, 50], 0.9, 0)]})  # second foot at x=205 outside
    kept = pe.filter_dets_in_pitch(dets, poly)
    assert len(kept[0][0]) == 1 and kept[0][0][0][0] == 10
    gt = {0: np.array([[10.0, 10, 20, 50], [300, 10, 310, 50]])}
    kept_gt = pe.filter_gt_in_pitch(gt, poly)
    assert len(kept_gt[0]) == 1


def test_mot_gt_boxes_helper_drops_ids():
    ids = np.array([3, 4])
    boxes = np.array([_box(0), _box(5)])
    out = pe.gt_boxes_only({7: (ids, boxes)})
    assert np.array_equal(out[7], boxes)


def test_compare_detections_pairs_boxes_by_overlap_not_by_order():
    # same two boxes, scores swapped in order: pairing must still find the right partners
    a = {0: (np.array([_box(0), _box(100)], float), np.array([0.9, 0.5]))}
    b = {0: (np.array([_box(100.5), _box(0)], float), np.array([0.5004, 0.9]))}
    got = pe.compare_detections(a, b, min_score=0.1)
    assert got["boxes_a"] == got["boxes_b"] == got["matched"] == 2
    assert got["unmatched_a"] == got["unmatched_b"] == 0
    assert got["max_box_diff"] == pytest.approx(0.5) and got["max_score_diff"] == pytest.approx(0.0004)


def test_compare_detections_counts_unmatched_and_ignores_boxes_below_min_score():
    a = {0: (np.array([_box(0), _box(100), _box(300)], float), np.array([0.9, 0.04, 0.8]))}
    b = {0: (np.array([_box(0), _box(500)], float), np.array([0.9, 0.95]))}
    got = pe.compare_detections(a, b, min_score=0.1, high_score=0.75)
    assert got["boxes_a"] == 2 and got["boxes_b"] == 2 and got["matched"] == 1
    assert got["unmatched_a"] == 1 and got["unmatched_b"] == 1
    assert got["unmatched_a_high"] == 1 and got["unmatched_b_high"] == 1  # 0.8 and 0.95 are both >= 0.75
    assert got["max_box_diff"] == 0.0


def _row(f1_05, f1_075, hota, ms):
    return {"f1_05": f1_05, "f1_075": f1_075, "hota_bytetrack": hota, "ms_per_frame": ms}


def test_acceptance_needs_plus_003_f1_on_every_clip_and_no_loss_at_075():
    base = {"a": _row(0.80, 0.60, 0.40, 100.0), "b": _row(0.70, 0.50, 0.40, 100.0)}
    good = {"a": _row(0.84, 0.62, 0.40, 110.0), "b": _row(0.73, 0.50, 0.399, 120.0)}
    r = pe.acceptance(good, base)
    assert r["criterion_2"]["ok"] and r["criterion_3"]["ok"] and r["criterion_4"]["ok"]
    short = {"a": _row(0.84, 0.62, 0.40, 110.0), "b": _row(0.7299, 0.50, 0.40, 110.0)}  # +0.0299 on clip b
    assert not pe.acceptance(short, base)["criterion_2"]["ok"]
    worse075 = {"a": _row(0.84, 0.599, 0.40, 110.0), "b": _row(0.75, 0.52, 0.40, 110.0)}
    assert not pe.acceptance(worse075, base)["criterion_2"]["ok"]


def test_acceptance_hota_and_speed_limits():
    base = {"a": _row(0.8, 0.6, 0.400, 100.0)}
    assert pe.acceptance({"a": _row(0.9, 0.7, 0.3951, 100.0)}, base)["criterion_3"]["ok"]
    assert not pe.acceptance({"a": _row(0.9, 0.7, 0.394, 100.0)}, base)["criterion_3"]["ok"]
    assert pe.acceptance({"a": _row(0.9, 0.7, 0.4, 130.0)}, base)["criterion_4"]["ok"]
    assert not pe.acceptance({"a": _row(0.9, 0.7, 0.4, 130.1)}, base)["criterion_4"]["ok"]


def test_acceptance_marks_missing_numbers_as_unknown_not_pass():
    base = {"a": _row(0.8, 0.6, 0.4, None)}
    r = pe.acceptance({"a": _row(0.9, 0.7, 0.4, None)}, base)
    assert r["criterion_4"]["ok"] is None and r["criterion_2"]["ok"] is True
    assert pe.acceptance({}, base)["criterion_2"]["ok"] is None


def test_expand_grid_is_the_ordered_cartesian_product_and_drops_nothing():
    grid = pe.expand_grid({"op": [0.7, 0.8], "lost": [30, 60, 90], "low": [0.35]})
    assert len(grid) == 6 and grid[0] == {"op": 0.7, "lost": 30, "low": 0.35} and grid[-1] == {"op": 0.8, "lost": 90, "low": 0.35}
    assert pe.expand_grid({}) == [{}]


def test_expand_grid_filters_impossible_combinations_with_a_predicate():
    grid = pe.expand_grid({"op": [0.5, 0.8], "low": [0.35, 0.6]}, valid=lambda c: c["low"] <= c["op"])
    assert {(c["op"], c["low"]) for c in grid} == {(0.5, 0.35), (0.8, 0.35), (0.8, 0.6)}


def test_best_run_picks_highest_metric_then_fewer_id_switches_then_the_first_listed():
    rows = [
        {"config": {"a": 1}, "hota": 0.40, "idsw": 100},
        {"config": {"a": 2}, "hota": 0.42, "idsw": 120},
        {"config": {"a": 3}, "hota": 0.42, "idsw": 90},
        {"config": {"a": 4}, "hota": 0.42, "idsw": 90},
    ]
    assert pe.best_run(rows, "hota")["config"] == {"a": 3}
    assert pe.best_run(rows, "hota", exclude=lambda r: r["config"]["a"] == 3)["config"] == {"a": 4}
    assert pe.best_run(rows, "hota", exclude=lambda r: r["config"]["a"] in (3, 4))["config"] == {"a": 2}
    assert pe.best_run([], "hota") is None
