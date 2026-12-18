"""T38 Colab bundle: COCO tiles of the train/val clips, manifest, credits and split zip parts (no torch).

Layout of the unzipped bundle (all parts extract into one folder)::

    dataset/train/<clip>_f<frame>_t<tile>.jpg + _annotations.coco.json      (RF-DETR "Roboflow COCO" layout)
    dataset/valid/...                                                        (the validation clip)
    CREDITS.txt, manifest.json

The zip is split into independent archives (``bundle.part01.zip`` ...), each at most ``MAX_PART_BYTES``; each one opens
and extracts on its own. ``bundle_manifest.json`` (kept next to the parts, not inside them) lists the parts with sha256.
Every build step is deterministic (fixed zip timestamps, sorted order), so a rebuild gives byte-identical parts.
"""

from __future__ import annotations

import hashlib
import json
import platform
import zipfile
from pathlib import Path
from typing import Callable, Iterable, Iterator

import cv2
import numpy as np

from sptb_cv.ailabel.export import EVAL_CLIPS
from sptb_cv.train import person_data as pdt

SCHEMA = "t38-bundle-v1"
SEED = 38  # training seed used by the notebook; building the bundle itself uses no randomness
JPEG_QUALITY = 92
MAX_PART_BYTES = 90_000_000  # 90 MB (decimal): safely under a 90 MiB limit
BUNDLE_NAME = "bundle"
SPLIT_DIR = {"train": "train", "val": "valid"}  # RF-DETR Roboflow-COCO folder names
ZIP_DATE = (1980, 1, 1, 0, 0, 0)
CREDIT_LINE = "Scott et al., SoccerTrack v2 (https://huggingface.co/datasets/atomscott/soccertrack-v2), CC BY 4.0"
LABELER_NOTE = (
    "Every box in this dataset was made by an AI ('AI (Antigravity Hydrogen)', F-49; export of T35b), not by a person. "
    "Agreement between AI labellers is not accuracy."
)

FrameSource = Callable[[str, list[int]], Iterator[tuple[int, np.ndarray]]]


class FrameMismatch(RuntimeError):
    """A decoded video frame is not the frame the label packet was made from."""


# ------------------------------------------------------------------------------------------- frames


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def frame_sha256(frame: np.ndarray) -> str:
    return sha256_bytes(np.ascontiguousarray(frame).tobytes())  # same recipe as ailabel.packets.build_packet


def verify_frame(frame: np.ndarray, packet: dict) -> None:
    """The decoded frame must equal the packet's ``image_sha256`` (decoded pixels) and size, else ``FrameMismatch``."""
    h, w = frame.shape[:2]
    where = f"clip {packet.get('clip')} frame {packet.get('frame')}"
    if (w, h) != (int(packet["image_width"]), int(packet["image_height"])):
        raise FrameMismatch(f"{where}: decoded {w}x{h}, packet says {packet['image_width']}x{packet['image_height']}")
    got = frame_sha256(frame)
    if got != packet["image_sha256"]:
        raise FrameMismatch(f"{where}: decoded pixels sha256 {got} != packet image_sha256 {packet['image_sha256']}")


def load_packet(packets_dir: Path | str, frame: int) -> dict:
    return json.loads((Path(packets_dir) / f"f{int(frame):06d}" / "packet.json").read_text(encoding="utf-8"))


def video_frame_source(
    packet_dirs: dict[str, Path], video_for_clip: Callable[[str], Path], rows: Iterable[dict]
) -> FrameSource:
    """Frame source that decodes the clip's video sequentially and checks every frame against its packet.

    Also checks the row's ``packet_hash`` against ``packet.json`` and the video's name/sha256 when the packet records them.
    """
    from sptb_cv.ailabel.packets import read_frames

    hashes: dict[tuple[str, int], str] = {}
    for r in rows:
        hashes[(str(r["clip"]), int(r["frame"]))] = r["packet_hash"]

    def source(clip: str, frames: list[int]) -> Iterator[tuple[int, np.ndarray]]:
        packets = {f: load_packet(packet_dirs[clip], f) for f in frames}
        for f, p in packets.items():
            if p["clip"] != clip or int(p["frame"]) != f:
                raise FrameMismatch(f"packet {packet_dirs[clip]}/f{f:06d} is for clip {p['clip']} frame {p['frame']}")
            if p["packet_hash"] != hashes[(clip, f)]:
                raise FrameMismatch(f"clip {clip} frame {f}: packet_hash differs between labels.jsonl and packet.json")
        video = video_for_clip(clip)
        for f, img in read_frames(video, sorted(frames)):
            verify_frame(img, packets[f])
            yield f, img

    return source


# ------------------------------------------------------------------------------------------- dataset


