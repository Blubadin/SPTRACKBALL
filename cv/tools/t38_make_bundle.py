"""T38 step 1 (local): build the Colab training bundle from the T35b AI-label export.

    cv\\.venv\\Scripts\\python cv\\tools\\t38_make_bundle.py            (defaults: export t35b_200, out <data>\\train\\T38)

Reads ``labels.jsonl`` + ``manifest.json`` of the export, keeps ``split == "train"`` rows only (hard failure if an eval clip
or a France-USA clip would enter), decodes each labelled frame from its source video and checks it against the label packet
(``image_sha256`` of the decoded pixels), cuts runtime-style tiles, writes COCO files, ``manifest.json``, ``CREDITS.txt``,
independent zip parts (<= 90 MB each) and ``bundle_manifest.json``. Labels were made by an AI, not by a person (F-41/F-49).
No GPU, no network. Paths come from SPTB_DATA_DIR (default C:\\SPTRACKBALL\\data).
"""

from __future__ import annotations

import argparse
import json
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from sptb_cv import paths  # noqa: E402
from sptb_cv.ailabel.packets import default_video_path  # noqa: E402
from sptb_cv.train import person_bundle as pb  # noqa: E402
from sptb_cv.train import person_data as pdt  # noqa: E402


def main(argv: list[str] | None = None) -> int:
    data = paths.get_data_dir()
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--export-dir", type=Path, default=data / "labels" / "ai" / "export" / "t35b_200")
    ap.add_argument("--out-dir", type=Path, default=data / "train" / "T38")
    ap.add_argument("--val-clip", default=pdt.VAL_CLIP)
    ap.add_argument("--max-part-mb", type=float, default=pb.MAX_PART_BYTES / 1e6)
    args = ap.parse_args(argv)

    labels = args.export_dir.resolve() / "labels.jsonl"
    manifest_path = args.export_dir.resolve() / "manifest.json"
    out = args.out_dir.resolve()
    max_bytes = int(args.max_part_mb * 1_000_000)

    rows, labels_sha = pdt.read_export(labels, manifest_path)
    export_manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    extra_eval = pdt.read_export_eval_clips(labels, manifest_path)
    train, val = pdt.select_training_rows(rows, val_clip=args.val_clip, extra_eval=extra_eval)
    print(f"export rows {len(rows)} (sha256 {labels_sha[:12]}...), train rows {len(train)}, val rows {len(val)}")
    print("train clips:", sorted({r['clip'] for r in train}), "val clip:", args.val_clip)

    packet_dirs = {}
    for e in export_manifest["frames"]:
        if e["clip"] is not None and e["status"] == "exported":
            packet_dirs[str(e["clip"])] = Path(e["packets_dir"])
    source = pb.video_frame_source(packet_dirs, default_video_path, train + val)

    dataset = out / "dataset"
    if dataset.exists():
        shutil.rmtree(dataset)  # our own output folder: rebuilt from scratch every time
    out.mkdir(parents=True, exist_ok=True)
    t0 = time.time()
    info = pb.build_dataset({"train": train, "val": val}, source, dataset)
    print(f"dataset built in {time.time() - t0:.0f} s; every decoded frame matched its packet image_sha256")

    export_info = {
        "labels_path": str(labels), "labels_sha256": labels_sha, "manifest_sha256": pdt.sha256_file(manifest_path),
        "rows_total": len(rows), "export_totals": export_manifest["totals"], "labelers": export_manifest.get("labelers"),
        "prompt_versions": export_manifest.get("prompt_versions"),
    }
    manifest = pb.write_manifest_and_credits(out, info, export_info, args.val_clip)
    parts = pb.make_parts(out, max_bytes)
    pb.write_bundle_manifest(out, parts, manifest, max_bytes)
    pb.verify_parts(out)

    print(json.dumps(info["stats"], indent=1))
    for p in parts:
        print(f"  {p['name']}  {p['bytes'] / 1e6:7.2f} MB  {len(p['members'])} files  sha256 {p['sha256'][:16]}...")
    print(f"total {sum(p['bytes'] for p in parts) / 1e6:.2f} MB in {len(parts)} parts -> {out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
