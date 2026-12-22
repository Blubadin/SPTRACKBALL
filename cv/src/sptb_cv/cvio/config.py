"""cv-io-v1 §2 config: strict parsing, recorded defaults, and the `auto` resolutions written to the manifest."""

from __future__ import annotations

import math
from dataclasses import asdict, dataclass
from typing import Any

from sptb_cv.cvio.errors import usage
from sptb_cv.detect.onnx_detector import tracker_profile_for
from sptb_cv.detect.tiling import compute_pitch_tiles
from sptb_cv.track.v2 import V2_RUN_DEFAULTS

CONTRACT = "cv-io-v1"

DEFAULTS: dict[str, Any] = {
    "detector": {
        "model": "yolox-m",
        "strategy": "tiled",
        "tiles": "auto",
        "min_score": 0.1,
        "batch": "auto",
        "detect_stride": 1,
    },
    "tracker": {
        "name": "bytetrack",
        "op_threshold": 0.75,
        "low_conf_threshold": 0.35,
        "lost_buffer": 60,
        "min_consec": 2,
    },
    "pitch_polygon": None,
    "team": {"enabled": False, "references": None},
    "frames": {"start": 0, "end": None},
    "checkpoint_every": 500,
    "camera": {"mode": "static", "anchors": None, "orientation": None, "far_goal": "G2", "tracking": "pitch", "pitch_box_m": 2.0,
               "pitch": {"length_m": 105.0, "width_m": 68.0, "status": "assumed"}, "params": {}},
    "ball": {"enabled": False, "model": "ball-rfdetr-n", "op_threshold": 0.55, "low_conf_threshold": 0.35,
             "max_speed_px_s": 2500.0, "max_interp_gap": 6, "min_consec": 2, "roi_lost_frames": 3,
             "blob_assist": True, "batch": "auto"},
}

# Panorama rule from T03 (cv/benchmarks/T03/report.md §3): 1x8 tiles over the pitch band y 6%..78%, 18% overlap.
PANORAMA_MIN_ASPECT = 3.0
PANORAMA_TILES = {"rows": 1, "cols": 8, "y_min_frac": 0.06, "y_max_frac": 0.78, "overlap": 0.18}
# T03 1x8 on 4096x1080 feeds each 608x779 tile to a 640 input at scale 640/779 = 0.82; small far-side players
# (~17x46 px native) then stay ~38 px tall at the model input. Other aspect ratios pick the smallest grid that keeps
# at least this scale so players keep the pixel size that was validated in T03.
TARGET_MIN_INPUT_SCALE = 0.8
TILE_OVERLAP = 0.18


def _type_name(v: Any) -> str:
    return type(v).__name__


def _check_keys(section: str, raw: dict[str, Any], allowed: set[str]) -> None:
    extra = sorted(set(raw) - allowed)
    if extra:
        raise usage(f"unknown config key(s) in {section}: {extra}")


def _num(section: str, key: str, value: Any, lo: float, hi: float) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(float(value)):
        raise usage(f"{section}.{key} must be a number, got {value!r}")
    if not (lo <= float(value) <= hi):
        raise usage(f"{section}.{key} must be in [{lo}, {hi}], got {value}")
    return float(value)


def _int(section: str, key: str, value: Any, lo: int, hi: int | None = None) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        raise usage(f"{section}.{key} must be an integer, got {value!r}")
    if value < lo or (hi is not None and value > hi):
        raise usage(f"{section}.{key} must be in [{lo}, {hi if hi is not None else 'inf'}], got {value}")
    return int(value)


@dataclass(frozen=True)
class DetectorConfig:
    model: str
    strategy: str
    tiles: Any  # "auto" or {"rows": r, "cols": c}
    min_score: float
    batch: Any  # "auto", True/False, or a positive int
    detect_stride: int


@dataclass(frozen=True)
class TrackerSettings:
    name: str
    op_threshold: float
    low_conf_threshold: float
    lost_buffer: int
    min_consec: int


CAMERA_TRACKING = ("pitch", "botsort_cmc")


