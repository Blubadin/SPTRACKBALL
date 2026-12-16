"""Answer validator. A malformed answer rejects the WHOLE frame (never repaired, never guessed): frame = UNKNOWN."""

from __future__ import annotations

import hashlib
import json
import math
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path

from sptb_cv.ailabel import schema

ANSWER_NAME = "answer.json"


@dataclass
class ValidationResult:
    ok: bool
    errors: list[str] = field(default_factory=list)
    answer: dict | None = None


def _num(v) -> bool:
    return isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v)


def _nonempty_str(v) -> bool:
    return isinstance(v, str) and bool(v.strip())


def _check_point(d, w: int, h: int, label: str, errors: list[str]) -> None:
    if not isinstance(d, dict) or not _num(d.get("x")) or not _num(d.get("y")):
        errors.append(f"{label}: needs numeric x and y")
    elif not (0 <= d["x"] <= w and 0 <= d["y"] <= h):
        errors.append(f"{label}: ({d['x']}, {d['y']}) is outside the {w}x{h} image")


def _check_box(b, w: int, h: int, label: str, errors: list[str]) -> None:
    if not isinstance(b, dict) or not all(_num(b.get(k)) for k in ("x1", "y1", "x2", "y2")):
        errors.append(f"{label}: box needs numeric x1, y1, x2, y2")
        return
    if b["x1"] < 0 or b["y1"] < 0 or b["x2"] > w or b["y2"] > h:
        errors.append(f"{label}: box {b['x1']},{b['y1']},{b['x2']},{b['y2']} is outside the {w}x{h} image")
    elif b["x1"] >= b["x2"] or b["y1"] >= b["y2"]:
        errors.append(f"{label}: box must have x1 < x2 and y1 < y2")


def _enum(d: dict, key: str, allowed: tuple, label: str, errors: list[str], required: bool = True):
    v = d.get(key)
    if v is None:
        if required:
            errors.append(f"{label}: missing {key} (use 'unknown' when unsure)")
        return "unknown"
    if v not in allowed:
        errors.append(f"{label}: {key}={v!r} is not one of {list(allowed)}")
    return v


def validate_answer(answer, packet: dict) -> ValidationResult:
    """Validate a parsed answer against its packet. ``answer`` may be any JSON value."""
    errors: list[str] = []
    if not isinstance(answer, dict):
        return ValidationResult(False, ["answer must be a JSON object"])
    w, h = int(packet["frame_width"]), int(packet["frame_height"])

    if packet.get("packet_hash") != schema.compute_packet_hash(packet):
        errors.append("packet hash: packet.json does not match its own packet_hash (files changed after creation)")
    if answer.get("schema") != schema.ANSWER_SCHEMA:
        errors.append(f"schema must be {schema.ANSWER_SCHEMA!r}")
    if answer.get("packet_hash") != packet.get("packet_hash"):
        errors.append("packet hash: answer.packet_hash does not match packet.json")
    if answer.get("frame") != packet.get("frame") or isinstance(answer.get("frame"), bool):
        errors.append(f"frame: answer says {answer.get('frame')!r}, packet is frame {packet.get('frame')}")
    for key in ("labeler", "prompt_version"):
        if not _nonempty_str(answer.get(key)):
            errors.append(f"{key}: required non-empty string")
    la = answer.get("labeled_at")
    try:
        if not isinstance(la, str):
            raise ValueError
        datetime.fromisoformat(la.replace("Z", "+00:00"))
    except ValueError:
        errors.append("labeled_at: required ISO-8601 timestamp")

    for key in ("image_sha256", "image_width", "image_height"):
        if answer.get(key) != packet.get(key) or isinstance(answer.get(key), bool):
            errors.append(f"image: {key} {answer.get(key)!r} does not match the packet ({packet.get(key)!r}); "
                          "the answer must echo the image identity")
    status = answer.get("status")
    if status not in schema.STATUSES:
        errors.append(f"status: must be one of {list(schema.STATUSES)}")
    if status == "skip_unusable":
        # replay / close-up / unreadable frame: nothing else is required or read (frame is excluded from scoring)
        return ValidationResult(not errors, errors, answer if not errors else None)

    if answer.get("is_wide_shot") not in (True, False, "unknown"):
        errors.append("is_wide_shot: must be true, false or 'unknown'")
    if answer.get("pitch_orientation", "unknown") not in schema.PITCH_ORIENTATIONS:
        errors.append(f"pitch_orientation: must be one of {list(schema.PITCH_ORIENTATIONS)}")

    # --- proposals: every packet proposal answered exactly once
    props = answer.get("proposals")
    packet_ids = {p["id"] for p in packet.get("proposals", [])}
    if not isinstance(props, list):
        errors.append("proposals: must be a list (one entry per packet proposal)")
        props = []
    seen: set = set()
    for i, p in enumerate(props):
        lab = f"proposals[{i}]"
        if not isinstance(p, dict):
            errors.append(f"{lab}: must be an object")
            continue
        pid = p.get("id")
        if isinstance(pid, bool) or pid not in packet_ids:
            errors.append(f"{lab}: proposal id {pid!r} is not in the packet")
        elif pid in seen:
            errors.append(f"{lab}: proposal id {pid} answered twice")
        seen.add(pid)
        verdict = _enum(p, "verdict", schema.VERDICTS, lab, errors)
        needs_labels = verdict in ("ok", "adjust")
        _enum(p, "role", schema.ROLES, lab, errors, required=needs_labels)
        _enum(p, "team", schema.TEAMS, lab, errors, required=needs_labels)
        _enum(p, "confidence", schema.CONFIDENCES, lab, errors, required=needs_labels)
        if verdict == "adjust":
            _check_box(p.get("box"), w, h, f"{lab}.box", errors)
        elif p.get("box") is not None:
            _check_box(p["box"], w, h, f"{lab}.box", errors)
    missing = sorted(packet_ids - seen)
    if missing:
        errors.append(f"proposals: proposal ids {missing[:10]} are not answered (answer 'unknown' instead of skipping)")

    # --- missed people
    missed = answer.get("missed")
    if not isinstance(missed, list):
        errors.append("missed: required list (use [] when you looked and found nobody to add)")
        missed = []
    for i, m in enumerate(missed):
        lab = f"missed[{i}]"
        if not isinstance(m, dict):
            errors.append(f"{lab}: must be an object")
            continue
        _check_box(m.get("box"), w, h, f"{lab}.box", errors)
        _enum(m, "role", schema.ROLES, lab, errors)
        _enum(m, "team", schema.TEAMS, lab, errors)
        _enum(m, "confidence", schema.CONFIDENCES, lab, errors)

    # --- ball
    ball = answer.get("ball")
    if not isinstance(ball, dict):
        errors.append("ball: required object {state: visible|not_visible|unknown}")
    else:
        state = _enum(ball, "state", schema.BALL_STATES, "ball", errors)
        if state == "visible":
            _check_point(ball, w, h, "ball", errors)
        elif ball.get("x") is not None or ball.get("y") is not None:
            errors.append("ball: x/y are only allowed when state is 'visible'")

    # --- landmarks
    lms = answer.get("landmarks")
    if lms != "unknown":
        if not isinstance(lms, list):
            errors.append("landmarks: must be a list or 'unknown'")
            lms = []
        names: set = set()
        for i, lm in enumerate(lms):
            lab = f"landmarks[{i}]"
            if not isinstance(lm, dict):
                errors.append(f"{lab}: landmark must be an object")
                continue
            name = lm.get("name")
            if name not in schema.LANDMARK_NAMES:
                errors.append(f"{lab}: landmark name {name!r} is not in the fixed list")
            elif name in names:
                errors.append(f"{lab}: landmark {name!r} given twice")
            names.add(name)
            _check_point(lm, w, h, f"{lab} landmark", errors)

    return ValidationResult(not errors, errors, answer if not errors else None)


