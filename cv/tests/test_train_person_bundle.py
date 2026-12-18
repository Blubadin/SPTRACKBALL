"""T38: Colab bundle (COCO tiles + manifest + credits + split zip). Synthetic frames only, no real video, no GPU."""

from __future__ import annotations

import hashlib
import json
import zipfile
from pathlib import Path

import numpy as np
import pytest

from sptb_cv.train import person_bundle as pb
from sptb_cv.train import person_data as pd

FW, FH = 800, 600


def _row(clip, frame, role="player", conf="high", box=(100, 100, 140, 180), split="train"):
    return {
        "clip": clip, "frame": frame, "split": split, "role": role, "team": "A", "confidence": conf,
        "box": dict(zip(("x1", "y1", "x2", "y2"), map(float, box))), "source": "ok",
        "frame_width": FW, "frame_height": FH, "labeler": "AI (Antigravity Hydrogen)", "arm": "adjudicate",
        "packet_hash": f"ph-{clip}-{frame}", "prompt_version": "v2", "proposal_id": 0, "cv_score": 0.9,
    }


def _rows():
    rows = []
    for clip in ("117092", "118575", "132831"):
        for frame in (3, 7):
            rows += [_row(clip, frame, box=(100, 100, 140, 180)),
                     _row(clip, frame, role="referee", box=(300, 200, 340, 290)),
                     _row(clip, frame, role="other", box=(500, 100, 530, 170)),
                     _row(clip, frame, role="player", conf="low", box=(600, 400, 640, 480)),
                     _row(clip, frame, role="unknown", conf="high", box=(50, 450, 90, 530))]
    return rows


def _frame(clip: str, frame: int) -> np.ndarray:
    seed = int(clip) + frame
    return np.random.default_rng(seed).integers(0, 255, (FH, FW, 3), dtype=np.uint8)  # noisy: JPEG does not shrink it


def _frame_source(clip, frames):
    for f in sorted(frames):
        yield f, _frame(clip, f)


@pytest.fixture()
def built(tmp_path):
    rows = _rows()
    train, val = pd.select_training_rows(rows, val_clip="132831")
    info = pb.build_dataset({"train": train, "val": val}, _frame_source, tmp_path / "dataset")
    return tmp_path, info, train, val


# ------------------------------------------------------------------------------------------- dataset


def test_dataset_layout_and_coco_files(built):
    root, info, _, _ = built
    ds = root / "dataset"
    assert (ds / "train" / "_annotations.coco.json").is_file() and (ds / "valid" / "_annotations.coco.json").is_file()
    coco = json.loads((ds / "train" / "_annotations.coco.json").read_text())
    assert [c["name"] for c in coco["categories"]] == ["player", "referee"]
    assert [c["id"] for c in coco["categories"]] == [1, 2]
    assert coco["images"] and coco["annotations"]
    ids = {im["id"] for im in coco["images"]}
    assert all(a["image_id"] in ids for a in coco["annotations"])
    for im in coco["images"]:
        assert (ds / "train" / im["file_name"]).is_file()
    for a in coco["annotations"]:
        x, y, w, h = a["bbox"]
        im = next(i for i in coco["images"] if i["id"] == a["image_id"])
        assert x >= 0 and y >= 0 and x + w <= im["width"] + 1e-6 and y + h <= im["height"] + 1e-6
        assert a["category_id"] in (1, 2) and a["iscrowd"] == 0


def test_dataset_contains_no_eval_or_france_usa_frames(built):
    root, info, _, _ = built
    for split_dir in ("train", "valid"):
        coco = json.loads((root / "dataset" / split_dir / "_annotations.coco.json").read_text())
        for im in coco["images"]:
            assert im["clip"] not in ("117093", "118578", "132877")
            assert not im["clip"].lower().startswith("fra-usa")
            assert not im["file_name"].lower().startswith(("117093", "118578", "132877", "fra-usa"))
    assert {f["clip"] for f in info["frames"] if f["split"] == "train"} == {"117092", "118575"}
    assert {f["clip"] for f in info["frames"] if f["split"] == "val"} == {"132831"}


