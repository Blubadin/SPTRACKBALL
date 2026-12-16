"""T35a: packet maker (frame sampling, crop <-> full-frame transforms, packet files, CV proposals)."""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np
import pytest

cv2 = pytest.importorskip("cv2")

from sptb_cv.ailabel import packets, schema  # noqa: E402
from sptb_cv.ailabel.geometry import Transform, crop_resize  # noqa: E402
from sptb_cv.ball.labels import sample_frames  # noqa: E402

W, H, NF = 320, 160, 40


def _write_video(path: Path, n_frames: int = NF) -> None:
    """MJPG avi; a white square whose x encodes the frame index (x = 4 * frame)."""
    vw = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"MJPG"), 25.0, (W, H))
    assert vw.isOpened()
    for i in range(n_frames):
        img = np.full((H, W, 3), 60, np.uint8)
        img[60:100, 4 * i : 4 * i + 12] = 255
        vw.write(img)
    vw.release()


def _marker_x(frame: np.ndarray) -> int:
    cols = np.where(frame[80, :, 0] > 200)[0]
    return int(cols.min())


def _sha(path: Path) -> str:
    import hashlib

    return hashlib.sha256(path.read_bytes()).hexdigest()


def _write_detections_run(root: Path, frames_done=(0, NF - 1), video_sha: str | None = None) -> Path:
    import pyarrow as pa
    import pyarrow.parquet as pq

    run = root / "cvrun"
    (run / "detections").mkdir(parents=True)
    rows = {"frame": [], "x1": [], "y1": [], "x2": [], "y2": [], "score": [], "class": [], "in_pitch": [], "source": []}
    for f in range(NF):
        for k, (x1, sc) in enumerate(((10.0, 0.9), (100.0, 0.8), (200.0, 0.1))):
            rows["frame"].append(f)
            rows["x1"].append(x1)
            rows["y1"].append(50.0)
            rows["x2"].append(x1 + 20.0)
            rows["y2"].append(100.0)
            rows["score"].append(sc)
            rows["class"].append("person")
            rows["in_pitch"].append(None)
            rows["source"].append("cv")
    tbl = pa.table(
        {
            "frame": pa.array(rows["frame"], pa.int64()),
            "x1": pa.array(rows["x1"], pa.float32()),
            "y1": pa.array(rows["y1"], pa.float32()),
            "x2": pa.array(rows["x2"], pa.float32()),
            "y2": pa.array(rows["y2"], pa.float32()),
            "score": pa.array(rows["score"], pa.float32()),
            "class": pa.array(rows["class"], pa.string()),
            "in_pitch": pa.array(rows["in_pitch"], pa.bool_()),
            "source": pa.array(rows["source"], pa.string()),
        }
    )
    pq.write_table(tbl, run / "detections" / "part-00000.parquet")
    manifest = {
        "contract": "cv-io-v1",
        "status": "completed",
        "video": {"width": W, "height": H, "video_id": video_sha},
        "frames_done": {"start": frames_done[0], "end": frames_done[1]},
        "parts": {"detections": ["part-00000.parquet"], "tracks": [], "teams": [], "ball": []},
    }
    (run / "manifest.json").write_text(json.dumps(manifest), encoding="utf-8")
    return run


@pytest.fixture()
def data_dir(tmp_path, monkeypatch) -> Path:
    d = tmp_path / "data"
    d.mkdir()
    monkeypatch.setenv("SPTB_DATA_DIR", str(d))
    return d


