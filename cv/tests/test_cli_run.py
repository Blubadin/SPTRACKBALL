"""End-to-end `python -m sptb_cv run` against cv-io-v1 (§1, §4, §5, §6, §7, §8) on a 60-frame real football clip.

Runs on CPU so that results are bit-reproducible (needed for the resume == single-run check).
"""

from __future__ import annotations

import hashlib
import json
import os
import queue
import shutil
import subprocess
import sys
import threading
import time
from pathlib import Path

import numpy as np
import pyarrow as pa
import pyarrow.parquet as pq
import pytest

from conftest import ffprobe_shown_pts, fixture_path, reference_pts_sha256
from sptb_cv import models
from sptb_cv.cvio.outputs import DETECTION_SCHEMA, TRACK_SCHEMA, read_parts

SRC_DIR = Path(__file__).resolve().parents[1] / "src"

BASE_CONFIG = {
    "contract": "cv-io-v1",
    "detector": {
        "model": "yolox-s",
        "strategy": "tiled",
        "tiles": {"rows": 1, "cols": 2},
        "min_score": 0.1,
        "batch": "auto",
        "detect_stride": 1,
    },
    "tracker": {
        "name": "bytetrack",
        "op_threshold": 0.6,
        "low_conf_threshold": 0.3,
        "lost_buffer": 30,
        "min_consec": 2,
    },
    "pitch_polygon": [[0, 120], [1280, 120], [1280, 384], [0, 384]],
    "team": {"enabled": False, "references": None},
    "frames": {"start": 0, "end": None},
    "checkpoint_every": 10,
}


class CliRun:
    """A running CLI process with stdout JSON Lines collected (with arrival times) on a thread."""

    def __init__(self, args: list[str]) -> None:
        env = dict(os.environ)
        env["PYTHONPATH"] = str(SRC_DIR) + os.pathsep + env.get("PYTHONPATH", "")
        env["PYTHONIOENCODING"] = "utf-8"
        self.proc = subprocess.Popen(
            [sys.executable, "-m", "sptb_cv", *args],
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            env=env,
        )
        self.lines: list[tuple[float, str]] = []
        self.q: queue.Queue = queue.Queue()
        self._t = threading.Thread(target=self._pump, daemon=True)
        self._t.start()
        self._err: list[bytes] = []
        self._te = threading.Thread(target=lambda: self._err.append(self.proc.stderr.read()), daemon=True)
        self._te.start()

    def _pump(self) -> None:
        for raw in self.proc.stdout:
            item = (time.monotonic(), raw.decode("utf-8").rstrip("\r\n"))
            self.lines.append(item)
            self.q.put(item)
        self.q.put(None)

    def wait_for(self, pred, timeout: float = 900.0) -> dict:
        end = time.monotonic() + timeout
        while time.monotonic() < end:
            try:
                item = self.q.get(timeout=0.5)
            except queue.Empty:
                continue
            if item is None:
                break
            msg = json.loads(item[1])
            if pred(msg):
                return msg
        raise AssertionError(f"condition not met; stderr={self.stderr()[-2000:]}")

    def send(self, line: str) -> None:
        self.proc.stdin.write((line + "\n").encode("utf-8"))
        self.proc.stdin.flush()

    def finish(self, timeout: float = 1200.0) -> int:
        rc = self.proc.wait(timeout=timeout)
        self._t.join(timeout=10)
        self._te.join(timeout=10)
        return rc

    def messages(self) -> list[dict]:
        return [json.loads(line) for _, line in self.lines]

    def stderr(self) -> str:
        return b"".join(self._err).decode("utf-8", errors="replace")


def _write_config(path: Path, cfg: dict) -> Path:
    path.write_text(json.dumps(cfg), encoding="utf-8")
    return path


def _run(video: Path, out: Path, cfg_path: Path, *extra: str) -> CliRun:
    return CliRun(
        ["run", "--video", str(video), "--out", str(out), "--config", str(cfg_path), "--device", "cpu", *extra]
    )


def _manifest(out: Path) -> dict:
    return json.loads((out / "manifest.json").read_text(encoding="utf-8"))


def _need_models() -> None:
    try:
        models.load_onnx("yolox-s", device="cpu")
    except FileNotFoundError as exc:  # pragma: no cover - machine without models
        pytest.skip(str(exc))