@dataclass(frozen=True)
class CameraConfig:
    """cv-io-v1 section 10 `camera` (T30). `mode="static"` is the old behaviour: CV writes no pitch coordinates."""

    mode: str = "static"
    anchors: str | None = None  # optional human anchors JSON (fallback / QA); the automatic fit needs none
    orientation: str | None = None  # optional one-time G1/G2 file (camera/orientation.py)
    far_goal: str = "G2"  # tactical-cam rule: the goal in the upper (far) part of the picture; G1 is then the near one
    tracking: str = "pitch"  # "pitch": association on pitch metres; "botsort_cmc": BoT-SORT with its own CMC in pixels
    pitch_box_m: float = 2.0
    pitch_length_m: float = 105.0
    pitch_width_m: float = 68.0
    pitch_status: str = "assumed"
    params: dict | None = None  # overrides of sptb_cv.camera.tracker.CameraParams fields

    def as_dict(self) -> dict[str, Any]:
        return {
            "mode": self.mode, "anchors": self.anchors, "orientation": self.orientation, "far_goal": self.far_goal,
            "tracking": self.tracking,
            "pitch_box_m": self.pitch_box_m,
            "pitch": {"length_m": self.pitch_length_m, "width_m": self.pitch_width_m, "status": self.pitch_status},
            "params": dict(self.params or {}),
        }


def _parse_camera(raw: Any) -> CameraConfig:
    if raw is None:
        return CameraConfig()
    if not isinstance(raw, dict):
        raise usage("config.camera must be an object")
    _check_keys("camera", raw, {"mode", "anchors", "orientation", "far_goal", "tracking", "pitch_box_m", "pitch", "params"})
    mode = raw.get("mode", "static")
    if mode not in ("static", "moving"):
        raise usage(f"camera.mode must be 'static' or 'moving', got {mode!r}")
    for key in ("anchors", "orientation"):
        v = raw.get(key)
        if v is not None and (not isinstance(v, str) or not v):
            raise usage(f"camera.{key} must be null or an absolute path")
    far_goal = raw.get("far_goal", "G2")
    if far_goal not in ("G1", "G2"):
        raise usage(f"camera.far_goal must be 'G1' or 'G2', got {far_goal!r}")
    tracking = raw.get("tracking", "pitch")
    if tracking not in CAMERA_TRACKING:
        raise usage(f"camera.tracking must be one of {CAMERA_TRACKING}, got {tracking!r}")
    pitch = raw.get("pitch", {})
    if not isinstance(pitch, dict):
        raise usage("camera.pitch must be an object")
    _check_keys("camera.pitch", pitch, {"length_m", "width_m", "status"})
    status = pitch.get("status", "assumed")
    if status not in ("assumed", "confirmed"):
        raise usage("camera.pitch.status must be 'assumed' or 'confirmed'")
    params = raw.get("params", {})
    if not isinstance(params, dict):
        raise usage("camera.params must be an object")
    from sptb_cv.camera.tracker import CameraParams

    import dataclasses

    allowed = {f.name for f in dataclasses.fields(CameraParams)}
    _check_keys("camera.params", params, allowed)
    for k, v in params.items():
        if not isinstance(v, (int, float, bool)):
            raise usage(f"camera.params.{k} must be a number or boolean")
    return CameraConfig(
        mode=mode,
        anchors=raw.get("anchors"),
        orientation=raw.get("orientation"),
        far_goal=far_goal,
        tracking=tracking,
        pitch_box_m=_num("camera", "pitch_box_m", raw.get("pitch_box_m", 2.0), 0.2, 10.0),
        pitch_length_m=_num("camera.pitch", "length_m", pitch.get("length_m", 105.0), 40.0, 130.0),
        pitch_width_m=_num("camera.pitch", "width_m", pitch.get("width_m", 68.0), 30.0, 100.0),
        pitch_status=status,
        params=dict(params) or None,
    )


@dataclass(frozen=True)
class BallConfig:
    """cv-io-v1 v1.3 optional `ball` section (T17b)."""

    enabled: bool = False
    model: str = "ball-rfdetr-n"
    op_threshold: float = 0.55
    low_conf_threshold: float = 0.35
    max_speed_px_s: float = 2500.0
    max_interp_gap: int = 6
    min_consec: int = 2
    roi_lost_frames: int = 3
    blob_assist: bool = True
    batch: Any = "auto"

    def as_dict(self) -> dict[str, Any]:
        return asdict(self)


