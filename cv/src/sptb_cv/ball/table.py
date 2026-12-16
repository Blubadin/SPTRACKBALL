"""cv-io-v1 §6 `ball/` Parquet table builder."""

from __future__ import annotations

from collections.abc import Sequence

import numpy as np
import pyarrow as pa

from sptb_cv.ball.tracker import BallFrame

BALL_SCHEMA = pa.schema(
    [
        pa.field("frame", pa.int64(), nullable=False),
        pa.field("state", pa.string(), nullable=False),
        pa.field("x", pa.float32(), nullable=True),
        pa.field("y", pa.float32(), nullable=True),
        pa.field("confidence", pa.float32(), nullable=False),
        pa.field("source", pa.string(), nullable=False),
    ]
)

VALID_BALL_STATES = frozenset({"visible", "not_visible", "unknown"})
VALID_BALL_SOURCES = frozenset({"cv", "interpolated"})


def ball_table(rows: Sequence[BallFrame]) -> pa.Table:
    """Build a cv-io-v1 §6 `ball/` Arrow table sorted by ``frame``."""
    ordered = sorted(rows, key=lambda r: r.frame)
    frames = np.array([r.frame for r in ordered], dtype=np.int64)
    states = [r.state for r in ordered]
    xs = [None if r.state != "visible" or r.x is None else float(r.x) for r in ordered]
    ys = [None if r.state != "visible" or r.y is None else float(r.y) for r in ordered]
    confs = np.array([float(r.confidence) for r in ordered], dtype=np.float32)
    sources = [r.source for r in ordered]

    for s in states:
        if s not in VALID_BALL_STATES:
            raise ValueError(f"invalid ball state {s!r}")
    for src in sources:
        if src not in VALID_BALL_SOURCES:
            raise ValueError(f"invalid ball source {src!r}")

    return pa.Table.from_arrays(
        [
            pa.array(frames, type=pa.int64()),
            pa.array(states, type=pa.string()),
            pa.array(xs, type=pa.float32()),
            pa.array(ys, type=pa.float32()),
            pa.array(confs, type=pa.float32()),
            pa.array(sources, type=pa.string()),
        ],
        schema=BALL_SCHEMA,
    )