# ----------------------------------------------------------------------------------------------- sampling
def test_pick_frames_deterministic_and_inside_range():
    a = packets.pick_frames(1000, 20, seed=7, lo_frac=0.0, hi_frac=0.6)
    b = packets.pick_frames(1000, 20, seed=7, lo_frac=0.0, hi_frac=0.6)
    c = packets.pick_frames(1000, 20, seed=8, lo_frac=0.0, hi_frac=0.6)
    assert a == b and a != c
    assert len(a) == 20 and a == sorted(set(a))
    assert min(a) >= 0 and max(a) < 600  # only the train part
    # same stratified sampler as the ball labeller
    assert a == sample_frames(600, 20, 7)
    # a range that does not start at 0 is offset
    d = packets.pick_frames(1000, 10, seed=1, lo_frac=0.5, hi_frac=1.0)
    assert min(d) >= 500 and max(d) < 1000
    with pytest.raises(ValueError):
        packets.pick_frames(1000, 5, seed=1, lo_frac=0.6, hi_frac=0.6)


# ----------------------------------------------------------------------------------------------- transforms
@pytest.mark.parametrize("scale", [1.0, 2.5, 0.4, 3.0])
def test_crop_roundtrip_within_half_pixel(scale):
    frame = np.zeros((H, W, 3), np.uint8)
    img, tf = crop_resize(frame, 37, 11, 211, 143, scale)
    assert img.shape[0] == tf.out_h and img.shape[1] == tf.out_w
    rng = np.random.default_rng(0)
    for _ in range(200):
        x = rng.uniform(37, 211)
        y = rng.uniform(11, 143)
        u, v = tf.to_crop(x, y)
        x2, y2 = tf.to_full(u, v)
        assert abs(x2 - x) <= 0.5 and abs(y2 - y) <= 0.5
    # crop corners map to the crop-region corners
    assert tf.to_full(0, 0) == pytest.approx((37, 11))
    assert tf.to_full(tf.out_w, tf.out_h) == pytest.approx((211, 143), abs=0.5)


def test_transform_with_offset_and_dict_roundtrip():
    tf = Transform(x0=100, y0=50, sx=2.0, sy=2.0, out_x=160, out_y=240, out_w=100, out_h=100)
    assert tf.to_full(160 + 20, 240 + 30) == (110.0, 65.0)
    assert Transform.from_dict(tf.as_dict()) == tf


def test_landmark_names_follow_pitch_model():
    from sptb_cv.camera.pitch_model import PitchSpec, landmarks

    assert set(schema.LANDMARK_NAMES) == set(landmarks(PitchSpec()).keys())
    assert len(schema.LANDMARK_NAMES) == len(set(schema.LANDMARK_NAMES))


# ----------------------------------------------------------------------------------------------- frame reading
def test_read_frames_returns_exact_indices(tmp_path):
    vid = tmp_path / "v.avi"
    _write_video(vid)
    wanted = [0, 3, 17, 39]
    got = {i: f for i, f in packets.read_frames(vid, wanted)}
    assert sorted(got) == wanted
    for i in wanted:
        assert abs(_marker_x(got[i]) - 4 * i) <= 2
    with pytest.raises(RuntimeError):
        list(packets.read_frames(vid, [5, NF + 10]))


