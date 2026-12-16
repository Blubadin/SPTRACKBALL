"""Packet maker: sample frames, build the images a labelling agent reads, write ``packet.json`` per frame.

Why this shape (docs/plan/AI-LABELING.md): vision models cannot localise tiny objects (players ~20x50 px, ball ~8 px)
in a 4096x1080 frame, so an agent never draws boxes from scratch. It judges boxes a CV run proposed and reads
coordinates off a grid labelled in FULL-FRAME pixel units. Images per frame:

- ``overview.jpg``: whole frame downscaled, with an axis grid (context: is it a wide shot, which pitch part).
- ``zoom_<k>.jpg``: full-height vertical strips at 1:1 (or ``zoom_scale``) with a full-frame pixel grid.
- ``props_<k>.jpg``: contact sheets of numbered per-proposal crops (box expanded ~2x), with grid ticks.

All crop -> full-frame transforms are stored in ``packet.json``, so an answer is always in full-frame pixels.
Nothing here calls an AI API. Output goes under ``%SPTB_DATA_DIR%\\labels\\ai\\<clip>\\<run_id>\\`` (never in git).
"""

from __future__ import annotations

import hashlib
import json
import math
from dataclasses import asdict, dataclass, replace
from pathlib import Path
from typing import Iterator

import cv2
import numpy as np

from sptb_cv import paths
from sptb_cv.ailabel import schema
from sptb_cv.ailabel.geometry import Transform, crop_resize
from sptb_cv.ball.labels import sample_frames

_FONT = cv2.FONT_HERSHEY_SIMPLEX
_GRID_BGR = (255, 200, 0)
_BOX_BGR = (0, 255, 255)
_NICE_STEPS = (5, 10, 20, 25, 50, 100, 200, 250, 500, 1000)


@dataclass(frozen=True)
class PacketConfig:
    zoom_cols: int = 4
    zoom_rows: int = 1
    zoom_overlap: int = 64  # full-frame px shared by neighbouring strips
    zoom_scale: float = 1.0
    overview_width: int = 1560  # long edge <= 1568 px: the vision API does not downscale it
    cell_w: int = 160
    cell_h: int = 240
    sheet_cols: int = 6
    sheet_rows: int = 2
    expand: float = 2.0  # proposal crop = box expanded by this factor
    jpeg_quality: int = 92


def scratch_config() -> PacketConfig:
    """Arm "scratch" (no CV proposals, the agent draws every person): smaller, magnified zoom tiles.

    Tiles are sized so no image exceeds 1568 px on its long edge (the vision API would downscale larger ones, which
    would defeat the magnification).
    """
    return PacketConfig(zoom_cols=4, zoom_rows=2, zoom_scale=1.4)  # 1088 * 1.4 = 1523 px wide, below 1568


def default_packet_dir(clip: str, run_id: str) -> Path:
    """``%SPTB_DATA_DIR%\\labels\\ai\\<clip>\\<run_id>`` (absolute)."""
    return paths.get_data_dir() / "labels" / "ai" / clip / run_id


def default_video_path(clip: str) -> Path:
    return paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips" / f"{clip}.mp4"


def pick_frames(n_frames: int, n: int, seed: int, lo_frac: float, hi_frac: float) -> list[int]:
    """Stratified deterministic sample (``ball.labels.sample_frames``) over ``[lo, hi)`` of the clip."""
    if not (0.0 <= lo_frac < hi_frac <= 1.0):
        raise ValueError(f"need 0 <= lo < hi <= 1, got {lo_frac}, {hi_frac}")
    lo = int(math.floor(n_frames * lo_frac))
    hi = int(math.floor(n_frames * hi_frac))
    if hi <= lo:
        raise ValueError(f"empty frame range [{lo}, {hi}) for {n_frames} frames")
    return [lo + f for f in sample_frames(hi - lo, n, seed)]


def read_frames(video: Path | str, wanted: list[int]) -> Iterator[tuple[int, np.ndarray]]:
    """Yield ``(index, BGR frame)`` for the sorted 0-based indices in ``wanted`` by sequential decoding (OpenCV).

    Sequential ``grab`` is used instead of seeking because seeking is not frame-exact on long-GOP H.264.
    """
    cap = cv2.VideoCapture(str(video))
    if not cap.isOpened():
        raise RuntimeError(f"cannot open video {video}")
    try:
        idx = -1
        for target in wanted:
            while idx < target:
                if not cap.grab():
                    raise RuntimeError(f"video {video} ended at frame {idx + 1} before wanted frame {target}")
                idx += 1
            ok, frame = cap.retrieve()
            if not ok or frame is None:
                raise RuntimeError(f"cannot decode frame {target} of {video}")
            yield target, frame
    finally:
        cap.release()


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


