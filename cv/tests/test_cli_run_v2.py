"""`tracker.name = "v2"` in `sptb_cv run` (T29): same contract output, resumable, offline merge keeps ids unique per frame.

60-frame real clip on CPU (bit-reproducible), like test_cli_run.py.
"""

from __future__ import annotations

import copy
import json
from pathlib import Path

import pytest

from sptb_cv.cvio.outputs import TRACK_SCHEMA, read_parts
from test_cli_run import baseline  # noqa: F401  (session fixture: the default bytetrack run)
from test_cli_run import BASE_CONFIG, CliRun, _assert_same_results, _manifest, _need_models, _run, _tables, _write_config

import pyarrow.parquet as pq

V2_CONFIG = copy.deepcopy(BASE_CONFIG)
# lost_buffer 1 frame: every missed detection breaks a track online, so the offline merge has real work to do
V2_CONFIG["tracker"] = {"name": "v2", "op_threshold": 0.6, "low_conf_threshold": 0.3, "lost_buffer": 1, "min_consec": 2}
V2_CONFIG["team"] = {"enabled": True, "references": None}


@pytest.fixture(scope="module")
def v2_run(small_clip, tmp_path_factory) -> dict:
    _need_models()
    root = tmp_path_factory.mktemp("v2")
    cfg = _write_config(root / "config.json", V2_CONFIG)
    out = root / "out"
    run = _run(small_clip, out, cfg)
    assert run.finish() == 0, run.stderr()[-3000:]
    return {"out": out, "cfg": cfg, "video": small_clip, "run": run}


def test_v2_run_completes_with_contract_schema_and_unique_ids_per_frame(v2_run) -> None:
    out: Path = v2_run["out"]
    m = _manifest(out)
    assert m["status"] == "completed" and m["frames_done"] == {"start": 0, "end": 59}
    t = m["config_effective"]["tracker"]
    assert t["name"] == "v2" and t["library"].startswith("sptb_cv.track.v2")
    assert t["internal"]["min_hits"] == 2 and t["internal"]["merge"] is True
    for name in m["parts"]["tracks"]:
        assert pq.read_schema(out / "tracks" / name).equals(TRACK_SCHEMA, check_metadata=False)
    trks = read_parts(out, m, "tracks")
    assert trks.num_rows > 100
    f, tid = trks.column("frame").to_pylist(), trks.column("track_id").to_pylist()
    assert len(set(zip(f, tid))) == len(f), "an ID appears twice in one frame (a merge of tracks that overlap)"
    assert min(tid) >= 0 and set(trks.column("source").to_pylist()) == {"cv"}
    # every row of a track is a detection row (nothing is invented between detections)
    dets = read_parts(out, m, "detections")
    det_keys = {(a, round(b, 3), round(c, 3)) for a, b, c in zip(dets.column("frame").to_pylist(), dets.column("x1").to_pylist(), dets.column("y1").to_pylist())}
    for a, b, c in zip(f, trks.column("x1").to_pylist(), trks.column("y1").to_pylist()):
        assert (a, round(b, 3), round(c, 3)) in det_keys
    # teams/ ids are track ids that exist
    teams = read_parts(out, m, "teams") if m["parts"]["teams"] else None
    if teams is not None:
        assert set(teams.column("track_id").to_pylist()) <= set(tid)


def test_v2_offline_merge_really_happened(v2_run) -> None:
    """Not a no-op: the online tracker made more confirmed tracks than there are distinct ids in the written file."""
    import pickle

    out: Path = v2_run["out"]
    m = _manifest(out)
    state = pickle.loads((out / "checkpoint" / m["checkpoint"]["file"]).read_bytes())
    assert state.merged is True
    online = state.tracker.tracklets()
    written = set(read_parts(out, m, "tracks").column("track_id").to_pylist())
    assert len(online) > len(written), (len(online), len(written))
    assert written <= {t.out_id for t in online}  # a merged chain keeps the id of its first track
    assert m["config_effective"]["tracker"]["offline_merge"]


def test_default_bytetrack_manifest_has_the_pre_T29_tracker_shape(baseline) -> None:  # noqa: F811
    """T29 must not change what a run of the default tracker writes (resume of older runs, manifest and checkpoint hashes)."""
    t = _manifest(baseline["out"])["config_effective"]["tracker"]
    assert t["name"] == "bytetrack"
    assert set(t) == {"name", "op_threshold", "low_conf_threshold", "lost_buffer", "min_consec", "library", "internal",
                      "time_mode", "output_rule", "interpolation"}, sorted(t)


def test_v2_cancel_then_resume_equals_single_run(v2_run, tmp_path) -> None:
    out = tmp_path / "out"
    cfg = _write_config(tmp_path / "config.json", V2_CONFIG)
    run = _run(v2_run["video"], out, cfg)
    run.wait_for(lambda m: m["type"] == "progress" and m.get("stage") == "detect" and m["frame"] >= 25)
    run.send("cancel")
    assert run.finish() == 2, run.stderr()[-3000:]
    resumed = _run(v2_run["video"], out, cfg, "--resume")
    assert resumed.finish() == 0, resumed.stderr()[-3000:]
    _assert_same_results(out, v2_run["out"])
    m1, m2 = _manifest(out), _manifest(v2_run["out"])
    t1 = read_parts(out, m1, "teams").to_pydict() if m1["parts"]["teams"] else None
    t2 = read_parts(v2_run["out"], m2, "teams").to_pydict() if m2["parts"]["teams"] else None
    assert t1 == t2


def test_v2_completed_run_resume_is_a_no_op(v2_run, tmp_path) -> None:
    import shutil

    out = tmp_path / "out"
    shutil.copytree(v2_run["out"], out)
    resumed = _run(v2_run["video"], out, v2_run["cfg"], "--resume")
    assert resumed.finish() == 0, resumed.stderr()[-3000:]
    _assert_same_results(out, v2_run["out"])


def test_run_config_rejects_unknown_tracker_name(small_clip, tmp_path) -> None:
    bad = copy.deepcopy(V2_CONFIG)
    bad["tracker"]["name"] = "v3"
    cfg = _write_config(tmp_path / "config.json", bad)
    run = _run(small_clip, tmp_path / "out", cfg)
    assert run.finish() == 64
    assert "v2" in run.stderr() + json.dumps(run.messages())
