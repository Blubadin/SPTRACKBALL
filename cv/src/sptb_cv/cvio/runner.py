"""`python -m sptb_cv run`: detect + track a video and write cv-io-v1 files (manifest, parts, checkpoint)."""

from __future__ import annotations

import dataclasses
import hashlib
import json
import os
import pickle
import platform
import queue
import sys
import threading
import time
from datetime import datetime, timezone
from importlib import metadata
from pathlib import Path
from typing import Any

import numpy as np

import sptb_cv
from sptb_cv import models
from sptb_cv.ball.blob_filter import confirm_low_score_detection
from sptb_cv.ball.roi import select_tiles
from sptb_cv.ball.table import ball_table
from sptb_cv.ball.tiled import TiledBallDetector
from sptb_cv.ball.tracker import BallFrame, BallTracker, BallTrackerParams
from sptb_cv.cvio.config import CONTRACT, RunConfig, parse_config, resolve_batch, resolve_tiles
from sptb_cv.cvio.errors import EXIT_CANCELLED, EXIT_OK, CvError, usage
from sptb_cv.cvio.messages import CancelWatcher, Emitter, Throttle
from sptb_cv.cvio.outputs import (
    PartWriter,
    camera_table,
    compute_in_pitch,
    detections_table,
    tracks_table,
    write_bytes_atomic,
    write_json_atomic,
)
from sptb_cv.cvio.video import FrameIndex, FrameReader, build_frame_index, classify_timing, sha256_file
from sptb_cv.detect.batched import TILE_NMS_IOU, YOLOX_NMS_IOU, TileDetector, prepare_batch, session_layout
from sptb_cv.detect.onnx_detector import DETECTOR_SPECS
from sptb_cv.track.interpolate import INTERPOLATION_DECAY, interpolate_between
from sptb_cv.team import TeamAccumulator, TeamParams, classify_tracks, teams_table
from sptb_cv.team.accumulate import MAX_SAMPLES, OVERLAP_SKIP, SAMPLE_EVERY
from sptb_cv.team.features import describe_colour_rule
from sptb_cv.track.pitch import PitchOnlineTracker
from sptb_cv.track.runners import OnlineTracker, TrackerConfig
from sptb_cv.track.v2 import TrackerV2, params_from_run_config, remap_ids, remap_team_samples

RESULT_DIRS = ("detections", "tracks", "teams", "camera", "ball", "checkpoint")
CHECKPOINT_VERSION = 2
PROVIDER_FOR_DEVICE = {
    "auto": "DmlExecutionProvider",
    "dml": "DmlExecutionProvider",
    "cuda": "CUDAExecutionProvider",
    "cpu": "CPUExecutionProvider",
}
DEVICE_FOR_PROVIDER = {v: k for k, v in PROVIDER_FOR_DEVICE.items() if k != "auto"}
PACKAGES = (
    "onnxruntime-directml",
    "onnxruntime-gpu",
    "onnxruntime",
    "numpy",
    "av",
    "opencv-python-headless",
    "pyarrow",
    "trackers",
    "supervision",
    "scipy",
)


def _utc_now() -> str:
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%fZ")


def _packages() -> dict[str, str]:
    out: dict[str, str] = {}
    for name in PACKAGES:
        try:
            out[name] = metadata.version(name)
        except metadata.PackageNotFoundError:
            continue
    return out


def _version(name: str) -> str:
    try:
        return metadata.version(name)
    except metadata.PackageNotFoundError:
        return "unknown"


def _normalise(obj: Any) -> Any:
    return json.loads(json.dumps(obj))


# --------------------------------------------------------------------------------------------- session / device


def create_session(onnx_path: Path, device: str, emitter: Emitter) -> tuple[Any, str, list[str], dict[str, Any]]:
    """ONNX Runtime session for `--device`; any provider other than the one asked for raises a warning."""
    from sptb_cv.runtime import import_onnxruntime

    ort = import_onnxruntime()
    available = list(ort.get_available_providers())
    want = PROVIDER_FOR_DEVICE[device]
    if want not in available:
        emitter.warning(
            "provider_fallback",
            f"--device {device} needs {want}, which this runtime does not have ({available}); running on CPU",
        )
        want = "CPUExecutionProvider"
    so = ort.SessionOptions()
    so.log_severity_level = 3
    if want != "CPUExecutionProvider":
        # GPU: CPU threads only feed the device, so do not let them spin (T03 setting)
        so.add_session_config_entry("session.intra_op.allow_spinning", "0")
        so.add_session_config_entry("session.inter_op.allow_spinning", "0")
    provider_options: dict[str, Any] = {}
    if want == "DmlExecutionProvider":
        so.enable_mem_pattern = False
        so.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
        dev_id = os.environ.get("SPTB_DML_DEVICE_ID", "").strip()
        if dev_id:
            provider_options = {"device_id": int(dev_id)}
        else:
            provider_options = {"performance_preference": "high_performance", "device_filter": "gpu"}
        providers: list[Any] = [(want, provider_options), "CPUExecutionProvider"]
    elif want == "CUDAExecutionProvider":
        provider_options = {"device_id": 0, "arena_extend_strategy": "kSameAsRequested"}
        providers = [(want, provider_options), "CPUExecutionProvider"]
    else:
        providers = ["CPUExecutionProvider"]
    session = ort.InferenceSession(str(onnx_path), sess_options=so, providers=providers)
    active = list(session.get_providers())
    if active[0] != want:
        emitter.warning("provider_fallback", f"asked for {want}, session runs on {active}")
    record = {"options": provider_options}
    if os.environ.get("SPTB_DML_DEVICE_ID", "").strip() and want == "DmlExecutionProvider":
        record["override"] = "SPTB_DML_DEVICE_ID"
    return session, DEVICE_FOR_PROVIDER.get(active[0], "cpu"), active, record


# --------------------------------------------------------------------------------------------- state


@dataclasses.dataclass
class RunState:
    """Everything needed to continue exactly where the last commit stopped (pickled as the checkpoint)."""

    version: int
    next_frame: int
    frames_done_end: int | None  # last committed (finalised) frame
    prev_detect_frame: int | None
    prev_obs: dict[int, tuple[np.ndarray, float]]
    tracker: OnlineTracker
    parts: dict[str, list[str]]
    checkpoint_seq: int
    elapsed_s: float
    frames_processed: int
    decoded_through_eof: bool
    team: TeamAccumulator | None = None  # shirt-colour samples (cv-io-v1 `teams/`), only when team.enabled
    camera: Any = None  # CameraTracker (cv-io-v1 section 10), only when camera.mode = "moving"
    camera_pending: list = dataclasses.field(default_factory=list)  # camera rows not yet written
    merged: bool = False  # tracker v2: the offline merge of broken tracks has been applied to the written parts
    cam_recent: dict = dataclasses.field(default_factory=dict)  # frame -> (H image->pitch | None, state, residual_px)
    ball_tracker: Any = None  # BallTracker (cv-io-v1 §6 `ball/`), only when ball.enabled
    ball_stats: dict[str, Any] | None = None  # accumulated ball summary counters across --resume