# ----------------------------------------------------------------------------------------------- CV proposals
def load_cv_detections(
    run_dir: Path | str,
    frames: list[int],
    min_score: float,
    frame_size: tuple[int, int] | None = None,
    video_sha256: str | None = None,
) -> dict[int, list[dict]]:
    """Read ``detections`` of an ``sptb_cv run`` output (cv-io-v1 section 6) for the given frames.

    A frame outside ``manifest.frames_done`` is UNKNOWN for the run (never "no detections"): raises ValueError.
    Boxes are numbered 0.. in order of (x1, y1) so the numbering is stable. When ``video_sha256`` is given the run
    manifest's ``video.video_id`` (sha256 of the video file, cv-io-v1 section 7) must equal it: proposals of another
    clip are refused, not silently drawn on the wrong frames.
    """
    import pyarrow.parquet as pq

    run = Path(run_dir)
    manifest = json.loads((run / "manifest.json").read_text(encoding="utf-8"))
    done = manifest.get("frames_done") or {}
    start, end = done.get("start"), done.get("end")
    if start is None or end is None:
        raise ValueError(f"{run}: manifest has no frames_done")
    outside = [f for f in frames if not (start <= f <= end)]
    if outside:
        raise ValueError(f"{run}: frames {outside[:5]} are outside frames_done [{start}, {end}] (UNKNOWN, not empty)")
    vid = manifest.get("video") or {}
    if frame_size is not None and (vid.get("width"), vid.get("height")) != tuple(frame_size):
        raise ValueError(
            f"{run}: video size {vid.get('width')}x{vid.get('height')} differs from the packet frame size {frame_size}"
        )
    if video_sha256 is not None and vid.get("video_id") != video_sha256:
        raise ValueError(
            f"{run}: manifest video_id {vid.get('video_id')!r} is not the sha256 of this video ({video_sha256}); "
            "the run belongs to another file"
        )
    out: dict[int, list[dict]] = {f: [] for f in frames}
    wanted = np.asarray(sorted(frames), dtype=np.int64)
    for part in manifest["parts"].get("detections", []):
        tbl = pq.read_table(run / "detections" / part, columns=["frame", "x1", "y1", "x2", "y2", "score"])
        cols = {c: tbl.column(c).to_numpy() for c in tbl.column_names}
        sel = np.isin(cols["frame"], wanted) & (cols["score"] >= min_score)
        for i in np.nonzero(sel)[0]:
            out[int(cols["frame"][i])].append(
                {k: float(cols[k][i]) for k in ("x1", "y1", "x2", "y2", "score")}
            )
    for f, rows in out.items():
        rows.sort(key=lambda r: (r["x1"], r["y1"], r["x2"], r["y2"]))
        for i, r in enumerate(rows):
            r["id"] = i
            out[f][i] = {"id": i, **{k: r[k] for k in ("x1", "y1", "x2", "y2", "score")}}
    return out


# ----------------------------------------------------------------------------------------------- drawing
def _text(img: np.ndarray, s: str, org: tuple[int, int], scale: float = 0.4, color=(255, 255, 255)) -> None:
    cv2.putText(img, s, org, _FONT, scale, (0, 0, 0), 3, cv2.LINE_AA)
    cv2.putText(img, s, org, _FONT, scale, color, 1, cv2.LINE_AA)


def nice_step(scale: float, min_px: float = 60.0) -> int:
    """Smallest round full-frame step whose grid lines are at least ``min_px`` apart in the image."""
    for s in _NICE_STEPS:
        if s * scale >= min_px:
            return s
    return _NICE_STEPS[-1]


