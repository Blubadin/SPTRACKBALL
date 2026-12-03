"""Print the T13 accuracy and speed tables (markdown) from accuracy.jsonl and speed.jsonl in this folder."""

from __future__ import annotations

import json
from pathlib import Path

HERE = Path(__file__).resolve().parent


def _rows(name: str) -> list[dict]:
    path = HERE / name
    if not path.is_file():
        return []
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]


def main() -> int:
    acc = {}
    for r in _rows("accuracy.jsonl"):
        acc[(r["label"], r["clip_id"], r["scope"])] = r  # last one wins
    print("| clip | run | scope | stride | AP50 | HOTA | IDF1 | IDsw | T03 HOTA | dHOTA | T03 IDF1 | dIDF1 |")
    print("|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|")
    for (label, clip, scope), r in sorted(acc.items(), key=lambda kv: (kv[0][1], kv[1]["detect_stride"], kv[0][0], kv[0][2])):
        t = r.get("t03") or {}
        print(
            f"| {clip} | {label} | {scope} | {r['detect_stride']} | {r['ap50']:.4f} | {r['hota']:.4f} | {r['idf1']:.4f} | "
            f"{r['idsw']} | {float(t.get('hota', 'nan')):.4f} | {r.get('delta_hota', float('nan')):+.4f} | "
            f"{float(t.get('idf1', 'nan')):.4f} | {r.get('delta_idf1', float('nan')):+.4f} |"
        )
    print()
    print("| device | batch | stride | frames | fps | processing / video length | wall s (incl. hash, index, model load) |")
    print("|---|---|---:|---:|---:|---:|---:|")
    for r in _rows("speed.jsonl"):
        bs = f"{r['batch_requested']} ({r['batch_size']})"
        x = r["x_realtime"]
        mark = " **<= 2x**" if x is not None and x <= 2.0 else ""
        print(f"| {r['label']} | {bs} | {r['detect_stride']} | {r['frames']} | {r['fps']} | {x}{mark} | {r['wall_s']} |")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