def _split_stats(rows: list[dict]) -> dict:
    kinds = {"player": 0, "referee": 0, "background": 0, "ignored_low_confidence": 0, "ignored_unknown_role": 0}
    for r in rows:
        k = pdt.role_class(r)
        if k == "ignore":
            kinds["ignored_" + pdt.ignore_reason(r)] += 1
        else:
            kinds[k] += 1
    return kinds


def build_dataset(
    splits: dict[str, list[dict]], frame_source: FrameSource, out_dir: Path | str, jpeg_quality: int = JPEG_QUALITY
) -> dict:
    """Write ``<out_dir>/{train,valid}`` tiles and COCO files. Returns ``{"frames": [...], "stats": {...}, "plans": {...}}``.

    ``splits`` maps ``"train"`` / ``"val"`` to rows that already went through ``person_data.select_training_rows``;
    the leak guard runs again here, so a caller cannot hand in rows of an eval or France-USA clip.
    """
    if set(splits) != {"train", "val"}:
        raise ValueError(f"splits must be exactly train and val, got {sorted(splits)}")
    for rows in splits.values():
        for r in rows:
            if pdt.is_forbidden_clip(r["clip"]):
                raise pdt.LeakError(f"row of forbidden clip {r['clip']!r} given to build_dataset")
    out = Path(out_dir)
    frames_info: list[dict] = []
    stats: dict[str, dict] = {}
    plans: dict[str, dict] = {}
    for split in ("train", "val"):
        rows = splits[split]
        sdir = out / SPLIT_DIR[split]
        sdir.mkdir(parents=True, exist_ok=True)
        images: list[dict] = []
        annos: list[dict] = []
        n_ign_rects = n_partial = n_lost = n_empty = 0
        groups = pdt.group_frames(rows)
        by_clip: dict[str, list[int]] = {}
        for clip, frame in groups:
            by_clip.setdefault(clip, []).append(frame)
        for clip in sorted(by_clip):
            wanted = sorted(by_clip[clip])
            got = set()
            for frame, img in frame_source(clip, wanted):
                got.add(frame)
                g = groups[(clip, frame)]
                w, h = g["width"], g["height"]
                if img.shape[:2] != (h, w):
                    raise FrameMismatch(f"clip {clip} frame {frame}: frame is {img.shape[1]}x{img.shape[0]}, rows say {w}x{h}")
                tiles = pdt.tile_boxes(w, h)
                plans.setdefault(f"{w}x{h}", pdt.tile_plan_info(w, h))
                for r in g["rows"]:
                    if pdt.role_class(r) in ("player", "referee") and not pdt.target_in_some_tile(r, tiles, w, h):
                        n_lost += 1
                n_tiles = 0
                for ti, tile in enumerate(tiles):
                    lab = pdt.tile_labels(g["rows"], tile, w, h)
                    x0, y0, x1, y1 = tile
                    crop = pdt.mask_ignored(img[y0:y1, x0:x1], lab.targets, lab.ignores)
                    ok, buf = cv2.imencode(".jpg", crop, [cv2.IMWRITE_JPEG_QUALITY, int(jpeg_quality)])
                    if not ok:
                        raise RuntimeError(f"cannot encode tile {clip} f{frame} t{ti}")
                    name = f"{clip}_f{frame:06d}_t{ti:02d}.jpg"
                    (sdir / name).write_bytes(buf.tobytes())
                    image_id = len(images) + 1
                    images.append({"id": image_id, "file_name": name, "width": x1 - x0, "height": y1 - y0,
                                   "clip": clip, "frame": frame, "tile_index": ti, "tile_xyxy": [x0, y0, x1, y1],
                                   "n_ignore_regions": len(lab.ignores)})
                    for cat, bx1, by1, bx2, by2 in lab.targets:
                        bbox = pdt.to_coco_bbox(bx1, by1, bx2, by2)
                        annos.append({"id": len(annos) + 1, "image_id": image_id, "category_id": pdt.CATEGORY_ID[cat],
                                      "bbox": bbox, "area": round(bbox[2] * bbox[3], 2), "iscrowd": 0})
                    n_ign_rects += len(lab.ignores)
                    n_partial += lab.partial_to_ignore
                    n_empty += not (lab.targets or lab.ignores)
                    n_tiles += 1
                frames_info.append({"clip": clip, "frame": frame, "split": split, "width": w, "height": h,
                                    "n_tiles": n_tiles, "packet_hash": g["rows"][0]["packet_hash"],
                                    "image_sha256": frame_sha256(img)})
            if got != set(wanted):
                raise FrameMismatch(f"clip {clip}: frame source did not return frames {sorted(set(wanted) - got)}")
        coco = {
            "info": {"description": "T38 person tiles (labels by AI, see CREDITS.txt)", "schema": SCHEMA, "split": split},
            "licenses": [{"id": 1, "name": "CC BY 4.0", "url": "https://creativecommons.org/licenses/by/4.0/"}],
            "categories": [{"id": pdt.CATEGORY_ID[n], "name": n, "supercategory": "none"} for n in pdt.CLASS_NAMES],
            "images": images, "annotations": annos,
        }
        (sdir / "_annotations.coco.json").write_text(json.dumps(coco, sort_keys=True), encoding="utf-8")
        per_class = {n: sum(a["category_id"] == pdt.CATEGORY_ID[n] for a in annos) for n in pdt.CLASS_NAMES}
        stats[split] = {
            "clips": sorted(by_clip), "frames": len(groups), "tiles": len(images), "tiles_without_any_label": n_empty,
            "annotations": per_class, "ignore_regions": n_ign_rects, "targets_demoted_to_ignore_by_tile_edge": n_partial,
            "targets_in_no_tile": n_lost, "boxes_frame_level": _split_stats(rows),
        }
    frames_info.sort(key=lambda f: (f["split"], f["clip"], f["frame"]))
    return {"frames": frames_info, "stats": stats, "plans": plans}


