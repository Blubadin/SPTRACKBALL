"""End-to-end `sptb_cv run` with camera.mode = "moving" (cv-io-v1 section 10) on the 60-frame real clip.

The clip is a static panorama without pitch lines, so the automatic fit finds nothing; a made-up 5-point anchor (test
data only, it exercises the plumbing and is not a calibration of that picture) gives the camera a homography. With no
lines to check it against, the thresholds are opened wide so the camera stays usable and pitch coordinates are written.
"""

from __future__ import annotations

import json
import shutil
import time
from pathlib import Path

import numpy as np
import pyarrow.parquet as pq
import pytest

from sptb_cv.camera.anchors import AnchorSet, Anchor, save_anchors
from sptb_cv.camera.pitch_model import PitchSpec, landmarks
from sptb_cv.cvio.outputs import CAMERA_SCHEMA, TRACK_SCHEMA_MOVING, read_parts
from test_cli_run import BASE_CONFIG, _manifest, _need_models, _run, _write_config


@pytest.fixture(scope="module")
def moving(small_clip, tmp_path_factory) -> dict:
    _need_models()
    root = tmp_path_factory.mktemp("moving")
    spec = PitchSpec()
    lm = landmarks(spec)
    names = ["corner_g1_t1", "corner_g2_t1", "corner_g2_t2", "corner_g1_t2", "centre_spot"]
    img = [(80.0, 150.0), (1200.0, 150.0), (1260.0, 370.0), (20.0, 370.0), (640.0, 250.0)]
    aset = AnchorSet(video="t13.mp4", frame_width=1280, frame_height=384, pitch=spec,
                     anchors=[Anchor(0, names, img, [lm[n] for n in names])])
    anchors = root / "anchors.json"
    save_anchors(anchors, aset)
    cfg_d = json.loads(json.dumps(BASE_CONFIG))
    cfg_d["camera"] = {"mode": "moving", "anchors": str(anchors), "pitch": {"length_m": 105, "width_m": 68, "status": "assumed"},
                       "params": {"auto_init": False, "refine": False, "ok_residual_px": 100000.0, "lost_residual_px": 1000000.0}}
    cfg = _write_config(root / "config.json", cfg_d)
    out = root / "out"
    run = _run(small_clip, out, cfg)
    assert run.finish() == 0, run.stderr()[-3000:]
    return {"out": out, "config": cfg, "video": small_clip, "root": root}


def test_camera_part_and_manifest_block(moving) -> None:
    out: Path = moving["out"]
    m = _manifest(out)
    assert m["parts"]["camera"], "camera/ part missing"
    for name in m["parts"]["camera"]:
        assert pq.read_schema(out / "camera" / name).equals(CAMERA_SCHEMA, check_metadata=False)
    cam = read_parts(out, m, "camera")
    assert cam.column("frame").to_pylist() == list(range(60))
    assert cam.column("source").to_pylist()[0] == "human_anchor" and cam.column("anchor_frame").to_pylist()[0] == 0
    assert set(cam.column("state").to_pylist()) <= {"ok", "uncertain", "lost", "not_pitch_view"}
    # H null exactly when lost / not_pitch_view
    for st, h22 in zip(cam.column("state").to_pylist(), cam.column("h22").to_pylist()):
        assert (h22 is None) == (st in ("lost", "not_pitch_view"))
    block = m["camera"]
    assert block["mode"] == "moving" and block["frames"] >= 1
    assert block["pitch"] == {"length_m": 105.0, "width_m": 68.0, "status": "assumed"}
    assert {"state_pct", "residual_px", "needs_anchor_spans", "anchors_used"} <= set(block)
    assert m["detection_frames"] == {"start": 0, "end": 59, "stride": 1}
    ce = m["config_effective"]["camera"]
    assert ce["mode"] == "moving" and ce["anchors"]["frames_used"] == [0] and ce["params"]["auto_init"] is False
    assert "pitch_conf" in ce
    assert ce["orientation"]["source"] == "rule_far_goal" and ce["orientation"]["heading_deg"] == 0.0