def test_build_refuses_rows_from_forbidden_clips(tmp_path):
    bad = _rows() + [_row("117093", 3, split="train")]
    with pytest.raises(pd.LeakError):
        pb.build_dataset({"train": [r for r in bad if r["clip"] != "132831"],
                          "val": [r for r in bad if r["clip"] == "132831"]}, _frame_source, tmp_path / "d")
    with pytest.raises(pd.LeakError):
        pb.build_dataset({"train": [_row("fra-usa_005", 1)], "val": [_row("132831", 1)]}, _frame_source, tmp_path / "d2")


def test_low_confidence_boxes_are_masked_grey_and_never_annotated(built):
    root, info, _, _ = built
    coco = json.loads((root / "dataset" / "train" / "_annotations.coco.json").read_text())
    import cv2
    # the low-confidence box (600,400)-(640,480) lies in some tile; find a tile that contains it and check grey pixels
    hit = 0
    for im in coco["images"]:
        x0, y0, x1, y1 = im["tile_xyxy"]
        if x0 <= 600 and x1 >= 640 and y0 <= 400 and y1 >= 480:
            img = cv2.imread(str(root / "dataset" / "train" / im["file_name"]))
            patch = img[400 - y0 : 480 - y0, 600 - x0 : 640 - x0]
            # JPEG blurs a little: compare the mean to the fill value
            assert abs(float(patch.mean()) - pd.IGNORE_FILL) < 6
            hit += 1
    assert hit >= 1
    assert info["stats"]["train"]["boxes_frame_level"]["ignored_low_confidence"] == 2 * 2 * 1  # 2 clips x 2 frames x 1 box
    assert info["stats"]["train"]["boxes_frame_level"]["ignored_unknown_role"] == 4


def test_stats_count_classes_and_tiles(built):
    _, info, train, val = built
    st = info["stats"]["train"]
    assert st["frames"] == 4 and info["stats"]["val"]["frames"] == 2
    assert st["boxes_frame_level"]["player"] == 4 and st["boxes_frame_level"]["referee"] == 4
    assert st["boxes_frame_level"]["background"] == 4
    assert st["tiles"] > 0 and st["annotations"]["player"] > 0 and st["annotations"]["referee"] > 0


# ------------------------------------------------------------------------------------------- frame verification


def test_verify_frame_detects_pixel_and_size_mismatch():
    img = _frame("117092", 3)
    good = {"image_sha256": hashlib.sha256(np.ascontiguousarray(img).tobytes()).hexdigest(),
            "image_width": FW, "image_height": FH, "clip": "117092", "frame": 3}
    pb.verify_frame(img, good)
    bad = dict(good, image_sha256="0" * 64)
    with pytest.raises(pb.FrameMismatch):
        pb.verify_frame(img, bad)
    with pytest.raises(pb.FrameMismatch):
        pb.verify_frame(img[:-1], good)


# ------------------------------------------------------------------------------------------- manifest, credits, parts


def _bundle(tmp_path, max_bytes=700_000):
    rows = _rows()
    train, val = pd.select_training_rows(rows, val_clip="132831")
    info = pb.build_dataset({"train": train, "val": val}, _frame_source, tmp_path / "dataset")
    export_info = {"labels_sha256": "e" * 64, "labels_path": "labels.jsonl", "manifest_sha256": "f" * 64,
                   "rows_total": len(rows)}
    man = pb.write_manifest_and_credits(tmp_path, info, export_info, val_clip="132831")
    parts = pb.make_parts(tmp_path, max_part_bytes=max_bytes)
    return tmp_path, man, parts


def test_manifest_has_sha256_of_every_file_seed_classes_and_source_export(tmp_path):
    root, man, _ = _bundle(tmp_path)
    inner = json.loads((root / "manifest.json").read_text())
    assert inner["seed"] == pb.SEED and inner["classes"]["names"] == ["player", "referee"]
    assert inner["source_export"]["labels_sha256"] == "e" * 64
    on_disk = {p.relative_to(root).as_posix() for p in (root / "dataset").rglob("*") if p.is_file()} | {"CREDITS.txt"}
    assert set(inner["files"]) == on_disk
    for rel, meta in inner["files"].items():
        data = (root / rel).read_bytes()
        assert meta["sha256"] == hashlib.sha256(data).hexdigest() and meta["bytes"] == len(data)
    assert inner["frames"] and all({"clip", "frame", "split", "image_sha256", "packet_hash"} <= set(f) for f in inner["frames"])
    assert inner["selection"]["eval_clips_excluded"] == ["117093", "118578", "132877"]