@pytest.fixture(scope="session")
def baseline(small_clip, tmp_path_factory) -> dict:
    """One uninterrupted run; other tests compare against it."""
    _need_models()
    root = tmp_path_factory.mktemp("baseline")
    cfg = _write_config(root / "config.json", BASE_CONFIG)
    out = root / "out"
    run = _run(small_clip, out, cfg)
    rc = run.finish()
    assert rc == 0, run.stderr()[-3000:]
    return {"out": out, "run": run, "config": cfg, "video": small_clip}


def test_stdout_is_json_lines_in_contract_order(baseline) -> None:
    run: CliRun = baseline["run"]
    msgs = run.messages()
    assert all("type" in m for m in msgs)
    types = [m["type"] for m in msgs]
    assert types.count("started") == 1
    started_at = types.index("started")
    pre = msgs[:started_at]
    assert pre and all(m["type"] == "progress" and m["stage"] in ("hash", "index") for m in pre)
    assert {m["stage"] for m in pre} == {"hash", "index"}
    assert all({"done", "total"} <= set(m) for m in pre)
    started = msgs[started_at]
    assert started["contract"] == "cv-io-v1"
    assert started["total_frames"] == 60
    assert started["device"] == "cpu" and started["providers"] == ["CPUExecutionProvider"]
    assert started["resume_from"] == 0
    assert len(started["video_id"]) == 64
    post = [m for m in msgs[started_at + 1 :] if m["type"] == "progress"]
    assert post and all(m["stage"] in ("detect", "track", "team", "write") for m in post)
    assert all({"frame", "total", "fps", "eta_s"} <= set(m) for m in post)
    assert types[-1] == "completed"
    done = msgs[-1]
    assert done["frames_done"] == 60 and done["out_dir"] == str(baseline["out"]) and done["elapsed_s"] >= 0
    # heartbeat: never silent for more than 2 s
    times = [t for t, _ in run.lines]
    assert max(np.diff(times)) <= 2.0


def test_manifest_has_everything(baseline, small_clip) -> None:
    out: Path = baseline["out"]
    m = _manifest(out)
    assert m["contract"] == "cv-io-v1"
    assert m["status"] == "completed"
    v = m["video"]
    assert v["video_id"] == hashlib.sha256(small_clip.read_bytes()).hexdigest()
    assert (v["width"], v["height"]) == (1280, 384)
    assert v["index_frame_count"] == 60 and v["decoded_frame_count"] == 60
    ref = ffprobe_shown_pts(small_clip)
    assert v["pts_sha256"] == reference_pts_sha256(ref)
    assert len(v["time_base"]) == 2 and (v["fps_num"], v["fps_den"]) == (25, 1)
    assert m["frames_done"] == {"start": 0, "end": 59}
    assert len(m["parts"]["detections"]) == 6 and len(m["parts"]["tracks"]) >= 5
    assert m["parts"]["teams"] == [] and m["parts"]["ball"] == []
    ce = m["config_effective"]
    assert ce["contract"] == "cv-io-v1"
    det = ce["detector"]
    assert det["model"] == "yolox-s" and det["strategy"] == "tiled" and det["detect_stride"] == 1
    assert det["tiles"]["rows"] == 1 and det["tiles"]["cols"] == 2 and len(det["tiles"]["boxes"]) == 2
    assert det["batch"]["batch_size"] >= 1 and det["batch"]["onnx_variant"] in ("static", "dynamic_batch")
    assert ce["tracker"]["op_threshold"] == 0.6 and ce["checkpoint_every"] == 10
    reg = models.load_registry()["yolox-s"]
    mod = m["models"][0]
    assert mod["name"] == "yolox-s" and mod["weights_license"] == "Apache-2.0"
    assert mod["source_sha256"] == reg["source_sha256"]
    expected_onnx = reg["onnx_sha256_local"] if det["batch"]["onnx_variant"] == "static" else (
        reg["dynamic_batch"]["onnx_sha256_local"]
    )
    assert mod["onnx_sha256"] == expected_onnx
    rt = m["runtime"]
    assert rt["python"] and rt["sptb_cv"] and "pyarrow" in rt["packages"]
    assert any(k.startswith("onnxruntime") for k in rt["packages"])
    assert rt["device"] == "cpu" and rt["providers"] == ["CPUExecutionProvider"]
    assert m["created_at"].endswith("Z")
    assert m["timing"]["elapsed_s"] > 0


