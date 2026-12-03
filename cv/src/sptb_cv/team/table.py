"""cv-io-v1 section 6 `teams/` part: one row per track."""

from __future__ import annotations

from collections.abc import Sequence

import numpy as np
import pyarrow as pa

from sptb_cv.team.classify import TeamResult

TEAM_SCHEMA = pa.schema(
    [
        pa.field("track_id", pa.int64(), nullable=False),
        pa.field("role", pa.string(), nullable=False),
        pa.field("team", pa.string(), nullable=False),
        pa.field("team_confidence", pa.float32(), nullable=False),
        pa.field("team_source", pa.string(), nullable=False),
        # null when the track had no usable colour sample (role/team are then `unknown`)
        pa.field("colour_l", pa.float32(), nullable=True),
        pa.field("colour_a", pa.float32(), nullable=True),
        pa.field("colour_b", pa.float32(), nullable=True),
    ]
)


def teams_table(results: Sequence[TeamResult]) -> pa.Table:
    rs = sorted(results, key=lambda r: r.track_id)

    def col(i: int) -> pa.Array:
        return pa.array([None if r.colour is None else float(np.float32(r.colour[i])) for r in rs], type=pa.float32())

    return pa.Table.from_arrays(
        [
            pa.array([r.track_id for r in rs], type=pa.int64()),
            pa.array([r.role for r in rs], type=pa.string()),
            pa.array([r.team for r in rs], type=pa.string()),
            pa.array([r.confidence for r in rs], type=pa.float32()),
            pa.array(["cv"] * len(rs), type=pa.string()),
            col(0),
            col(1),
            col(2),
        ],
        schema=TEAM_SCHEMA,
    )