def _parse_ball(raw: Any) -> BallConfig | None:
    if raw is None:
        return None
    if not isinstance(raw, dict):
        raise usage("config.ball must be an object")
    _check_keys("ball", raw, set(DEFAULTS["ball"]))
    b = {**DEFAULTS["ball"], **raw}
    enabled = b["enabled"]
    if not isinstance(enabled, bool):
        raise usage("ball.enabled must be true or false")
    if not isinstance(b["model"], str) or not b["model"]:
        raise usage("ball.model must be a model name from models/registry.json")
    op_thr = _num("ball", "op_threshold", b["op_threshold"], 0.0, 1.0)
    low_thr = _num("ball", "low_conf_threshold", b["low_conf_threshold"], 0.0, 1.0)
    if low_thr > op_thr:
        raise usage("ball.low_conf_threshold must not exceed ball.op_threshold")
    blob_assist = b["blob_assist"]
    if not isinstance(blob_assist, bool):
        raise usage("ball.blob_assist must be true or false")
    batch = b["batch"]
    if not (batch == "auto" or isinstance(batch, bool) or (isinstance(batch, int) and batch >= 1)):
        raise usage(f"ball.batch must be 'auto', true, false or a positive integer, got {batch!r}")
    return BallConfig(
        enabled=enabled,
        model=b["model"],
        op_threshold=op_thr,
        low_conf_threshold=low_thr,
        max_speed_px_s=_num("ball", "max_speed_px_s", b["max_speed_px_s"], 50.0, 20000.0),
        max_interp_gap=_int("ball", "max_interp_gap", b["max_interp_gap"], 0, 60),
        min_consec=_int("ball", "min_consec", b["min_consec"], 1, 30),
        roi_lost_frames=_int("ball", "roi_lost_frames", b["roi_lost_frames"], 0, 30),
        blob_assist=blob_assist,
        batch=batch,
    )


@dataclass(frozen=True)
class RunConfig:
    detector: DetectorConfig
    tracker: TrackerSettings
    pitch_polygon: list[list[float]] | None
    team_enabled: bool
    team_references: Any
    frames_start: int
    frames_end: int | None
    checkpoint_every: int
    camera: CameraConfig = CameraConfig()
    ball: BallConfig | None = None

    def as_dict(self) -> dict[str, Any]:
        """The requested config with every default filled in."""
        out: dict[str, Any] = {
            "contract": CONTRACT,
            "detector": asdict(self.detector),
            "tracker": asdict(self.tracker),
            "pitch_polygon": self.pitch_polygon,
            "team": {"enabled": self.team_enabled, "references": self.team_references},
            "frames": {"start": self.frames_start, "end": self.frames_end},
            "checkpoint_every": self.checkpoint_every,
            "camera": self.camera.as_dict(),
        }
        if self.ball is not None and self.ball.enabled:
            out["ball"] = self.ball.as_dict()
        return out


def _rgb(section: str, value: Any) -> list[int]:
    if not isinstance(value, (list, tuple)) or len(value) != 3:
        raise usage(f"{section} must be [r, g, b], got {value!r}")
    return [_int(section, "channel", v, 0, 255) for v in value]


def _parse_team_references(raw: Any) -> dict[str, Any] | None:
    """cv-io-v1 section 2 `team.references`: human-picked colours (RGB 0..255), or null to let CV cluster alone."""
    if raw is None:
        return None
    if not isinstance(raw, dict):
        raise usage("team.references must be null or an object")
    _check_keys("team.references", raw, {"a", "b", "referee"})
    out: dict[str, Any] = {"a": None, "b": None, "referee": []}
    for team in ("a", "b"):
        side = raw.get(team)
        if side is None:
            continue
        if not isinstance(side, dict):
            raise usage(f"team.references.{team} must be an object")
        _check_keys(f"team.references.{team}", side, {"kit", "goalkeeper"})
        out[team] = {
            "kit": None if side.get("kit") is None else _rgb(f"team.references.{team}.kit", side["kit"]),
            "goalkeeper": None if side.get("goalkeeper") is None else _rgb(f"team.references.{team}.goalkeeper", side["goalkeeper"]),
        }
    refs = raw.get("referee")
    if refs is not None:
        if not isinstance(refs, list):
            raise usage("team.references.referee must be null or a list of [r, g, b]")
        out["referee"] = [_rgb("team.references.referee", c) for c in refs]
    return out