def test_parts_have_contract_schema_and_every_row_has_source_and_confidence(baseline) -> None:
    out: Path = baseline["out"]
    m = _manifest(out)
    for name in m["parts"]["detections"]:
        assert pq.read_schema(out / "detections" / name).equals(DETECTION_SCHEMA, check_metadata=False)
    for name in m["parts"]["tracks"]:
        assert pq.read_schema(out / "tracks" / name).equals(TRACK_SCHEMA, check_metadata=False)
    dets = read_parts(out, m, "detections")
    trks = read_parts(out, m, "tracks")
    assert dets.num_rows > 100 and trks.num_rows > 100
    assert dets.column("score").null_count == 0 and set(dets.column("source").to_pylist()) == {"cv"}
    assert trks.column("confidence").null_count == 0 and set(trks.column("source").to_pylist()) == {"cv"}
    assert min(dets.column("score").to_pylist()) >= 0.1
    assert min(trks.column("track_id").to_pylist()) >= 0
    # in_pitch present (polygon given) and consistent with the foot point
    fy = np.asarray(trks.column("foot_y").to_pylist())
    ip = np.asarray(trks.column("in_pitch").to_pylist())
    assert ((fy >= 120) == ip).all()
    # rows sorted and parts do not overlap
    f = trks.column("frame").to_pylist()
    tid = trks.column("track_id").to_pylist()
    assert list(zip(f, tid)) == sorted(zip(f, tid))
    assert len(set(zip(f, tid))) == len(f)
    assert 0 <= min(f) and max(f) <= 59


def _tables(out: Path) -> tuple[pa.Table, pa.Table]:
    m = _manifest(out)
    return read_parts(out, m, "detections"), read_parts(out, m, "tracks")


def _assert_same_results(a: Path, b: Path) -> None:
    da, ta = _tables(a)
    db, tb = _tables(b)
    assert da.equals(db), "detections differ"
    assert ta.equals(tb), "tracks differ"


def test_cancel_via_stdin_then_resume_equals_single_run(baseline, tmp_path) -> None:
    cfg = _write_config(tmp_path / "config.json", BASE_CONFIG)
    out = tmp_path / "out"
    run = _run(baseline["video"], out, cfg)
    run.wait_for(lambda m: m["type"] == "progress" and m.get("stage") == "detect" and m["frame"] >= 25)
    t0 = time.monotonic()
    run.send("cancel")
    rc = run.finish()
    assert rc == 2, run.stderr()[-3000:]
    assert time.monotonic() - t0 < 10.0
    last = run.messages()[-1]
    assert last["type"] == "cancelled" and last["resumable"] is True
    m = _manifest(out)
    assert m["status"] == "cancelled"
    assert m["frames_done"]["start"] == 0 and 25 <= m["frames_done"]["end"] < 59
    assert last["frames_done"] == m["frames_done"]["end"] + 1
    dets, trks = _tables(out)  # readable after cancel
    assert trks.num_rows > 0 and max(trks.column("frame").to_pylist()) <= m["frames_done"]["end"]

    # leftovers of a killed run that the manifest does not list must be removed on resume
    stray = out / "tracks" / "part-00099.parquet"
    shutil.copy(out / "tracks" / m["parts"]["tracks"][0], stray)

    resumed = _run(baseline["video"], out, cfg, "--resume")
    assert resumed.finish() == 0, resumed.stderr()[-3000:]
    started = next(x for x in resumed.messages() if x["type"] == "started")
    assert started["resume_from"] == m["frames_done"]["end"] + 1
    assert not stray.exists()
    assert _manifest(out)["status"] == "completed"
    _assert_same_results(out, baseline["out"])


def test_killed_run_resumes_to_identical_result(baseline, tmp_path) -> None:
    cfg = _write_config(tmp_path / "config.json", BASE_CONFIG)
    out = tmp_path / "out"
    run = _run(baseline["video"], out, cfg)
    run.wait_for(lambda m: m["type"] == "progress" and m.get("stage") == "detect" and m["frame"] >= 35)
    # kill the whole tree: a venv python.exe is a launcher that starts the real interpreter as a child
    if os.name == "nt":
        subprocess.run(["taskkill", "/F", "/T", "/PID", str(run.proc.pid)], capture_output=True, check=False)
    else:
        run.proc.kill()
    run.finish()
    assert _manifest(out)["status"] == "running"
    resumed = _run(baseline["video"], out, cfg, "--resume")
    assert resumed.finish() == 0, resumed.stderr()[-3000:]
    _assert_same_results(out, baseline["out"])