# ----------------------------------------------------------------------------------------------- make_packets
def test_make_packets_files_paths_and_determinism(tmp_path, data_dir):
    vid = tmp_path / "clip.avi"
    _write_video(vid)
    det = _write_detections_run(tmp_path, video_sha=_sha(vid))
    cfg = packets.PacketConfig(zoom_cols=2, overview_width=200, cell_w=48, cell_h=72, sheet_cols=2, sheet_rows=1)

    s1 = packets.make_packets(
        video=vid, clip="synth", n=5, seed=3, run_id="r1", lo_frac=0.0, hi_frac=0.6,
        detections_run=det, min_score=0.5, cfg=cfg,
    )
    out = Path(s1["out_dir"])
    assert out == data_dir / "labels" / "ai" / "synth" / "r1"  # outside git, under SPTB_DATA_DIR
    assert s1["n_packets"] == 5
    frames = s1["frames"]
    assert frames == packets.pick_frames(NF, 5, 3, 0.0, 0.6) and max(frames) < int(NF * 0.6)

    index = json.loads((out / "index.json").read_text(encoding="utf-8"))
    assert index["frames"] == frames and index["seed"] == 3

    hashes = {}
    for f in frames:
        pj = out / f"f{f:06d}" / "packet.json"
        pk = json.loads(pj.read_text(encoding="utf-8"))
        hashes[f] = pk["packet_hash"]
        assert pk["frame"] == f and pk["frame_width"] == W and pk["frame_height"] == H
        assert pk["packet_hash"] == schema.compute_packet_hash(pk)
        assert pk["arm"] == "adjudicate" and len(pk["image_sha256"]) == 64
        assert (pk["image_width"], pk["image_height"]) == (W, H)
        # score filter: 2 of the 3 detections pass min_score 0.5; ids are stable (sorted by x1)
        assert [p["id"] for p in pk["proposals"]] == [0, 1]
        assert pk["proposals"][0]["x1"] == 10.0 and pk["proposals"][1]["x1"] == 100.0
        kinds = [im["kind"] for im in pk["images"]]
        assert kinds.count("overview") == 1 and kinds.count("zoom") == 2 and kinds.count("proposals") == 1
        for im in pk["images"]:
            p = Path(im["path"])
            assert p.is_absolute() and p.is_file() and str(p).startswith(str(data_dir))
            assert im["regions"] and all("transform" in r for r in im["regions"])
        assert Path(pk["answer_path"]).is_absolute() and Path(pk["answer_path"]).parent == pj.parent
        # the stored transforms map the proposal-sheet cell back to the proposal box (within half a pixel)
        sheet = next(im for im in pk["images"] if im["kind"] == "proposals")
        for reg in sheet["regions"]:
            tf = Transform.from_dict(reg["transform"])
            prop = pk["proposals"][reg["proposal_id"]]
            u0, v0 = tf.to_crop(prop["x1"], prop["y1"])
            x, y = tf.to_full(u0, v0)
            assert abs(x - prop["x1"]) <= 0.5 and abs(y - prop["y1"]) <= 0.5
            assert tf.out_w <= cfg.cell_w and tf.out_h <= cfg.cell_h
    assert s1["total_bytes"] > 0 and s1["n_images"] == 5 * 4

    # second run: identical packets (same hashes), also from a different place on disk
    s2 = packets.make_packets(
        video=vid, clip="synth", n=5, seed=3, run_id="r1", lo_frac=0.0, hi_frac=0.6,
        detections_run=det, min_score=0.5, cfg=cfg,
    )
    assert s2["frames"] == frames
    for f in frames:
        pk = json.loads((out / f"f{f:06d}" / "packet.json").read_text(encoding="utf-8"))
        assert pk["packet_hash"] == hashes[f]


def test_make_packets_without_detections_has_no_proposal_sheet(tmp_path, data_dir):
    vid = tmp_path / "clip.avi"
    _write_video(vid)
    cfg = packets.PacketConfig(zoom_cols=2, overview_width=200)
    s = packets.make_packets(video=vid, clip="synth", n=3, seed=1, run_id="r0", cfg=cfg, arm="scratch")
    pk = json.loads((Path(s["out_dir"]) / f"f{s['frames'][0]:06d}" / "packet.json").read_text(encoding="utf-8"))
    assert pk["proposals"] == [] and pk["proposal_source"]["type"] == "none" and pk["arm"] == "scratch"
    assert [im["kind"] for im in pk["images"]].count("proposals") == 0


def test_detections_outside_frames_done_are_unknown_not_empty(tmp_path, data_dir):
    det = _write_detections_run(tmp_path, frames_done=(0, 9))
    got = packets.load_cv_detections(det, [0, 5], min_score=0.0)
    assert len(got[0]) == 3 and len(got[5]) == 3
    with pytest.raises(ValueError, match="frames_done"):
        packets.load_cv_detections(det, [0, 20], min_score=0.0)
    # frame size mismatch between the run and the packet frame is refused (no silent rescale)
    with pytest.raises(ValueError, match="size"):
        packets.load_cv_detections(det, [0], min_score=0.0, frame_size=(W + 1, H))


