"""cv-io-v1 §6 Parquet part files and §7 atomic JSON writes."""

from __future__ import annotations

import json
import os
import re
import tempfile
from collections.abc import Sequence
from pathlib import Path
from typing import Any

import numpy as np
import pyarrow as pa
import pyarrow.parquet as pq

from sptb_cv.ball.table import BALL_SCHEMA, ball_table
from sptb_cv.eval.pitch import point_in_polygon

DETECTION_SCHEMA = pa.schema(
    [
        pa.field("frame", pa.int64(), nullable=False),
        pa.field("x1", pa.float32(), nullable=False),
        pa.field("y1", pa.float32(), nullable=False),
        pa.field("x2", pa.float32(), nullable=False),
        pa.field("y2", pa.float32(), nullable=False),
        pa.field("score", pa.float32(), nullable=False),
        pa.field("class", pa.string(), nullable=False),
        pa.field("in_pitch", pa.bool_(), nullable=True),
        pa.field("source", pa.string(), nullable=False),
    ]
)

TRACK_SCHEMA = pa.schema(
    [
        pa.field("track_id", pa.int64(), nullable=False),
        pa.field("frame", pa.int64(), nullable=False),
        pa.field("x1", pa.float32(), nullable=False),
        pa.field("y1", pa.float32(), nullable=False),
        pa.field("x2", pa.float32(), nullable=False),
        pa.field("y2", pa.float32(), nullable=False),
        pa.field("foot_x", pa.float32(), nullable=False),
        pa.field("foot_y", pa.float32(), nullable=False),
        pa.field("confidence", pa.float32(), nullable=False),
        pa.field("source", pa.string(), nullable=False),
        pa.field("in_pitch", pa.bool_(), nullable=True),
    ]
)

# cv-io-v1 section 10 (moving camera): pitch metres of the foot point, null (UNKNOWN) when the camera state is not
# ok/uncertain; `pitch_conf` is the camera fit quality 1 / (1 + (residual_px / ok_residual_px)^2), null with it.
TRACK_SCHEMA_MOVING = pa.schema(list(TRACK_SCHEMA) + [
    pa.field("pitch_x", pa.float32(), nullable=True),
    pa.field("pitch_y", pa.float32(), nullable=True),
    pa.field("pitch_conf", pa.float32(), nullable=True),
])

CAMERA_SCHEMA = pa.schema(
    [pa.field("frame", pa.int64(), nullable=False)]
    + [pa.field(f"h{r}{c}", pa.float64(), nullable=True) for r in range(3) for c in range(3)]
    + [
        pa.field("state", pa.string(), nullable=False),
        pa.field("residual_px", pa.float32(), nullable=True),
        pa.field("source", pa.string(), nullable=False),
        pa.field("anchor_frame", pa.int64(), nullable=True),
    ]
)

PART_RE = re.compile(r"^part-(\d{5})\.parquet$")


def compute_in_pitch(boxes_xyxy: np.ndarray, polygon: Sequence[Sequence[float]] | None) -> np.ndarray | None:
    """Foot point ((x1 + x2) / 2, y2) inside the pitch polygon; None when no polygon is configured."""
    if polygon is None:
        return None
    boxes = np.asarray(boxes_xyxy, dtype=np.float64).reshape(-1, 4)
    if boxes.shape[0] == 0:
        return np.zeros((0,), dtype=bool)
    feet = np.column_stack(((boxes[:, 0] + boxes[:, 2]) * 0.5, boxes[:, 3]))
    return point_in_polygon(feet, polygon)


def _in_pitch_array(in_pitch: np.ndarray | None, n: int) -> pa.Array:
    if in_pitch is None:
        return pa.nulls(n, type=pa.bool_())
    return pa.array(np.asarray(in_pitch, dtype=bool), type=pa.bool_())


def detections_table(
    frames: np.ndarray,
    boxes: np.ndarray,
    scores: np.ndarray,
    in_pitch: np.ndarray | None,
) -> pa.Table:
    """One row per detection after NMS, sorted by (frame, x1) with remaining columns as tie-breakers."""
    f = np.asarray(frames, dtype=np.int64).reshape(-1)
    b = np.asarray(boxes, dtype=np.float32).reshape(-1, 4)
    s = np.asarray(scores, dtype=np.float32).reshape(-1)
    order = np.lexsort((-s, b[:, 3], b[:, 2], b[:, 1], b[:, 0], f))
    n = len(f)
    ip = None if in_pitch is None else np.asarray(in_pitch, dtype=bool)[order]
    return pa.Table.from_arrays(
        [
            pa.array(f[order], type=pa.int64()),
            pa.array(b[order, 0], type=pa.float32()),
            pa.array(b[order, 1], type=pa.float32()),
            pa.array(b[order, 2], type=pa.float32()),
            pa.array(b[order, 3], type=pa.float32()),
            pa.array(s[order], type=pa.float32()),
            pa.array(["person"] * n, type=pa.string()),
            _in_pitch_array(ip, n),
            pa.array(["cv"] * n, type=pa.string()),
        ],
        schema=DETECTION_SCHEMA,
    )