def test_cancel_file_stops_the_run(baseline, tmp_path) -> None:
    cfg = _write_config(tmp_path / "config.json", BASE_CONFIG)
    out = tmp_path / "out"
    run = _run(baseline["video"], out, cfg)
    run.wait_for(lambda m: m["type"] == "started")
    (out / "cancel").write_text("", encoding="utf-8")
    assert run.finish() == 2
    assert _manifest(out)["status"] == "cancelled"


def test_stale_cancel_file_is_removed_at_start(baseline, tmp_path) -> None:
    out = tmp_path / "out"
    out.mkdir()
    (out / "cancel").write_text("", encoding="utf-8")
    cfg = dict(BASE_CONFIG, frames={"start": 0, "end": 4})
    run = _run(baseline["video"], out, _write_config(tmp_path / "c.json", cfg))
    assert run.finish() == 0, run.stderr()[-3000:]
    assert not (out / "cancel").exists()


def test_detect_stride_3_fills_skipped_frames_as_interpolated(baseline, tmp_path) -> None:
    cfg = json.loads(json.dumps(BASE_CONFIG))
    cfg["detector"]["detect_stride"] = 3
    out = tmp_path / "out"
    run = _run(baseline["video"], out, _write_config(tmp_path / "c.json", cfg))
    assert run.finish() == 0, run.stderr()[-3000:]
    dets, trks = _tables(out)
    det_frames = sorted(set(dets.column("frame").to_pylist()))
    assert set(det_frames) <= set(range(0, 60, 3)) | {59}
    src = np.asarray(trks.column("source").to_pylist())
    frames = np.asarray(trks.column("frame").to_pylist())
    assert set(src.tolist()) == {"cv", "interpolated"}
    assert set(frames[src == "cv"].tolist()) <= set(range(0, 60, 3)) | {59}
    # contract bound checked on the stored float32 values: interp <= min(real ends) * 0.9 ** distance
    conf = np.asarray(trks.column("confidence").to_pylist(), dtype=np.float64)
    tids = np.asarray(trks.column("track_id").to_pylist())
    real = {(int(t), int(f)): c for t, f, c, s in zip(tids, frames, conf, src) if s == "cv"}
    detect = sorted(set(range(0, 60, 3)) | {59})
    checked = 0
    for t, f, c, s in zip(tids, frames, conf, src):
        if s != "interpolated":
            continue
        p = max(x for x in detect if x < f)
        n = min(x for x in detect if x > f)
        bound = min(real[(int(t), p)], real[(int(t), n)]) * 0.9 ** min(f - p, n - f)
        assert c <= bound, (t, f, c, bound)
        checked += 1
    assert checked > 0
    m = _manifest(out)
    assert m["config_effective"]["detector"]["detect_stride"] == 3


def test_stride_3_cancel_then_resume_equals_single_run(baseline, tmp_path) -> None:
    cfg = json.loads(json.dumps(BASE_CONFIG))
    cfg["detector"]["detect_stride"] = 3
    cfg_path = _write_config(tmp_path / "c.json", cfg)
    single = tmp_path / "single"
    run = _run(baseline["video"], single, cfg_path)
    assert run.finish() == 0, run.stderr()[-3000:]
    out = tmp_path / "out"
    run = _run(baseline["video"], out, cfg_path)
    run.wait_for(lambda m: m["type"] == "progress" and m.get("stage") == "detect" and m["frame"] >= 25)
    run.send("cancel")
    assert run.finish() == 2, run.stderr()[-3000:]
    m = _manifest(out)
    assert m["status"] == "cancelled" and m["frames_done"]["end"] < 59
    # finalised frames end on a detected frame (rows between detected frames are only written once both ends exist)
    assert m["frames_done"]["end"] % 3 == 0
    resumed = _run(baseline["video"], out, cfg_path, "--resume")
    assert resumed.finish() == 0, resumed.stderr()[-3000:]
    _assert_same_results(out, single)


