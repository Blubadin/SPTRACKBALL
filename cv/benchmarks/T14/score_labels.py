"""Acceptance 3: team accuracy from the hand labels (labels_<clip>.csv, label in a|b|gk|ref|other|unclear) against the CV
prediction (private/pred_<clip>.csv). Team a/b are scored up to a swap (without references CV's a/b is arbitrary):
the better of the two mappings is reported. `unclear` rows are left out. Also reports coverage (share decided).

usage: python score_labels.py --dir <reports>/<clip> --clip 118578
"""

from __future__ import annotations

import argparse
import csv
from pathlib import Path


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", type=Path, required=True)
    ap.add_argument("--clip", required=True)
    args = ap.parse_args()
    lab = {int(r["track_id"]): r["label"].strip().lower() for r in csv.DictReader((args.dir / f"labels_{args.clip}.csv").open(encoding="utf-8"))}
    pred = {int(r["track_id"]): r for r in csv.DictReader((args.dir / "private" / f"pred_{args.clip}.csv").open(encoding="utf-8"))}
    rows = [(t, l, pred[t]) for t, l in lab.items() if l and l != "unclear" and t in pred]
    if not rows:
        print("no labels filled in")
        return 1

    def role_of(r):
        return {"player": None, "goalkeeper": "gk", "referee": "ref", "other": "other", "unknown": "unknown"}[r["role"]]

    best = None
    for swap in (False, True):
        ok = wrong = unk = 0
        for _, l, p in rows:
            if l in ("a", "b"):
                team = p["team"]
                if p["role"] != "player" or team == "unknown":
                    unk += 1
                    continue
                team = ({"a": "b", "b": "a"}[team] if swap else team)
                ok += team == l
                wrong += team != l
        if best is None or ok > best[0]:
            best = (ok, wrong, unk, swap)
    ok, wrong, unk, swap = best
    role_ok = sum(1 for _, l, p in rows if l in ("gk", "ref", "other") and role_of(p) == l)
    role_n = sum(1 for _, l, _ in rows if l in ("gk", "ref", "other"))
    print(f"{args.clip}: labelled {len(rows)}; player tracks a/b: correct {ok}, wrong {wrong}, unknown {unk} "
          f"(accuracy among decided {ok / max(ok + wrong, 1):.3f}, coverage {(ok + wrong) / max(ok + wrong + unk, 1):.3f}, a/b swapped={swap}); "
          f"gk/ref/other role correct {role_ok}/{role_n}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
