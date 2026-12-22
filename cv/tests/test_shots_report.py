"""T37a: shot list, shot types, legacy keys and the shot-filter CLI."""

from __future__ import annotations

import json

import numpy as np
import pytest

from sptb_cv import __main__ as cli_main
from sptb_cv.camera.grass import scan_video_shots
from sptb_cv.camera.shots import analyze_video
from test_shots_synth import Scene, blend, cuts, dissolve, shot, through, write_video

LEGACY = ["video", "frames_total", "frames_scanned", "sample_stride", "wide_frames", "wide_ratio", "segments"]


def mixed_video(tmp_path):
    frames, _ = cuts(shot(Scene("wide", 1), 30), shot(Scene("close", 2), 25), shot(Scene("graphic", 3), 25))
    tail, _ = dissolve(Scene("crowd", 4), Scene("wide", 5), 25, 12, 25)
    return write_video(tmp_path / "m.avi", frames + tail)


def check_partition(report):
    shots, trans = report["shots"], report["transitions"]
    assert shots[0]["start_frame"] == 0 or (trans and trans[0]["type"] == "fade" and trans[0]["start_frame"] == 0)
    fades = [t for t in trans if t["type"] == "fade"]
    covered = sorted([(s["start_frame"], s["end_frame"]) for s in shots]
                     + [(t["start_frame"], t["end_frame"]) for t in fades])
    assert covered[0][0] == 0 and covered[-1][1] == report["frames_total"] - 1
    for (_, e), (s, _) in zip(covered, covered[1:]):
        assert s == e + 1, covered
    assert [s["index"] for s in shots] == list(range(len(shots)))
    for s in shots:
        assert s["start_frame"] <= s["end_frame"]
        assert s["transition_in"] in ("start", "cut", "fade")
        assert s["type"] in ("wide", "close", "replay_graphic", "unknown")
        assert (s["confidence"] is None) == (s["type"] == "unknown")
        assert s["confidence"] is None or 0.0 <= s["confidence"] <= 1.0
        assert isinstance(s["reason"], str) and s["reason"]


@pytest.mark.parametrize("seed", [1, 2, 3])
@pytest.mark.parametrize("kind,expected", [("wide", "wide"), ("close", "close"), ("graphic", "replay_graphic"),
                                           ("crowd", "unknown"), ("black", "unknown"), ("white", "unknown")])
def test_shot_type(tmp_path, kind, expected, seed):
    report = analyze_video(write_video(tmp_path / "t.avi", shot(Scene(kind, seed), 30)))
    assert [s["type"] for s in report["shots"]] == [expected], report["shots"]
    check_partition(report)


def test_mixed_shot_is_unknown(tmp_path):
    scene = Scene("wide", 6, zoom=lambda k: 1.0)
    frames = shot(scene, 30)
    for f in frames[15:]:
        f[60:160, 100:220] = (40, 40, 180)
    report = analyze_video(write_video(tmp_path / "x.avi", frames), min_shot_frames=40)
    assert [s["type"] for s in report["shots"]] == ["unknown"]


@pytest.mark.parametrize("stride", [1, 3])
def test_partition_and_legacy_keys_identical(tmp_path, stride):
    path = mixed_video(tmp_path)
    old = scan_video_shots(path, sample_stride=stride)
    new = analyze_video(path, sample_stride=stride)
    assert {k: new[k] for k in LEGACY} == old
    assert set(new) == set(LEGACY) | {"transitions", "shots", "shot_params"}
    assert new["shot_params"]["version"]
    check_partition(new)


def test_types_of_the_mixed_video(tmp_path):
    report = analyze_video(mixed_video(tmp_path))
    assert [s["type"] for s in report["shots"]] == ["wide", "close", "replay_graphic", "unknown", "wide"]
    assert [s["transition_in"] for s in report["shots"]] == ["start", "cut", "cut", "cut", "fade"]


def test_fade_frames_belong_to_no_shot(tmp_path):
    frames, _ = through(Scene("wide", 7), Scene("close", 8), 30, 10, 5, 10, 30)
    report = analyze_video(write_video(tmp_path / "f.avi", frames))
    a, b = report["shots"]
    fade = report["transitions"][0]
    assert a["end_frame"] == fade["start_frame"] - 1 and b["start_frame"] == fade["end_frame"] + 1
    check_partition(report)


@pytest.mark.parametrize("n,size,stride", [(1, (320, 180), 1), (3, (320, 180), 1), (10, (16, 16), 1),
                                           (10, (32, 24), 1), (20, (320, 180), 50), (2, (640, 360), 1)])
def test_edge_cases(tmp_path, n, size, stride):
    frames = [np.full((size[1], size[0], 3), (40, 140, 45), np.uint8) for _ in range(n)]
    report = analyze_video(write_video(tmp_path / "e.avi", frames), sample_stride=stride)
    assert report["transitions"] == []
    assert len(report["shots"]) == 1
    check_partition(report)


def test_cli_adds_keys_and_validates(tmp_path, capsys):
    path = mixed_video(tmp_path)
    out = tmp_path / "o.json"
    assert cli_main.main(["shot-filter", "--video", str(path), "--out", str(out)]) == 0
    payload = json.loads(capsys.readouterr().out)
    assert payload == json.loads(out.read_text(encoding="utf-8"))
    assert [t["type"] for t in payload["transitions"]] == ["cut", "cut", "cut", "fade"]
    assert cli_main.main(["shot-filter", "--video", str(path), "--min-shot", "0"]) == 64
    assert cli_main.main(["shot-filter", "--video", str(path), "--max-fade", "1"]) == 64
    assert cli_main.main(["shot-filter", "--video", str(tmp_path / "no.avi")]) == 1
