"""T38 data side of the person detector: T35b AI labels -> training tiles. Pure NumPy, no torch (testable in the runtime venv).

Source: ``labels.jsonl`` + ``manifest.json`` written by ``sptb_cv ailabel export`` (T35b). Every label was made by an AI
(F-41/F-46/F-49), never by a person.

Rules (capsule T38 "ทำอะไร" 1 and F-49/F-51):

- **Leak guard.** Only rows with ``split == "train"`` are used. A row of an eval clip (117093, 118578, 132877 or the
  clips listed as eval in the export manifest) that is labelled ``train`` is a hard failure (``LeakError``); a row of a
  clip starting with ``fra-usa`` (FIFA footage, measurement only) is a hard failure whatever its split. Rows labelled
  ``eval`` are dropped, which is the normal case. One of the remaining clips (``VAL_CLIP``) is the validation clip.
- **Classes.** ``player`` = role player or goalkeeper, ``referee`` = role referee, both at ``confidence == "high"``.
  High-confidence ``other`` is *background* (a deliberate "not a target": spectators, staff, ...). A box that is
  ``confidence != "high"`` is **never** background: it is an *ignore region* (grey-filled in the tile, ``IGNORE_FILL``).
  Role ``unknown`` is also an ignore region: the export carries no pitch polygon, so "inside the pitch" cannot be decided
  reliably and the box is not guessed into a class (in T35b every ``unknown`` box has low confidence, so this is moot).
- **Tiles** are the runtime tiles of ``detector.strategy = tiled, tiles = auto`` for an RF-DETR-S input (512), taken from
  ``sptb_cv.cvio.config.resolve_tiles`` so a model trained on them sees what the runtime feeds it (native crop, stretched
  to the square network input).
- **Box clipped by a tile edge** (same spirit as T17a, where a sample either contains the ball with a margin or keeps a
  clearance from it, and is never ambiguous): the box is clipped to the tile; if at least ``MIN_VISIBLE_FRAC`` of its
  (frame-clamped) area is visible and the clipped box is at least ``MIN_BOX_PX`` wide and high, it is a target; if a
  smaller part is visible it becomes an ignore region (the sliver is masked, so the model is neither taught that a half
  person is a person nor that it is background).
"""

from __future__ import annotations

import hashlib
import json
import math
from dataclasses import dataclass, field
from pathlib import Path
from typing import Iterable

import numpy as np

from sptb_cv.ailabel.export import EVAL_CLIPS
from sptb_cv.cvio.config import resolve_tiles

EXPORT_SCHEMA = "ailabel-export-v1"
FORBIDDEN_CLIP_PREFIXES = ("fra-usa",)
VAL_CLIP = "132831"
CLASS_NAMES = ("player", "referee")
CATEGORY_ID = {"player": 1, "referee": 2}
MODEL_INPUT = (512, 512)  # RF-DETR-S network input (sptb_cv.detect.onnx_detector "rf-detr-s")
MIN_VISIBLE_FRAC = 0.5
MIN_BOX_PX = 4.0
IGNORE_FILL = 114  # grey, as in a letterbox

_ROLE_TARGET = {"player": "player", "goalkeeper": "player", "referee": "referee"}
_ROLES = set(_ROLE_TARGET) | {"other", "unknown"}


class LeakError(ValueError):
    """A row of an eval or France-USA clip would enter the training data."""


# ------------------------------------------------------------------------------------------- export + leak guard


def is_forbidden_clip(clip: str, extra_eval: Iterable[str] = ()) -> bool:
    c = str(clip)
    return c in EVAL_CLIPS or c in set(map(str, extra_eval)) or c.lower().startswith(FORBIDDEN_CLIP_PREFIXES)