def test_cancel_during_hash_is_quick(baseline, tmp_path) -> None:
    """Cancel works before `started` too (hash/index/model load), review T13 #2."""
    video = fixture_path("cfr-long-gop.mp4")
    env_before = os.environ.get("SPTB_CV_TEST_HASH_DELAY_S")
    os.environ["SPTB_CV_TEST_HASH_DELAY_S"] = "0.5"
    try:
        run = _run(video, tmp_path / "out", baseline["config"])
    finally:
        if env_before is None:
            os.environ.pop("SPTB_CV_TEST_HASH_DELAY_S")
        else:
            os.environ["SPTB_CV_TEST_HASH_DELAY_S"] = env_before
    run.wait_for(lambda m: m["type"] == "progress" and m.get("stage") == "hash" and m["done"] > 0)
    t0 = time.monotonic()
    run.send("cancel")
    assert run.finish() == 2, run.stderr()[-3000:]
    assert time.monotonic() - t0 < 10.0
    last = run.messages()[-1]
    assert last["type"] == "cancelled" and last["frames_done"] == 0
    assert not any(m["type"] == "started" for m in run.messages())


def test_run_help_keeps_stdout_clean(tmp_path) -> None:
    run = CliRun(["run", "--help"])
    assert run.finish() == 0
    assert run.lines == []
    assert "--video" in run.stderr()


def test_existing_results_without_resume_is_usage(baseline, tmp_path) -> None:
    out = tmp_path / "out"
    shutil.copytree(baseline["out"], out)
    run = _run(baseline["video"], out, baseline["config"])
    assert run.finish() == 64
    last = run.messages()[-1]
    assert last["type"] == "failed" and last["code"] == "usage"


def test_relative_paths_are_usage(baseline) -> None:
    run = CliRun(["run", "--video", "clip.mp4", "--out", "out", "--config", "c.json"])
    assert run.finish() == 64
    assert run.messages()[-1]["code"] == "usage"


def test_bad_config_is_usage(baseline, tmp_path) -> None:
    cfg = dict(BASE_CONFIG, contract="cv-io-v9")
    run = _run(baseline["video"], tmp_path / "out", _write_config(tmp_path / "c.json", cfg))
    assert run.finish() == 64
    assert run.messages()[-1]["code"] == "usage"


def test_unknown_argument_is_usage_not_argparse_exit_2(tmp_path) -> None:
    run = CliRun(["run", "--bogus"])
    assert run.finish() == 64


def test_resume_with_changed_config_is_resume_mismatch(baseline, tmp_path) -> None:
    out = tmp_path / "out"
    shutil.copytree(baseline["out"], out)
    cfg = json.loads(json.dumps(BASE_CONFIG))
    cfg["detector"]["min_score"] = 0.2
    run = _run(baseline["video"], out, _write_config(tmp_path / "c.json", cfg), "--resume")
    assert run.finish() == 64
    last = run.messages()[-1]
    assert last["type"] == "failed" and last["code"] == "resume_mismatch"


def test_resume_of_completed_run_is_a_no_op(baseline, tmp_path) -> None:
    out = tmp_path / "out"
    shutil.copytree(baseline["out"], out)
    run = _run(baseline["video"], out, baseline["config"], "--resume")
    assert run.finish() == 0
    assert run.messages()[-1]["type"] == "completed"
    _assert_same_results(out, baseline["out"])


def test_cli_index_of_edit_list_fixture_matches_reference(baseline, tmp_path) -> None:
    video = fixture_path("edit-list.mp4")
    cfg = dict(BASE_CONFIG, frames={"start": 0, "end": 2}, pitch_polygon=None)
    out = tmp_path / "out"
    run = _run(video, out, _write_config(tmp_path / "c.json", cfg))
    assert run.finish() == 0, run.stderr()[-3000:]
    v = _manifest(out)["video"]
    ref = ffprobe_shown_pts(video)
    assert v["index_frame_count"] == len(ref) == 1388
    assert v["pts_sha256"] == reference_pts_sha256(ref)
    assert v["decoded_frame_count"] is None  # only frames 0..2 were decoded
    assert _manifest(out)["frames_done"] == {"start": 0, "end": 2}


@pytest.mark.parametrize("name,code", [("vfr.mp4", "vfr_not_supported"), ("rotated.mp4", "rotated_video_not_supported")])
def test_unsupported_videos_fail_with_code(baseline, tmp_path, name: str, code: str) -> None:
    video = fixture_path(name)
    run = _run(video, tmp_path / "out", baseline["config"])
    assert run.finish() == 1
    last = run.messages()[-1]
    assert last["type"] == "failed" and last["code"] == code
