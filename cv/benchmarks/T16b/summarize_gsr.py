"""One streaming pass over a GSR file: structure summary + compact numpy cache of ball/person boxes.

Usage (PYTHONPATH=cv/src):
    python summarize_gsr.py --gsr <117093_1st.json> --out-dir <dir under SPTB_DATA_DIR>

Never loads the whole JSON. Writes `<name>_summary.json` and `<name>_boxes.npz` (outside git).
"""

from __future__ import annotations

import argparse
import json
import time
from collections import Counter, defaultdict
from pathlib import Path

import numpy as np

from sptb_cv import paths
from sptb_cv.ball.gsr import GsrStream


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--gsr", type=Path, required=True)
    ap.add_argument("--out-dir", type=Path, default=paths.get_data_dir() / "cache" / "T16b")
    args = ap.parse_args()
    args.out_dir.mkdir(parents=True, exist_ok=True)
    stream = GsrStream(args.gsr)
    name = args.gsr.stem

    t0 = time.time()
    info = stream.read_info()
    categories = list(stream.iter_array("categories"))
    cat_names = {c["id"]: c["name"] for c in categories}

    # images: order, flags
    image_ids: list[str] = []
    file_names: list[str] = []
    image_keys: Counter[str] = Counter()
    flag_counts: Counter[str] = Counter()
    sizes: Counter[tuple[int, int]] = Counter()
    for img in stream.iter_array("images"):
        image_ids.append(str(img["image_id"]))
        file_names.append(img["file_name"])
        image_keys.update(img.keys())
        for k, v in img.items():
            if isinstance(v, bool):
                flag_counts[f"{k}={v}"] += 1
        sizes[(img["width"], img["height"])] += 1
    id_to_frame = {iid: i for i, iid in enumerate(image_ids)}
    # file_name 000001.jpg is 1-based -> frame0 = number - 1
    nums = [int(Path(f).stem) for f in file_names]
    contiguous = nums == list(range(nums[0], nums[0] + len(nums)))

    ann_count: Counter[str] = Counter()
    ann_keys: dict[str, Counter[str]] = defaultdict(Counter)
    ann_attr_keys: dict[str, Counter[str]] = defaultdict(Counter)
    ann_attr_vals: dict[str, Counter[str]] = defaultdict(Counter)
    bbox_keys: dict[str, Counter[str]] = defaultdict(Counter)
    ball_samples: list[dict] = []
    rows: list[tuple[int, int, int, float, float, float, float]] = []  # frame, cat, track, cx, cy, w, h
    ball_rows: list[tuple[int, float, float, float, float]] = []
    ball_pitch: list[tuple[int, float, float]] = []
    missing_image = 0
    n_ann = 0
    for ann in stream.iter_array("annotations"):
        n_ann += 1
        cid = ann.get("category_id")
        cname = cat_names.get(cid, str(cid))
        ann_count[cname] += 1
        ann_keys[cname].update(ann.keys())
        if cname == "pitch":
            continue
        for k, v in (ann.get("attributes") or {}).items():
            ann_attr_keys[cname][k] += 1
            if k in ("visibility", "occluded", "ignore", "role", "team", "supercategory"):
                ann_attr_vals[cname][f"{k}={v}"] += 1
        box = ann.get("bbox_image")
        if box:
            bbox_keys[cname].update(box.keys())
        frame = id_to_frame.get(str(ann.get("image_id")))
        if frame is None:
            missing_image += 1
            continue
        if box:
            rows.append(
                (
                    frame,
                    int(cid),
                    int(ann.get("track_id", -1)),
                    float(box["x_center"]),
                    float(box["y_center"]),
                    float(box["w"]),
                    float(box["h"]),
                )
            )
        if cname == "ball":
            if len(ball_samples) < 3:
                ball_samples.append(ann)
            if box:
                ball_rows.append((frame, float(box["x_center"]), float(box["y_center"]), float(box["w"]), float(box["h"])))
            bp = ann.get("bbox_pitch")
            if bp:
                ball_pitch.append((frame, float(bp.get("x_bottom_middle", np.nan)), float(bp.get("y_bottom_middle", np.nan))))

    arr = np.array(rows, dtype=np.float64)
    np.savez_compressed(
        args.out_dir / f"{name}_boxes.npz",
        rows=arr,
        columns=np.array(["frame0", "category_id", "track_id", "cx", "cy", "w", "h"]),
    )
    ball = np.array(ball_rows, dtype=np.float64).reshape(-1, 5)
    n_frames = len(image_ids)
    ball_frames = np.unique(ball[:, 0].astype(int)) if len(ball) else np.array([], dtype=int)
    per_frame = Counter(ball[:, 0].astype(int).tolist())
    summary = {
        "file": str(args.gsr),
        "size_bytes": args.gsr.stat().st_size,
        "info": info,
        "categories": categories,
        "n_images": n_frames,
        "image_keys": dict(image_keys),
        "image_bool_flag_counts": dict(flag_counts),
        "image_sizes": {f"{w}x{h}": c for (w, h), c in sizes.items()},
        "first_file_name": file_names[0],
        "last_file_name": file_names[-1],
        "file_name_numbers_contiguous": contiguous,
        "first_file_number": nums[0],
        "n_annotations": n_ann,
        "annotations_by_category": dict(ann_count),
        "annotation_keys_by_category": {k: dict(v) for k, v in ann_keys.items()},
        "attribute_keys_by_category": {k: dict(v) for k, v in ann_attr_keys.items()},
        "attribute_values_by_category": {k: dict(v) for k, v in ann_attr_vals.items()},
        "bbox_image_keys_by_category": {k: dict(v) for k, v in bbox_keys.items()},
        "annotations_with_unknown_image_id": missing_image,
        "ball_annotation_samples": ball_samples,
        "ball_annotation_count": int(len(ball)),
        "ball_frames_with_annotation": int(len(ball_frames)),
        "ball_coverage_pct_of_images": 100.0 * len(ball_frames) / max(1, n_frames),
        "ball_annotations_per_frame_hist": dict(Counter(per_frame.values())),
        "ball_first_frame0": int(ball_frames.min()) if len(ball_frames) else None,
        "ball_last_frame0": int(ball_frames.max()) if len(ball_frames) else None,
        "ball_w_stats": _stats(ball[:, 3]) if len(ball) else None,
        "ball_h_stats": _stats(ball[:, 4]) if len(ball) else None,
        "ball_x_stats": _stats(ball[:, 1]) if len(ball) else None,
        "ball_y_stats": _stats(ball[:, 2]) if len(ball) else None,
        "ball_pitch_coord_samples": ball_pitch[:5],
        "elapsed_s": time.time() - t0,
    }
    (args.out_dir / f"{name}_summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(json.dumps({k: v for k, v in summary.items() if k not in ("ball_annotation_samples",)}, indent=1)[:6000])
    return 0


def _stats(a: np.ndarray) -> dict[str, float]:
    return {
        "min": float(a.min()),
        "p5": float(np.percentile(a, 5)),
        "median": float(np.median(a)),
        "p95": float(np.percentile(a, 95)),
        "max": float(a.max()),
        "mean": float(a.mean()),
    }


if __name__ == "__main__":
    raise SystemExit(main())
