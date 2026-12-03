"""Schema check for the SPTRACKBALL 3D viewer data format (see README.md). Stdlib only.

    python validate_data.py <file.json> [--margin 5]

validate(data) returns a list of error strings (empty = valid) and a stats dict via check_positions().
Missing x/y are legal (UNKNOWN); present values must be finite numbers.
"""

from __future__ import annotations

import json
import math
import re
import sys
from typing import Any

TEAMS = {"a", "b", "none", "unknown", "other"}   # a/b = the two teams; the rest = no team (referees, unknown)
ROLES = {"player", "goalkeeper", "referee", "other", "unknown"}
GOALS = {"G1", "G2"}


def _is_num(v: Any) -> bool:
    return isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v)


def validate(data: Any) -> list[str]:
    err: list[str] = []
    if not isinstance(data, dict):
        return ["root must be an object"]
    if not (_is_num(data.get("fps")) and data["fps"] > 0):
        err.append("fps must be a positive number")
    pitch = data.get("pitch")
    if not isinstance(pitch, dict) or not (_is_num(pitch.get("length")) and _is_num(pitch.get("width"))):
        err.append("pitch.length and pitch.width must be numbers")
    elif pitch.get("status") not in ("assumed", "confirmed"):
        err.append("pitch.status must be 'assumed' or 'confirmed'")
    teams = data.get("teams")
    if not isinstance(teams, dict):
        err.append("teams must be an object")
    else:
        for k, v in teams.items():
            if not isinstance(v, dict):
                err.append(f"teams.{k} must be an object")
                continue
            col = v.get("color")
            if col is not None and not (isinstance(col, str) and re.fullmatch(r"#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})", col)):
                err.append(f"teams.{k}.color must be '#rgb' or '#rrggbb'")
    if "far_goal" in data and data["far_goal"] not in GOALS:
        err.append("far_goal must be 'G1' or 'G2'")
    frames = data.get("frames")
    if not isinstance(frames, list) or not frames:
        err.append("frames must be a non-empty array")
        return err
    last_f = None
    for i, fr in enumerate(frames):
        if not isinstance(fr, dict) or not isinstance(fr.get("f"), int):
            err.append(f"frames[{i}].f must be an int")
            continue
        if last_f is not None and fr["f"] <= last_f:
            err.append(f"frames[{i}].f not strictly increasing")
        last_f = fr["f"]
        players = fr.get("players")
        if not isinstance(players, list):
            err.append(f"frames[{i}].players must be an array")
            continue
        for j, p in enumerate(players):
            where = f"frames[{i}].players[{j}]"
            if not isinstance(p, dict) or "id" not in p:
                err.append(f"{where} needs an id")
                continue
            if "team" in p and p["team"] not in TEAMS:
                err.append(f"{where}.team must be one of {sorted(TEAMS)} (or omitted = unknown)")
            if "role" in p and p["role"] not in ROLES:
                err.append(f"{where}.role must be one of {sorted(ROLES)}")
            for k in ("x", "y"):
                if k in p and not _is_num(p[k]):
                    err.append(f"{where}.{k} must be a finite number or omitted")
            if ("x" in p) != ("y" in p):
                err.append(f"{where} has only one of x/y")
        ball = fr.get("ball")
        if ball is not None and not isinstance(ball, dict):
            err.append(f"frames[{i}].ball must be an object")
        if len(err) > 50:
            err.append("... too many errors, stopping")
            return err
    events = data.get("events")
    if events is not None:
        if not isinstance(events, list):
            err.append("events must be an array")
        else:
            for i, ev in enumerate(events):
                if not isinstance(ev, dict) or not isinstance(ev.get("f"), int) or not isinstance(ev.get("type"), str):
                    err.append(f"events[{i}] needs int f and string type")
    return err


def check_positions(data: dict[str, Any], margin: float = 5.0) -> dict[str, float]:
    """Fraction of located points inside the pitch +- margin (metres)."""
    L, W = float(data["pitch"]["length"]), float(data["pitch"]["width"])
    total = inside = 0
    for fr in data["frames"]:
        for p in fr["players"]:
            if "x" in p:
                total += 1
                if -margin <= p["x"] <= L + margin and -margin <= p["y"] <= W + margin:
                    inside += 1
    return {"points": total, "inside": inside, "fraction": (inside / total) if total else float("nan")}


def main(argv: list[str]) -> int:
    if not argv:
        print(__doc__)
        return 2
    margin = float(argv[argv.index("--margin") + 1]) if "--margin" in argv else 5.0
    with open(argv[0], encoding="utf-8") as fh:
        data = json.load(fh)
    errs = validate(data)
    for e in errs:
        print("ERROR", e)
    if not errs:
        print("schema OK", check_positions(data, margin))
    return 1 if errs else 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