def parse_config(raw: Any) -> RunConfig:
    """Validate a config.json object; any problem is a `usage` error (exit 64)."""
    if not isinstance(raw, dict):
        raise usage("config must be a JSON object")
    _check_keys("config", raw, {"contract", "detector", "tracker", "pitch_polygon", "team", "frames", "checkpoint_every", "camera", "ball"})
    if raw.get("contract") != CONTRACT:
        raise usage(f"config.contract must be {CONTRACT!r}, got {raw.get('contract')!r}")

    d_raw = raw.get("detector", {})
    if not isinstance(d_raw, dict):
        raise usage("config.detector must be an object")
    _check_keys("detector", d_raw, set(DEFAULTS["detector"]))
    d = {**DEFAULTS["detector"], **d_raw}
    if not isinstance(d["model"], str) or not d["model"]:
        raise usage("detector.model must be a model name from models/registry.json")
    if d["strategy"] not in ("tiled", "full_frame"):
        raise usage(f"detector.strategy must be 'tiled' or 'full_frame', got {d['strategy']!r}")
    tiles = d["tiles"]
    if tiles != "auto":
        if not isinstance(tiles, dict) or set(tiles) != {"rows", "cols"}:
            raise usage("detector.tiles must be 'auto' or {\"rows\": r, \"cols\": c}")
        tiles = {"rows": _int("detector.tiles", "rows", tiles["rows"], 1, 8), "cols": _int("detector.tiles", "cols", tiles["cols"], 1, 16)}
    batch = d["batch"]
    if not (batch == "auto" or isinstance(batch, bool) or (isinstance(batch, int) and batch >= 1)):
        raise usage(f"detector.batch must be 'auto', true, false or a positive integer, got {batch!r}")
    detector = DetectorConfig(
        model=d["model"],
        strategy=d["strategy"],
        tiles=tiles,
        min_score=_num("detector", "min_score", d["min_score"], 0.0, 1.0),
        batch=batch,
        detect_stride=_int("detector", "detect_stride", d["detect_stride"], 1, 30),
    )

    t_raw = raw.get("tracker", {})
    if not isinstance(t_raw, dict):
        raise usage("config.tracker must be an object")
    _check_keys("tracker", t_raw, set(DEFAULTS["tracker"]))
    t_name = t_raw.get("name", DEFAULTS["tracker"]["name"])
    # defaults < tracker v2 defaults < defaults of the selected detector (T38 phase 2b; none for older detectors) < the config
    t = {**DEFAULTS["tracker"], **(V2_RUN_DEFAULTS if t_name == "v2" else {}), **tracker_profile_for(detector.model, t_name), **t_raw}
    if t["name"] not in ("bytetrack", "botsort", "v2"):
        raise usage(f"tracker.name must be 'bytetrack', 'botsort' or 'v2', got {t['name']!r}")
    tracker = TrackerSettings(
        name=t["name"],
        op_threshold=_num("tracker", "op_threshold", t["op_threshold"], 0.0, 1.0),
        low_conf_threshold=_num("tracker", "low_conf_threshold", t["low_conf_threshold"], 0.0, 1.0),
        lost_buffer=_int("tracker", "lost_buffer", t["lost_buffer"], 0, 100000),
        min_consec=_int("tracker", "min_consec", t["min_consec"], 1, 100),
    )
    if tracker.low_conf_threshold > tracker.op_threshold:
        raise usage("tracker.low_conf_threshold must not exceed tracker.op_threshold")

    poly = raw.get("pitch_polygon", None)
    polygon: list[list[float]] | None = None
    if poly is not None:
        if not isinstance(poly, list) or len(poly) < 3:
            raise usage("pitch_polygon must be null or a list of at least 3 [x, y] points")
        polygon = []
        for pt in poly:
            if not isinstance(pt, (list, tuple)) or len(pt) != 2:
                raise usage(f"pitch_polygon point must be [x, y], got {pt!r}")
            polygon.append([_num("pitch_polygon", "x", pt[0], -1e7, 1e7), _num("pitch_polygon", "y", pt[1], -1e7, 1e7)])

    team = raw.get("team", DEFAULTS["team"])
    if not isinstance(team, dict):
        raise usage("config.team must be an object")
    _check_keys("team", team, {"enabled", "references"})
    team_enabled = team.get("enabled", False)
    if not isinstance(team_enabled, bool):
        raise usage("team.enabled must be true or false")
    team_references = _parse_team_references(team.get("references"))

    frames = raw.get("frames", DEFAULTS["frames"])
    if not isinstance(frames, dict):
        raise usage("config.frames must be an object")
    _check_keys("frames", frames, {"start", "end"})
    start = _int("frames", "start", frames.get("start", 0), 0)
    end = frames.get("end", None)
    if end is not None:
        end = _int("frames", "end", end, 0)
        if end < start:
            raise usage(f"frames.end ({end}) is before frames.start ({start})")

    camera_cfg = _parse_camera(raw.get("camera"))
    if camera_cfg.mode == "moving" and camera_cfg.tracking == "botsort_cmc" and tracker.name != "botsort":
        raise usage("camera.tracking 'botsort_cmc' needs tracker.name 'botsort'")
    ball_cfg = _parse_ball(raw.get("ball"))
    return RunConfig(
        detector=detector,
        tracker=tracker,
        pitch_polygon=polygon,
        team_enabled=team_enabled,
        team_references=team_references,
        frames_start=start,
        frames_end=end,
        checkpoint_every=_int("config", "checkpoint_every", raw.get("checkpoint_every", DEFAULTS["checkpoint_every"]), 1),
        camera=camera_cfg,
        ball=ball_cfg,
    )


