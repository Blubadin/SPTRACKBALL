"""Cache full-frame and tiled ONNX person detections to Parquet for T03 clips."""

from __future__ import annotations

import argparse
import queue
import subprocess
import sys
import tempfile
import threading
import time
from pathlib import Path
from typing import Any

import cv2
import numpy as np
import torch
from rfdetr import RFDETRMedium, RFDETRNano, RFDETRSmall

from sptb_cv import models, paths, runtime
from sptb_cv.detect.cache import get_cache_path, save_detections_parquet
from sptb_cv.detect.onnx_detector import (
    DETECTOR_SPECS,
    decode_rfdetr,
    decode_yolox,
    preprocess_rfdetr,
    preprocess_yolox,
)
from sptb_cv.detect.tiling import TileBox, compute_pitch_tiles, nms_xyxy
from sptb_cv.detect.yolox_export import build_yolox
from sptb_cv.eval.mot_io import read_video_metadata

_IMAGENET_MEAN = np.array([0.485, 0.456, 0.406], dtype=np.float32)
_IMAGENET_STD = np.array([0.229, 0.224, 0.225], dtype=np.float32)
_RFDETR_CLASSES = {
    "rf-detr-n": RFDETRNano,
    "rf-detr-s": RFDETRSmall,
    "rf-detr-m": RFDETRMedium,
}


def _create_cuda_session(onnx_path: Path) -> Any:
    ort = runtime.import_onnxruntime()
    so = ort.SessionOptions()
    so.add_session_config_entry("session.intra_op.allow_spinning", "0")
    so.add_session_config_entry("session.inter_op.allow_spinning", "0")
    providers: list[Any] = [
        (
            "CUDAExecutionProvider",
            {
                "device_id": 0,
                "arena_extend_strategy": "kSameAsRequested",
            },
        ),
        "CPUExecutionProvider",
    ]
    return ort.InferenceSession(str(onnx_path), sess_options=so, providers=providers)


def _export_batched_session(model_name: str, temp_dir: Path) -> Any:
    """Create a dynamic-batch CUDA session from the verified source weights for fast tiled caching."""
    spec = DETECTOR_SPECS[model_name]
    src_pth = models.ensure_source(model_name)
    out_onnx = temp_dir / f"{model_name}_dyn.onnx"
    if spec.family == "rfdetr":
        cls = _RFDETR_CLASSES[model_name]
        m = cls(pretrain_weights=str(src_pth), device="cpu")
        exported = m.export(
            output_dir=str(temp_dir),
            output_name=f"{model_name}_dyn",
            opset_version=17,
            dynamic_batch=True,
            format="onnx",
            verbose=False,
        )
        del m
        return _create_cuda_session(Path(exported))

    ym = build_yolox(model_name, src_pth)  # type: ignore[arg-type]
    dummy = torch.zeros(1, 3, spec.input_height, spec.input_width, dtype=torch.float32)
    torch.onnx.export(
        ym,
        (dummy,),
        str(out_onnx),
        input_names=["images"],
        output_names=["output"],
        dynamic_axes={"images": {0: "batch"}, "output": {0: "batch"}},
        opset_version=11,
        export_params=True,
        do_constant_folding=True,
        dynamo=False,
    )
    del ym
    return _create_cuda_session(out_onnx)


def _prepare_batch(
    frame_bgr: np.ndarray,
    model_name: str,
    strategy: str,
    tiles: list[TileBox] | None,
) -> tuple[np.ndarray, list[tuple[int, int, int, int, float]]]:
    """Prepare `(B, 3, H, W)` tensor and per-tile `(x0, y0, w, h, ratio)` mapping."""
    spec = DETECTOR_SPECS[model_name]
    h, w = frame_bgr.shape[:2]
    regions = (
        [(0, 0, w, h)]
        if strategy == "full_frame"
        else [(t.x0, t.y0, t.x1, t.y1) for t in (tiles or [])]
    )
    batch = np.empty(
        (len(regions), 3, spec.input_height, spec.input_width), dtype=np.float32
    )
    meta_list: list[tuple[int, int, int, int, float]] = []

    if spec.family == "rfdetr":
        rgb = cv2.cvtColor(frame_bgr, cv2.COLOR_BGR2RGB)
        for i, (x0, y0, x1, y1) in enumerate(regions):
            crop = rgb[y0:y1, x0:x1]
            resized = cv2.resize(
                crop, (spec.input_width, spec.input_height), interpolation=cv2.INTER_LINEAR
            )
            norm = (resized.astype(np.float32) / 255.0 - _IMAGENET_MEAN) / _IMAGENET_STD
            batch[i] = norm.transpose(2, 0, 1)
            meta_list.append((x0, y0, x1 - x0, y1 - y0, 1.0))
    else:
        for i, (x0, y0, x1, y1) in enumerate(regions):
            crop = frame_bgr[y0:y1, x0:x1]
            t, ratio = preprocess_yolox(crop, spec.input_height, spec.input_width)
            batch[i] = t[0]
            meta_list.append((x0, y0, x1 - x0, y1 - y0, ratio))
    return batch, meta_list


