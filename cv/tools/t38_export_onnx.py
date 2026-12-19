"""T38: Colab checkpoint (`checkpoint_best_total.pth`, RF-DETR-S, classes player/referee) -> ONNX + registry entry.

Run in the CUDA venv (torch/rfdetr/onnx live there; nothing is trained, the export runs on the CPU):

    cv\\.venv-cuda\\Scripts\\python cv\\tools\\t38_export_onnx.py                  # real export from SPTB_DATA_DIR\\train\\T38\\colab_out
    cv\\.venv-cuda\\Scripts\\python cv\\tools\\t38_export_onnx.py --placeholders-only   # only (re)write cv/benchmarks/T38/registry_entry.json

Same route as the T03 / T17a exports (`RFDETRSmall.export`, opset 17), with a dynamic batch dimension so all tiles of a
frame go in one call. Steps: (1) sha256 of the input is checked against `train_summary.json` (or --expected-sha256);
(2) the class names in the checkpoint must give the class map the detector spec decodes with; (3) export; (4) ONNX vs
PyTorch on real validation tiles; (5) the column of each class is measured from labelled tiles and must match the map;
(6) the ONNX goes to SPTB_MODELS_DIR\\onnx and the proposed registry entry is written. models/registry.json is NOT edited.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import sys
import tempfile
from importlib import metadata
from pathlib import Path

import numpy as np

from sptb_cv import paths
from sptb_cv.detect.onnx_detector import DETECTOR_SPECS, preprocess_rfdetr
from sptb_cv.models import load_registry, sha256_file
from sptb_cv.train import person_export as px

NAME = px.MODEL_NAME
BENCH = paths.get_repo_root() / "cv" / "benchmarks" / "T38"
TRAIN_DIR = paths.get_data_dir() / "train" / "T38"


def _pkg_versions() -> dict[str, str]:
    out = {}
    for p in ("rfdetr", "torch", "onnx", "onnxscript"):
        try:
            out[p] = metadata.version(p)
        except metadata.PackageNotFoundError:
            pass
    return out


def _bundle_hashes() -> tuple[str, str]:
    """(labels.jsonl sha256 recorded in the bundle manifest, sha256 of bundle_manifest.json) - placeholders if absent."""
    labels, bundle = "<LABELS_SHA256>", "<BUNDLE_MANIFEST_SHA256>"
    bm = TRAIN_DIR / "bundle_manifest.json"
    mf = TRAIN_DIR / "manifest.json"
    if bm.is_file():
        bundle = sha256_file(bm)
    if mf.is_file():
        labels = json.loads(mf.read_text(encoding="utf-8"))["source_export"]["labels_sha256"]
    return labels, bundle


def _entry(dynamic_batch: bool = True) -> dict:
    base = load_registry()["rf-detr-s"]["source_sha256"]
    labels, bundle = _bundle_hashes()
    spec = DETECTOR_SPECS[NAME]
    return px.registry_entry(NAME, dict(spec.class_map), base, _pkg_versions(), 17, dynamic_batch, labels, bundle)


def _find_checkpoint(arg: str | None) -> Path:
    if arg:
        return Path(arg).resolve()
    found = sorted((TRAIN_DIR / "colab_out").rglob("checkpoint_best_total.pth"))
    if len(found) != 1:
        raise SystemExit(f"expected exactly one checkpoint_best_total.pth under {TRAIN_DIR / 'colab_out'}, found {len(found)}")
    return found[0]


def _expected_sha(ckpt: Path, given: str | None, allow_unverified: bool) -> str | None:
    if given:
        return given.strip().lower()
    summary = ckpt.parent / "train_summary.json"
    if summary.is_file():
        files = json.loads(summary.read_text(encoding="utf-8"))["files"]
        for rel, meta in files.items():
            if rel.replace("\\", "/").endswith(ckpt.name):
                return meta["sha256"].lower()
        raise SystemExit(f"{summary} has no entry for {ckpt.name}")
    if allow_unverified:
        return None
    raise SystemExit(f"no train_summary.json next to {ckpt} and no --expected-sha256: refusing an unverified checkpoint")


def _val_tiles(n: int, tiles_dir: Path):
    """Deterministic validation tiles that have at least one labelled box: (bgr image, [(name, norm xyxy)])."""
    import cv2

    coco = json.loads((tiles_dir / "_annotations.coco.json").read_text(encoding="utf-8"))
    names = {c["id"]: c["name"] for c in coco["categories"]}
    by_img: dict[int, list] = {}
    for a in coco["annotations"]:
        by_img.setdefault(a["image_id"], []).append(a)
    images = sorted((i for i in coco["images"] if i["id"] in by_img), key=lambda i: i["file_name"])
    step = max(1, len(images) // n)
    out = []
    for im in images[::step][:n]:
        bgr = cv2.imread(str(tiles_dir / im["file_name"]))
        if bgr is None:
            raise SystemExit(f"cannot read {tiles_dir / im['file_name']}")
        h, w = bgr.shape[:2]
        gts = [(names[a["category_id"]], (a["bbox"][0] / w, a["bbox"][1] / h, (a["bbox"][0] + a["bbox"][2]) / w,
                                          (a["bbox"][1] + a["bbox"][3]) / h)) for a in by_img[im["id"]]]
        out.append((bgr, gts, im["file_name"]))
    return out


def _load_rfdetr(ckpt: Path, n_classes: int):
    from rfdetr import RFDETRSmall

    try:
        m = RFDETRSmall.from_checkpoint(str(ckpt), trust_checkpoint=True, device="cpu")
    except ValueError as exc:  # stripped file without model_name: use the class it was trained with
        print("from_checkpoint:", exc, "-> constructing RFDETRSmall directly", file=sys.stderr)
        m = RFDETRSmall(pretrain_weights=str(ckpt), num_classes=n_classes, device="cpu")
    if type(m).__name__ != "RFDETRSmall":
        raise SystemExit(f"checkpoint resolves to {type(m).__name__}, expected RFDETRSmall")
    return m


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--checkpoint", help="default: the single checkpoint_best_total.pth under SPTB_DATA_DIR/train/T38/colab_out")
    ap.add_argument("--expected-sha256", help="overrides train_summary.json")
    ap.add_argument("--allow-unverified", action="store_true", help="scratch/stand-in checkpoints only (no sha256 to check)")
    ap.add_argument("--class-names", help="comma list; only when the checkpoint has no args.class_names")
    ap.add_argument("--out-dir", help="default: SPTB_MODELS_DIR/onnx")
    ap.add_argument("--tiles-dir", default=str(TRAIN_DIR / "dataset" / "valid"))
    ap.add_argument("--n-tiles", type=int, default=24, help="validation tiles for the parity and class-column checks")
    ap.add_argument("--skip-column-check", action="store_true",
                    help="STAND-IN checkpoints with an untrained head only: the class-column check cannot pass there; the entry says SKIPPED")
    ap.add_argument("--static", action="store_true", help="batch-1 ONNX instead of a dynamic batch dimension")
    ap.add_argument("--force", action="store_true", help="overwrite an existing ONNX of the same name")
    ap.add_argument("--placeholders-only", action="store_true", help="only write cv/benchmarks/T38/registry_entry.json")
    ap.add_argument("--entry-out", default=str(BENCH / "registry_entry.json"))
    ap.add_argument("--filled-out", default=str(BENCH / "registry_entry.filled.json"))
    ap.add_argument("--report-out", default=str(paths.get_data_dir() / "reports" / "T38" / f"export_{NAME}.json"))
    ap.add_argument("--copy-provenance", action="store_true", help="copy colab_out env files into cv/benchmarks/T38/colab_env")
    a = ap.parse_args(argv)

    if a.placeholders_only:
        Path(a.entry_out).parent.mkdir(parents=True, exist_ok=True)
        Path(a.entry_out).write_text(json.dumps(_entry(not a.static), indent=2) + "\n", encoding="utf-8")
        print("wrote", a.entry_out)
        return 0

    import torch  # noqa: F401  (fails early in the wrong venv)

    ckpt = _find_checkpoint(a.checkpoint)
    ckpt_sha = sha256_file(ckpt)
    want = _expected_sha(ckpt, a.expected_sha256, a.allow_unverified)
    if want is not None and ckpt_sha != want:
        raise SystemExit(f"checkpoint sha256 {ckpt_sha} != expected {want}")
    print(f"checkpoint {ckpt} sha256 {ckpt_sha} ({'verified' if want else 'UNVERIFIED'})")

    import torch

    raw = torch.load(str(ckpt), map_location="cpu", weights_only=False)  # our own file, sha256 checked above
    names = px.class_names_from_checkpoint(raw)
    if names is None:
        if not a.class_names:
            raise SystemExit("checkpoint has no args.class_names; pass --class-names player,referee")
        names = [n.strip() for n in a.class_names.split(",")]
    n_cols = px.head_columns(raw)
    if n_cols is None:
        raise SystemExit("checkpoint has no class_embed.weight")
    class_map = px.build_class_map(names, n_cols)
    px.require_spec_map(class_map, DETECTOR_SPECS[NAME])
    print("class map", class_map, "head columns", n_cols)
    del raw

    m = _load_rfdetr(ckpt, len(names))
    out_dir = Path(a.out_dir) if a.out_dir else paths.get_models_dir() / "onnx"
    target = out_dir / f"{NAME}.onnx"
    if target.exists() and not a.force:
        raise SystemExit(f"{target} exists; pass --force to overwrite")
    out_dir.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="t38_export_") as tmp:
        produced = Path(m.export(output_dir=tmp, output_name=NAME, opset_version=17, dynamic_batch=not a.static,
                                 format="onnx", verbose=False))
        shutil.copy2(produced, target)
    onnx_sha = sha256_file(target)
    print("ONNX", target, onnx_sha)

    # ---- ONNX vs PyTorch, and the column of every class, on real validation tiles -------------------------------
    import onnxruntime as ort
    from rfdetr.utilities.tensors import nested_tensor_from_tensor_list

    tiles = _val_tiles(a.n_tiles, Path(a.tiles_dir))
    x = np.concatenate([preprocess_rfdetr(bgr, 512, 512) for bgr, _, _ in tiles], axis=0)
    ref_model = _load_rfdetr(ckpt, len(names)).model.model.eval()
    with torch.no_grad():
        o = ref_model(nested_tensor_from_tensor_list(list(torch.from_numpy(x))))
    ref_logits = o["pred_logits"].float().numpy()
    ref_boxes = o["pred_boxes"].float().numpy()
    sess = ort.InferenceSession(str(target), providers=["CPUExecutionProvider"])
    in_name = sess.get_inputs()[0].name
    outs = {o_.name: v for o_, v in zip(sess.get_outputs(), sess.run(None, {in_name: x}))}
    boxes, logits = outs["dets"], outs["labels"]
    parity = {
        "n_tiles": len(tiles),
        "max_abs_diff_boxes": float(np.abs(boxes - ref_boxes).max()),
        "max_abs_diff_logits": float(np.abs(logits - ref_logits).max()),
        "output_names": list(outs),
        "input": {"name": in_name, "shape": list(sess.get_inputs()[0].shape)},
    }
    # a trained model returns near-tied useless queries in another order in PyTorch and ONNX Runtime, so the gate is the
    # comparison on the queries that reach the detector (probability >= runtime min_score); the positional numbers above
    # are kept for information
    conf = px.parity_on_confident(ref_boxes, ref_logits, boxes, logits, min_prob=0.1)
    parity["on_confident_queries"] = conf
    print("parity", parity)
    if conf["n_compared"] == 0:
        raise SystemExit(f"no confident query on the validation tiles to compare: {parity}")
    if conf["unmatched"] or conf["max_box_diff"] > 1e-3 or conf["max_logit_diff"] > 2e-2:
        raise SystemExit(f"ONNX differs from PyTorch on confident queries: {parity}")
    cols = px.infer_class_columns(boxes, logits, [g for _, g, _ in tiles])
    print("class columns measured on validation tiles:", json.dumps(cols))
    if a.skip_column_check:
        print("WARNING: class-column check SKIPPED; this ONNX must not be registered or used for numbers")
    for col, name in ([] if a.skip_column_check else class_map.items()):
        got = cols.get(name)
        if got is None:
            print(f"warning: no validation tile has a '{name}' box that a query covers; column of '{name}' NOT measured")
            if name == "player":
                raise SystemExit("cannot measure the player column")
        elif got["column"] != col or got["share"] < (0.8 if name == "player" else 0.5):
            # `player` is measured on many boxes (>= 0.8 of them must land in its column); a rare class such as `referee`
            # has only a few validation boxes, so its column must be the majority column (the counts are in the report)
            raise SystemExit(f"class '{name}': map says column {col}, tiles say {got}")

    # ---- registry entry (never written into models/registry.json) ------------------------------------------------
    entry = _entry(not a.static)
    entry["source_sha256"] = ckpt_sha
    entry["onnx_sha256_local"] = onnx_sha
    if "dynamic_batch" in entry:
        entry["dynamic_batch"]["onnx_sha256_local"] = onnx_sha
    entry["export"]["check"] = {"parity_vs_pytorch": parity,
                                "class_columns_from_validation_tiles": "SKIPPED (stand-in head)" if a.skip_column_check else cols}
    Path(a.filled_out).parent.mkdir(parents=True, exist_ok=True)
    Path(a.filled_out).write_text(json.dumps(entry, indent=2) + "\n", encoding="utf-8")
    Path(a.report_out).parent.mkdir(parents=True, exist_ok=True)
    Path(a.report_out).write_text(json.dumps({"checkpoint": str(ckpt), "checkpoint_sha256": ckpt_sha, "onnx": str(target),
                                              "onnx_sha256": onnx_sha, "class_map": class_map, "parity": parity,
                                              "class_columns": cols, "packages": _pkg_versions()}, indent=1, default=str),
                                  encoding="utf-8")
    if a.copy_provenance:
        dst = BENCH / "colab_env"
        dst.mkdir(parents=True, exist_ok=True)
        for rel in ("train_summary.json", "env/pip_freeze.txt", "env/nvidia_smi.txt", "env/run_config.json", "train_log.jsonl"):
            src = ckpt.parent / rel
            if src.is_file():
                shutil.copy2(src, dst / Path(rel).name)
    print("filled registry entry:", a.filled_out, "| NEXT: review it, then add it to models/registry.json by hand")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