def test_manifest_frame_list_has_no_eval_or_france_usa(tmp_path):
    root, _, _ = _bundle(tmp_path)
    inner = json.loads((root / "manifest.json").read_text())
    assert not any(f["clip"] in ("117093", "118578", "132877") or f["clip"].startswith("fra-usa") for f in inner["frames"])
    assert not any(rel.split("/")[-1].startswith(("117093", "118578", "132877", "fra-usa")) for rel in inner["files"])


def test_credits_mention_license_credit_and_ai_labeler(tmp_path):
    root, _, _ = _bundle(tmp_path)
    text = (root / "CREDITS.txt").read_text(encoding="utf-8")
    assert "CC BY 4.0" in text and "Scott et al." in text and "SoccerTrack" in text
    assert "AI (Antigravity Hydrogen)" in text and "not made by a person" in text.lower().replace("\n", " ")


def test_parts_respect_size_limit_each_extracts_alone_and_cover_all_files(tmp_path):
    root, man, parts = _bundle(tmp_path, max_bytes=700_000)
    assert len(parts) >= 3, "the synthetic noise tiles are large enough to need several parts"
    names = [p["name"] for p in parts]
    assert names == [f"bundle.part{i:02d}.zip" for i in range(1, len(parts) + 1)]
    inner = json.loads((root / "manifest.json").read_text())
    seen: set[str] = set()
    for p in parts:
        zp = root / p["name"]
        assert zp.stat().st_size <= 700_000 and p["bytes"] == zp.stat().st_size
        assert hashlib.sha256(zp.read_bytes()).hexdigest() == p["sha256"]
        out = tmp_path / "x" / p["name"]
        with zipfile.ZipFile(zp) as z:  # independent zip: opens and extracts on its own
            assert z.testzip() is None
            z.extractall(out)
            members = [m for m in z.namelist()]
        for m in members:
            seen.add(m)
            data = (out / m).read_bytes()
            if m != "manifest.json":
                assert hashlib.sha256(data).hexdigest() == inner["files"][m]["sha256"]
    assert seen == set(inner["files"]) | {"manifest.json"}
    assert "manifest.json" in zipfile.ZipFile(root / names[0]).namelist()  # part01 carries the manifest


def test_bundle_manifest_lists_parts_with_hashes_and_is_deterministic(tmp_path):
    root, man, parts = _bundle(tmp_path / "a")
    bm = pb.write_bundle_manifest(root, parts, man, max_part_bytes=700_000)
    data = json.loads((root / "bundle_manifest.json").read_text())
    assert data["parts"] == [{k: p[k] for k in ("name", "bytes", "sha256", "members")} for p in parts]
    assert data["total_bytes"] == sum(p["bytes"] for p in parts)
    assert data["max_part_bytes"] == 700_000 and data["inner_manifest_sha256"] == hashlib.sha256(
        (root / "manifest.json").read_bytes()).hexdigest()
    root2, _, parts2 = _bundle(tmp_path / "b")
    assert [p["sha256"] for p in parts] == [p["sha256"] for p in parts2]


def test_verify_parts_helper_catches_tampering(tmp_path):
    root, man, parts = _bundle(tmp_path)
    pb.write_bundle_manifest(root, parts, man)
    pb.verify_parts(root)  # clean bundle passes
    (root / parts[0]["name"]).write_bytes((root / parts[0]["name"]).read_bytes() + b"x")
    with pytest.raises(ValueError, match="sha256"):
        pb.verify_parts(root)


def test_single_file_larger_than_limit_is_an_error(tmp_path):
    rows = _rows()
    train, val = pd.select_training_rows(rows, val_clip="132831")
    pb.build_dataset({"train": train, "val": val}, _frame_source, tmp_path / "dataset")
    pb.write_manifest_and_credits(tmp_path, pb.build_dataset({"train": train, "val": val}, _frame_source,
                                                            tmp_path / "dataset"),
                                  {"labels_sha256": "e" * 64, "labels_path": "l", "manifest_sha256": "f" * 64,
                                   "rows_total": 1}, val_clip="132831")
    with pytest.raises(ValueError, match="larger than"):
        pb.make_parts(tmp_path, max_part_bytes=1000)