def sha256_file(path: Path | str) -> str:
    h = hashlib.sha256()
    with Path(path).open("rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def _manifest_path(labels_path: Path) -> Path:
    return labels_path.with_name("manifest.json")


def read_export(labels_path: Path | str, manifest_path: Path | str | None = None) -> tuple[list[dict], str]:
    """Rows of ``labels.jsonl`` and its sha256; the sha256 must equal ``labels_sha256`` of the export manifest."""
    lp = Path(labels_path)
    mp = Path(manifest_path) if manifest_path else _manifest_path(lp)
    manifest = json.loads(mp.read_text(encoding="utf-8"))
    if manifest.get("schema") not in (None, EXPORT_SCHEMA):
        raise ValueError(f"{mp}: unexpected schema {manifest.get('schema')!r}")
    sha = sha256_file(lp)
    if manifest.get("labels_sha256") != sha:
        raise ValueError(f"{lp}: sha256 {sha} does not match labels_sha256 {manifest.get('labels_sha256')!r} of {mp}")
    rows = [json.loads(line) for line in lp.read_text(encoding="ascii").splitlines() if line.strip()]
    return rows, sha


def read_export_eval_clips(labels_path: Path | str, manifest_path: Path | str | None = None) -> set[str]:
    """Eval clips named by the export manifest, united with the built-in ``EVAL_CLIPS``."""
    lp = Path(labels_path)
    mp = Path(manifest_path) if manifest_path else _manifest_path(lp)
    manifest = json.loads(mp.read_text(encoding="utf-8"))
    return set(EVAL_CLIPS) | set(map(str, manifest.get("eval_clips", [])))


def assert_no_leak(rows: Iterable[dict], extra_eval: Iterable[str] = ()) -> None:
    """Raise ``LeakError`` when any row belongs to an eval clip, a France-USA clip or is not labelled ``train``."""
    extra = tuple(extra_eval)
    for r in rows:
        if is_forbidden_clip(r["clip"], extra):
            raise LeakError(f"row of forbidden clip {r['clip']!r} (frame {r.get('frame')}) would enter the training data")
        if r.get("split") != "train":
            raise LeakError(f"row of clip {r['clip']!r} has split {r.get('split')!r}, only 'train' may enter")


def select_training_rows(
    rows: list[dict], val_clip: str = VAL_CLIP, extra_eval: Iterable[str] = ()
) -> tuple[list[dict], list[dict]]:
    """``(train_rows, val_rows)``: ``split == "train"`` rows only, the validation clip separated from the rest."""
    extra = tuple(extra_eval)
    val_clip = str(val_clip)
    if is_forbidden_clip(val_clip, extra):
        raise LeakError(f"validation clip {val_clip!r} is an eval or France-USA clip")
    kept: list[dict] = []
    for r in rows:
        if r["clip"] is not None and str(r["clip"]).lower().startswith(FORBIDDEN_CLIP_PREFIXES):
            raise LeakError(f"France-USA row (clip {r['clip']!r}, split {r.get('split')!r}) found in the export")
        if r.get("split") not in ("train", "eval"):
            raise ValueError(f"row of clip {r['clip']!r} has unknown split {r.get('split')!r}")
        if r["split"] == "train":
            kept.append(r)
    assert_no_leak(kept, extra)
    val = [r for r in kept if str(r["clip"]) == val_clip]
    train = [r for r in kept if str(r["clip"]) != val_clip]
    if not val:
        raise ValueError(f"validation clip {val_clip!r} has no train-split rows")
    if not train:
        raise ValueError("no training rows left after removing the validation clip")
    return train, val


# ------------------------------------------------------------------------------------------- classes


def role_class(row: dict) -> str:
    """``"player"`` | ``"referee"`` | ``"background"`` | ``"ignore"`` (see the module docstring)."""
    role = row["role"]
    if role not in _ROLES:
        raise ValueError(f"unexpected role {role!r} in clip {row.get('clip')} frame {row.get('frame')}")
    if row.get("confidence") != "high":
        return "ignore"
    if role == "other":
        return "background"
    if role == "unknown":
        return "ignore"
    return _ROLE_TARGET[role]


def ignore_reason(row: dict) -> str | None:
    """Why a box is an ignore region (``None`` when it is not one)."""
    if role_class(row) != "ignore":
        return None
    return "low_confidence" if row.get("confidence") != "high" else "unknown_role"


# ------------------------------------------------------------------------------------------- tiles


def group_frames(rows: Iterable[dict]) -> dict[tuple[str, int], dict]:
    """``{(clip, frame): {"width", "height", "rows"}}``; one frame must have one size."""
    out: dict[tuple[str, int], dict] = {}
    for r in rows:
        key = (str(r["clip"]), int(r["frame"]))
        g = out.setdefault(key, {"width": int(r["frame_width"]), "height": int(r["frame_height"]), "rows": []})
        if (g["width"], g["height"]) != (int(r["frame_width"]), int(r["frame_height"])):
            raise ValueError(f"clip {key[0]} frame {key[1]}: rows disagree on the frame size")
        g["rows"].append(r)
    return dict(sorted(out.items()))


def tile_boxes(width: int, height: int) -> list[tuple[int, int, int, int]]:
    """Runtime tiles ``(x0, y0, x1, y1)`` of ``detector.strategy = tiled`` for an RF-DETR-S input."""
    plan = resolve_tiles("auto", "tiled", int(width), int(height), MODEL_INPUT)
    return [tuple(int(v) for v in b) for b in plan.boxes]


def tile_plan_info(width: int, height: int) -> dict:
    plan = resolve_tiles("auto", "tiled", int(width), int(height), MODEL_INPUT)
    return plan.as_dict()


@dataclass
class TileLabels:
    """Labels of one tile in tile pixels: ``targets = [(class, x1, y1, x2, y2)]``, ``ignores = [(x1, y1, x2, y2)]``."""

    targets: list[tuple[str, float, float, float, float]] = field(default_factory=list)
    ignores: list[tuple[float, float, float, float]] = field(default_factory=list)
    partial_to_ignore: int = 0  # target boxes demoted to an ignore region (too little visible)


def frame_box(row: dict, frame_w: int, frame_h: int) -> tuple[float, float, float, float]:
    b = row["box"]
    return (min(max(float(b["x1"]), 0.0), frame_w), min(max(float(b["y1"]), 0.0), frame_h),
            min(max(float(b["x2"]), 0.0), frame_w), min(max(float(b["y2"]), 0.0), frame_h))


def tile_labels(rows: Iterable[dict], tile: tuple[int, int, int, int], frame_w: int, frame_h: int) -> TileLabels:
    """Targets and ignore regions of one frame's rows inside ``tile`` (see the module docstring for the edge rule)."""
    tx0, ty0, tx1, ty1 = tile
    out = TileLabels()
    for r in rows:
        kind = role_class(r)
        if kind == "background":
            continue
        x1, y1, x2, y2 = frame_box(r, frame_w, frame_h)
        area = max(0.0, x2 - x1) * max(0.0, y2 - y1)
        ix1, iy1, ix2, iy2 = max(x1, tx0), max(y1, ty0), min(x2, tx1), min(y2, ty1)
        iw, ih = ix2 - ix1, iy2 - iy1
        if iw <= 0 or ih <= 0 or area <= 0:
            continue
        rel = (ix1 - tx0, iy1 - ty0, ix2 - tx0, iy2 - ty0)
        if kind == "ignore":
            out.ignores.append(rel)
        elif iw * ih / area >= MIN_VISIBLE_FRAC and iw >= MIN_BOX_PX and ih >= MIN_BOX_PX:
            out.targets.append((kind, *rel))
        else:
            out.ignores.append(rel)
            out.partial_to_ignore += 1
    return out


def target_in_some_tile(row: dict, tiles: Iterable[tuple[int, int, int, int]], frame_w: int, frame_h: int) -> bool:
    """True when at least one tile keeps this target box (so it is not lost between tiles or outside the pitch band)."""
    return any(tile_labels([row], t, frame_w, frame_h).targets for t in tiles)


def _slice(x1: float, y1: float, x2: float, y2: float, w: int, h: int) -> tuple[slice, slice]:
    return (slice(max(0, int(math.floor(y1))), min(h, int(math.ceil(y2)))),
            slice(max(0, int(math.floor(x1))), min(w, int(math.ceil(x2)))))


def mask_ignored(img: np.ndarray, targets: Iterable[tuple], ignores: Iterable[tuple], fill: int = IGNORE_FILL) -> np.ndarray:
    """Copy of ``img`` with the ignore regions filled grey, except where a kept target box lies (its pixels stay)."""
    ignores = list(ignores)
    if not ignores:
        return img
    h, w = img.shape[:2]
    mask = np.zeros((h, w), bool)
    for x1, y1, x2, y2 in ignores:
        mask[_slice(x1, y1, x2, y2, w, h)] = True
    for t in targets:
        mask[_slice(*t[1:5], w, h)] = False
    out = img.copy()
    out[mask] = fill
    return out


def to_coco_bbox(x1: float, y1: float, x2: float, y2: float) -> list[float]:
    return [round(x1, 2), round(y1, 2), round(x2 - x1, 2), round(y2 - y1, 2)]