def test_tracks_have_pitch_columns_null_when_unknown(moving) -> None:
    out: Path = moving["out"]
    m = _manifest(out)
    for name in m["parts"]["tracks"]:
        assert pq.read_schema(out / "tracks" / name).equals(TRACK_SCHEMA_MOVING, check_metadata=False)
    trk = read_parts(out, m, "tracks")
    cam = read_parts(out, m, "camera")
    state = dict(zip(cam.column("frame").to_pylist(), cam.column("state").to_pylist()))
    frames = trk.column("frame").to_pylist()
    px = trk.column("pitch_x").to_pylist()
    pc = trk.column("pitch_conf").to_pylist()
    assert trk.num_rows > 50
    known = 0
    from sptb_cv.camera.homography import apply_h_checked
    hs = {f: np.array([cam.column(f"h{r}{c}").to_pylist()[i] for r in range(3) for c in range(3)], dtype=float).reshape(3, 3)
          for i, f in enumerate(cam.column("frame").to_pylist()) if state[f] in ("ok", "uncertain")}
    fx, fy = trk.column("foot_x").to_pylist(), trk.column("foot_y").to_pylist()
    for f, x, c, ax, ay in zip(frames, px, pc, fx, fy):
        if state[f] in ("ok", "uncertain"):
            # null (UNKNOWN) exactly where the point is beyond the horizon or > 15 m outside the pitch
            expect = apply_h_checked(hs[f], np.array([[ax, ay]]), 105.0, 68.0, 15.0)[0]
            if np.isfinite(expect).all():
                assert x is not None and c is not None and 0.0 <= c <= 1.0
                known += 1
            else:
                assert x is None and c is None
        else:
            assert x is None and c is None
    assert known > 0


def test_cancel_then_resume_equals_single_run(moving, tmp_path) -> None:
    out = tmp_path / "out"
    run = _run(moving["video"], out, moving["config"])
    run.wait_for(lambda m: m["type"] == "progress" and m.get("stage") == "detect" and m["frame"] >= 25)
    run.send("cancel")
    assert run.finish() == 2, run.stderr()[-3000:]
    m = _manifest(out)
    assert m["status"] == "cancelled"
    cam = read_parts(out, m, "camera")
    assert max(cam.column("frame").to_pylist()) <= m["frames_done"]["end"]
    resumed = _run(moving["video"], out, moving["config"], "--resume")
    assert resumed.finish() == 0, resumed.stderr()[-3000:]
    a, b = _manifest(out), _manifest(moving["out"])
    for name in ("camera", "tracks", "detections"):
        assert read_parts(out, a, name).equals(read_parts(moving["out"], b, name)), f"{name} differ after resume"


@pytest.fixture(scope="module")
def synthetic_pitch_clip(tmp_path_factory) -> Path:
    """30 frames of a rendered pitch seen from behind G1 (camera slowly panning), written as MPEG-4 (test file only)."""
    import cv2

    from sptb_cv.camera.synth import Players, _camera_p2i, render_texture, render_view

    spec = PitchSpec()
    tex, ppm = render_texture(spec, ppm=14)
    path = tmp_path_factory.mktemp("synthclip") / "synthetic_pitch.mp4"
    vw = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"mp4v"), 25.0, (640, 360))
    assert vw.isOpened()
    focal = 320.0 / np.tan(np.radians(45.0) / 2)
    players = Players(spec)
    for i in range(30):
        h = _camera_p2i(np.array([-14.0, 34.0, -30.0]), np.array([55.0 + 0.3 * i, 34.0]), focal, 0.0, (640, 360))
        players.step()
        img = render_view(tex, ppm, h, (640, 360), noise_seed=i)
        players.draw(img, h)
        vw.write(img)
    vw.release()
    return path


def test_end_to_end_automatic_init_without_anchors(synthetic_pitch_clip, tmp_path) -> None:
    """auto_init on, no anchors, default far-goal rule (image up = +X = G2): the CLI finds the pitch from the lines."""
    _need_models()
    cfg_d = json.loads(json.dumps(BASE_CONFIG))
    cfg_d["detector"]["tiles"] = "auto"
    cfg_d["pitch_polygon"] = None
    cfg_d["camera"] = {"mode": "moving", "anchors": None, "pitch": {"length_m": 105, "width_m": 68, "status": "assumed"}}
    cfg = _write_config(tmp_path / "config.json", cfg_d)
    out = tmp_path / "out"
    run = _run(synthetic_pitch_clip, out, cfg)
    assert run.finish() == 0, run.stderr()[-3000:]
    m = _manifest(out)
    cam = read_parts(out, m, "camera")
    states = cam.column("state").to_pylist()
    sources = cam.column("source").to_pylist()
    assert cam.num_rows == 30
    assert sources[states.index("ok")] == "auto_init" if "ok" in states else False, (states, sources)
    assert m["camera"]["auto_inits"] >= 1 and m["camera"]["sources"]["auto_init"] >= 1
    assert m["config_effective"]["camera"]["orientation"]["source"] == "rule_far_goal"
    ok_rows = [i for i, s in enumerate(states) if s == "ok"]
    assert len(ok_rows) >= 20, states
    # the fit lands on the pitch: the image centre maps inside the pitch +- 15 m
    row = ok_rows[-1]
    h = np.array([cam.column(f"h{r}{c}").to_pylist()[row] for r in range(3) for c in range(3)]).reshape(3, 3)
    p = h @ np.array([320.0, 180.0, 1.0])
    p = p[:2] / p[2]
    assert -15 <= p[0] <= 120 and -15 <= p[1] <= 83, p
