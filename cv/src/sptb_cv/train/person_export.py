"""T38: class-map and registry helpers for exporting the fine-tuned RF-DETR-S person detector (no torch import here).

The checkpoint written by the Colab run (`checkpoint_best_total.pth`) names its classes by position
(`args.class_names`); a logits column is a class when its index is a position in that list. This module reads those
facts, checks them against the detector spec in `sptb_cv.detect.onnx_detector`, and measures the column of each class
from real labelled tiles, so a wrong assumption stops the export instead of silently swapping players and referees.
"""

from __future__ import annotations

from collections.abc import Mapping, Sequence
from typing import Any

import numpy as np

from sptb_cv.detect.onnx_detector import DetectorSpec
from sptb_cv.eval.detection import compute_iou_matrix

MODEL_NAME = "person-rfdetr-s-t38"
BASE_MODEL = "rf-detr-s"
LICENSE_NOTE = (
    "RF-DETR-S Apache-2.0 base weights fine-tuned on SoccerTrack v2 (CC BY 4.0, Scott et al.) frames; every training "
    "label was made by an AI labeller (AI (Antigravity Hydrogen), F-41/F-49), not by a person"
)


def class_names_from_checkpoint(ckpt: Mapping[str, Any]) -> list[str] | None:
    """`args.class_names` of a checkpoint (dict or argparse-style object), or None when absent."""
    args = ckpt.get("args") if isinstance(ckpt, Mapping) else None
    if args is None:
        return None
    names = args.get("class_names") if isinstance(args, Mapping) else getattr(args, "class_names", None)
    if names is None:
        return None
    return [str(n) for n in names]


def head_columns(ckpt: Mapping[str, Any]) -> int | None:
    """Number of logits columns = rows of `class_embed.weight` (keys may carry a `model.` style prefix)."""
    state = ckpt.get("model") if isinstance(ckpt, Mapping) else None
    if not isinstance(state, Mapping):
        return None
    for key, value in state.items():
        if str(key).endswith("class_embed.weight"):
            return int(value.shape[0])
    return None


def build_class_map(class_names: Sequence[str], n_columns: int) -> dict[int, str]:
    """`{column: name}` for the named classes. The head has exactly one spare column on top of the classes."""
    if n_columns != len(class_names) + 1:
        raise ValueError(
            f"head has {n_columns} logits columns for {len(class_names)} class names {list(class_names)}; "
            f"expected {len(class_names) + 1} (classes + one spare column), so the layout is unknown"
        )
    return {i: n for i, n in enumerate(class_names) if n}


def require_spec_map(class_map: Mapping[int, str], spec: DetectorSpec) -> None:
    """Fail when the checkpoint's class map differs from the one the detector spec decodes with."""
    want = dict(spec.class_map)
    if dict(class_map) != want:
        raise ValueError(f"checkpoint class map {dict(class_map)} != detector spec {spec.name} class map {want}")


def _cxcywh_to_xyxy(b: np.ndarray) -> np.ndarray:
    return np.column_stack([b[:, 0] - b[:, 2] / 2, b[:, 1] - b[:, 3] / 2, b[:, 0] + b[:, 2] / 2, b[:, 1] + b[:, 3] / 2])


def infer_class_columns(
    boxes_cwh: np.ndarray,
    logits: np.ndarray,
    gt_per_tile: Sequence[Sequence[tuple[str, tuple[float, float, float, float]]]],
    min_iou: float = 0.5,
    min_prob: float = 0.25,
) -> dict[str, dict[str, Any]]:
    """For each ground-truth box take the query that overlaps it best (IoU >= `min_iou`, top probability >= `min_prob`)
    and record its argmax column. Returns per class name: `column` (most frequent), `n`, `share`, `histogram`.

    boxes_cwh `(N, Q, 4)` normalised cxcywh, logits `(N, Q, C)`, gt boxes normalised xyxy of the same tile.
    """
    hist: dict[str, dict[int, int]] = {}
    probs = 1.0 / (1.0 + np.exp(-np.clip(logits.astype(np.float64), -88.0, 88.0)))
    for t, gts in enumerate(gt_per_tile):
        if not gts:
            continue
        q_xyxy = _cxcywh_to_xyxy(boxes_cwh[t].astype(np.float64))
        top_p = probs[t].max(axis=1)
        top_c = probs[t].argmax(axis=1)
        iou = compute_iou_matrix(np.asarray([g for _, g in gts], dtype=np.float64), q_xyxy)
        iou[:, top_p < min_prob] = 0.0
        for k, (name, _) in enumerate(gts):
            q = int(np.argmax(iou[k]))
            if iou[k, q] >= min_iou:
                h = hist.setdefault(name, {})
                h[int(top_c[q])] = h.get(int(top_c[q]), 0) + 1
    out: dict[str, dict[str, Any]] = {}
    for name, h in hist.items():
        col = max(h, key=lambda c: (h[c], -c))
        n = sum(h.values())
        out[name] = {"column": col, "n": n, "share": h[col] / n, "histogram": {str(c): v for c, v in sorted(h.items())}}
    return out