# ------------------------------------------------------------------------------------------- manifest, credits


def _file_table(root: Path, rels: Iterable[str]) -> dict[str, dict]:
    table = {}
    for rel in sorted(rels):
        data = (root / rel).read_bytes()
        table[rel] = {"sha256": sha256_bytes(data), "bytes": len(data)}
    return table


def credits_text(val_clip: str, train_clips: list[str]) -> str:
    return "\n".join([
        "SPTRACKBALL T38 training bundle",
        "",
        "Images: tiles cut from SoccerTrack v2 match footage.",
        f"Credit: {CREDIT_LINE}",
        "License of the data: CC BY 4.0 (attribution required). Derived tiles and labels keep CC BY 4.0.",
        "",
        "Labels: " + LABELER_NOTE,
        "Labels were not made by a person and have not been checked by one (F-41/F-46/F-49).",
        "",
        f"Train clips: {', '.join(train_clips)}",
        f"Validation clip: {val_clip}",
        "The measurement clips (117093, 118578, 132877) and every France-USA clip are NOT part of this bundle.",
        "",
    ])


def write_manifest_and_credits(root: Path | str, info: dict, export_info: dict, val_clip: str) -> dict:
    """Write ``CREDITS.txt`` and ``manifest.json`` next to ``dataset/`` and return the manifest dict."""
    root = Path(root)
    train_clips = info["stats"]["train"]["clips"]
    (root / "CREDITS.txt").write_text(credits_text(val_clip, train_clips), encoding="utf-8")
    dataset_files = [p.relative_to(root).as_posix() for p in (root / "dataset").rglob("*") if p.is_file()]
    files = _file_table(root, dataset_files + ["CREDITS.txt"])
    frames = info["frames"]
    clips_in = {f["clip"] for f in frames}
    if any(pdt.is_forbidden_clip(c) for c in clips_in):
        raise pdt.LeakError(f"manifest would list a forbidden clip: {sorted(c for c in clips_in if pdt.is_forbidden_clip(c))}")
    manifest = {
        "schema": SCHEMA,
        "seed": SEED,
        "bundle_randomness": "none (sorted order, fixed zip timestamps); SEED is the training seed",
        "source_export": export_info,
        "selection": {
            "rule": "rows with split == 'train' of the T35b export; one train clip is the validation clip",
            "train_clips": train_clips, "val_clip": val_clip, "eval_clips_excluded": list(EVAL_CLIPS),
            "forbidden_clip_prefixes": list(pdt.FORBIDDEN_CLIP_PREFIXES),
        },
        "classes": {"names": list(pdt.CLASS_NAMES), "category_ids": pdt.CATEGORY_ID},
        "rules": {
            "background": "role 'other' with confidence 'high' (no annotation, pixels kept)",
            "ignore_region": f"confidence != 'high', role 'unknown', or a target with < {pdt.MIN_VISIBLE_FRAC:.0%} visible in "
                             f"the tile: no annotation, pixels filled with grey {pdt.IGNORE_FILL} (not under kept targets)",
            "tile_edge": f"clipped box kept when >= {pdt.MIN_VISIBLE_FRAC:.0%} of its frame-clamped area is visible and "
                         f">= {pdt.MIN_BOX_PX:g} px wide and high",
            "tiles": "runtime tile plan (cvio.config.resolve_tiles, detector.strategy=tiled, tiles=auto, input 512x512)",
            "jpeg_quality": JPEG_QUALITY,
        },
        "tile_plans": info["plans"],
        "labeler_note": LABELER_NOTE,
        "credit": CREDIT_LINE,
        "built_with": {"python": platform.python_version(), "opencv": cv2.__version__, "numpy": np.__version__},
        "stats": info["stats"],
        "frames": frames,
        "files": files,
    }
    (root / "manifest.json").write_text(json.dumps(manifest, indent=1, sort_keys=True), encoding="utf-8")
    return manifest