def draw_grid(img: np.ndarray, tf: Transform, step: int | None = None, font: float = 0.4) -> int:
    """Draw a semi-transparent grid inside the crop region of ``img``; labels are FULL-FRAME pixel values.

    X labels sit on the top edge, Y labels on the left edge of the region. Returns the step used.
    """
    step = step or nice_step(min(tf.sx, tf.sy))
    x_lo, x_hi = tf.x0, tf.x0 + tf.out_w / tf.sx
    y_lo, y_hi = tf.y0, tf.y0 + tf.out_h / tf.sy
    xs = [x for x in np.arange(math.ceil(x_lo / step) * step, x_hi + 1e-9, step)]
    ys = [y for y in np.arange(math.ceil(y_lo / step) * step, y_hi + 1e-9, step)]
    ovl = img.copy()
    x_end, y_end = tf.out_x + tf.out_w - 1, tf.out_y + tf.out_h - 1
    for x in xs:
        u = int(round(tf.to_crop(float(x), 0.0)[0]))
        if tf.out_x <= u <= x_end:
            cv2.line(ovl, (u, tf.out_y), (u, y_end), _GRID_BGR, 1)
    for y in ys:
        v = int(round(tf.to_crop(0.0, float(y))[1]))
        if tf.out_y <= v <= y_end:
            cv2.line(ovl, (tf.out_x, v), (x_end, v), _GRID_BGR, 1)
    img[:] = cv2.addWeighted(ovl, 0.3, img, 0.7, 0)
    for x in xs:
        u = int(round(tf.to_crop(float(x), 0.0)[0]))
        if tf.out_x + 2 <= u <= x_end - 12:
            _text(img, str(int(x)), (u + 2, tf.out_y + 11), font)
    for y in ys:
        v = int(round(tf.to_crop(0.0, float(y))[1]))
        if tf.out_y + 14 <= v <= y_end:
            _text(img, str(int(y)), (tf.out_x + 2, v - 2), font)
    return step


def _draw_boxes(img: np.ndarray, tf: Transform, proposals: list[dict], numbers: bool, font: float = 0.4) -> None:
    for p in proposals:
        u1, v1 = tf.to_crop(p["x1"], p["y1"])
        u2, v2 = tf.to_crop(p["x2"], p["y2"])
        if u2 < tf.out_x or v2 < tf.out_y or u1 > tf.out_x + tf.out_w or v1 > tf.out_y + tf.out_h:
            continue
        cv2.rectangle(img, (int(round(u1)), int(round(v1))), (int(round(u2)), int(round(v2))), _BOX_BGR, 1)
        if numbers:
            _text(img, str(p["id"]), (int(round(u1)), max(tf.out_y + 22, int(round(v1)) - 3)), font, _BOX_BGR)


def _encode(img: np.ndarray, quality: int) -> bytes:
    ok, buf = cv2.imencode(".jpg", img, [cv2.IMWRITE_JPEG_QUALITY, quality])
    if not ok:
        raise RuntimeError("JPEG encoding failed")
    return buf.tobytes()


def proposal_region(p: dict, frame_w: int, frame_h: int, cfg: PacketConfig) -> tuple[int, int, int, int]:
    """Integer crop region around a proposal: box expanded ``cfg.expand`` times, cell aspect, clamped to the frame."""
    bw, bh = max(1.0, p["x2"] - p["x1"]), max(1.0, p["y2"] - p["y1"])
    aspect = cfg.cell_w / cfg.cell_h
    rh = max(cfg.expand * bh, 96.0)
    rw = rh * aspect
    if rw < cfg.expand * bw:
        rw = cfg.expand * bw
        rh = rw / aspect
    rw, rh = min(rw, float(frame_w)), min(rh, float(frame_h))
    cx, cy = (p["x1"] + p["x2"]) / 2.0, (p["y1"] + p["y2"]) / 2.0
    x0 = min(max(0.0, cx - rw / 2.0), frame_w - rw)
    y0 = min(max(0.0, cy - rh / 2.0), frame_h - rh)
    return int(math.floor(x0)), int(math.floor(y0)), int(math.ceil(x0 + rw)), int(math.ceil(y0 + rh))


def _proposal_cell(frame: np.ndarray, p: dict, cfg: PacketConfig) -> tuple[np.ndarray, Transform]:
    """One ``cell_w x cell_h`` tile (gray background) with the proposal crop, its box, grid ticks and its number."""
    h, w = frame.shape[:2]
    x0, y0, x1, y1 = proposal_region(p, w, h, cfg)
    scale = min(cfg.cell_w / (x1 - x0), cfg.cell_h / (y1 - y0))
    crop, tf = crop_resize(frame, x0, y0, x1, y1, scale)
    cell = np.full((cfg.cell_h, cfg.cell_w, 3), 40, np.uint8)
    ch, cw = crop.shape[:2]
    cell[:ch, :cw] = crop
    _draw_boxes(cell, tf, [p], numbers=False)
    draw_grid(cell, tf, font=0.28)
    cv2.rectangle(cell, (0, cfg.cell_h - 15), (30, cfg.cell_h - 1), (0, 0, 0), -1)
    _text(cell, str(p["id"]), (2, cfg.cell_h - 3), 0.45, _BOX_BGR)
    cv2.rectangle(cell, (0, 0), (cfg.cell_w - 1, cfg.cell_h - 1), (120, 120, 120), 1)
    return cell, tf