@dataclass(frozen=True)
class TilePlan:
    mode: str  # "auto" or "explicit" or "full_frame"
    rows: int
    cols: int
    y_min_frac: float
    y_max_frac: float
    overlap: float
    boxes: list[tuple[int, int, int, int]]
    min_input_scale: float
    reason: str

    def as_dict(self) -> dict[str, Any]:
        out = asdict(self)
        out["boxes"] = [list(b) for b in self.boxes]
        out["min_input_scale"] = round(self.min_input_scale, 4)
        return out


def _grid(width: int, height: int, rows: int, cols: int, y0: float, y1: float, overlap: float) -> list[tuple[int, int, int, int]]:
    tiles = compute_pitch_tiles(width, height, rows=rows, cols=cols, y_min_frac=y0, y_max_frac=y1, overlap=overlap)
    return [(t.x0, t.y0, t.x1, t.y1) for t in tiles]


def _min_scale(boxes: list[tuple[int, int, int, int]], model_input: tuple[int, int]) -> float:
    in_h, in_w = model_input
    return min(min(in_w / (x1 - x0), in_h / (y1 - y0)) for x0, y0, x1, y1 in boxes)


def resolve_tiles(tiles: Any, strategy: str, width: int, height: int, model_input: tuple[int, int]) -> TilePlan:
    """Resolve `detector.tiles` for one video size; the reason text goes into the manifest."""
    if strategy == "full_frame":
        boxes = [(0, 0, width, height)]
        return TilePlan("full_frame", 1, 1, 0.0, 1.0, 0.0, boxes, _min_scale(boxes, model_input), "strategy=full_frame: whole frame")
    aspect = width / float(height)
    if tiles != "auto":
        rows, cols = int(tiles["rows"]), int(tiles["cols"])
        y0, y1 = (PANORAMA_TILES["y_min_frac"], PANORAMA_TILES["y_max_frac"]) if aspect >= PANORAMA_MIN_ASPECT else (0.0, 1.0)
        boxes = _grid(width, height, rows, cols, y0, y1, TILE_OVERLAP)
        return TilePlan(
            "explicit", rows, cols, y0, y1, TILE_OVERLAP, boxes, _min_scale(boxes, model_input),
            f"explicit {rows}x{cols} from config; band y {y0:.2f}..{y1:.2f} (aspect {aspect:.2f})",
        )
    if aspect >= PANORAMA_MIN_ASPECT:
        p = PANORAMA_TILES
        boxes = _grid(width, height, p["rows"], p["cols"], p["y_min_frac"], p["y_max_frac"], p["overlap"])
        scale = _min_scale(boxes, model_input)
        return TilePlan(
            "auto", p["rows"], p["cols"], p["y_min_frac"], p["y_max_frac"], p["overlap"], boxes, scale,
            f"aspect {aspect:.2f} >= {PANORAMA_MIN_ASPECT}: panorama rule from T03 (1x8 over the pitch band y 6%..78%, "
            f"overlap 18%, chosen on 117093 where 1x8 beat 2x5..2x7); model-input scale {scale:.2f}",
        )
    best: tuple[int, int, int] | None = None
    for rows in range(1, 5):
        for cols in range(1, 11):
            boxes = _grid(width, height, rows, cols, 0.0, 1.0, TILE_OVERLAP)
            if _min_scale(boxes, model_input) >= TARGET_MIN_INPUT_SCALE:
                key = (rows * cols, abs(cols - round(rows * aspect)), rows)
                if best is None or key < best:
                    best = key
                    choice = (rows, cols)
    if best is None:
        choice = (4, 10)
    rows, cols = choice
    boxes = _grid(width, height, rows, cols, 0.0, 1.0, TILE_OVERLAP)
    scale = _min_scale(boxes, model_input)
    est_player = 0.04 * height
    return TilePlan(
        "auto", rows, cols, 0.0, 1.0, TILE_OVERLAP, boxes, scale,
        f"aspect {aspect:.2f} < {PANORAMA_MIN_ASPECT}: smallest grid whose tiles reach the model input at scale >= "
        f"{TARGET_MIN_INPUT_SCALE} (the scale validated by T03 1x8 on the panorama, 0.82); a far-side player of about "
        f"4% of the frame height ({est_player:.0f} px, assumption, not validated on 16:9 footage) stays "
        f"~{est_player * scale:.0f} px tall at the model input; whole frame height used (no pitch band)",
    )


