"""Read the `camera/` parts of a finished `sptb_cv run` output folder."""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np
import pyarrow as pa
import pyarrow.parquet as pq


def read_camera_table(out_dir: str | Path) -> pa.Table:
    out = Path(out_dir)
    manifest = json.loads((out / "manifest.json").read_text(encoding="utf-8"))
    parts = manifest.get("parts", {}).get("camera", [])
    return pa.concat_tables([pq.read_table(out / "camera" / p) for p in parts])


def homographies_from_run(out_dir: str | Path) -> dict[int, np.ndarray | None]:
    """frame -> image -> pitch H (None where the part has a null homography: lost / not_pitch_view)."""
    t = read_camera_table(out_dir)
    frames = t.column("frame").to_numpy()
    cols = [t.column(f"h{r}{c}").to_pylist() for r in range(3) for c in range(3)]
    out: dict[int, np.ndarray | None] = {}
    for i, f in enumerate(frames):
        vals = [c[i] for c in cols]
        out[int(f)] = None if any(v is None for v in vals) else np.array(vals, dtype=np.float64).reshape(3, 3)
    return out
