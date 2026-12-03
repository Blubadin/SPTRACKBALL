"""`sptb_cv run` with team.enabled (T14): teams/ part per cv-io-v1 section 6, determinism, cancel + resume, references."""

from __future__ import annotations

import copy
import json
import time
from pathlib import Path

import pyarrow.parquet as pq
import pytest

from sptb_cv.cvio.outputs import read_parts
from sptb_cv.team import TEAM_SCHEMA
from test_cli_run import BASE_CONFIG, _manifest, _need_models, _run, _write_config

ROLES = {"player", "goalkeeper", "referee", "other", "unknown"}
TEAMS = {"a", "b", "none", "unknown"}


def _team_config(references=None) -> dict:
    cfg = copy.deepcopy(BASE_CONFIG)
    cfg["team"] = {"enabled": True, "references": references}
    return cfg


def _teams(out: Path):
    m = _manifest(out)
    assert len(m["parts"]["teams"]) == 1
    return m, pq.read_table(out / "teams" / m["parts"]["teams"][0])


@pytest.fixture(scope="module")
def team_run(small_clip, tmp_path_factory):
    _need_models()
    root = tmp_path_factory.mktemp("team")
    cfg = _write_config(root / "config.json", _team_config())
    out = root / "out"
    run = _run(small_clip, out, cfg)
    assert run.finish() == 0, run.stderr()[-3000:]
    return {"out": out, "run": run, "video": small_clip, "root": root}


def test_teams_part_has_one_row_per_track_with_contract_columns(team_run) -> None:
    out: Path = team_run["out"]
    m, teams = _teams(out)
    assert m["status"] == "completed"
    assert pq.read_schema(out / "teams" / m["parts"]["teams"][0]).equals(TEAM_SCHEMA, check_metadata=False)
    tracks = read_parts(out, m, "tracks")
    ids = sorted(set(tracks.column("track_id").to_pylist()))
    assert teams.column("track_id").to_pylist() == ids  # exactly the tracks of the run, sorted
    assert set(teams.column("role").to_pylist()) <= ROLES
    assert set(teams.column("team").to_pylist()) <= TEAMS
    assert set(teams.column("team_source").to_pylist()) == {"cv"}
    conf = teams.column("team_confidence").to_pylist()
    assert all(0.0 <= c <= 1.0 for c in conf)
    for role, team in zip(teams.column("role").to_pylist(), teams.column("team").to_pylist()):
        if role in ("referee", "other"):
            assert team == "none"
        if role == "unknown":
            assert team == "unknown"


def test_manifest_records_team_settings_and_progress_stage(team_run) -> None:
    m = _manifest(team_run["out"])
    t = m["config_effective"]["team"]
    assert t["enabled"] is True and t["references"] is None
    assert t["params"]["seed"] == 0 and t["params"]["space"] == "hsv" and t["params"]["min_margin"] == 0.3
    assert t["sampling"]["every_n_detected_frames_per_track"] >= 1
    msgs = team_run["run"].messages()
    assert any(x["type"] == "progress" and x.get("stage") == "team" for x in msgs)
    assert msgs[-1]["type"] == "completed"


def test_team_disabled_writes_no_teams(small_clip, tmp_path) -> None:
    _need_models()
    cfg = _write_config(tmp_path / "c.json", dict(BASE_CONFIG, frames={"start": 0, "end": 9}))
    run = _run(small_clip, tmp_path / "out", cfg)
    assert run.finish() == 0
    assert _manifest(tmp_path / "out")["parts"]["teams"] == []
    assert not (tmp_path / "out" / "teams").exists() or not any((tmp_path / "out" / "teams").iterdir())


def test_rerun_gives_identical_teams_and_tracks(team_run, tmp_path) -> None:
    cfg = _write_config(tmp_path / "config.json", _team_config())
    out = tmp_path / "out"
    run = _run(team_run["video"], out, cfg)
    assert run.finish() == 0, run.stderr()[-3000:]
    _, a = _teams(team_run["out"])
    _, b = _teams(out)
    assert a.equals(b)
    m1, m2 = _manifest(team_run["out"]), _manifest(out)
    assert read_parts(team_run["out"], m1, "tracks").equals(read_parts(out, m2, "tracks"))


def test_cancel_then_resume_gives_same_teams(team_run, tmp_path) -> None:
    cfg = _write_config(tmp_path / "config.json", _team_config())
    out = tmp_path / "out"
    run = _run(team_run["video"], out, cfg)
    run.wait_for(lambda m: m["type"] == "progress" and m.get("stage") == "detect" and m["frame"] >= 25)
    run.send("cancel")
    assert run.finish() == 2
    m = _manifest(out)
    assert m["status"] == "cancelled" and len(m["parts"]["teams"]) == 1  # readable for the finished range
    _, partial = _teams(out)
    assert partial.num_rows > 0
    resumed = _run(team_run["video"], out, cfg, "--resume")
    assert resumed.finish() == 0, resumed.stderr()[-3000:]
    _, a = _teams(team_run["out"])
    _, b = _teams(out)
    assert a.equals(b)
    assert sorted(p.name for p in (out / "teams").iterdir()) == _manifest(out)["parts"]["teams"]


def test_references_are_accepted_and_recorded(team_run, tmp_path) -> None:
    refs = {"a": {"kit": [250, 250, 250], "goalkeeper": None}, "b": {"kit": [20, 40, 200], "goalkeeper": [255, 220, 0]},
            "referee": [[10, 10, 10]]}
    cfg = _write_config(tmp_path / "config.json", _team_config(refs))
    out = tmp_path / "out"
    run = _run(team_run["video"], out, cfg)
    assert run.finish() == 0, run.stderr()[-3000:]
    m, teams = _teams(out)
    assert m["config_effective"]["team"]["references"]["a"]["kit"] == [250, 250, 250]
    assert set(teams.column("team_source").to_pylist()) == {"cv"}
    # a resume with different references is a different config: refused
    other = _write_config(tmp_path / "config2.json", _team_config({"a": {"kit": [1, 2, 3]}}))
    r2 = _run(team_run["video"], out, other, "--resume")
    assert r2.finish() == 64
    assert any(x.get("code") == "resume_mismatch" for x in r2.messages() if x["type"] == "failed")


def test_manifest_colour_description_matches_the_code(team_run) -> None:
    from sptb_cv.team import features as F

    assert _manifest(team_run["out"])["config_effective"]["team"]["colour"] == F.describe_colour_rule()
