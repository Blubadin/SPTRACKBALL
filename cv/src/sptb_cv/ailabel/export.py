"""``sptb_cv ailabel export``: merge validated answers of several packet run folders into one dataset (T35b).

Output (``labels.jsonl`` one row per kept box + ``manifest.json``):

- a box is exported when the AI kept it: proposal verdict ``ok`` (CV box), ``adjust`` (the AI's corrected box) or a
  ``missed`` person (AI box). ``wrong`` and ``unknown`` proposals are NOT exported.
- a frame is exported only if its ``answer.json`` passes ``validate``. A frame with no answer, or with an answer that
  fails validate, is UNKNOWN (counted in the manifest, never treated as "nobody on the pitch"). A ``skip_unusable``
  frame (replay / close-up) is valid but has no boxes; it is counted apart.
- ``split`` is decided by CLIP, never by frame: ``EVAL_CLIPS`` are the clips the tracker is measured on
  (docs/plan/capsules/T35b.md), every other clip is ``train``.
- ``labeler`` and ``prompt_version`` are copied from the answer and never rewritten. Every label is made by an AI
  (F-41/F-46), not by a person: say so whenever the dataset is reported.
"""

from __future__ import annotations

import hashlib
import json
from collections import Counter
from pathlib import Path

from sptb_cv import paths
from sptb_cv.ailabel import validate

EXPORT_SCHEMA = "ailabel-export-v1"
EVAL_CLIPS = ("117093", "118578", "132877")  # clips with a human MOT ground truth; used to measure, never to train
SPLIT_RULE = "by clip: eval = EVAL_CLIPS (clips the tracker is measured on), train = every other clip; never by frame"
UNKNOWN_POLICY = (
    "frames with no answer or an answer that fails validate are UNKNOWN: they are not exported and must not be read "
    "as 'no people'; skip_unusable frames are valid answers without boxes"
)
_BOX_KEYS = ("x1", "y1", "x2", "y2")


def split_of(clip: str) -> str:
    return "eval" if str(clip) in EVAL_CLIPS else "train"


def default_out_dir() -> Path:
    """``%SPTB_DATA_DIR%\\labels\\ai\\export`` (absolute)."""
    return paths.get_data_dir() / "labels" / "ai" / "export"


def _box(d: dict) -> dict:
    return {k: float(d[k]) for k in _BOX_KEYS}


def _rows_of(packet: dict, answer: dict, split: str) -> list[dict]:
    """Rows of one valid, ``done`` frame: ok -> CV box, adjust -> corrected box, missed -> AI box."""
    base = {
        "clip": packet["clip"], "frame": int(packet["frame"]), "split": split, "arm": packet.get("arm", "adjudicate"),
        "frame_width": int(packet["frame_width"]), "frame_height": int(packet["frame_height"]),
    }
    tail = {"labeler": answer["labeler"], "prompt_version": answer["prompt_version"],
            "packet_hash": packet["packet_hash"]}
    cv = {p["id"]: p for p in packet.get("proposals", [])}
    rows = []
    for p in sorted(answer.get("proposals", []), key=lambda p: p["id"]):
        if p["verdict"] == "ok":
            src = cv[p["id"]]
            rows.append({**base, "box": _box(src), "role": p["role"], "team": p["team"],
                         "confidence": p["confidence"], "source": "ok", "proposal_id": int(p["id"]),
                         "cv_score": src.get("score"), **tail})
        elif p["verdict"] == "adjust":
            rows.append({**base, "box": _box(p["box"]), "role": p["role"], "team": p["team"],
                         "confidence": p["confidence"], "source": "adjust", "proposal_id": int(p["id"]),
                         "cv_score": cv[p["id"]].get("score"), **tail})
    for m in answer.get("missed", []):
        rows.append({**base, "box": _box(m["box"]), "role": m["role"], "team": m["team"],
                     "confidence": m["confidence"], "source": "missed", "proposal_id": None, "cv_score": None, **tail})
    return rows


def _frame_entry(frame_dir: Path, answer_name: str, split_fn) -> tuple[dict, list[dict]]:
    """Judge one ``f<frame>`` folder: returns (manifest entry, exported rows)."""
    entry = {"clip": None, "frame": None, "arm": None, "split": None, "status": None, "boxes": 0}
    try:
        entry["frame"] = int(frame_dir.name[1:])  # provisional; the packet's own frame number replaces it
        packet = validate.load_packet(frame_dir / "packet.json")
        entry["clip"] = str(packet["clip"])
        entry["split"] = split_fn(entry["clip"])
        entry["frame"] = int(packet["frame"])
        entry["arm"] = packet.get("arm", "adjudicate")
    except (OSError, ValueError, KeyError) as exc:
        entry.update(status="unknown_invalid", errors=[f"packet: cannot read ({exc})"])
        return entry, []
    ap = frame_dir / answer_name
    if not ap.is_file():
        entry["status"] = "unknown_missing_answer"
        return entry, []
    res = validate.validate_answer_file(ap)
    if not res.ok:
        entry.update(status="unknown_invalid", errors=res.errors[:5])
        return entry, []
    if res.answer["status"] == "skip_unusable":
        entry["status"] = "skip_unusable"
        return entry, []
    rows = _rows_of(packet, res.answer, entry["split"])
    entry.update(status="exported", boxes=len(rows))
    return entry, rows


