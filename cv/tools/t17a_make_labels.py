"""T17a step 4: reviewer answers -> ``<SPTB_DATA_DIR>/labels/ball/117093_1st.csv`` (outside git).

Columns: frame,x,y,visible (LabelStore format, full-frame pixels, 0-based video frame) then confirmed_by,
seed_source, answer, review_round, tag, split. ``unclear`` / blank answers are UNKNOWN and are not written.
confirmed_by is always "AI (Claude)" (F-41): these are NOT human-verified labels.

  python -I cv/tools/t17a_make_labels.py --source 1 review/key/key.csv review/answers_part1.csv,review/answers_part2.csv
                                         [--source 2 review/round2/key/key.csv review/round2/answers_r2.csv] [--out X.csv]
(relative paths in --source are relative to <SPTB_DATA_DIR>/labels/ball)
"""

from __future__ import annotations

import argparse
import hashlib
import json
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from sptb_cv import paths  # noqa: E402
from sptb_cv.ball import review as rv  # noqa: E402
from sptb_cv.ball.labels import default_label_path  # noqa: E402


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", nargs=3, action="append", metavar=("ROUND", "KEY_CSV", "ANSWERS_CSV[,ANSWERS_CSV]"),
                    required=True)
    ap.add_argument("--out", type=Path, default=None)
    a = ap.parse_args()
    base = paths.get_data_dir() / "labels" / "ball"
    all_rounds, stats_all = [], Counter()
    per_round = {}
    for rnd, key_csv, answers in a.source:
        key_rows = rv.read_csv_rows(base / key_csv)
        answer_rows = [r for f in answers.split(",") for r in rv.read_csv_rows(base / f)]
        rows, stats = rv.build_label_rows(answer_rows, key_rows, int(rnd))
        all_rounds.append(rows)
        per_round[rnd] = {f"{s}/{k}": n for (s, k), n in sorted(stats.items())}
        stats_all.update(stats)
    merged = rv.merge_label_rounds(all_rounds)
    out = a.out or default_label_path("117093_1st")
    rv.write_label_csv(out, merged)
    by_split: dict[str, Counter] = {}
    for r in merged:
        by_split.setdefault(r["split"], Counter())[r["answer"]] += 1
    report = {
        "out": str(out), "sha256": hashlib.sha256(out.read_bytes()).hexdigest(), "rows": len(merged),
        "confirmed_by": rv.CONFIRMED_BY, "answers_by_round_split_kind": per_round,
        "label_rows_by_split_kind": {s: dict(c) for s, c in sorted(by_split.items())},
        "tags": dict(Counter(r["tag"] for r in merged if r["tag"])),
    }
    print(json.dumps(report, indent=1))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