def _write_checkpoint(out: Path, state: RunState) -> tuple[str, str]:
    data = pickle.dumps(state, protocol=pickle.HIGHEST_PROTOCOL)
    name = f"state-{state.checkpoint_seq:05d}.pkl"
    write_bytes_atomic(out / "checkpoint" / name, data)
    return name, hashlib.sha256(data).hexdigest()


def _load_checkpoint(out: Path, ref: dict[str, Any]) -> RunState:
    path = out / "checkpoint" / ref["file"]
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != ref["sha256"]:
        raise CvError("resume_mismatch", f"checkpoint {path} does not match the manifest hash")
    state = pickle.loads(data)
    if not isinstance(state, RunState) or state.version != CHECKPOINT_VERSION:
        raise CvError("resume_mismatch", f"checkpoint {path} has an unknown format")
    return state


def _clean_unlisted(out: Path, manifest: dict[str, Any] | None) -> None:
    """Delete parts and checkpoints that the manifest does not list (leftovers of a killed run)."""
    parts = (manifest or {}).get("parts", {})
    keep_ckpt = ((manifest or {}).get("checkpoint") or {}).get("file")
    for name in ("detections", "tracks", "teams", "camera", "ball"):
        d = out / name
        if not d.is_dir():
            continue
        listed = set(parts.get(name, []))
        for f in d.iterdir():
            if f.is_file() and f.name not in listed:
                f.unlink()
    d = out / "checkpoint"
    if d.is_dir():
        for f in d.iterdir():
            if f.is_file() and f.name != keep_ckpt:
                f.unlink()


def _has_results(out: Path) -> bool:
    if (out / "manifest.json").exists():
        return True
    return any((out / d).is_dir() and any((out / d).iterdir()) for d in RESULT_DIRS)


# --------------------------------------------------------------------------------------------- main


class CancelledBeforeStart(Exception):
    """Cancel arrived during hash / index / model load: nothing was processed or written."""