def export_labels(
    packets_dirs: list[Path | str],
    out_dir: Path | str | None = None,
    answer_name: str = validate.ANSWER_NAME,
) -> dict:
    """Merge the answers of every packet run folder in ``packets_dirs`` into ``labels.jsonl`` + ``manifest.json``.

    Returns the manifest. Raises ValueError when one (clip, frame) appears in two folders (which answer wins would be
    a guess) or when no folder contains any packet.
    """
    roots = sorted({Path(p).resolve() for p in packets_dirs}, key=str)
    out = Path(out_dir).resolve() if out_dir else default_out_dir().resolve()

    entries: list[dict] = []
    rows: list[dict] = []
    seen: dict[tuple, Path] = {}
    for root in roots:
        for fdir in validate.packet_dirs(root):
            if not fdir.name[1:].isdigit():  # only f<frame> folders are packets
                continue
            entry, frame_rows = _frame_entry(fdir, answer_name, split_of)
            key = (entry["clip"], entry["frame"])
            if entry["clip"] is not None and key in seen:
                raise ValueError(f"clip {entry['clip']} frame {entry['frame']} appears in both {seen[key]} and {root}")
            seen[key] = root
            entry["packets_dir"] = str(root)
            entries.append(entry)
            rows.extend(frame_rows)
    if not entries:
        raise ValueError(f"no packets (f*/packet.json) found under {[str(r) for r in roots]}")

    entries.sort(key=lambda e: (e["clip"] or "", e["frame"] if e["frame"] is not None else -1))
    rows.sort(key=lambda r: (r["clip"], r["frame"], {"ok": 0, "adjust": 0, "missed": 1}[r["source"]],
                             r["proposal_id"] if r["proposal_id"] is not None else 10**9, r["box"]["x1"], r["box"]["y1"]))

    out.mkdir(parents=True, exist_ok=True)
    blob = "".join(json.dumps(r, sort_keys=True, ensure_ascii=True) + "\n" for r in rows).encode("ascii")
    (out / "labels.jsonl").write_bytes(blob)

    clips: dict[str, dict] = {}
    for e in entries:
        c = clips.setdefault(e["clip"] or "UNKNOWN", {
            "split": e["split"], "frames": 0, "frames_exported": 0, "frames_skip_unusable": 0,
            "frames_unknown": 0, "boxes": 0})
        c["frames"] += 1
        c["boxes"] += e["boxes"]
        c["frames_exported"] += e["status"] == "exported"
        c["frames_skip_unusable"] += e["status"] == "skip_unusable"
        c["frames_unknown"] += e["status"].startswith("unknown")
    splits: dict[str, dict] = {}
    for c in clips.values():
        if c["split"] is None:
            continue
        s = splits.setdefault(c["split"], {"clips": 0, "frames_exported": 0, "boxes": 0})
        s["clips"] += 1
        s["frames_exported"] += c["frames_exported"]
        s["boxes"] += c["boxes"]
    manifest = {
        "schema": EXPORT_SCHEMA,
        "labels_file": str(out / "labels.jsonl"),
        "labels_sha256": hashlib.sha256(blob).hexdigest(),
        "answer_name": answer_name,
        "packets_dirs": [str(r) for r in roots],
        "eval_clips": list(EVAL_CLIPS),
        "arms": sorted({e["arm"] for e in entries if e["arm"]}),
        "split_rule": SPLIT_RULE,
        "unknown_policy": UNKNOWN_POLICY,
        "totals": {
            "clips": len(clips),
            "frames": len(entries),
            "frames_exported": sum(e["status"] == "exported" for e in entries),
            "frames_skip_unusable": sum(e["status"] == "skip_unusable" for e in entries),
            "frames_unknown": sum(e["status"].startswith("unknown") for e in entries),
            "boxes": len(rows),
            "boxes_by_source": dict(sorted(Counter(r["source"] for r in rows).items())),
            "boxes_by_role": dict(sorted(Counter(r["role"] for r in rows).items())),
        },
        "splits": dict(sorted(splits.items())),
        "clips": dict(sorted(clips.items())),
        "labelers": dict(sorted(Counter(r["labeler"] for r in rows).items())),
        "prompt_versions": sorted({r["prompt_version"] for r in rows}),
        "frames": entries,
        "note": "every label was made by an AI (F-41/F-46), not a person; agreement between AI labellers is not accuracy",
    }
    (out / "manifest.json").write_text(json.dumps(manifest, indent=1, ensure_ascii=True), encoding="utf-8")
    return {**manifest, "out_dir": str(out)}
