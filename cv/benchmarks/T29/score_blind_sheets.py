"""T29 acceptance 4: score the blind labels (labels.csv) against the hidden key (key/key.json).

Reports, per detector and tracker (ByteTrack baseline vs v2):
  n_labelled, n_unclear, and counts of every label,
  mixed_player_referee, mixed_any (mixed_player_referee + mixed_player_other + mixed_player_player), referee_only, other_only;
  the same restricted to the "suspect" tracks (selected because GT hints suggested a non-player), where the selection is
  complete when suspects_available == suspects_selected (otherwise the selection is a ranked subset: see key["selection"]).
The labeller is recorded as in the key ("AI (Claude)", F-41/F-42): this is not a human label, state that limit whenever the
result is reported. Also prints a per-detector verdict "v2 < baseline" for mixed_player_referee (acceptance 4: it must fall).
Usage: python score_blind_sheets.py [--root <reports>/T29/blind] [--json out.json]
"""

from __future__ import annotations

import argparse
import csv
import json
from collections import Counter, defaultdict
from pathlib import Path

from sptb_cv import paths

LABELS = ("player_only", "referee_only", "other_only", "mixed_player_referee", "mixed_player_other", "mixed_player_player", "unclear")
MIXED = ("mixed_player_referee", "mixed_player_other", "mixed_player_player")


def read_labels(path: Path) -> dict[str, str]:
    out = {}
    with path.open(encoding="utf-8", newline="") as fh:
        for r in csv.DictReader(fh):
            lab = (r.get("label") or "").strip().lower()
            if lab:
                if lab not in LABELS:
                    raise ValueError(f"{r['sheet']}: unknown label {lab!r}")
                out[r["sheet"].strip()] = lab
    return out


def score(key: dict, labels: dict[str, str]) -> dict:
    cnt: dict[str, Counter] = defaultdict(Counter)
    cnt_sus: dict[str, Counter] = defaultdict(Counter)
    missing = [s for s in key["sheets"] if s not in labels]
    for sheet, info in key["sheets"].items():
        lab = labels.get(sheet)
        if lab is None:
            continue
        for e in info["entries"]:
            k = f"{e['detector']}/{e['tracker']}"
            cnt[k][lab] += 1
            if e["selected_as"] == "suspect":
                cnt_sus[k][lab] += 1
    res = {}
    for k in sorted(cnt):
        def summ(c: Counter) -> dict:
            n = sum(c.values())
            return {"n_labelled": n, "n_unclear": c["unclear"], **{lab: c[lab] for lab in LABELS},
                    "mixed_any": sum(c[m] for m in MIXED), "decided": n - c["unclear"]}
        res[k] = {"all_selected": summ(cnt[k]), "suspect_only": summ(cnt_sus[k]), "selection": key["selection"].get(k)}
    return {"labeller": key.get("labeller", "AI (Claude)"), "clip": key["clip"], "unlabelled_sheets": missing, "by_run": res}


def verdicts(res: dict) -> dict:
    out = {}
    for det in sorted({k.split("/")[0] for k in res["by_run"]}):
        b, v = res["by_run"].get(f"{det}/bytetrack"), res["by_run"].get(f"{det}/v2")
        if not b or not v:
            continue
        out[det] = {m: {"bytetrack": b["suspect_only"][m], "v2": v["suspect_only"][m],
                        "v2_lower": v["suspect_only"][m] < b["suspect_only"][m]} for m in ("mixed_player_referee", "mixed_any")}
    return out


def main(argv=None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", type=Path, default=paths.get_data_dir() / "reports" / "T29" / "blind")
    ap.add_argument("--labels", type=Path, default=None)
    ap.add_argument("--json", type=Path, default=None)
    a = ap.parse_args(argv)
    key = json.loads((a.root / "key" / "key.json").read_text(encoding="utf-8"))
    labels = read_labels(a.labels or (a.root / "sheets" / "labels.csv"))
    if not labels:
        print("no labels filled in")
        return 1
    res = score(key, labels)
    res["verdicts_suspect_only"] = verdicts(res)
    print(f"labeller: {res['labeller']} (NOT a human label, F-41/F-42); clip {res['clip']}; unlabelled sheets: {len(res['unlabelled_sheets'])}")
    for k, v in res["by_run"].items():
        for part in ("all_selected", "suspect_only"):
            s = v[part]
            print(f"{k:20s} {part:13s} n={s['n_labelled']:3d} unclear={s['n_unclear']:2d} player_only={s['player_only']:3d} "
                  f"referee_only={s['referee_only']:2d} other_only={s['other_only']:2d} mixed_player_referee={s['mixed_player_referee']:2d} "
                  f"mixed_any={s['mixed_any']:2d}")
        print(f"{'':20s} selection: {v['selection']}")
    for det, d in res["verdicts_suspect_only"].items():
        print(det, {m: f"bytetrack {x['bytetrack']} -> v2 {x['v2']} ({'lower' if x['v2_lower'] else 'NOT lower'})" for m, x in d.items()})
    if a.json:
        a.json.write_text(json.dumps(res, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