def check_packet_images(packet: dict, packet_dir: Path | str) -> list[str]:
    """Re-hash every image file next to ``packet.json`` against the sha256 the packet lists."""
    errors = []
    d = Path(packet_dir)
    for im in packet.get("images", []):
        f = d / im["file"]
        if not f.is_file():
            errors.append(f"image file: {im['file']} is missing")
        elif hashlib.sha256(f.read_bytes()).hexdigest() != im["sha256"]:
            errors.append(f"image file: {im['file']} does not match the sha256 in packet.json (changed after creation)")
    return errors


def load_packet(path: Path | str) -> dict:
    return json.loads(Path(path).read_text(encoding="utf-8"))


def validate_answer_file(answer_path: Path | str, packet_path: Path | str | None = None) -> ValidationResult:
    """Parse and validate ``answer.json``; ``packet.json`` is expected next to it unless given."""
    ap = Path(answer_path)
    pp = Path(packet_path) if packet_path else ap.parent / "packet.json"
    try:
        packet = load_packet(pp)
    except (OSError, ValueError) as exc:
        return ValidationResult(False, [f"packet: cannot read {pp}: {exc}"])
    try:
        text = ap.read_text(encoding="utf-8")
    except OSError as exc:
        return ValidationResult(False, [f"answer: cannot read {ap}: {exc}"])
    try:
        parsed = json.loads(text)
    except ValueError as exc:
        return ValidationResult(False, [f"answer: malformed JSON ({exc})"])
    res = validate_answer(parsed, packet)
    img_errors = check_packet_images(packet, pp.parent)
    if img_errors:
        return ValidationResult(False, res.errors + img_errors)
    return res


def packet_dirs(root: Path | str) -> list[Path]:
    """Per-frame folders (``f<frame>`` containing ``packet.json``) of a run folder, sorted by frame."""
    return sorted(p.parent for p in Path(root).glob("f*/packet.json"))


def validate_run(root: Path | str, answer_name: str = ANSWER_NAME) -> dict:
    """Validate every frame of a packet run folder. Missing answer files are reported, not errors of a frame."""
    frames = []
    n_ok = n_rej = n_missing = 0
    for d in packet_dirs(root):
        fno = int(d.name[1:])
        ap = d / answer_name
        if not ap.is_file():
            n_missing += 1
            frames.append({"frame": fno, "status": "missing"})
            continue
        res = validate_answer_file(ap)
        if res.ok:
            n_ok += 1
            frames.append({"frame": fno, "status": "ok"})
        else:
            n_rej += 1
            frames.append({"frame": fno, "status": "rejected", "errors": res.errors})
    return {
        "packets_dir": str(Path(root).resolve()), "answer_name": answer_name,
        "n_packets": len(frames), "n_ok": n_ok, "n_rejected": n_rej, "n_missing": n_missing, "frames": frames,
    }
