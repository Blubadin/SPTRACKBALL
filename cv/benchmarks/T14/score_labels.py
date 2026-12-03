"""Acceptance 3: team accuracy from the hand labels (labels_<clip>.csv, label in a|b|gk|ref|other|unclear) against the CV
prediction (private/pred_<clip>.csv). Team a/b are scored up to a swap (without references CV's a/b is arbitrary): the
better of the two mappings is reported. `unclear` rows are left out.

For a track labelled a or b the outcomes are
  ok          predicted player with the right team
  wrong       predicted player with the other team
  unknown     predicted player with team unknown, or role unknown (nothing claimed)
  role_error  predicted referee / goalkeeper / other (the track would be cut from player statistics: harmful)
For a track labelled gk / ref / other, role_ok counts the matching predicted role.

usage: python score_labels.py --dir <reports>/<clip> --clip 118578
"""

from __future__ import annotations

import argparse
import csv
from pathlib import Path

ROLE_OF = {"goalkeeper": "gk", "referee": "ref", "other": "other"}


def score(rows) -> dict:
    """rows: iterable of (track_id, label, prediction dict with `role` and `team`)."""
    rows = [r for r in rows if r[1] and r[1] != "unclear"]
    best = None
    for swap in (False, True):
        ok = wrong = unk = role_err = 0
        for _, label, p in rows:
            if label not in ("a", "b"):
                continue
            if p["role"] in ROLE_OF:
                role_err += 1
            elif p["role"] != "player" or p["team"] == "unknown":
                unk += 1
            else:
                team = {"a": "b", "b": "a"}[p["team"]] if swap else p["team"]
                ok += team == label
                wrong += team != label
        if best is None or ok > best["ok"]:
            best = {"ok": ok, "wrong": wrong, "unknown": unk, "role_error": role_err, "swapped": swap}
    role_n = sum(1 for _, label, _ in rows if label in ("gk", "ref", "other"))
    role_ok = sum(1 for _, label, p in rows if label in ("gk", "ref", "other") and ROLE_OF.get(p["role"]) == label)
    return {**(best or {"ok": 0, "wrong": 0, "unknown": 0, "role_error": 0, "swapped": False}),
            "role_ok": role_ok, "role_n": role_n, "labelled": len(rows)}


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", type=Path, required=True)
    ap.add_argument("--clip", required=True)
    args = ap.parse_args()
    lab = {int(r["track_id"]): r["label"].strip().lower() for r in csv.DictReader((args.dir / f"labels_{args.clip}.csv").open(encoding="utf-8"))}
    pred = {int(r["track_id"]): r for r in csv.DictReader((args.dir / "private" / f"pred_{args.clip}.csv").open(encoding="utf-8"))}
    r = score([(t, l, pred[t]) for t, l in lab.items() if t in pred])
    if not r["labelled"]:
        print("no labels filled in")
        return 1
    n_ab = r["ok"] + r["wrong"] + r["unknown"] + r["role_error"]
    print(f"{args.clip}: labelled {r['labelled']}; a/b tracks {n_ab}: correct {r['ok']}, wrong {r['wrong']}, "
          f"unknown {r['unknown']}, role_error (player predicted referee/gk/other) {r['role_error']} "
          f"(accuracy among decided {r['ok'] / max(r['ok'] + r['wrong'], 1):.3f}, a/b swapped={r['swapped']}); "
          f"gk/ref/other role correct {r['role_ok']}/{r['role_n']}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