def registry_entry(
    name: str,
    class_map: Mapping[int, str],
    base_sha: str,
    packages: Mapping[str, str],
    opset: int,
    dynamic_batch: bool,
    labels_sha: str,
    bundle_sha: str,
    dynamic_variant: Mapping[str, Any] | None = None,
) -> dict[str, Any]:
    """Proposed `models/registry.json` entry; the hashes stay placeholders until the real files exist.

    `dynamic_variant` (phase 2b) gives the `dynamic_batch` key its own file, e.g. the uint8-input fp16 model, with
    `onnx_filename` and optional `input` / `precision` descriptions; the top-level file stays the float32-input one."""
    entry: dict[str, Any] = {
        "name": name,
        "source_url": None,
        "source_filename": f"{name}.pth",
        "source_sha256": "<CHECKPOINT_SHA256>",
        "weights_license": "Apache-2.0",
        "task": "T38 person detector for football: classes player (player + goalkeeper) and referee, tiled input (512 px tiles)",
        "base_model": BASE_MODEL,
        "base_source_sha256": base_sha,
        "trained_with": "cv/tools/t38_colab_train.ipynb on Google Colab (rfdetr 1.12.1, seed 38; GPU/torch versions in cv/benchmarks/T38/)",
        "training_data": (
            "SoccerTrack v2 (CC BY 4.0, Scott et al.) frames of 6 train clips + 1 val clip (T35b export); "
            "every label made by an AI labeller (AI (Antigravity Hydrogen), F-41/F-49), NOT by a person; "
            f"labels.jsonl sha256 {labels_sha}; bundle manifest sha256 {bundle_sha}"
        ),
        "class_map": {str(c): n for c, n in sorted(class_map.items())},
        "status": "trained; T38 acceptance not decided (see docs/plan/handoffs/cv.md)",
        "export": {
            "script": "cv/tools/t38_export_onnx.py (rfdetr.RFDETRSmall.export)",
            "opset": opset,
            "dynamic_batch": dynamic_batch,
            "packages": dict(packages),
        },
        "onnx_filename": f"{name}.onnx",
        "onnx_sha256_local": "<ONNX_SHA256>",
    }
    if dynamic_batch:
        # one file serves both: a dynamic-batch model also runs tile by tile (batch 1); this key lets `detector.batch=auto`
        # send all tiles of a frame in one call (cvio.config.resolve_batch)
        entry["dynamic_batch"] = {
            "onnx_filename": f"{name}.onnx",
            "onnx_sha256_local": "<ONNX_SHA256>",
            "export": {"script": entry["export"]["script"], "opset": opset, "packages": dict(packages)},
        }
        if dynamic_variant:
            entry["dynamic_batch"]["onnx_filename"] = dynamic_variant["onnx_filename"]
            entry["dynamic_batch"]["onnx_sha256_local"] = "<ONNX_SHA256_U8FP16>"
            for key in ("input", "precision"):
                if dynamic_variant.get(key):
                    entry["dynamic_batch"]["export"][key] = dynamic_variant[key]
    return entry


def parity_on_confident(
    boxes_a: np.ndarray,
    logits_a: np.ndarray,
    boxes_b: np.ndarray,
    logits_b: np.ndarray,
    min_prob: float = 0.1,
    box_tol: float = 1e-2,
    partner_min_prob: float | None = None,
) -> dict[str, Any]:
    """Compare two RF-DETR outputs `[tile, query, 4]` / `[tile, query, cols]` on the queries that matter, both ways.

    RF-DETR picks its queries with a top-k; among near-equal, useless (low score) queries PyTorch and ONNX Runtime may
    return a different order, so a positional comparison of all 300 queries is not meaningful for a trained model.
    Per tile, a query is *confident* when its best class probability is >= `min_prob` (the runtime `detector.min_score`).
    Every confident query of A must be paired with a query of B and every confident query of B with a query of A, one to
    one (greedy by smallest box distance, max-abs difference of the normalised cxcywh <= `box_tol`), so a box that only
    one side reports - or one that one side reports twice - is counted: `unmatched_a` / `unmatched_b`. A partner may be
    slightly weaker than `min_prob` (down to `partner_min_prob`, default `min_prob`), which absorbs a borderline score that
    lands on the other side of the threshold after an fp16 conversion. Box and logit differences are taken over pairs
    that have a confident query on at least one side. `unmatched` = `unmatched_a + unmatched_b`; `n_compared` = `n_a`."""
    floor = min_prob if partner_min_prob is None else float(partner_min_prob)
    prob_a = 1.0 / (1.0 + np.exp(-np.max(logits_a, axis=-1)))
    prob_b = 1.0 / (1.0 + np.exp(-np.max(logits_b, axis=-1)))
    n_a = n_b = n_pairs = unmatched_a = unmatched_b = 0
    max_box = 0.0
    max_logit = 0.0
    for t in range(boxes_a.shape[0]):
        conf_a = set(np.flatnonzero(prob_a[t] >= min_prob).tolist())
        conf_b = set(np.flatnonzero(prob_b[t] >= min_prob).tolist())
        n_a += len(conf_a)
        n_b += len(conf_b)
        cand_a = np.flatnonzero(prob_a[t] >= floor)
        cand_b = np.flatnonzero(prob_b[t] >= floor)
        used_a: set[int] = set()
        used_b: set[int] = set()
        if len(cand_a) and len(cand_b):
            dist = np.abs(boxes_a[t, cand_a][:, None, :] - boxes_b[t, cand_b][None, :, :]).max(axis=2)
            for flat in np.argsort(dist, axis=None, kind="stable"):
                i, j = divmod(int(flat), len(cand_b))
                if dist[i, j] > box_tol:
                    break
                qa, qb = int(cand_a[i]), int(cand_b[j])
                if qa in used_a or qb in used_b:
                    continue
                used_a.add(qa)
                used_b.add(qb)
                if qa in conf_a or qb in conf_b:
                    n_pairs += 1
                    max_box = max(max_box, float(dist[i, j]))
                    max_logit = max(max_logit, float(np.abs(logits_b[t, qb] - logits_a[t, qa]).max()))
        unmatched_a += len(conf_a - used_a)
        unmatched_b += len(conf_b - used_b)
    return {"n_compared": n_a, "n_a": n_a, "n_b": n_b, "n_pairs": n_pairs, "unmatched": unmatched_a + unmatched_b,
            "unmatched_a": unmatched_a, "unmatched_b": unmatched_b, "max_box_diff": max_box, "max_logit_diff": max_logit,
            "min_prob": min_prob, "partner_min_prob": floor, "box_tol": box_tol}