@dataclass(frozen=True)
class BatchPlan:
    requested: Any
    batch_size: int
    onnx_variant: str  # "static" (batch-1 ONNX) or "dynamic_batch"
    reason: str

    def as_dict(self) -> dict[str, Any]:
        return asdict(self)


def resolve_batch(batch: Any, num_regions: int, has_dynamic_variant: bool, device: str | None = None) -> BatchPlan:
    """`auto`: one inference call for all tiles of a frame when a dynamic-batch ONNX exists and the session runs on
    a GPU; tile by tile on CPU (T13 speed table: batch 8 was 2.4x slower than batch 1 on CPUExecutionProvider)."""
    if batch == "auto" and device == "cpu":
        variant = "dynamic_batch" if has_dynamic_variant else "static"
        return BatchPlan(batch, 1, variant, "auto on CPU: one call per tile (batching measured 2.4x slower on CPU in T13)")
    if batch is False:
        if has_dynamic_variant:
            return BatchPlan(batch, 1, "dynamic_batch", "batch=false: same ONNX as batch on, one call per tile")
        return BatchPlan(batch, 1, "static", "batch=false: static batch-1 ONNX, one call per tile")
    if batch == "auto":
        if has_dynamic_variant:
            return BatchPlan(batch, num_regions, "dynamic_batch", f"auto: dynamic-batch ONNX, all {num_regions} tiles of a frame in one call")
        return BatchPlan(batch, 1, "static", "auto: no dynamic-batch ONNX registered for this model, one call per tile")
    if not has_dynamic_variant:
        raise usage(f"detector.batch={batch!r} needs a dynamic-batch ONNX for this model in models/registry.json")
    size = num_regions if batch is True else min(int(batch), num_regions)
    return BatchPlan(batch, size, "dynamic_batch", f"batch={batch!r}: dynamic-batch ONNX, up to {size} tiles per call")
