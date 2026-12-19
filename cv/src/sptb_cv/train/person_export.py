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
) -> dict[str, Any]:
    """Proposed `models/registry.json` entry; the two hashes stay placeholders until the real files exist."""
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
    return entry


def parity_on_confident(
    boxes_a: np.ndarray,
    logits_a: np.ndarray,
    boxes_b: np.ndarray,
    logits_b: np.ndarray,
    min_prob: float = 0.1,
    box_tol: float = 1e-2,
) -> dict[str, Any]:
    """Compare two RF-DETR outputs `[tile, query, 4]` / `[tile, query, cols]` on the queries that matter.

    RF-DETR picks its queries with a top-k; among near-equal, useless (low score) queries PyTorch and ONNX Runtime may
    return a different order, so a positional comparison of all 300 queries is not meaningful for a trained model. Every
    query of A whose best class probability is >= `min_prob` (the runtime `detector.min_score`) is paired with the
    closest-box query of B that is also >= `min_prob`; box and logit differences are taken over those pairs. A query with
    no partner within `box_tol` is counted in `unmatched`."""
    prob_a = 1.0 / (1.0 + np.exp(-np.max(logits_a, axis=-1)))
    prob_b = 1.0 / (1.0 + np.exp(-np.max(logits_b, axis=-1)))
    n = 0
    unmatched = 0
    max_box = 0.0
    max_logit = 0.0
    for t in range(boxes_a.shape[0]):
        cand = np.flatnonzero(prob_b[t] >= min_prob)
        for q in np.flatnonzero(prob_a[t] >= min_prob):
            n += 1
            if len(cand) == 0:
                unmatched += 1
                continue
            d = np.abs(boxes_b[t, cand] - boxes_a[t, q]).max(axis=1)
            j = int(np.argmin(d))
            if d[j] > box_tol:
                unmatched += 1
                continue
            max_box = max(max_box, float(d[j]))
            max_logit = max(max_logit, float(np.abs(logits_b[t, cand[j]] - logits_a[t, q]).max()))
    return {"n_compared": n, "unmatched": unmatched, "max_box_diff": max_box, "max_logit_diff": max_logit,
            "min_prob": min_prob, "box_tol": box_tol}