def cache_clip_model(
    clip_id: str,
    model_name: str,
    strategy: str,
    session: Any,
    min_score: float = 0.05,
    nms_iou: float = 0.50,
    yolox_nms_iou: float = 0.45,
    tile_rows: int = 1,
    tile_cols: int = 8,
    tile_overlap: float = 0.18,
    overwrite: bool = False,
) -> Path:
    """Run pipelined video decode + GPU ONNX inference and save Parquet cache."""
    out_path = get_cache_path(clip_id, model_name, strategy)
    if out_path.is_file() and not overwrite:
        print(f"[SKIP] Exists: {out_path}", flush=True)
        return out_path

    mot_dir = paths.get_data_dir() / "soccertrack-v2" / "mot"
    video_path = mot_dir / "clips" / f"{clip_id}.mp4"
    meta = read_video_metadata(video_path)
    tiles = (
        compute_pitch_tiles(
            meta.width,
            meta.height,
            rows=tile_rows,
            cols=tile_cols,
            overlap=tile_overlap,
        )
        if strategy == "tiled"
        else None
    )

    spec = DETECTOR_SPECS[model_name]
    input_name = session.get_inputs()[0].name
    output_names = [o.name for o in session.get_outputs()]

    work_q: queue.Queue[tuple[int, np.ndarray, list[tuple[int, int, int, int, float]]] | None] = (
        queue.Queue(maxsize=4)
    )
    err_holder: list[BaseException] = []

    def _producer() -> None:
        cap = cv2.VideoCapture(str(meta.path))
        if not cap.isOpened():
            err_holder.append(RuntimeError(f"Failed to open {meta.path}"))
            work_q.put(None)
            return
        try:
            for f_idx in range(meta.frame_count):
                ok, frame_bgr = cap.read()
                if not ok:
                    break
                batch, rmeta = _prepare_batch(frame_bgr, model_name, strategy, tiles)
                work_q.put((f_idx, batch, rmeta))
        except BaseException as exc:
            err_holder.append(exc)
        finally:
            cap.release()
            work_q.put(None)

    t_start = time.perf_counter()
    worker = threading.Thread(target=_producer, daemon=True)
    worker.start()

    det_by_frame: dict[int, tuple[np.ndarray, np.ndarray]] = {}
    processed = 0
    max_sub_batch = 4 if (strategy == "tiled" and model_name in {"yolox-s", "yolox-m"}) else 8
    while True:
        item = work_q.get()
        if item is None:
            break
        f_idx, batch, rmeta = item
        if len(batch) <= max_sub_batch:
            outputs = session.run(None, {input_name: batch})
        else:
            chunks = [
                session.run(None, {input_name: batch[s : s + max_sub_batch]})
                for s in range(0, len(batch), max_sub_batch)
            ]
            outputs = [
                np.concatenate([c[k] for c in chunks], axis=0)
                for k in range(len(chunks[0]))
            ]
        out_map = dict(zip(output_names, outputs))

        all_boxes: list[np.ndarray] = []
        all_scores: list[np.ndarray] = []

        if spec.family == "rfdetr":
            boxes_b = out_map.get("dets", outputs[0])
            logits_b = out_map.get("labels", outputs[1])
            for i, (x0, y0, cw, ch, _) in enumerate(rmeta):
                tb, ts = decode_rfdetr(
                    boxes_b[i],
                    logits_b[i],
                    orig_w=cw,
                    orig_h=ch,
                    score_threshold=min_score,
                    person_class_id=spec.person_class_id,
                )
                if len(tb) > 0:
                    tb[:, [0, 2]] += float(x0)
                    tb[:, [1, 3]] += float(y0)
                    all_boxes.append(tb)
                    all_scores.append(ts)
        else:
            preds_b = outputs[0]
            for i, (x0, y0, cw, ch, ratio) in enumerate(rmeta):
                tb, ts = decode_yolox(
                    preds_b[i],
                    ratio=ratio,
                    orig_w=cw,
                    orig_h=ch,
                    score_threshold=min_score,
                    nms_iou=yolox_nms_iou,
                    person_class_id=spec.person_class_id,
                )
                if len(tb) > 0:
                    tb[:, [0, 2]] += float(x0)
                    tb[:, [1, 3]] += float(y0)
                    all_boxes.append(tb)
                    all_scores.append(ts)

        if all_boxes:
            fb, fs = nms_xyxy(
                np.vstack(all_boxes), np.concatenate(all_scores), iou_threshold=nms_iou
            )
            det_by_frame[f_idx] = (fb, fs)
        else:
            det_by_frame[f_idx] = (
                np.empty((0, 4), dtype=np.float64),
                np.empty((0,), dtype=np.float64),
            )

        processed += 1
        if processed % 1000 == 0 or processed == meta.frame_count:
            elapsed = time.perf_counter() - t_start
            fps_now = processed / max(elapsed, 1e-6)
            print(
                f"  [{clip_id} | {model_name} | {strategy}] {processed}/{meta.frame_count} "
                f"({elapsed:.1f}s, {fps_now:.1f} fps)",
                flush=True,
            )

    worker.join()
    if err_holder:
        raise err_holder[0]

    reg_entry = models.load_registry()[model_name]
    cache_meta = {
        "clip_id": clip_id,
        "model_name": model_name,
        "strategy": strategy,
        "width": meta.width,
        "height": meta.height,
        "fps": meta.fps,
        "frame_count": meta.frame_count,
        "frames_processed": processed,
        "min_score": min_score,
        "nms_iou": nms_iou,
        "tile_rows": tile_rows if strategy == "tiled" else 0,
        "tile_cols": tile_cols if strategy == "tiled" else 0,
        "tile_overlap": tile_overlap if strategy == "tiled" else 0.0,
        "source_sha256": reg_entry.get("source_sha256"),
        "onnx_sha256_local": reg_entry.get("onnx_sha256_local"),
    }
    save_detections_parquet(
        out_path,
        det_by_frame,
        metadata=cache_meta,
        person_class_id=spec.person_class_id,
    )
    return out_path


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Cache T03 ONNX detections to Parquet.")
    parser.add_argument(
        "--clips",
        nargs="+",
        default=["117093", "118578", "132877"],
    )
    parser.add_argument(
        "--models",
        nargs="+",
        default=["rf-detr-n", "rf-detr-s", "rf-detr-m", "yolox-s", "yolox-m"],
    )
    parser.add_argument(
        "--strategies",
        nargs="+",
        default=["full_frame", "tiled"],
        choices=["full_frame", "tiled"],
    )
    parser.add_argument("--overwrite", action="store_true")
    parser.add_argument("--in-process", action="store_true")
    args = parser.parse_args(argv)

    # Isolate each model in a fresh subprocess so CUDA/ORT arena memory is completely reclaimed.
    if not args.in_process and (len(args.models) > 1 or len(args.strategies) > 1):
        for model_name in args.models:
            for strategy in args.strategies:
                cmd = [
                    sys.executable,
                    str(Path(__file__).resolve()),
                    "--clips",
                    *args.clips,
                    "--models",
                    model_name,
                    "--strategies",
                    strategy,
                    "--in-process",
                ]
                if args.overwrite:
                    cmd.append("--overwrite")
                rc = subprocess.run(cmd, check=False).returncode
                if rc != 0:
                    return rc
        return 0

    with tempfile.TemporaryDirectory(prefix="sptb_dyn_onnx_") as td:
        temp_dir = Path(td)
        for model_name in args.models:
            if "full_frame" in args.strategies:
                needed_ff = [
                    cid
                    for cid in args.clips
                    if args.overwrite or not get_cache_path(cid, model_name, "full_frame").is_file()
                ]
                if needed_ff:
                    sess_ff = models.load_onnx(model_name, device="cuda")
                    for cid in needed_ff:
                        cache_clip_model(
                            cid,
                            model_name,
                            "full_frame",
                            session=sess_ff,
                            overwrite=args.overwrite,
                        )
                    del sess_ff
                    torch.cuda.empty_cache()
                else:
                    for cid in args.clips:
                        print(f"[SKIP] Exists: {get_cache_path(cid, model_name, 'full_frame')}", flush=True)

            if "tiled" in args.strategies:
                # Check if any clip actually needs tiled caching
                needed = [
                    cid
                    for cid in args.clips
                    if args.overwrite or not get_cache_path(cid, model_name, "tiled").is_file()
                ]
                if needed:
                    sess_dyn = _export_batched_session(model_name, temp_dir)
                    for cid in needed:
                        cache_clip_model(
                            cid,
                            model_name,
                            "tiled",
                            session=sess_dyn,
                            overwrite=args.overwrite,
                        )
                    del sess_dyn
                    torch.cuda.empty_cache()
                else:
                    for cid in args.clips:
                        print(f"[SKIP] Exists: {get_cache_path(cid, model_name, 'tiled')}", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