# ------------------------------------------------------------------------------------------- zip parts


def _zinfo(arcname: str) -> zipfile.ZipInfo:
    zi = zipfile.ZipInfo(arcname, date_time=ZIP_DATE)
    zi.external_attr = 0o644 << 16
    zi.compress_type = zipfile.ZIP_STORED if arcname.endswith(".jpg") else zipfile.ZIP_DEFLATED
    return zi


def _est_size(root: Path, rel: str) -> int:
    return (root / rel).stat().st_size + 2 * len(rel) + 140  # local header + central directory entry, generous


def make_parts(root: Path | str, max_part_bytes: int = MAX_PART_BYTES) -> list[dict]:
    """Pack ``dataset/``, ``CREDITS.txt`` and ``manifest.json`` into independent zips of at most ``max_part_bytes``.

    ``manifest.json``, ``CREDITS.txt`` and the annotation files come first so part01 carries them. Old ``bundle.part*.zip``
    in ``root`` are removed first. Returns ``[{"name", "bytes", "sha256", "members"}]``.
    """
    root = Path(root)
    for old in root.glob(f"{BUNDLE_NAME}.part*.zip"):
        old.unlink()
    rels = [p.relative_to(root).as_posix() for p in (root / "dataset").rglob("*") if p.is_file()] + ["CREDITS.txt", "manifest.json"]
    head = ["manifest.json", "CREDITS.txt"] + sorted(r for r in rels if r.endswith(".coco.json"))
    rest = sorted(r for r in rels if r not in head)
    order = head + rest
    budget = max_part_bytes - 22 - 64  # end-of-central-directory record + slack
    groups: list[list[str]] = [[]]
    used = 0
    for rel in order:
        size = _est_size(root, rel)
        if size > budget:
            raise ValueError(f"{rel} ({size} bytes) is larger than the part limit {max_part_bytes}")
        if used + size > budget and groups[-1]:
            groups.append([])
            used = 0
        groups[-1].append(rel)
        used += size
    parts = []
    for i, members in enumerate(groups, start=1):
        name = f"{BUNDLE_NAME}.part{i:02d}.zip"
        with zipfile.ZipFile(root / name, "w") as z:
            for rel in members:
                z.writestr(_zinfo(rel), (root / rel).read_bytes())
        size = (root / name).stat().st_size
        if size > max_part_bytes:
            raise ValueError(f"{name} is {size} bytes, over the limit {max_part_bytes}")
        parts.append({"name": name, "bytes": size, "sha256": sha256_bytes((root / name).read_bytes()), "members": members})
    return parts


def write_bundle_manifest(root: Path | str, parts: list[dict], manifest: dict, max_part_bytes: int = MAX_PART_BYTES) -> dict:
    """``bundle_manifest.json`` (next to the parts): part names/sizes/sha256 and the hash of the inner manifest."""
    root = Path(root)
    bm = {
        "schema": SCHEMA + "-parts",
        "parts": [{k: p[k] for k in ("name", "bytes", "sha256", "members")} for p in parts],
        "total_bytes": sum(p["bytes"] for p in parts),
        "max_part_bytes": max_part_bytes,
        "inner_manifest_sha256": sha256_bytes((root / "manifest.json").read_bytes()),
        "source_export_sha256": manifest["source_export"]["labels_sha256"],
        "how_to_use": "put all bundle.part*.zip and this file in one Drive folder; the Colab notebook verifies the sha256 "
                      "of every part, extracts them into one folder and verifies every file against manifest.json",
    }
    (root / "bundle_manifest.json").write_text(json.dumps(bm, indent=1, sort_keys=True), encoding="utf-8")
    return bm


def verify_parts(root: Path | str) -> None:
    """Re-check the parts against ``bundle_manifest.json`` (sha256 and size); raises ``ValueError`` on any difference."""
    root = Path(root)
    bm = json.loads((root / "bundle_manifest.json").read_text(encoding="utf-8"))
    for p in bm["parts"]:
        data = (root / p["name"]).read_bytes()
        got = sha256_bytes(data)
        if got != p["sha256"] or len(data) != p["bytes"]:
            raise ValueError(f"{p['name']}: sha256/size {got}/{len(data)} differs from bundle_manifest.json")
