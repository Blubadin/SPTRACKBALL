"""CLI and --resume tests for cv-io-v1 v1.3 optional `ball` pipeline (T17b)."""

from __future__ import annotations

import io
import json
from pathlib import Path
from types import SimpleNamespace

import numpy as np
import pytest

from conftest import SMALL_CLIP_DIR, SMALL_CLIP_NAME
from sptb_cv.ball.table import BALL_SCHEMA
from sptb_cv.cvio.config import parse_config
from sptb_cv.cvio.messages import Emitter
from sptb_cv.cvio.outputs import read_parts
from sptb_cv.cvio.runner import Run


def _make_fake_ball_session(width: int, height: int, strong: bool = True):
    """Deterministic fake ONNX session returning a moving ball across frames."""
    call_counter = {"n": 0}

    class _FakeNode:
        def __init__(self, name: str) -> None:
            self.name = name

    class _FakeSession:
        def get_inputs(self):
            return [_FakeNode("input")]

        def get_outputs(self):
            return [_FakeNode("dets"), _FakeNode("labels")]

        def run(self, _out_names, feed):
            batch = next(iter(feed.values()))
            bsize = int(batch.shape[0])
            dets = np.zeros((bsize, 300, 4), dtype=np.float32)
            labels = np.full((bsize, 300, 2), -10.0, dtype=np.float32)
            # Emit a strong ball detection in the first tile of the batch
            if strong:
                dets[0, 0] = [0.5, 0.5, 0.04, 0.04]
                labels[0, 0, 1] = 4.0  # sigmoid(4.0) ~= 0.982
            call_counter["n"] += 1
            return [dets, labels]

    return _FakeSession()


def test_config_ball_disabled_omits_ball_from_effective_dict() -> None:
    cfg_omitted = parse_config({"contract": "cv-io-v1"})
    cfg_false = parse_config({"contract": "cv-io-v1", "ball": {"enabled": False}})
    assert "ball" not in cfg_omitted.as_dict()
    assert "ball" not in cfg_false.as_dict()

    cfg_on = parse_config({"contract": "cv-io-v1", "ball": {"enabled": True}})
    assert cfg_on.ball is not None
    assert cfg_on.ball.enabled is True
    assert cfg_on.as_dict()["ball"]["enabled"] is True


