"""T38: person-detector training data (AI labels of T35b) -> tiles. Pure NumPy, no torch, no video, no GPU."""

from __future__ import annotations

import hashlib
import json
from pathlib import Path

import numpy as np
import pytest

from sptb_cv.cvio.config import resolve_tiles
from sptb_cv.train import person_data as pd


def _row(clip="117092", frame=10, role="player", conf="high", box=(100, 100, 140, 180), split="train", **kw):
    r = {
        "clip": clip, "frame": frame, "split": split, "role": role, "team": "A", "confidence": conf,
        "box": dict(zip(("x1", "y1", "x2", "y2"), map(float, box))), "source": "ok",
        "frame_width": 1000, "frame_height": 800, "labeler": "AI (Antigravity Hydrogen)", "arm": "adjudicate",
        "packet_hash": "p", "prompt_version": "v2", "proposal_id": 0, "cv_score": 0.9,
    }
    r.update(kw)
    return r


def _write_export(tmp_path: Path, rows: list[dict], eval_clips=("117093", "118578", "132877")) -> Path:
    blob = "".join(json.dumps(r, sort_keys=True) + "\n" for r in rows).encode("ascii")
    (tmp_path / "labels.jsonl").write_bytes(blob)
    man = {"schema": "ailabel-export-v1", "labels_sha256": hashlib.sha256(blob).hexdigest(),
           "eval_clips": list(eval_clips)}
    (tmp_path / "manifest.json").write_text(json.dumps(man), encoding="utf-8")
    return tmp_path / "labels.jsonl"


# ------------------------------------------------------------------------------------------- leak guard


def test_selection_keeps_train_split_only_and_splits_val_clip():
    rows = [_row(clip="117092"), _row(clip="118575"), _row(clip="132831"),
            _row(clip="117093", split="eval"), _row(clip="118578", split="eval")]
    train, val = pd.select_training_rows(rows, val_clip="132831")
    assert {r["clip"] for r in train} == {"117092", "118575"}
    assert {r["clip"] for r in val} == {"132831"}
    assert all(r["split"] == "train" for r in train + val)


@pytest.mark.parametrize("clip", ["117093", "118578", "132877"])
def test_eval_clip_row_labelled_train_is_a_hard_failure(clip):
    rows = [_row(clip="117092"), _row(clip="132831"), _row(clip=clip, split="train")]
    with pytest.raises(pd.LeakError):
        pd.select_training_rows(rows, val_clip="132831")


@pytest.mark.parametrize("clip", ["fra-usa_005", "fra-usa_010", "FRA-USA_x"])
@pytest.mark.parametrize("split", ["train", "eval"])
def test_france_usa_rows_never_enter_whatever_their_split(clip, split):
    rows = [_row(clip="117092"), _row(clip="132831"), _row(clip=clip, split=split)]
    with pytest.raises(pd.LeakError):
        pd.select_training_rows(rows, val_clip="132831")


def test_manifest_eval_clips_are_also_forbidden():
    rows = [_row(clip="117092"), _row(clip="132831"), _row(clip="999999", split="train")]
    with pytest.raises(pd.LeakError):
        pd.select_training_rows(rows, val_clip="132831", extra_eval=("999999",))


def test_val_clip_must_not_be_an_eval_clip_and_must_exist():
    rows = [_row(clip="117092"), _row(clip="132831")]
    with pytest.raises(pd.LeakError):
        pd.select_training_rows(rows, val_clip="117093")
    with pytest.raises(ValueError):
        pd.select_training_rows(rows, val_clip="000000")


def test_unknown_split_value_is_rejected():
    with pytest.raises(ValueError):
        pd.select_training_rows([_row(clip="117092", split="test"), _row(clip="132831")], val_clip="132831")


def test_read_export_checks_sha_against_manifest(tmp_path):
    p = _write_export(tmp_path, [_row(), _row(clip="132831")])
    rows, sha = pd.read_export(p)
    assert len(rows) == 2 and sha == hashlib.sha256(p.read_bytes()).hexdigest()
    p.write_bytes(p.read_bytes() + b"\n{}\n")  # tampered after export
    with pytest.raises(ValueError, match="sha256"):
        pd.read_export(p)


def test_read_export_returns_manifest_eval_clips(tmp_path):
    p = _write_export(tmp_path, [_row()], eval_clips=("117093", "123456"))
    assert pd.read_export_eval_clips(p) >= {"117093", "123456"}


# ------------------------------------------------------------------------------------------- classes


@pytest.mark.parametrize("role,expected", [("player", "player"), ("goalkeeper", "player"), ("referee", "referee"),
                                            ("other", "background")])
def test_role_class_high_confidence(role, expected):
    assert pd.role_class(_row(role=role, conf="high")) == expected


def test_role_class_unknown_role_is_ignored_not_guessed():
    # No pitch polygon in the export, so "unknown role inside the pitch" cannot be decided: the box is masked.
    r = _row(role="unknown", conf="high")
    assert pd.role_class(r) == "ignore"
    assert pd.ignore_reason(r) == "unknown_role"