def _zoom_regions(w: int, h: int, cfg: PacketConfig) -> list[tuple[int, int, int, int]]:
    out = []
    bw, bh = w / cfg.zoom_cols, h / cfg.zoom_rows
    half = cfg.zoom_overlap / 2.0
    for r in range(cfg.zoom_rows):
        for c in range(cfg.zoom_cols):
            out.append((
                int(round(max(0.0, c * bw - half))), int(round(max(0.0, r * bh - half))),
                int(round(min(float(w), (c + 1) * bw + half))), int(round(min(float(h), (r + 1) * bh + half))),
            ))
    return out


# ----------------------------------------------------------------------------------------------- packet
def build_packet(
    frame: np.ndarray,
    frame_idx: int,
    clip: str,
    run_id: str,
    frame_dir: Path | str,
    proposals: list[dict],
    cfg: PacketConfig,
    video_info: dict,
    proposal_source: dict | None = None,
    team_hint: dict | None = None,
    arm: str = "adjudicate",
) -> dict:
    """Write the images and ``packet.json`` for one frame into ``frame_dir`` and return the packet dict."""
    fdir = Path(frame_dir).resolve()
    fdir.mkdir(parents=True, exist_ok=True)
    h, w = frame.shape[:2]
    images: list[dict] = []

    def add(img_id: str, kind: str, img: np.ndarray, regions: list[dict]) -> None:
        data = _encode(img, cfg.jpeg_quality)
        path = fdir / f"{img_id}.jpg"
        path.write_bytes(data)
        images.append({
            "id": img_id, "kind": kind, "file": path.name, "path": str(path),
            "sha256": hashlib.sha256(data).hexdigest(), "bytes": len(data),
            "width": int(img.shape[1]), "height": int(img.shape[0]), "regions": regions,
        })

    # overview
    ov, tf = crop_resize(frame, 0, 0, w, h, min(1.0, cfg.overview_width / w))
    draw_grid(ov, tf)
    _draw_boxes(ov, tf, proposals, numbers=False)
    add("overview", "overview", ov, [{"proposal_id": None, "transform": tf.as_dict()}])

    # zoom strips
    for k, (x0, y0, x1, y1) in enumerate(_zoom_regions(w, h, cfg)):
        img, tf = crop_resize(frame, x0, y0, x1, y1, cfg.zoom_scale)
        draw_grid(img, tf)
        _draw_boxes(img, tf, proposals, numbers=True)
        add(f"zoom_{k}", "zoom", img, [{"proposal_id": None, "transform": tf.as_dict()}])

    # proposal contact sheets
    per_sheet = cfg.sheet_cols * cfg.sheet_rows
    for k in range(0, len(proposals), per_sheet):
        chunk = proposals[k : k + per_sheet]
        rows = math.ceil(len(chunk) / cfg.sheet_cols)
        sheet = np.full((rows * cfg.cell_h, cfg.sheet_cols * cfg.cell_w, 3), 20, np.uint8)
        regions = []
        for j, p in enumerate(chunk):
            cell, tf = _proposal_cell(frame, p, cfg)
            cx, cy = (j % cfg.sheet_cols) * cfg.cell_w, (j // cfg.sheet_cols) * cfg.cell_h
            sheet[cy : cy + cfg.cell_h, cx : cx + cfg.cell_w] = cell
            regions.append({"proposal_id": p["id"], "transform": replace(tf, out_x=cx, out_y=cy).as_dict()})
        add(f"props_{k // per_sheet}", "proposals", sheet, regions)

    packet = {
        "schema": schema.PACKET_SCHEMA,
        "clip": clip,
        "run_id": run_id,
        "frame": int(frame_idx),
        "frame_width": int(w),
        "frame_height": int(h),
        "image_sha256": hashlib.sha256(np.ascontiguousarray(frame).tobytes()).hexdigest(),  # decoded pixels
        "image_width": int(w),
        "image_height": int(h),
        "arm": arm,
        "video_name": video_info.get("name"),
        "video_sha256": video_info.get("sha256"),
        "config": asdict(cfg),
        "proposal_source": proposal_source or {"type": "none"},
        "proposals": [
            {"id": int(p["id"]), "x1": float(p["x1"]), "y1": float(p["y1"]), "x2": float(p["x2"]),
             "y2": float(p["y2"]), "score": p.get("score")}
            for p in proposals
        ],
        "images": images,
        "landmark_names": list(schema.LANDMARK_NAMES),
        "task": {
            "prompt_file": schema.PROMPT_FILE,
            "prompt_version": schema.PROMPT_VERSION,
            "answer_schema": schema.ANSWER_SCHEMA,
            "team_hint": team_hint,
            "instructions": (
                ("Arm adjudicate: judge every numbered proposal and add missed people in `missed`. "
                 if arm == "adjudicate" else
                 "Arm scratch: there are NO proposals; list every person you can see in `missed`. ")
                + "Report the ball and visible pitch landmarks, echo image_sha256/image_width/image_height, set "
                "`status` (done | skip_unusable) and a `confidence` (high | low) on every box, and write answer.json "
                "at `answer_path`. All coordinates are FULL-FRAME pixels (the grid labels), never crop pixels. "
                "Say `unknown` when unsure."
            ),
        },
        "answer_path": str(fdir / "answer.json"),
    }
    packet["packet_hash"] = schema.compute_packet_hash(packet)
    (fdir / "packet.json").write_text(json.dumps(packet, indent=1, ensure_ascii=True), encoding="utf-8")
    return packet


def make_packets(
    *,
    video: Path | str | None = None,
    clip: str,
    n: int,
    seed: int,
    run_id: str | None = None,
    lo_frac: float = 0.0,
    hi_frac: float = 1.0,
    out_dir: Path | str | None = None,
    detections_run: Path | str | None = None,
    min_score: float = 0.3,
    team_a: str | None = None,
    team_b: str | None = None,
    cfg: PacketConfig | None = None,
    arm: str = "adjudicate",
) -> dict:
    """Sample ``n`` frames from ``[lo_frac, hi_frac)`` of the clip and write one packet per frame. Returns a summary."""
    if arm not in schema.ARMS:
        raise ValueError(f"arm must be one of {list(schema.ARMS)}")
    if arm == "adjudicate" and not detections_run:
        raise ValueError("arm 'adjudicate' needs --detections-run (CV proposals to judge); use arm 'scratch' without")
    if arm == "scratch" and detections_run:
        raise ValueError("arm 'scratch' must not get CV proposals (the agent draws every person itself)")
    cfg = cfg or (scratch_config() if arm == "scratch" else PacketConfig())
    video = Path(video) if video else default_video_path(clip)
    if not video.is_file():
        raise FileNotFoundError(f"video not found: {video}")
    run_id = run_id or f"{arm}_s{seed}_n{n}"
    root = Path(out_dir).resolve() if out_dir else default_packet_dir(clip, run_id).resolve()

    cap = cv2.VideoCapture(str(video))
    if not cap.isOpened():
        raise RuntimeError(f"cannot open video {video}")
    n_frames = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    width, height = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    cap.release()

    frames = pick_frames(n_frames, n, seed, lo_frac, hi_frac)
    video_info = {"name": video.name, "sha256": _sha256_file(video)}
    if detections_run:
        det = load_cv_detections(detections_run, frames, min_score, frame_size=(width, height),
                                 video_sha256=video_info["sha256"])
        source = {"type": "cv_run", "dir": str(Path(detections_run).resolve()), "min_score": min_score}
    else:
        det, source = {}, {"type": "none"}
    hint = {"A": team_a, "B": team_b} if (team_a or team_b) else None

    root.mkdir(parents=True, exist_ok=True)
    total_bytes = n_images = 0
    per_frame = []
    for f, frame in read_frames(video, frames):
        pk = build_packet(frame, f, clip, run_id, root / f"f{f:06d}", det.get(f, []), cfg, video_info, source, hint, arm)
        n_images += len(pk["images"])
        total_bytes += sum(im["bytes"] for im in pk["images"]) + (root / f"f{f:06d}" / "packet.json").stat().st_size
        per_frame.append({"frame": f, "n_images": len(pk["images"]), "n_proposals": len(pk["proposals"]),
                          "packet_hash": pk["packet_hash"]})

    index = {
        "schema": "ailabel-index-v1", "clip": clip, "run_id": run_id, "video_name": video.name,
        "video_sha256": video_info["sha256"], "video_frames": n_frames, "frame_width": width, "frame_height": height,
        "arm": arm, "seed": seed, "n_requested": n, "range_frac": [lo_frac, hi_frac], "frames": frames,
        "proposal_source": source, "config": asdict(cfg), "per_frame": per_frame,
    }
    (root / "index.json").write_text(json.dumps(index, indent=1), encoding="utf-8")
    return {
        "out_dir": str(root), "clip": clip, "run_id": run_id, "arm": arm, "n_packets": len(frames), "frames": frames,
        "n_images": n_images, "total_bytes": total_bytes, "n_proposals_total": sum(p["n_proposals"] for p in per_frame),
        "proposal_source": source,
    }
