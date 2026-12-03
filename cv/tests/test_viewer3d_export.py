"""T30b: viewer data format, GSR export conversion, and (if present) the exported demo file."""

from __future__ import annotations

import importlib.util
import json
from pathlib import Path

import pytest

from sptb_cv import paths

REPO = paths.get_repo_root()


def _load(name: str, path: Path):
    spec = importlib.util.spec_from_file_location(name, path)
    mod = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    spec.loader.exec_module(mod)
    return mod


validator = _load("viewer3d_validate", REPO / "tools" / "viewer3d" / "validate_data.py")
export_gsr = _load("t30b_export_gsr", REPO / "cv" / "benchmarks" / "T30b" / "export_gsr.py")
DEMO = paths.get_data_dir() / "reports" / "T30b" / "gsr_117093_5min.json"


def _ann(track, team, role, x, y, cat=1, image_id="1"):
    bp = None if x is None else {"x_bottom_middle": x, "y_bottom_middle": y}
    return {"image_id": image_id, "track_id": track, "category_id": cat,
            "attributes": {"team": team, "role": role, "jersey": "9"}, "bbox_pitch": bp,
            "bbox_image": {"x_center": 100.0 + (x or 0), "y_center": 200.0 + (y or 0)}}


def test_convert_person_maps_axes_and_omits_unknown():
    rec = export_gsr.convert_person(_ann(3, "left", "goalkeeper", -52.5, -34.0), 105.0, 68.0)
    assert rec == {"id": 3, "role": "goalkeeper", "team": "a", "label": "9", "x": 0.0, "y": 0.0}
    rec = export_gsr.convert_person(_ann(4, "right", "player", 52.5, 34.0), 105.0, 68.0)
    assert (rec["team"], rec["x"], rec["y"]) == ("b", 105.0, 68.0)
    unknown = export_gsr.convert_person(_ann(5, "right", "player", None, None), 105.0, 68.0)
    assert "x" not in unknown and "y" not in unknown          # never zero-filled
    no_team = export_gsr.convert_person(_ann(6, "?", "player", 0.0, 0.0), 105.0, 68.0)
    assert "team" not in no_team


def test_export_frames_stride_and_window():
    images = [{"image_id": str(i)} for i in range(10)]
    anns = [_ann(1, "left", "player", float(i), 0.0, image_id=str(i)) for i in range(10)]
    frames = list(export_gsr.export_frames(images, anns, length=105, width=68, max_source_frames=6, stride=2))
    assert [f["f"] for f in frames] == [0, 1, 2]
    assert [f["players"][0]["x"] for f in frames] == [52.5, 54.5, 56.5]


def test_validator_accepts_minimal_and_rejects_bad():
    good = {"fps": 25, "pitch": {"length": 105, "width": 68, "status": "assumed"}, "teams": {"a": {"name": "A"}, "b": {"name": "B"}},
            "frames": [{"f": 0, "players": [{"id": 1, "team": "a", "role": "player", "x": 1.0, "y": 2.0}, {"id": 2}]}]}
    assert validator.validate(good) == []
    bad = json.loads(json.dumps(good))
    bad["frames"][0]["players"][0]["x"] = None
    bad["frames"][0]["players"][1]["team"] = "red"
    errs = validator.validate(bad)
    assert any("finite number" in e for e in errs) and any("team" in e for e in errs)


def test_validator_accepts_t30_style_export():
    data = {"fps": 60.0, "far_goal": "G2",
            "teams": {"a": {"color": "#e63c3c"}, "b": {"color": "#2878e6"}, "none": {"color": "#ffd700"}, "unknown": {"color": "#b4b4b4"}},
            "pitch": {"length": 105.0, "width": 68.0, "status": "assumed"},
            "frames": [{"f": 1, "players": [{"id": 1, "team": "unknown", "role": "unknown", "x": 1.0, "y": 2.0},
                                            {"id": 2, "team": "none", "role": "referee", "x": 5.0, "y": 6.0}]},
                       {"f": 3, "players": [{"id": 1, "team": "unknown", "role": "player"}]}]}
    assert validator.validate(data) == []
    data["teams"]["a"]["color"] = "red"
    data["far_goal"] = "G3"
    errs = validator.validate(data)
    assert any("color" in e for e in errs) and any("far_goal" in e for e in errs)


@pytest.mark.skipif(not DEMO.exists(), reason="demo file not exported (run cv/benchmarks/T30b/export_gsr.py)")
def test_exported_demo_matches_schema_and_pitch():
    data = json.loads(DEMO.read_text(encoding="utf-8"))
    assert validator.validate(data) == []
    assert "CC BY 4.0" in data["source"]
    assert data["fps"] == 12.5 and len(data["frames"]) >= 3000
    stats = validator.check_positions(data, margin=5.0)
    assert stats["points"] > 50000
    assert stats["fraction"] >= 0.99, stats
