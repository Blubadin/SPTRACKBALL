"""cv-io-v1 §6/§7 output files: exact Arrow schemas, row order, in_pitch, parts, atomic manifest."""

from __future__ import annotations

import json

import numpy as np
import pyarrow as pa
import pyarrow.parquet as pq

from sptb_cv.cvio.outputs import (
    DETECTION_SCHEMA,
    TRACK_SCHEMA,
    PartWriter,
    compute_in_pitch,
    detections_table,
    read_parts,
    tracks_table,
    write_json_atomic,
)

EXPECTED_DETECTION_COLUMNS = [
    ("frame", pa.int64()),
    ("x1", pa.float32()),
    ("y1", pa.float32()),
    ("x2", pa.float32()),
    ("y2", pa.float32()),
    ("score", pa.float32()),
    ("class", pa.string()),
    ("in_pitch", pa.bool_()),
    ("source", pa.string()),
]
EXPECTED_TRACK_COLUMNS = [
    ("track_id", pa.int64()),
    ("frame", pa.int64()),
    ("x1", pa.float32()),
    ("y1", pa.float32()),
    ("x2", pa.float32()),
    ("y2", pa.float32()),
    ("foot_x", pa.float32()),
    ("foot_y", pa.float32()),
    ("confidence", pa.float32()),
    ("source", pa.string()),
    ("in_pitch", pa.bool_()),
]


def test_schemas_match_contract_exactly() -> None:
    assert [(f.name, f.type) for f in DETECTION_SCHEMA] == EXPECTED_DETECTION_COLUMNS
    assert [(f.name, f.type) for f in TRACK_SCHEMA] == EXPECTED_TRACK_COLUMNS
    for schema in (DETECTION_SCHEMA, TRACK_SCHEMA):
        assert not any(pa.types.is_list(f.type) for f in schema)
        assert schema.field("in_pitch").nullable


def test_detections_sorted_by_frame_then_x1() -> None:
    t = detections_table(
        frames=np.array([5, 3, 5]),
        boxes=np.array([[30.0, 1, 40, 9], [7.0, 1, 9, 9], [10.0, 1, 20, 9]]),
        scores=np.array([0.5, 0.9, 0.7]),
        in_pitch=None,
    )
    assert t.schema.equals(DETECTION_SCHEMA, check_metadata=False)
    assert t.column("frame").to_pylist() == [3, 5, 5]
    assert t.column("x1").to_pylist() == [7.0, 10.0, 30.0]
    assert set(t.column("class").to_pylist()) == {"person"}
    assert set(t.column("source").to_pylist()) == {"cv"}
    assert t.column("in_pitch").null_count == 3


def test_tracks_sorted_with_foot_point_and_source() -> None:
    t = tracks_table(
        track_ids=np.array([9, 2, 4]),
        frames=np.array([1, 1, 0]),
        boxes=np.array([[10.0, 10, 20, 50], [0.0, 0, 4, 8], [1.0, 1, 3, 5]]),
        confidences=np.array([0.8, 0.9, 0.5]),
        sources=["cv", "cv", "interpolated"],
        in_pitch=np.array([True, False, True]),
    )
    assert t.schema.equals(TRACK_SCHEMA, check_metadata=False)
    assert t.column("frame").to_pylist() == [0, 1, 1]
    assert t.column("track_id").to_pylist() == [4, 2, 9]
    assert t.column("foot_x").to_pylist() == [2.0, 2.0, 15.0]
    assert t.column("foot_y").to_pylist() == [5.0, 8.0, 50.0]
    assert t.column("source").to_pylist() == ["interpolated", "cv", "cv"]
    assert t.column("in_pitch").to_pylist() == [True, False, True]
    assert t.column("confidence").null_count == 0


def test_in_pitch_uses_foot_point_and_none_without_polygon() -> None:
    boxes = np.array([[0.0, 0.0, 10.0, 40.0], [0.0, 0.0, 10.0, 200.0]])
    poly = [[0, 0], [100, 0], [100, 100], [0, 100]]
    assert compute_in_pitch(boxes, poly).tolist() == [True, False]
    assert compute_in_pitch(boxes, None) is None


def test_part_writer_and_reader_roundtrip(tmp_path) -> None:
    w = PartWriter(tmp_path, "tracks", existing=[])
    a = tracks_table(np.array([1]), np.array([0]), np.array([[0.0, 0, 1, 1]]), np.array([0.5]), ["cv"], None)
    b = tracks_table(np.array([1]), np.array([1]), np.array([[0.0, 0, 1, 1]]), np.array([0.5]), ["cv"], None)
    n1 = w.write(a)
    n2 = w.write(b)
    assert (n1, n2) == ("part-00000.parquet", "part-00001.parquet")
    assert pq.read_schema(tmp_path / "tracks" / n1).equals(TRACK_SCHEMA, check_metadata=False)
    manifest = {"parts": {"tracks": [n1, n2]}}
    # a stray part not listed in the manifest is never read
    pq.write_table(a, tmp_path / "tracks" / "part-00002.parquet")
    both = read_parts(tmp_path, manifest, "tracks")
    assert both.column("frame").to_pylist() == [0, 1]


def test_part_writer_continues_numbering_after_existing(tmp_path) -> None:
    w = PartWriter(tmp_path, "detections", existing=["part-00000.parquet", "part-00001.parquet"])
    t = detections_table(np.array([0]), np.array([[0.0, 0, 1, 1]]), np.array([0.5]), None)
    assert w.write(t) == "part-00002.parquet"


def test_write_json_atomic_replaces_without_leftovers(tmp_path) -> None:
    p = tmp_path / "manifest.json"
    write_json_atomic(p, {"a": 1})
    write_json_atomic(p, {"a": 2, "t": "ไทย"})
    assert json.loads(p.read_text(encoding="utf-8")) == {"a": 2, "t": "ไทย"}
    assert sorted(x.name for x in tmp_path.iterdir()) == ["manifest.json"]