@pytest.mark.parametrize("role", ["player", "goalkeeper", "referee", "other", "unknown"])
def test_low_confidence_is_ignored_never_background(role):
    r = _row(role=role, conf="low")
    assert pd.role_class(r) == "ignore"
    assert pd.ignore_reason(r) == "low_confidence"


def test_unexpected_confidence_or_role_values_fail_loudly_or_ignore():
    assert pd.role_class(_row(conf="medium")) == "ignore"
    with pytest.raises(ValueError):
        pd.role_class(_row(role="coach", conf="high"))


def test_class_map_is_player_and_referee_only():
    assert pd.CLASS_NAMES == ("player", "referee")
    assert pd.CATEGORY_ID == {"player": 1, "referee": 2}


# ------------------------------------------------------------------------------------------- tiling


def test_tile_boxes_follow_the_runtime_tile_plan():
    plan = resolve_tiles("auto", "tiled", 4096, 1080, (512, 512))
    assert pd.tile_boxes(4096, 1080) == [tuple(b) for b in plan.boxes]
    assert len(pd.tile_boxes(4096, 1080)) == 8


TILE = (100, 50, 300, 250)


def _targets_ignores(rows, tile=TILE, fw=1000, fh=800):
    lab = pd.tile_labels(rows, tile, fw, fh)
    return lab.targets, lab.ignores


def test_inside_box_is_kept_in_tile_coordinates():
    t, i = _targets_ignores([_row(box=(150, 100, 190, 180))])
    assert i == [] and len(t) == 1
    cat, x1, y1, x2, y2 = t[0]
    assert (cat, x1, y1, x2, y2) == ("player", 50.0, 50.0, 90.0, 130.0)


def test_box_mostly_inside_is_clipped_and_kept():
    # width 40, 30 px inside the tile (75% visible)
    t, i = _targets_ignores([_row(box=(90, 100, 130, 180))])
    assert i == [] and len(t) == 1
    assert t[0][1:] == (0.0, 50.0, 30.0, 130.0)


def test_box_less_than_half_visible_is_masked_not_negative():
    # 10 of 40 px inside (25% visible): neither a positive nor a plain background
    t, i = _targets_ignores([_row(box=(70, 100, 110, 180))])
    assert t == []
    assert i == [(0.0, 50.0, 10.0, 130.0)]


def test_box_outside_tile_is_dropped():
    t, i = _targets_ignores([_row(box=(500, 500, 540, 580))])
    assert t == [] and i == []


def test_tiny_sliver_after_clipping_is_masked():
    # visible fraction would be fine (box is only 3 px wide) but < MIN_BOX_PX px: not a usable target
    t, i = _targets_ignores([_row(box=(98, 100, 101, 180))])
    assert t == [] and len(i) == 1


def test_background_box_gives_nothing_and_low_confidence_box_gives_a_mask():
    t, i = _targets_ignores([_row(role="other", box=(150, 100, 190, 180)),
                             _row(role="player", conf="low", box=(200, 100, 240, 180))])
    assert t == []
    assert i == [(100.0, 50.0, 140.0, 130.0)]


def test_referee_target_keeps_its_class():
    t, _ = _targets_ignores([_row(role="referee", box=(150, 100, 190, 180))])
    assert t[0][0] == "referee"


def test_goalkeeper_is_a_player():
    t, _ = _targets_ignores([_row(role="goalkeeper", box=(150, 100, 190, 180))])
    assert t[0][0] == "player"


def test_box_is_clamped_to_the_frame_before_visibility_is_computed():
    # box sticks 20 px out of the frame at the right (frame 1000 wide): the 20 px outside do not count against it
    lab = pd.tile_labels([_row(box=(980, 100, 1020, 180))], (900, 50, 1000, 250), 1000, 800)
    assert len(lab.targets) == 1 and lab.targets[0][1:] == (80.0, 50.0, 100.0, 130.0)


# ------------------------------------------------------------------------------------------- masking


def test_mask_fills_ignored_area_with_grey_but_not_inside_kept_boxes():
    img = np.zeros((100, 100, 3), np.uint8)
    out = pd.mask_ignored(img, targets=[("player", 20.0, 20.0, 40.0, 60.0)], ignores=[(10.0, 10.0, 50.0, 50.0)])
    assert (out[12, 12] == pd.IGNORE_FILL).all()          # inside the ignore rect, outside the target
    assert (out[30, 30] == 0).all()                        # ignore rect overlaps a kept target: pixels stay
    assert (out[80, 80] == 0).all()                        # elsewhere untouched
    assert (img == 0).all()                                # input not modified


def test_mask_without_ignores_is_identity():
    img = np.random.default_rng(0).integers(0, 255, (40, 40, 3), dtype=np.uint8)
    assert np.array_equal(pd.mask_ignored(img, [], []), img)


def test_frame_groups_require_consistent_frame_size():
    a, b = _row(), _row(box=(1, 1, 30, 30), frame_width=999)
    with pytest.raises(ValueError):
        pd.group_frames([a, b])
    g = pd.group_frames([_row(), _row(box=(1, 1, 30, 30)), _row(frame=11)])
    assert set(g) == {("117092", 10), ("117092", 11)} and len(g[("117092", 10)]["rows"]) == 2