def test_cli_make_packets_and_validate_smoke(tmp_path, data_dir, capsys):
    from sptb_cv.__main__ import main

    vid = tmp_path / "clip.avi"
    _write_video(vid)
    code = main(["ailabel", "make-packets", "--clip", "synth", "--video", str(vid), "--n", "3", "--seed", "2",
                 "--arm", "scratch", "--run-id", "cli", "--range-frac", "0", "0.5"])
    assert code == 0
    summary = json.loads(capsys.readouterr().out)
    assert summary["n_packets"] == 3 and Path(summary["out_dir"]).is_dir()
    # no answers yet -> validate reports every frame as missing and exits non-zero
    code = main(["ailabel", "validate", "--packets-dir", summary["out_dir"]])
    assert code == 1
    rep = json.loads(capsys.readouterr().out)
    assert rep["n_missing"] == 3 and rep["n_ok"] == 0
    # unknown subcommand style errors are usage errors (64), like the rest of the CLI
    assert main(["ailabel", "nonsense"]) == 64


def test_arms_are_enforced_and_scratch_uses_finer_zoom(tmp_path, data_dir):
    vid = tmp_path / "clip.avi"
    _write_video(vid)
    det = _write_detections_run(tmp_path, video_sha=_sha(vid))
    with pytest.raises(ValueError, match="adjudicate"):
        packets.make_packets(video=vid, clip="synth", n=2, seed=1)  # default arm needs CV proposals
    with pytest.raises(ValueError, match="scratch"):
        packets.make_packets(video=vid, clip="synth", n=2, seed=1, arm="scratch", detections_run=det)
    with pytest.raises(ValueError, match="arm"):
        packets.make_packets(video=vid, clip="synth", n=2, seed=1, arm="both", detections_run=det)
    a = packets.make_packets(video=vid, clip="synth", n=2, seed=1, arm="scratch")
    b = packets.make_packets(video=vid, clip="synth", n=2, seed=1, arm="adjudicate", detections_run=det)
    assert a["frames"] == b["frames"]  # same seed -> same frames, so the two arms can be compared
    assert a["run_id"] != b["run_id"]  # different default folders
    pa = json.loads((Path(a["out_dir"]) / f"f{a['frames'][0]:06d}" / "packet.json").read_text(encoding="utf-8"))
    pb = json.loads((Path(b["out_dir"]) / f"f{b['frames'][0]:06d}" / "packet.json").read_text(encoding="utf-8"))
    assert pa["image_sha256"] == pb["image_sha256"]  # same decoded frame
    assert sum(im["kind"] == "zoom" for im in pa["images"]) == 8 and pa["proposals"] == []
    # every image stays within the 1568 px long edge the vision API accepts without downscaling
    assert all(max(im["width"], im["height"]) <= 1568 for im in pa["images"] + pb["images"])
    assert "NO proposals" in pa["task"]["instructions"]


def test_detections_run_must_belong_to_this_video(tmp_path, data_dir):
    vid = tmp_path / "clip.avi"
    _write_video(vid)
    wrong = _write_detections_run(tmp_path, video_sha="0" * 64)
    with pytest.raises(ValueError, match="video_id"):
        packets.make_packets(video=vid, clip="synth", n=2, seed=1, arm="adjudicate", detections_run=wrong)
    # a manifest without a video_id cannot be verified either
    (wrong / "manifest.json").write_text(json.dumps({**json.loads((wrong / "manifest.json").read_text()),
                                                     "video": {"width": W, "height": H}}), encoding="utf-8")
    with pytest.raises(ValueError, match="video_id"):
        packets.make_packets(video=vid, clip="synth", n=2, seed=1, arm="adjudicate", detections_run=wrong)