class Run:
    def __init__(self, args: Any, emitter: Emitter) -> None:
        self.args = args
        self.emitter = emitter
        self.t0 = time.monotonic()
        self.manifest: dict[str, Any] | None = None
        self.state: RunState | None = None
        self.out: Path | None = None
        self.pending_det: list[tuple[np.ndarray, np.ndarray, np.ndarray]] = []
        self.pending_trk: list[tuple[np.ndarray, np.ndarray, np.ndarray, np.ndarray, list[str]]] = []
        self.pending_ball: list[BallFrame] = []
        self.session_elapsed_base = 0.0
        self.team_params = TeamParams()
        self.team_references: dict[str, Any] | None = None
        self.moving = False
        self.cam_cfg = None
        self.cam_params = None
        self.last_boxes = np.empty((0, 4))
        self.anchor_count = 0
        self.ball_enabled = False
        self.ball_cfg = None
        self.ball_detector: TiledBallDetector | None = None

    # ---- setup -----------------------------------------------------------------------------------------------

    def _paths(self) -> tuple[Path, Path, Path]:
        a = self.args
        for label, value in (("--video", a.video), ("--out", a.out), ("--config", a.config)):
            if not value or not os.path.isabs(value):
                raise usage(f"{label} must be an absolute path, got {value!r}")
        video, out, cfg = Path(a.video), Path(a.out), Path(a.config)
        if not video.is_file():
            raise usage(f"video not found: {video}")
        if not cfg.is_file():
            raise usage(f"config not found: {cfg}")
        if out.exists() and not out.is_dir():
            raise usage(f"--out is a file: {out}")
        return video, out, cfg

    def _read_config(self, path: Path) -> RunConfig:
        try:
            raw = json.loads(path.read_text(encoding="utf-8-sig"))
        except (OSError, UnicodeDecodeError, json.JSONDecodeError) as exc:
            raise usage(f"cannot read config {path}: {exc}") from exc
        return parse_config(raw)

    def execute(self) -> int:
        args = self.args
        video, out, cfg_path = self._paths()
        cfg = self._read_config(cfg_path)
        if cfg.detector.model not in DETECTOR_SPECS:
            raise usage(f"detector.model {cfg.detector.model!r} is not supported; expected one of {sorted(DETECTOR_SPECS)}")
        try:
            reg_entry = models.load_registry()[cfg.detector.model]
        except KeyError as exc:
            raise usage(f"detector.model {cfg.detector.model!r} is not in models/registry.json") from exc

        if _has_results(out) and not args.resume:
            raise usage(f"{out} already holds results; pass --resume or use an empty folder")
        out.mkdir(parents=True, exist_ok=True)
        self.out = out
        cancel_file = out / "cancel"
        cancel_file.unlink(missing_ok=True)
        stdin_fd = _stdin_fd()
        self.cancel = CancelWatcher(cancel_file, stdin_fd)
        self.emitter.start_heartbeat()

        # ---- video identity (cv-io-v1 §3) -------------------------------------------------------------------
        thr = Throttle(0.5)
        hash_delay = float(os.environ.get("SPTB_CV_TEST_HASH_DELAY_S", "0") or 0)  # test hook: slow hash

        def hash_progress(d: int, t: int) -> None:
            self._check_cancel_before_start()
            if hash_delay:
                time.sleep(hash_delay)
            if thr.ready(force=d == t):
                self.emitter.progress(stage="hash", done=d, total=t)

        video_id = sha256_file(video, progress=hash_progress, chunk_size=8 * 1024 * 1024)
        thr = Throttle(0.5)

        def index_progress(d: int, t: int | None) -> None:
            self._check_cancel_before_start()
            if thr.ready():
                self.emitter.progress(stage="index", done=d, total=t)

        index = build_frame_index(video, progress=index_progress)
        self._check_cancel_before_start()
        self.emitter.progress(stage="index", done=index.packet_count, total=index.packet_count)
        timing = classify_timing(index.frame_pts, index.time_base)
        if not timing.is_constant:
            raise CvError(
                "vfr_not_supported",
                f"variable frame rate: PTS steps {timing.min_step}..{timing.max_step} ticks, "
                f"lower median {timing.median_step}; convert the video to constant frame rate first",
            )
        last = index.index_frame_count - 1
        start = cfg.frames_start
        end = last if cfg.frames_end is None else cfg.frames_end
        if start > last or end > last:
            raise usage(f"frames {start}..{end} outside the video (frames 0..{last})")

        # ---- model, tiles, batch, session -------------------------------------------------------------------
        spec = DETECTOR_SPECS[cfg.detector.model]
        tiles = resolve_tiles(cfg.detector.tiles, cfg.detector.strategy, index.width, index.height,
                              (spec.input_height, spec.input_width))
        batch = resolve_batch(cfg.detector.batch, len(tiles.boxes), "dynamic_batch" in reg_entry)
        try:
            onnx_path, onnx_sha = models.resolve_onnx_path(cfg.detector.model, batch.onnx_variant)
        except models.HashMismatchError as exc:
            raise CvError("model_hash_mismatch", str(exc)) from exc
        except FileNotFoundError as exc:
            raise CvError("model_hash_mismatch", f"model file missing: {exc}") from exc
        self._check_cancel_before_start()
        session, device, providers, provider_record = create_session(onnx_path, args.device, self.emitter)
        self._check_cancel_before_start()
        batch = resolve_batch(cfg.detector.batch, len(tiles.boxes), "dynamic_batch" in reg_entry, device=device)
        self.index_pts = index.frame_pts
        self.cfg_polygon = cfg.pitch_polygon
        self.team_references = cfg.team_references
        detector = TileDetector(session, spec, tiles.boxes, batch.batch_size, cfg.detector.min_score)
        self.layout = session_layout(session)

        fps = timing.fps_num / timing.fps_den
        stride = cfg.detector.detect_stride
        tcfg = TrackerConfig(
            tracker_type=cfg.tracker.name,  # type: ignore[arg-type]
            fps=fps,
            low_conf_threshold=cfg.tracker.low_conf_threshold,
            operating_score_threshold=cfg.tracker.op_threshold,
            lost_track_buffer=cfg.tracker.lost_buffer,
            track_activation_threshold=cfg.tracker.op_threshold,
            high_conf_det_threshold=cfg.tracker.op_threshold,
            minimum_consecutive_frames=cfg.tracker.min_consec,
        )
        self._setup_camera(cfg, index, start, end)
        config_effective = _normalise(self._config_effective(cfg, spec, tiles, batch, tcfg, start, end, stride))
        model_record = {
            "name": cfg.detector.model,
            "variant": batch.onnx_variant,
            "onnx_filename": onnx_path.name,
            "onnx_sha256": onnx_sha,
            "source_sha256": reg_entry.get("source_sha256"),
            "weights_license": reg_entry.get("weights_license"),
            "input_size": [spec.input_height, spec.input_width],
        }
        model_records = [model_record]
        self.ball_enabled = bool(cfg.ball is not None and cfg.ball.enabled)
        self.ball_cfg = cfg.ball
        if self.ball_enabled:
            assert cfg.ball is not None
            try:
                ball_reg = models.load_registry()[cfg.ball.model]
            except KeyError as exc:
                raise usage(f"ball.model {cfg.ball.model!r} is not in models/registry.json") from exc
            try:
                ball_onnx_path, ball_onnx_sha = models.resolve_onnx_path(cfg.ball.model, "static")
            except models.HashMismatchError as exc:
                raise CvError("model_hash_mismatch", str(exc)) from exc
            except FileNotFoundError as exc:
                raise CvError("model_hash_mismatch", f"model file missing: {exc}") from exc
            self._check_cancel_before_start()
            ball_session, _, _, _ = create_session(ball_onnx_path, args.device, self.emitter)
            self._check_cancel_before_start()
            if cfg.ball.batch is False or (cfg.ball.batch == "auto" and device == "cpu"):
                ball_batch = 1
            elif isinstance(cfg.ball.batch, int) and not isinstance(cfg.ball.batch, bool):
                ball_batch = int(cfg.ball.batch)
            else:
                ball_batch = 13
            self.ball_detector = TiledBallDetector(ball_session, batch=ball_batch)
            model_records.append(
                {
                    "name": cfg.ball.model,
                    "variant": "static",
                    "onnx_filename": ball_onnx_path.name,
                    "onnx_sha256": ball_onnx_sha,
                    "source_sha256": ball_reg.get("source_sha256"),
                    "weights_license": ball_reg.get("weights_license"),
                    "input_size": [384, 384],
                }
            )

        # ---- fresh run or resume (cv-io-v1 §8) ----------------------------------------------------------------
        old = None
        mpath = out / "manifest.json"
        if args.resume and mpath.exists():
            try:
                old = json.loads(mpath.read_text(encoding="utf-8"))
            except (OSError, json.JSONDecodeError) as exc:
                raise CvError("resume_mismatch", f"cannot read {mpath}: {exc}") from exc
            mismatches = []
            if old.get("video", {}).get("video_id") != video_id:
                mismatches.append("video_id")
            if old.get("video", {}).get("pts_sha256") != index.pts_sha256:
                mismatches.append("pts_sha256")
            if old.get("config_effective") != config_effective:
                mismatches.append("config_effective")
            if old.get("runtime", {}).get("device_requested") != args.device:
                mismatches.append("--device")
            if mismatches:
                raise CvError("resume_mismatch", f"--resume does not match the earlier run: {', '.join(mismatches)}")

        state: RunState | None = None
        if old is not None and old.get("checkpoint"):
            _clean_unlisted(out, old)
            state = _load_checkpoint(out, old["checkpoint"])
            self.manifest = old
        else:
            _clean_unlisted(out, None)
        if state is None:
            state = RunState(
                version=CHECKPOINT_VERSION,
                next_frame=start,
                frames_done_end=None,
                prev_detect_frame=None,
                prev_obs={},
                tracker=self._make_tracker(cfg, tcfg, stride),
                parts={"detections": [], "tracks": [], "teams": [], "ball": [], **({"camera": []} if self.moving else {})},
                checkpoint_seq=0,
                elapsed_s=0.0,
                frames_processed=0,
                decoded_through_eof=False,
                team=TeamAccumulator() if cfg.team_enabled else None,
                camera=self._make_camera(index) if self.moving else None,
                ball_tracker=(
                    BallTracker(
                        BallTrackerParams(
                            fps=fps,
                            op_threshold=cfg.ball.op_threshold,
                            low_conf_threshold=cfg.ball.low_conf_threshold,
                            max_speed_px_s=cfg.ball.max_speed_px_s,
                            max_interp_gap=cfg.ball.max_interp_gap,
                            min_consec=cfg.ball.min_consec,
                            detect_stride=stride,
                        )
                    )
                    if self.ball_enabled and cfg.ball is not None
                    else None
                ),
                ball_stats=(
                    {
                        "visible_frames": 0,
                        "interpolated_frames": 0,
                        "unknown_frames": 0,
                        "not_visible_frames": 0,
                        "conf_sum": 0.0,
                        "conf_count": 0,
                    }
                    if self.ball_enabled
                    else None
                ),
            )
        self.state = state
        self.session_elapsed_base = state.elapsed_s
        created_at = (old or {}).get("created_at") or _utc_now()
        self.manifest = {
            "contract": CONTRACT,
            "contract_revision": "1.1",
            "status": "running",
            "video": {
                "path": str(video),
                "video_id": video_id,
                "width": index.width,
                "height": index.height,
                "time_base": list(index.time_base),
                "index_frame_count": index.index_frame_count,
                "decoded_frame_count": None,
                "pts_sha256": index.pts_sha256,
                "fps_num": timing.fps_num,
                "fps_den": timing.fps_den,
                "stream_index": index.stream_index,
                "codec": index.codec,
                "pts_step_ticks": {"min": timing.min_step, "median": timing.median_step, "max": timing.max_step},
                "discarded_packets": len(index.discarded_pts),
            },
            "frames_requested": {"start": start, "end": end},
            "detection_frames": {"start": start, "end": end, "stride": stride},
            "frames_done": None,
            "detection_coverage": (
                "detector runs on frames start + i*detect_stride and on the last requested frame; with "
                "detect_stride > 1 the other frames have no detections rows and their track rows are "
                "source=interpolated"
            ),
            "parts": state.parts,
            "config_requested": cfg.as_dict(),
            "config_effective": config_effective,
            "models": model_records,
            "runtime": {
                "python": platform.python_version(),
                "sptb_cv": sptb_cv.__version__,
                "packages": _packages(),
                "ffmpeg_libs": {k: ".".join(map(str, v)) for k, v in _av_versions().items()},
                "device_requested": args.device,
                "device": device,
                "providers": providers,
                "provider_options": provider_record,
            },
            "timing": {"elapsed_s": round(state.elapsed_s, 3), "fps": 0.0},
            "checkpoint": (old or {}).get("checkpoint"),
            "created_at": created_at,
            "updated_at": _utc_now(),
        }
        self._apply_frames_done()
        if state.decoded_through_eof and start == 0 and end == last:
            self.manifest["video"]["decoded_frame_count"] = index.index_frame_count
        if old is not None and old.get("status") == "completed" and state.next_frame > end:
            self.emitter.emit(self._started(video_id, index, device, providers, state.next_frame))
            self.emitter.emit({"type": "completed", "out_dir": str(out), "frames_done": end - start + 1,
                               "elapsed_s": round(state.elapsed_s, 3)})
            return EXIT_OK
        write_json_atomic(mpath, self.manifest)
        self.emitter.emit(self._started(video_id, index, device, providers, state.next_frame))
        # from here on the heartbeat repeats a detect-stage progress, never the pre-start index progress
        self.emitter.progress(stage="detect", frame=state.next_frame, total=end + 1, fps=0.0, eta_s=None)

        # ---- process -------------------------------------------------------------------------------------------
        return self._process(video, index, detector, spec, tiles.boxes, cfg, start, end, stride)

    def _check_cancel_before_start(self) -> None:
        if self.cancel.requested():
            raise CancelledBeforeStart()

    def _started(self, video_id: str, index: FrameIndex, device: str, providers: list[str], resume_from: int) -> dict:
        return {
            "type": "started",
            "contract": CONTRACT,
            "video_id": video_id,
            "total_frames": index.index_frame_count,
            "device": device,
            "providers": providers,
            "resume_from": resume_from,
        }

    def _config_effective(self, cfg, spec, tiles, batch, tcfg, start, end, stride) -> dict[str, Any]:
        eff = {
            "contract": CONTRACT,
            "detector": {
                "model": cfg.detector.model,
                "family": spec.family,
                "input_size": [spec.input_height, spec.input_width],
                "person_class_id": spec.person_class_id,
                "strategy": cfg.detector.strategy,
                "tiles": {**tiles.as_dict(), "requested": cfg.detector.tiles},
                "min_score": cfg.detector.min_score,
                "batch": batch.as_dict(),
                "onnx_variant": batch.onnx_variant,
                "input_layout": "uint8 NHWC (cast/transpose in the graph)" if batch.onnx_variant == "dynamic_batch" else "float32 NCHW",
                "detect_stride": stride,
                "tile_nms_iou": TILE_NMS_IOU,
                "yolox_nms_iou": YOLOX_NMS_IOU if spec.family == "yolox" else None,
            },
            "tracker": {
                "name": cfg.tracker.name,
                "op_threshold": cfg.tracker.op_threshold,
                "low_conf_threshold": cfg.tracker.low_conf_threshold,
                "lost_buffer": cfg.tracker.lost_buffer,
                "min_consec": cfg.tracker.min_consec,
                "library": "sptb_cv.track.v2 (NumPy/SciPy, own code)" if cfg.tracker.name == "v2" else f"trackers=={_version('trackers')}",
                "internal": dataclasses.asdict(tcfg) if cfg.tracker.name != "v2" else self._v2_params(cfg, tcfg).as_dict(),
                "time_mode": "timestamp (PTS seconds)" if stride > 1 else "fixed_rate (one step per frame)",
                "output_rule": (
                    "a row per detection matched to a confirmed track in that frame (box and score of the "
                    "detection); frames before confirmation and lost-track predictions are not written"
                ),
                "interpolation": (
                    {
                        "rule": "linear box between consecutive detected frames for tracks seen at both",
                        "confidence": f"min(both ends) * {INTERPOLATION_DECAY} ** distance to nearest detected frame",
                    }
                    if stride > 1
                    else None
                ),
            },
            "pitch_polygon": cfg.pitch_polygon,
            "in_pitch_rule": "foot point ((x1+x2)/2, y2) inside or on pitch_polygon; null when no polygon",
            "team": (
                {"enabled": cfg.team_enabled, "references": cfg.team_references}
                if not cfg.team_enabled
                else {
                    "enabled": True,
                    "references": cfg.team_references,
                    "params": self.team_params.as_dict(),
                    "sampling": {
                        "every_n_detected_frames_per_track": SAMPLE_EVERY, "max_samples_per_track": MAX_SAMPLES,
                        "skip_if_box_covered_by_others_over": OVERLAP_SKIP,
                    },
                    "colour": describe_colour_rule(),
                    "output_rule": (
                        "teams/ is written once when the run ends (completed or cancelled): one row per track seen; "
                        "role/team `unknown` when the evidence is not enough"
                    ),
                }
            ),
            "frames": {"start": start, "end": end},
            "checkpoint_every": cfg.checkpoint_every,
            "camera": self._camera_effective(cfg),
        }
        if cfg.tracker.name == "v2":  # only v2 adds the key: the manifest of the default tracker must stay what it was before T29
            eff["tracker"]["offline_merge"] = (
                "after the last frame (completed runs only) tracks of the same person that were broken by occlusion or "
                "missed detections are given one ID; frames in between stay without rows"
            )
        if cfg.ball is not None and cfg.ball.enabled:
            eff["ball"] = cfg.ball.as_dict()
        return eff

    # ---- moving camera (T30) ---------------------------------------------------------------------------------------

    def _setup_camera(self, cfg: RunConfig, index: FrameIndex, start: int, end: int) -> None:
        from sptb_cv.camera.anchors import AnchorError, load_anchors
        from sptb_cv.camera.orientation import OrientationError, load_orientation
        from sptb_cv.camera.pitch_model import PitchSpec
        from sptb_cv.camera.tracker import CameraParams

        cam = cfg.camera
        self.moving = cam.mode == "moving"
        self.cam_cfg = cam
        self.anchor_h: dict[int, np.ndarray] = {}
        # tactical-cam rule (Blue, 3 Dec 2026): the goal in the upper / far part of the picture is `far_goal` (default G2),
        # so the image 'up' vector points along +X (heading 0) for far_goal = G2 and along -X (heading 180) for G1;
        # a per-match orientation file (human flip) overrides the rule
        self.orientation_heading: float | None = None
        self.orientation_file: str | None = None
        self.orientation_source = "rule_far_goal"
        if not self.moving:
            return
        self.pitch_spec = PitchSpec(cam.pitch_length_m, cam.pitch_width_m, cam.pitch_status)
        self.orientation_heading = 0.0 if cam.far_goal == "G2" else 180.0
        self.cam_params = CameraParams(**(cam.params or {}))
        if cam.anchors:
            if not os.path.isabs(cam.anchors) or not Path(cam.anchors).is_file():
                raise usage(f"camera.anchors must be an existing absolute path, got {cam.anchors!r}")
            try:
                aset = load_anchors(cam.anchors)
            except AnchorError as exc:
                raise usage(f"camera.anchors: {exc}") from exc
            if (aset.frame_width, aset.frame_height) != (index.width, index.height):
                raise usage(f"camera.anchors were made for {aset.frame_width}x{aset.frame_height}, video is {index.width}x{index.height}")
            if (aset.pitch.length_m, aset.pitch.width_m) != (self.pitch_spec.length_m, self.pitch_spec.width_m):
                raise usage("camera.anchors pitch size differs from camera.pitch")
            for a in aset.anchors:
                if start <= a.frame <= end:
                    self.anchor_h[a.frame] = a.homography()[0]
        if cam.orientation:
            if not os.path.isabs(cam.orientation):
                raise usage("camera.orientation must be an absolute path")
            try:
                self.orientation_heading = load_orientation(cam.orientation)
            except OrientationError as exc:
                raise usage(f"camera.orientation: {exc}") from exc
            self.orientation_file = cam.orientation
            self.orientation_source = "orientation_file"
        self.anchor_count = len(self.anchor_h)

    def _make_camera(self, index: FrameIndex):
        from sptb_cv.camera.tracker import CameraTracker

        return CameraTracker(self.pitch_spec, self.anchor_h, self.cam_params, (index.width, index.height),
                             orientation_heading_deg=self.orientation_heading)

    def _make_tracker(self, cfg: RunConfig, tcfg: TrackerConfig, stride: int):
        if cfg.tracker.name == "v2":
            return TrackerV2(self._v2_params(cfg, tcfg), timestamp_mode=stride > 1)
        if self.moving and cfg.camera.tracking == "pitch":
            return PitchOnlineTracker(tcfg, timestamp_mode=stride > 1, box_m=cfg.camera.pitch_box_m)
        if self.moving and cfg.camera.tracking == "botsort_cmc":
            return OnlineTracker(dataclasses.replace(tcfg, enable_cmc=True), timestamp_mode=stride > 1)
        return OnlineTracker(tcfg, timestamp_mode=stride > 1)

    @staticmethod
    def _v2_params(cfg: RunConfig, tcfg: TrackerConfig):
        t = cfg.tracker
        return params_from_run_config(tcfg.fps, t.op_threshold, t.low_conf_threshold, t.lost_buffer, t.min_consec)

    def _camera_effective(self, cfg: RunConfig) -> dict[str, Any]:
        if not self.moving:
            return {"mode": "static", "rule": "no pitch coordinates are written (the app converts with its Calibration)"}
        return {
            "mode": "moving",
            "pitch": {"length_m": cfg.camera.pitch_length_m, "width_m": cfg.camera.pitch_width_m, "status": cfg.camera.pitch_status},
            "tracking": cfg.camera.tracking,
            "pitch_box_m": cfg.camera.pitch_box_m,
            "anchors": {"file": cfg.camera.anchors, "frames_used": sorted(self.anchor_h)},
            "orientation": {"source": self.orientation_source, "far_goal": cfg.camera.far_goal, "file": self.orientation_file,
                            "heading_deg": self.orientation_heading,
                            "rule": "heading = direction of the image 'up' vector in pitch axes; an automatic fit is "
                                    "accepted only if its heading is within 80 degrees of this reference, else UNKNOWN"},
            "params": self.cam_params.as_dict(),
            "homography": "image -> pitch metres (domain-v1 section 3), full-resolution pixels; null when lost / not_pitch_view",
            "pitch_conf": "1 / (1 + (residual_px / ok_residual_px) ** 2) of the camera fit; null with the position",
            "tracking_rule": (
                "pitch: players are associated on pitch metres (2 m squares around the projected foot point); frames "
                "without a homography update the tracker with no detections and write no track rows"
                if cfg.camera.tracking == "pitch" else
                "botsort_cmc: BoT-SORT with its camera-motion compensation in pixels; pitch_x/pitch_y are projected afterwards"
            ),
        }

    def _camera_manifest(self) -> dict[str, Any] | None:
        st = self.state
        if not self.moving or st is None or st.camera is None:
            return None
        sm = st.camera.summary()
        sm["mode"] = "moving"
        sm["anchors_in_file_used"] = self.anchor_count
        sm["pitch"] = {"length_m": self.pitch_spec.length_m, "width_m": self.pitch_spec.width_m, "status": self.pitch_spec.status}
        return sm

    def _camera_step(self, f: int, img: np.ndarray | None, boxes: np.ndarray) -> None:
        st = self.state
        row = st.camera.update(f, img, boxes)
        h = None if row.h is None else np.asarray(row.h, dtype=np.float64)
        st.camera_pending.append((f, None if h is None else h.ravel().tolist(), row.state, row.residual_px, row.source, row.anchor_frame))
        st.cam_recent[f] = (h, row.state, row.residual_px)

    def _pitch_columns(self, frames: np.ndarray, boxes: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        """Pitch metres of the foot points and the camera quality, NaN where the frame has no homography."""
        from sptb_cv.camera.homography import apply_h_checked

        frames = np.asarray(frames, dtype=np.int64).reshape(-1)
        b = np.asarray(boxes, dtype=np.float64).reshape(-1, 4)
        xy = np.full((len(frames), 2), np.nan)
        conf = np.full((len(frames),), np.nan)
        ok_px = self.cam_params.ok_residual_px
        for fr in np.unique(frames):
            h, state, res = self.state.cam_recent.get(int(fr), (None, "lost", None))
            if h is None or state not in ("ok", "uncertain"):
                continue
            sel = np.flatnonzero(frames == fr)
            feet = np.column_stack(((b[sel, 0] + b[sel, 2]) * 0.5, b[sel, 3]))
            # UNKNOWN (NaN) where the point is beyond the horizon (w <= 0) or more than 15 m outside the pitch
            xy[sel] = apply_h_checked(h, feet, self.pitch_spec.length_m, self.pitch_spec.width_m, 15.0)
            conf[sel] = 0.25 if res is None else 1.0 / (1.0 + (float(res) / ok_px) ** 2)
        return xy, conf

    # ---- loop --------------------------------------------------------------------------------------------------

    def _process(self, video, index, detector, spec, regions, cfg, start, end, stride) -> int:
        state = self.state
        assert state is not None and self.out is not None
        out = self.out
        last = index.index_frame_count - 1
        pts0 = int(index.frame_pts[start])
        tb_num, tb_den = index.time_base

        def is_detect(f: int) -> bool:
            return (f - start) % stride == 0 or f == end

        if state.next_frame > end:
            self._merge_tracks(index, start, end)
            self._write_teams(end)
            return self._finish(index, start, end, "completed")

        q: queue.Queue = queue.Queue(maxsize=6)
        stop = threading.Event()
        moving = self.moving
        reader = FrameReader(video, index, state.next_frame, end, to_bgr=True, want=None if moving else is_detect)

        def produce() -> None:
            try:
                for f, img in reader:
                    if stop.is_set():
                        return
                    if img is None:
                        item = (f, None)
                    elif moving and not is_detect(f):
                        item = (f, None, img)  # camera registration needs every frame, the detector only the stride ones
                    else:
                        item = (f, prepare_batch(img, spec, regions, layout=self.layout),
                                img if (cfg.team_enabled or moving or cfg.tracker.name == "v2" or self.ball_enabled) else None)
                    if not put(q, item):
                        return
                put(q, ("eof", reader.reached_clean_eof))
            except BaseException as exc:  # noqa: BLE001 - handed to the main thread
                put(q, ("error", exc))

        # Inference runs on its own thread so the GPU works on frame f+1 while this thread decodes boxes and tracks
        # frame f; one inference thread and FIFO queues keep the frame order (results do not depend on timing).
        q_out: queue.Queue = queue.Queue(maxsize=4)

        def put(qq: queue.Queue, item: Any) -> bool:
            while not stop.is_set():
                try:
                    qq.put(item, timeout=0.2)
                    return True
                except queue.Full:
                    continue
            return False

        def infer() -> None:
            try:
                while not stop.is_set():
                    try:
                        item = q.get(timeout=0.2)
                    except queue.Empty:
                        continue
                    if item[0] in ("eof", "error") or item[1] is None:
                        if not put(q_out, item) or item[0] in ("eof", "error"):
                            return
                        continue
                    f, (batch, metas), keep_img = item
                    if not put(q_out, (f, (detector.infer(batch), metas), keep_img)):
                        return
            except BaseException as exc:  # noqa: BLE001 - handed to the main thread
                put(q_out, ("error", exc))

        producer = threading.Thread(target=produce, name="cvio-decode", daemon=True)
        producer.start()
        inferer = threading.Thread(target=infer, name="cvio-infer", daemon=True)
        inferer.start()
        thr = Throttle(0.5)
        t_session = time.monotonic()
        processed_session = 0
        last_flush_end = state.frames_done_end if state.frames_done_end is not None else start - 1
        try:
            while True:
                if self.cancel.requested():
                    stop.set()
                    self._flush(index, start, end)
                    self._write_teams(end)
                    self._set_status("cancelled", index, start, end)
                    done = 0 if state.frames_done_end is None else state.frames_done_end - start + 1
                    self.emitter.emit({"type": "cancelled", "frames_done": done, "resumable": True})
                    return EXIT_CANCELLED
                try:
                    item = q_out.get(timeout=0.2)
                except queue.Empty:
                    continue
                if item[0] == "error":
                    raise item[1]
                if item[0] == "eof":
                    state.decoded_through_eof = bool(item[1])
                    break
                f, payload = item[0], item[1]
                frame_img = item[2] if len(item) > 2 else None
                processed_session += 1
                state.frames_processed += 1
                state.next_frame = f + 1
                if payload is not None:
                    outputs, metas = payload
                    boxes, scores = detector.decode(outputs, metas)
                    if moving:
                        self._camera_step(f, frame_img, boxes)
                        self.last_boxes = boxes
                    self._handle_detect_frame(f, boxes, scores, cfg, pts0, tb_num, tb_den, frame_img)
                    if f - last_flush_end >= cfg.checkpoint_every or f == end:
                        self._flush(index, start, end)
                        last_flush_end = f
                elif moving:
                    self._camera_step(f, frame_img, self.last_boxes)
                if thr.ready():
                    el = time.monotonic() - t_session
                    rate = processed_session / el if el > 0 else 0.0
                    self.emitter.progress(
                        stage="detect", frame=f, total=end + 1, fps=round(rate, 3),
                        eta_s=round((end - f) / rate, 1) if rate > 0 else None,
                    )
        except CvError as exc:
            stop.set()
            self._fail(exc, index, start, end)
            raise
        except BaseException as exc:
            stop.set()
            self._fail(CvError("internal", f"{type(exc).__name__}: {exc}"), index, start, end)
            raise
        finally:
            stop.set()
        producer.join(timeout=5)
        inferer.join(timeout=5)
        if state.ball_tracker is not None:
            self.pending_ball.extend(state.ball_tracker.flush())
        self._flush(index, start, end)
        self._merge_tracks(index, start, end)
        self._write_teams(end)
        if state.decoded_through_eof and start == 0 and end == last:
            self.manifest["video"]["decoded_frame_count"] = index.index_frame_count
        return self._finish(index, start, end, "completed")

    def _handle_detect_frame(self, f, boxes, scores, cfg, pts0, tb_num, tb_den, frame_img=None) -> None:
        state = self.state
        n = len(boxes)
        self.pending_det.append((np.full((n,), f, dtype=np.int64), boxes, scores))
        timestamp = (int(self.index_pts[f]) - pts0) * tb_num / tb_den if state.tracker.timestamp_mode else None
        if isinstance(state.tracker, TrackerV2):
            h = state.cam_recent[f][0] if (self.moving and self.cam_cfg.tracking == "pitch") else None
            if self.moving and self.cam_cfg.tracking == "pitch" and h is None:
                # UNKNOWN camera: no pitch position, nothing to track (tracks age), as for PitchOnlineTracker
                ids, tboxes, tconf = state.tracker.update(np.empty((0, 4)), np.empty((0,)), timestamp=timestamp, frame_index=f)
            else:
                ids, tboxes, tconf = state.tracker.update(boxes, scores, timestamp=timestamp, frame=frame_img, h_img2pitch=h, frame_index=f)
        elif self.moving and self.cam_cfg.tracking == "pitch":
            ids, tboxes, tconf = state.tracker.update(boxes, scores, timestamp=timestamp, h_img2pitch=state.cam_recent[f][0])
        elif self.moving:
            ids, tboxes, tconf = state.tracker.update(boxes, scores, timestamp=timestamp, frame=frame_img)
        else:
            ids, tboxes, tconf = state.tracker.update(boxes, scores, timestamp=timestamp)
        if state.prev_detect_frame is not None and f - state.prev_detect_frame > 1:
            fr, iid, ib, ic = interpolate_between(state.prev_detect_frame, state.prev_obs, f, ids, tboxes, tconf)
            if len(fr):
                self.pending_trk.append((iid, fr, ib, ic, ["interpolated"] * len(fr)) + self._pitch_pack(fr, ib))
        if len(ids):
            fr_cur = np.full((len(ids),), f, dtype=np.int64)
            self.pending_trk.append((ids, fr_cur, tboxes, tconf, ["cv"] * len(ids)) + self._pitch_pack(fr_cur, tboxes))
        if self.moving:  # frames before this detection are no longer needed for interpolation
            for k in [k for k in state.cam_recent if k < f]:
                del state.cam_recent[k]
        if state.team is not None and frame_img is not None and len(ids):
            state.team.update(frame_img, ids, tboxes, compute_in_pitch(tboxes, self.cfg_polygon))
        state.prev_obs = {int(i): (np.asarray(b, dtype=np.float64), float(c)) for i, b, c in zip(ids, tboxes, tconf)}
        state.prev_detect_frame = f
        state.frames_done_end = f
        if state.ball_tracker is not None and self.ball_detector is not None and frame_img is not None:
            self._ball_step(f, frame_img)

    def _ball_step(self, f: int, frame_img: np.ndarray) -> None:
        state = self.state
        assert state is not None and state.ball_tracker is not None and self.ball_detector is not None and self.ball_cfg is not None
        h, w = frame_img.shape[:2]
        pred_xy = state.ball_tracker.predicted_position(f)
        tiles = select_tiles(
            w,
            h,
            pitch_polygon=self.cfg_polygon,
            pred_xy=pred_xy,
            lost_frames=state.ball_tracker.lost_frames_at(f),
            roi_lost_frames=self.ball_cfg.roi_lost_frames,
        )
        dets = self.ball_detector.detect_frame(frame_img, score_threshold=self.ball_cfg.low_conf_threshold, tiles=tiles)
        if len(dets) and self.ball_cfg.blob_assist:
            keep = np.ones(len(dets), dtype=bool)
            for i, (cx, cy, sc) in enumerate(dets):
                if sc < self.ball_cfg.op_threshold:
                    keep[i] = confirm_low_score_detection(
                        frame_img,
                        float(cx),
                        float(cy),
                        float(sc),
                        pitch_polygon=self.cfg_polygon,
                        min_score=self.ball_cfg.low_conf_threshold,
                    )
            dets = dets[keep]
        self.pending_ball.extend(state.ball_tracker.step(f, dets))

    def _pitch_pack(self, frames, boxes) -> tuple:
        if not self.moving:
            return ()
        xy, conf = self._pitch_columns(frames, boxes)
        return (xy, conf)

    def _flush(self, index, start, end) -> None:
        """Commit finalised rows: write parts, then the checkpoint, then the manifest (all atomic)."""
        state = self.state
        out = self.out
        poly = self.cfg_polygon
        if self.pending_det:
            frames = np.concatenate([p[0] for p in self.pending_det])
            boxes = np.vstack([np.asarray(p[1], dtype=np.float64).reshape(-1, 4) for p in self.pending_det])
            scores = np.concatenate([np.asarray(p[2], dtype=np.float64) for p in self.pending_det])
            if len(frames):
                table = detections_table(frames, boxes, scores, compute_in_pitch(boxes, poly))
                state.parts["detections"].append(PartWriter(out, "detections", state.parts["detections"]).write(table))
            self.pending_det = []
        if self.pending_trk:
            ids = np.concatenate([p[0] for p in self.pending_trk])
            frames = np.concatenate([p[1] for p in self.pending_trk])
            boxes = np.vstack([np.asarray(p[2], dtype=np.float64).reshape(-1, 4) for p in self.pending_trk])
            conf = np.concatenate([np.asarray(p[3], dtype=np.float64) for p in self.pending_trk])
            src = [s for p in self.pending_trk for s in p[4]]
            pitch = None
            if self.moving:
                pitch = (np.vstack([p[5] for p in self.pending_trk]), np.concatenate([p[6] for p in self.pending_trk]))
            if len(ids):
                table = tracks_table(ids, frames, boxes, conf, src, compute_in_pitch(boxes, poly), pitch=pitch)
                state.parts["tracks"].append(PartWriter(out, "tracks", state.parts["tracks"]).write(table))
            self.pending_trk = []
        if self.moving and state.frames_done_end is not None:
            rows = [r for r in state.camera_pending if r[0] <= state.frames_done_end]
            if rows:
                state.parts["camera"].append(PartWriter(out, "camera", state.parts["camera"]).write(camera_table(rows)))
                state.camera_pending = [r for r in state.camera_pending if r[0] > state.frames_done_end]
        if self.pending_ball and state.ball_stats is not None:
            for bf in self.pending_ball:
                if bf.state == "visible":
                    if bf.source == "interpolated":
                        state.ball_stats["interpolated_frames"] += 1
                    else:
                        state.ball_stats["visible_frames"] += 1
                    state.ball_stats["conf_sum"] += float(bf.confidence)
                    state.ball_stats["conf_count"] += 1
                elif bf.state == "not_visible":
                    state.ball_stats["not_visible_frames"] += 1
                else:
                    state.ball_stats["unknown_frames"] += 1
            state.parts["ball"].append(PartWriter(out, "ball", state.parts["ball"]).write(ball_table(self.pending_ball)))
            self.pending_ball = []
        state.elapsed_s = self.session_elapsed_base + (time.monotonic() - self.t0)
        if state.frames_done_end is None:
            return
        state.checkpoint_seq += 1
        name, sha = _write_checkpoint(out, state)
        previous = (self.manifest.get("checkpoint") or {}).get("file")
        self.manifest["checkpoint"] = {"file": name, "sha256": sha, "frame": state.frames_done_end,
                                       "next_frame": state.frames_done_end + 1}
        self.manifest["parts"] = state.parts
        self._apply_frames_done()
        self._write_manifest()
        if previous and previous != name:
            (out / "checkpoint" / previous).unlink(missing_ok=True)

    def _merge_tracks(self, index, start, end) -> None:
        """Tracker v2, completed runs only: give broken tracks of one person a single ID in every written `tracks/` part
        (and in the colour samples behind `teams/`). New part files are written first; the manifest then switches to
        them in one atomic write together with a new checkpoint, so a kill in between leaves the earlier, consistent
        state (unlisted files are removed on resume)."""
        state = self.state
        if state is None or self.out is None or state.merged or not isinstance(state.tracker, TrackerV2):
            return
        mapping = state.tracker.merge_map()
        changed = {k: v for k, v in mapping.items() if k != v}
        if changed:
            import pyarrow as pa
            import pyarrow.parquet as pq

            old_parts = list(state.parts["tracks"])
            writer = PartWriter(self.out, "tracks", old_parts)
            new_parts: list[str] = []
            for name in old_parts:
                table = pq.read_table(self.out / "tracks" / name)
                col = remap_ids(table.column("track_id").to_numpy(zero_copy_only=False), changed)
                idx = table.schema.get_field_index("track_id")
                table = table.set_column(idx, table.schema.field(idx), pa.array(col, type=table.schema.field(idx).type))
                new_parts.append(writer.write(table))
            state.parts["tracks"] = new_parts
            if state.team is not None:
                remap_team_samples(state.team, changed)
            state.merged = True
            self._flush(index, start, end)
            for name in old_parts:
                (self.out / "tracks" / name).unlink(missing_ok=True)
        else:
            state.merged = True

    def _write_teams(self, end: int) -> None:
        """Classify every track seen so far and write the single `teams/` part (replaces a part from a cancelled run)."""
        state = self.state
        if state is None or state.team is None or self.out is None:
            return
        done = state.frames_done_end if state.frames_done_end is not None else end
        self.emitter.progress(stage="team", frame=done, total=end + 1, fps=0.0, eta_s=0.0)
        results = classify_tracks(state.team.evidence(), self.team_params, self.team_references)
        state.parts["teams"] = [PartWriter(self.out, "teams", []).write(teams_table(results))]
        self.manifest["parts"] = state.parts

    def _apply_frames_done(self) -> None:
        state = self.state
        start = self.manifest["frames_requested"]["start"]
        self.manifest["frames_done"] = (
            None if state.frames_done_end is None else {"start": start, "end": state.frames_done_end}
        )
        cam = self._camera_manifest()
        if cam is not None:
            self.manifest["camera"] = cam
        if self.ball_enabled and state.ball_tracker is not None and state.ball_stats is not None:
            bs = state.ball_stats
            vis = int(bs["visible_frames"])
            interp = int(bs["interpolated_frames"])
            unk = int(bs["unknown_frames"])
            nvis = int(bs["not_visible_frames"])
            total_b = vis + interp + unk + nvis
            cc = int(bs["conf_count"])
            self.manifest["ball"] = {
                "visible_frames": vis,
                "interpolated_frames": interp,
                "unknown_frames": unk,
                "not_visible_frames": nvis,
                # null (not 0.0) when there is no data at all or every row is UNKNOWN: "no information", not "0 %"
                "coverage_pct": round(100.0 * (vis + interp) / total_b, 2) if total_b and unk < total_b else None,
                "static_spots_suppressed": int(state.ball_tracker.static_spots_suppressed),
                "mean_confidence": round(float(bs["conf_sum"]) / cc, 4) if cc else None,
                "label_caveat": "F-41: ball-rfdetr-n trained/evaluated on AI-confirmed labels (117093), not human-verified",
            }
        done = 0 if state.frames_done_end is None else state.frames_done_end - start + 1
        el = max(state.elapsed_s, 1e-9)
        self.manifest["timing"] = {"elapsed_s": round(state.elapsed_s, 3), "fps": round(done / el, 3)}

    def _write_manifest(self) -> None:
        self.manifest["updated_at"] = _utc_now()
        write_json_atomic(self.out / "manifest.json", self.manifest)

    def _set_status(self, status: str, index, start, end) -> None:
        self.state.elapsed_s = self.session_elapsed_base + (time.monotonic() - self.t0)
        self.manifest["status"] = status
        self._apply_frames_done()
        self._write_manifest()

    def _finish(self, index, start, end, status: str) -> int:
        self._set_status(status, index, start, end)
        self.emitter.emit({
            "type": "completed",
            "out_dir": str(self.out),
            "frames_done": end - start + 1,
            "elapsed_s": round(self.state.elapsed_s, 3),
        })
        return EXIT_OK

    def _fail(self, exc: CvError, index, start, end) -> None:
        if self.manifest is None or self.state is None:
            return
        try:
            self._flush(index, start, end)
        except Exception:  # noqa: BLE001 - best effort, the failure itself is reported
            pass
        exc.resumable = exc.code == "internal" and bool(self.manifest.get("checkpoint"))
        try:
            self.manifest["error"] = {"code": exc.code, "message": exc.message}
            self._set_status("failed", index, start, end)
        except Exception:  # noqa: BLE001
            pass


def _stdin_fd() -> int | None:
    try:
        if sys.stdin is None:
            return None
        return os.dup(sys.stdin.fileno())
    except (OSError, ValueError, AttributeError):
        return None


def _av_versions() -> dict[str, tuple[int, ...]]:
    try:
        import av

        return dict(av.library_versions)
    except Exception:  # noqa: BLE001
        return {}


__all__ = ["Run", "create_session"]
