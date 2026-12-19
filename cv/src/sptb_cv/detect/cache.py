"""Parquet detection caching for reproducible offline tracking."""

from __future__ import annotations

import json
from pathlib import Path
from typing import Any

import numpy as np
import pyarrow as pa
import pyarrow.parquet as pq

from sptb_cv.paths import get_data_dir

_DET_SCHEMA = pa.schema(
    [
        ("frame_idx", pa.int32()),
        ("x1", pa.float32()),
        ("y1", pa.float32()),
        ("x2", pa.float32()),
        ("y2", pa.float32()),
        ("score", pa.float32()),
        ("class_id", pa.int32()),
    ]
)


def get_cache_path(
    clip_id: str,
    model_name: str,
    strategy: str,
    data_dir: Path | None = None,
) -> Path:
    """Resolve absolute Parquet cache path under `SPTB_DATA_DIR/cache/T03/`."""
    base = Path(data_dir).resolve() if data_dir is not None else get_data_dir()
    safe_strategy = strategy.replace("/", "_")
    return (base / "cache" / "T03" / f"{model_name}_{safe_strategy}_{clip_id}.parquet").resolve()


def save_detections_parquet(
    path: Path,
    detections_by_frame: dict[int, tuple[np.ndarray, np.ndarray]],
    metadata: dict[str, Any] | None = None,
    person_class_id: int = 1,
    class_ids_by_frame: dict[int, np.ndarray] | None = None,
) -> Path:
    """Write per-frame `(boxes_xyxy, scores)` detections to an uncompressed/snappy Parquet file.

    `class_ids_by_frame` (T38, multi-class models) gives one class id per box; without it every row gets `person_class_id`.
    """
    out_path = Path(path).resolve()
    out_path.parent.mkdir(parents=True, exist_ok=True)

    frames_col: list[np.ndarray] = []
    boxes_col: list[np.ndarray] = []
    scores_col: list[np.ndarray] = []
    classes_col: list[np.ndarray] = []

    for frame_idx in sorted(detections_by_frame):
        boxes, scores = detections_by_frame[frame_idx]
        if len(boxes) == 0:
            continue
        b = np.asarray(boxes, dtype=np.float32)
        s = np.asarray(scores, dtype=np.float32)
        f_arr = np.full((len(b),), int(frame_idx), dtype=np.int32)
        frames_col.append(f_arr)
        boxes_col.append(b)
        scores_col.append(s)
        if class_ids_by_frame is not None:
            c = np.asarray(class_ids_by_frame[frame_idx], dtype=np.int32)
            if len(c) != len(b):
                raise ValueError(f"frame {frame_idx}: {len(c)} class ids for {len(b)} boxes")
            classes_col.append(c)

    if boxes_col:
        f_all = np.concatenate(frames_col)
        b_all = np.vstack(boxes_col)
        s_all = np.concatenate(scores_col)
        c_all = (
            np.concatenate(classes_col)
            if class_ids_by_frame is not None
            else np.full((len(f_all),), int(person_class_id), dtype=np.int32)
        )
    else:
        f_all = np.empty((0,), dtype=np.int32)
        b_all = np.empty((0, 4), dtype=np.float32)
        s_all = np.empty((0,), dtype=np.float32)
        c_all = np.empty((0,), dtype=np.int32)

    meta_bytes = {b"sptb_meta": json.dumps(metadata or {}).encode("utf-8")}
    table = pa.table(
        {
            "frame_idx": pa.array(f_all, type=pa.int32()),
            "x1": pa.array(b_all[:, 0], type=pa.float32()),
            "y1": pa.array(b_all[:, 1], type=pa.float32()),
            "x2": pa.array(b_all[:, 2], type=pa.float32()),
            "y2": pa.array(b_all[:, 3], type=pa.float32()),
            "score": pa.array(s_all, type=pa.float32()),
            "class_id": pa.array(c_all, type=pa.int32()),
        },
        schema=_DET_SCHEMA.with_metadata(meta_bytes),
    )
    pq.write_table(table, out_path, compression="snappy")
    return out_path


def load_detections_parquet(
    path: Path,
) -> tuple[dict[int, tuple[np.ndarray, np.ndarray]], dict[str, Any]]:
    """Load detections from Parquet back into `{frame_idx: (boxes_xyxy, scores)}` and metadata."""
    in_path = Path(path).resolve()
    table = pq.read_table(in_path)

    raw_meta = table.schema.metadata or {}
    meta: dict[str, Any] = {}
    if b"sptb_meta" in raw_meta:
        meta = json.loads(raw_meta[b"sptb_meta"].decode("utf-8"))

    if table.num_rows == 0:
        return {}, meta

    frames = table.column("frame_idx").to_numpy(zero_copy_only=False).astype(np.int64)
    x1 = table.column("x1").to_numpy(zero_copy_only=False).astype(np.float64)
    y1 = table.column("y1").to_numpy(zero_copy_only=False).astype(np.float64)
    x2 = table.column("x2").to_numpy(zero_copy_only=False).astype(np.float64)
    y2 = table.column("y2").to_numpy(zero_copy_only=False).astype(np.float64)
    scores = table.column("score").to_numpy(zero_copy_only=False).astype(np.float64)

    boxes = np.column_stack((x1, y1, x2, y2))
    order = np.argsort(frames, kind="mergesort")
    frames = frames[order]
    boxes = boxes[order]
    scores = scores[order]

    unique_frames, start_idx = np.unique(frames, return_index=True)
    ends = list(start_idx[1:]) + [len(frames)]
    out: dict[int, tuple[np.ndarray, np.ndarray]] = {}
    for f_val, s_i, e_i in zip(unique_frames.tolist(), start_idx.tolist(), ends):
        out[int(f_val)] = (boxes[s_i:e_i], scores[s_i:e_i])
    return out, meta


def load_detections_parquet_classes(
    path: Path,
) -> dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]]:
    """Load `{frame_idx: (boxes_xyxy, scores, class_ids)}`; the same row order as `load_detections_parquet`."""
    in_path = Path(path).resolve()
    table = pq.read_table(in_path)
    if table.num_rows == 0:
        return {}
    frames = table.column("frame_idx").to_numpy(zero_copy_only=False).astype(np.int64)
    boxes = np.column_stack(
        [table.column(c).to_numpy(zero_copy_only=False).astype(np.float64) for c in ("x1", "y1", "x2", "y2")]
    )
    scores = table.column("score").to_numpy(zero_copy_only=False).astype(np.float64)
    classes = table.column("class_id").to_numpy(zero_copy_only=False).astype(np.int64)
    order = np.argsort(frames, kind="mergesort")
    frames, boxes, scores, classes = frames[order], boxes[order], scores[order], classes[order]
    unique_frames, start_idx = np.unique(frames, return_index=True)
    ends = list(start_idx[1:]) + [len(frames)]
    return {
        int(f): (boxes[s:e], scores[s:e], classes[s:e])
        for f, s, e in zip(unique_frames.tolist(), start_idx.tolist(), ends)
    }

