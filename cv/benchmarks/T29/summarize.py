"""Markdown tables of the final 5-seed runs (reports/T29/final_{tune,test}_{base,v2}.jsonl) with the acceptance 3 checks."""
from __future__ import annotations

import json
import sys

import numpy as np

from sptb_cv import paths


def load(tag):
    p = paths.get_data_dir() / "reports" / "T29" / f"{tag}.jsonl"
    rows = [json.loads(line) for line in p.read_text(encoding="utf-8").splitlines() if line.strip()]
    out = {}
    for r in rows:
        out.setdefault((r["clip"], r["model"]), []).append(r)
    return out


def ms(rows, k):
    v = np.array([r[k] for r in rows], dtype=float)
    return v.mean(), v.std(ddof=1)


def main():
    print("| clip | detector | tracker | n seeds | HOTA | AssA | IDF1 | IDsw |")
    print("|---|---|---|---:|---:|---:|---:|---:|")
    verdicts = []
    for split, label in (("tune", "tuning"), ("test", "TEST")):
        base, v2 = load(f"final_{split}_base"), load(f"final_{split}_v2")
        for key in sorted(base):
            for name, d in (("ByteTrack (T03)", base), ("v2", v2)):
                rows = d[key]
                cells = " | ".join(f"{ms(rows, k)[0]:.4f} ± {ms(rows, k)[1]:.4f}" if k != "idsw" else f"{ms(rows, k)[0]:.1f} ± {ms(rows, k)[1]:.1f}" for k in ("hota", "assa", "idf1", "idsw"))
                print(f"| {key[0]} ({label}) | {key[1]} | {name} | {len(rows)} | {cells} |")
            b, v = base[key], v2[key]
            d_idsw = 100 * (ms(v, "idsw")[0] / ms(b, "idsw")[0] - 1)
            d_hota = ms(v, "hota")[0] - ms(b, "hota")[0]
            sd = max(ms(b, "hota")[1], ms(v, "hota")[1])
            # 2 sd of the seed noise (larger of the two sds); also vs the baseline's own sd
            verdicts.append((key, split, d_idsw, d_hota, 2 * sd, d_idsw <= -30.0 and d_hota >= 2 * sd))
    print()
    print("| clip | detector | IDsw change | HOTA change | 2 sd (larger of the two) | IDsw <= -30% and HOTA >= +2 sd |")
    print("|---|---|---:|---:|---:|---|")
    for key, split, di, dh, s2, ok in verdicts:
        print(f"| {key[0]} ({split}) | {key[1]} | {di:+.1f}% | {dh:+.4f} | {s2:.4f} | {'PASS' if ok else 'FAIL'} |")


if __name__ == "__main__":
    main()