def test_run_with_ball_enabled_writes_parquet_and_resumes_bit_exact(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    clip = SMALL_CLIP_DIR / SMALL_CLIP_NAME
    if not clip.exists():
        pytest.skip(f"{SMALL_CLIP_NAME} fixture not present")

    # Use a fast fake session for both person and ball detectors so the test runs in ~1s
    from sptb_cv.cvio import runner as runner_mod

    orig_create = runner_mod.create_session

    def fake_create_session(onnx_path: Path, device: str, emitter: Emitter):
        if "ball" in onnx_path.name:
            return _make_fake_ball_session(1280, 720), "cpu", ["CPUExecutionProvider"], {"options": {}}
        return orig_create(onnx_path, "cpu", emitter)

    monkeypatch.setattr(runner_mod, "create_session", fake_create_session)

    cfg = {
        "contract": "cv-io-v1",
        "detector": {"model": "yolox-s", "strategy": "tiled", "tiles": {"rows": 1, "cols": 1}, "min_score": 0.5, "batch": False, "detect_stride": 1},
        "tracker": {"name": "bytetrack", "op_threshold": 0.6, "low_conf_threshold": 0.3, "lost_buffer": 30, "min_consec": 2},
        "pitch_polygon": [[0, 100], [1280, 100], [1280, 600], [0, 600]],
        "frames": {"start": 0, "end": 14},
        "checkpoint_every": 5,
        "ball": {"enabled": True, "model": "ball-rfdetr-n", "op_threshold": 0.55, "low_conf_threshold": 0.25, "blob_assist": False},
    }
    cfg_path = tmp_path / "cfg.json"
    cfg_path.write_text(json.dumps(cfg), encoding="utf-8")

    # 1. Full uninterrupted run
    out_full = tmp_path / "full"
    args_full = SimpleNamespace(video=str(clip), out=str(out_full), config=str(cfg_path), device="cpu", resume=False)
    rc = Run(args_full, Emitter(stream=io.BytesIO())).execute()
    assert rc == 0

    manifest_full = json.loads((out_full / "manifest.json").read_text(encoding="utf-8"))
    assert len(manifest_full["parts"]["ball"]) >= 1
    assert "ball" in manifest_full
    for key in (
        "visible_frames",
        "interpolated_frames",
        "unknown_frames",
        "not_visible_frames",
        "coverage_pct",
        "static_spots_suppressed",
        "mean_confidence",
        "label_caveat",
    ):
        assert key in manifest_full["ball"]
    assert "F-41" in manifest_full["ball"]["label_caveat"]

    tbl_full = read_parts(out_full, manifest_full, "ball")
    assert tbl_full.schema.equals(BALL_SCHEMA, check_metadata=False)
    assert tbl_full.column("frame").to_pylist() == list(range(15))

    # 2. Cancel at frame 6, then --resume -> must be bit-exact on ball/ rows
    out_res = tmp_path / "resumed"
    cancel_after = {"n": 0}
    orig_step = runner_mod.Run._ball_step

    def cancelling_step(self, f: int, frame_img: np.ndarray) -> None:
        orig_step(self, f, frame_img)
        cancel_after["n"] += 1
        if cancel_after["n"] == 7:
            (out_res / "cancel").write_text("cancel", encoding="utf-8")

    monkeypatch.setattr(runner_mod.Run, "_ball_step", cancelling_step)
    args_part1 = SimpleNamespace(video=str(clip), out=str(out_res), config=str(cfg_path), device="cpu", resume=False)
    rc1 = Run(args_part1, Emitter(stream=io.BytesIO())).execute()
    assert rc1 == 2  # EXIT_CANCELLED

    monkeypatch.setattr(runner_mod.Run, "_ball_step", orig_step)
    args_part2 = SimpleNamespace(video=str(clip), out=str(out_res), config=str(cfg_path), device="cpu", resume=True)
    rc2 = Run(args_part2, Emitter(stream=io.BytesIO())).execute()
    assert rc2 == 0

    manifest_res = json.loads((out_res / "manifest.json").read_text(encoding="utf-8"))
    tbl_res = read_parts(out_res, manifest_res, "ball")
    assert tbl_res.to_pydict() == tbl_full.to_pydict()


def _run_ball(tmp_path: Path, monkeypatch: pytest.MonkeyPatch, *, stride: int = 1, strong: bool = True, last: int = 14, name: str = "o"):
    clip = SMALL_CLIP_DIR / SMALL_CLIP_NAME
    if not clip.exists():
        pytest.skip(f"{SMALL_CLIP_NAME} fixture not present")
    from sptb_cv.cvio import runner as runner_mod

    orig_create = runner_mod.create_session

    def fake_create_session(onnx_path: Path, device: str, emitter: Emitter):
        if "ball" in onnx_path.name:
            return _make_fake_ball_session(1280, 720, strong), "cpu", ["CPUExecutionProvider"], {"options": {}}
        return orig_create(onnx_path, "cpu", emitter)

    monkeypatch.setattr(runner_mod, "create_session", fake_create_session)
    cfg = {
        "contract": "cv-io-v1",
        "detector": {"model": "yolox-s", "strategy": "tiled", "tiles": {"rows": 1, "cols": 1}, "min_score": 0.5, "batch": False, "detect_stride": stride},
        "tracker": {"name": "bytetrack", "op_threshold": 0.6, "low_conf_threshold": 0.3, "lost_buffer": 30, "min_consec": 2},
        "pitch_polygon": [[0, 100], [1280, 100], [1280, 600], [0, 600]],
        "frames": {"start": 0, "end": last},
        "checkpoint_every": 5,
        "ball": {"enabled": True, "model": "ball-rfdetr-n", "op_threshold": 0.55, "low_conf_threshold": 0.25, "blob_assist": False},
    }
    cfg_path = tmp_path / f"{name}.json"
    cfg_path.write_text(json.dumps(cfg), encoding="utf-8")
    out = tmp_path / name
    args = SimpleNamespace(video=str(clip), out=str(out), config=str(cfg_path), device="cpu", resume=False)
    assert Run(args, Emitter(stream=io.BytesIO())).execute() == 0
    manifest = json.loads((out / "manifest.json").read_text(encoding="utf-8"))
    return manifest, read_parts(out, manifest, "ball")


@pytest.mark.parametrize("stride", [3, 10])
def test_detect_stride_still_writes_exactly_one_ball_row_per_frame(tmp_path: Path, monkeypatch: pytest.MonkeyPatch, stride: int) -> None:
    manifest, tbl = _run_ball(tmp_path, monkeypatch, stride=stride, last=14)
    assert tbl.column("frame").to_pylist() == list(range(15))  # cv-io-v1 s6: 1 row per frame, unique, sorted
    states = tbl.column("state").to_pylist()
    sources = tbl.column("source").to_pylist()
    detect_frames = sorted({f for f in range(15) if f % stride == 0} | {14})
    for f in range(15):
        if f in detect_frames:
            assert states[f] == "visible" and sources[f] == "cv"
            continue
        lo = max(d for d in detect_frames if d < f)
        hi = min(d for d in detect_frames if d > f)
        if hi - lo - 1 <= 6:  # gap <= max_interp_gap: bridged and labelled interpolated
            assert states[f] == "visible" and sources[f] == "interpolated"
        else:  # gap > max_interp_gap: not guessed
            assert states[f] == "unknown"
    b = manifest["ball"]
    assert b["visible_frames"] + b["interpolated_frames"] + b["unknown_frames"] + b["not_visible_frames"] == 15


def test_manifest_ball_summary_is_null_when_every_frame_is_unknown(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    manifest, tbl = _run_ball(tmp_path, monkeypatch, strong=False, last=9)
    assert set(tbl.column("state").to_pylist()) == {"unknown"}
    assert manifest["ball"]["coverage_pct"] is None
    assert manifest["ball"]["mean_confidence"] is None
    assert manifest["ball"]["unknown_frames"] == 10


def test_default_low_conf_threshold_is_0_35_everywhere_f47() -> None:
    from sptb_cv.ball.pipeline import BallStepParams
    from sptb_cv.ball.tracker import BallTrackerParams

    cfg = parse_config({"contract": "cv-io-v1", "ball": {"enabled": True}})
    assert cfg.ball is not None and cfg.ball.low_conf_threshold == 0.35
    assert cfg.as_dict()["ball"]["low_conf_threshold"] == 0.35
    assert BallTrackerParams().low_conf_threshold == 0.35
    assert BallStepParams().low_conf_threshold == 0.35