# ---- gates of the uint8-input exports (phase 2b) -------------------------------------------------------------------
# Thresholds were set after looking at this checkpoint's numbers (documented in the handoff), so they catch gross
# mistakes - channel order, a shifted resize, a wrong dtype - not small drifts. What fp16 does to detection quality is
# decided separately, on the validation clip.
PRE_MAX_ABS = 0.02  # normalised units; one grey level is 1 / (255 * 0.224) = 0.0175
PRE_MEAN_ABS = 0.007  # cv2 rounds its resize back to uint8, the graph does not: ~0.25 grey level = 0.0046 on noisy crops
FP32_BOX, FP32_LOGIT = 1e-3, 2e-2
FP16_BOX, FP16_CONF_BOX, FP16_CONF_LOGIT = 5e-3, 2e-3, 0.5


def gate_preprocess(max_abs: float, mean_abs: float) -> list[str]:
    """Failures of the in-graph preprocessing against `preprocess_rfdetr` on real tiles (empty list = pass)."""
    out = []
    if max_abs > PRE_MAX_ABS:
        out.append(f"preprocessing max |diff| {max_abs:.4f} > {PRE_MAX_ABS}")
    if mean_abs > PRE_MEAN_ABS:
        out.append(f"preprocessing mean |diff| {mean_abs:.4f} > {PRE_MEAN_ABS}")
    return out


def _unmatched_failures(r: Mapping[str, Any], label: str) -> list[str]:
    return [f"{label}: {r[k]} confident quer{'y' if r[k] == 1 else 'ies'} without a partner ({k})" for k in ("unmatched_a", "unmatched_b") if r[k]]


def gate_body(parity: Mapping[str, Any], precision: str, confident: Mapping[str, Any] | None = None) -> list[str]:
    """Failures of an export's body against PyTorch fed the same input tensor (empty list = pass).

    `parity` = `parity_on_confident` at the runtime floor (0.1; for fp16 with a partner floor of 0.05). fp32 must agree
    tightly. fp16 loses precision inside the transformer, so its box/logit tolerance is wider, and a second view at
    probability >= 0.5 (partner floor 0.25) must stay tight: a clear detection may not move or change score much."""
    if precision == "fp32":
        out = _unmatched_failures(parity, "fp32")
        if parity["max_box_diff"] > FP32_BOX:
            out.append(f"fp32 max box diff {parity['max_box_diff']:.5f} > {FP32_BOX}")
        if parity["max_logit_diff"] > FP32_LOGIT:
            out.append(f"fp32 max logit diff {parity['max_logit_diff']:.4f} > {FP32_LOGIT}")
        return out
    if precision == "fp16":
        if confident is None:
            raise ValueError("fp16 needs the second view (probability >= 0.5)")
        out = _unmatched_failures(parity, "fp16") + _unmatched_failures(confident, "fp16 (p>=0.5)")
        if parity["max_box_diff"] > FP16_BOX:
            out.append(f"fp16 max box diff {parity['max_box_diff']:.5f} > {FP16_BOX}")
        if confident["max_box_diff"] > FP16_CONF_BOX:
            out.append(f"fp16 (p>=0.5) max box diff {confident['max_box_diff']:.5f} > {FP16_CONF_BOX}")
        if confident["max_logit_diff"] > FP16_CONF_LOGIT:
            out.append(f"fp16 (p>=0.5) max logit diff {confident['max_logit_diff']:.4f} > {FP16_CONF_LOGIT}")
        return out
    raise ValueError(f"unknown precision {precision!r}")