def tracks_table(
    track_ids: np.ndarray,
    frames: np.ndarray,
    boxes: np.ndarray,
    confidences: np.ndarray,
    sources: Sequence[str],
    in_pitch: np.ndarray | None,
    pitch: tuple[np.ndarray, np.ndarray] | None = None,
) -> pa.Table:
    """One row per (track, frame), sorted by (frame, track_id); foot point = bottom-centre of the box.

    `pitch` = (xy (n, 2) metres with NaN for UNKNOWN, conf (n,) with NaN for UNKNOWN) adds the moving-camera columns."""
    t = np.asarray(track_ids, dtype=np.int64).reshape(-1)
    f = np.asarray(frames, dtype=np.int64).reshape(-1)
    b64 = np.asarray(boxes, dtype=np.float64).reshape(-1, 4)
    c = np.asarray(confidences, dtype=np.float32).reshape(-1)
    src = np.asarray(list(sources), dtype=object)
    if not (len(t) == len(f) == len(b64) == len(c) == len(src)):
        raise ValueError("track columns differ in length")
    order = np.lexsort((t, f))
    b = b64[order]
    foot_x = (b[:, 0] + b[:, 2]) * 0.5
    foot_y = b[:, 3]
    n = len(t)
    ip = None if in_pitch is None else np.asarray(in_pitch, dtype=bool)[order]
    cols = [
        pa.array(t[order], type=pa.int64()),
        pa.array(f[order], type=pa.int64()),
        pa.array(b[:, 0].astype(np.float32), type=pa.float32()),
        pa.array(b[:, 1].astype(np.float32), type=pa.float32()),
        pa.array(b[:, 2].astype(np.float32), type=pa.float32()),
        pa.array(b[:, 3].astype(np.float32), type=pa.float32()),
        pa.array(foot_x.astype(np.float32), type=pa.float32()),
        pa.array(foot_y.astype(np.float32), type=pa.float32()),
        pa.array(c[order], type=pa.float32()),
        pa.array(src[order].tolist(), type=pa.string()),
        _in_pitch_array(ip, n),
    ]
    if pitch is None:
        return pa.Table.from_arrays(cols, schema=TRACK_SCHEMA)
    xy = np.asarray(pitch[0], dtype=np.float64).reshape(-1, 2)[order]
    pc = np.asarray(pitch[1], dtype=np.float64).reshape(-1)[order]
    bad = ~np.isfinite(xy).all(axis=1)
    cols += [
        pa.array(xy[:, 0].astype(np.float32), type=pa.float32(), mask=bad),
        pa.array(xy[:, 1].astype(np.float32), type=pa.float32(), mask=bad),
        pa.array(pc.astype(np.float32), type=pa.float32(), mask=bad | ~np.isfinite(pc)),
    ]
    return pa.Table.from_arrays(cols, schema=TRACK_SCHEMA_MOVING)


def camera_table(rows: Sequence[tuple]) -> pa.Table:
    """`camera/` part: rows are (frame, h (9 floats row-major) | None, state, residual_px | None, source, anchor_frame | None);
    sorted by frame."""
    rows = sorted(rows, key=lambda r: r[0])
    cols: list[pa.Array] = [pa.array([r[0] for r in rows], type=pa.int64())]
    for k in range(9):
        cols.append(pa.array([None if r[1] is None else float(r[1][k]) for r in rows], type=pa.float64()))
    cols.append(pa.array([r[2] for r in rows], type=pa.string()))
    cols.append(pa.array([None if r[3] is None else float(r[3]) for r in rows], type=pa.float32()))
    cols.append(pa.array([r[4] for r in rows], type=pa.string()))
    cols.append(pa.array([None if r[5] is None else int(r[5]) for r in rows], type=pa.int64()))
    return pa.Table.from_arrays(cols, schema=CAMERA_SCHEMA)


def _fsync_dir(path: Path) -> None:
    if os.name == "nt":
        return  # directory handles cannot be fsynced on Windows; os.replace is atomic on NTFS
    fd = os.open(str(path), os.O_RDONLY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def write_bytes_atomic(path: Path, data: bytes) -> None:
    """Write to a temporary file in the same folder, flush to disk, then replace the target."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(prefix=f".{path.name}.", suffix=".tmp", dir=str(path.parent))
    try:
        with os.fdopen(fd, "wb") as fh:
            fh.write(data)
            fh.flush()
            os.fsync(fh.fileno())
        os.replace(tmp, path)
    except BaseException:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise
    _fsync_dir(path.parent)


def write_json_atomic(path: Path, obj: Any) -> None:
    write_bytes_atomic(path, (json.dumps(obj, ensure_ascii=False, indent=2) + "\n").encode("utf-8"))


class PartWriter:
    """Writes `<out>/<name>/part-NNNNN.parquet`, numbering after the parts already listed in the manifest."""

    def __init__(self, out_dir: Path, name: str, existing: Sequence[str]) -> None:
        self.dir = Path(out_dir) / name
        self.dir.mkdir(parents=True, exist_ok=True)
        numbers = [int(m.group(1)) for p in existing if (m := PART_RE.match(p))]
        self.next_number = (max(numbers) + 1) if numbers else 0

    def write(self, table: pa.Table) -> str:
        name = f"part-{self.next_number:05d}.parquet"
        target = self.dir / name
        tmp = self.dir / f".{name}.tmp"
        pq.write_table(table, tmp, compression="zstd")
        with open(tmp, "rb+") as fh:
            os.fsync(fh.fileno())
        os.replace(tmp, target)
        self.next_number += 1
        return name


def read_parts(out_dir: Path, manifest: dict[str, Any], name: str) -> pa.Table:
    """Concatenate exactly the parts the manifest lists (cv-io-v1 §6); unlisted files are ignored."""
    moving = ((manifest.get("config_effective") or {}).get("camera") or {}).get("mode") == "moving"
    schema = {"detections": DETECTION_SCHEMA, "tracks": TRACK_SCHEMA_MOVING if moving else TRACK_SCHEMA,
              "camera": CAMERA_SCHEMA, "ball": BALL_SCHEMA}.get(name)
    parts = manifest.get("parts", {}).get(name, [])
    tables = [pq.read_table(Path(out_dir) / name / p) for p in parts]
    if not tables:
        if schema is None:
            raise ValueError(f"no parts for {name}")
        return schema.empty_table()
    return pa.concat_tables(tables)
