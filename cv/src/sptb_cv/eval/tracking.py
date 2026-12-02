"""Tracking evaluation via TrackEval MotChallenge2DBox (HOTA, DetA, AssA, IDF1, IDsw)."""

from __future__ import annotations

import contextlib
import io
import tempfile
from dataclasses import dataclass
from pathlib import Path

import numpy as np

# Patch removed NumPy 1.x aliases only when missing before importing TrackEval;
# never overwrite existing attributes such as np.bool in NumPy 2.x (needed by numpy.ma).
if not hasattr(np, "float"):
    np.float = float  # type: ignore[attr-defined]
if not hasattr(np, "int"):
    np.int = int  # type: ignore[attr-defined]
if not hasattr(np, "bool"):
    np.bool = bool  # type: ignore[attr-defined]

import trackeval  # noqa: E402

from sptb_cv.eval.mot_io import xyxy_to_xywh  # noqa: E402


@dataclass(frozen=True)
class TrackingMetrics:
    """Multi-object tracking metrics produced by TrackEval."""

    hota: float
    deta: float
    assa: float
    idf1: float
    idsw: int
    mota: float
    clr_tp: int
    clr_fp: int
    clr_fn: int
    num_gt_dets: int
    num_pred_dets: int


def _write_seqinfo_ini(
    path: Path,
    seq_name: str,
    num_frames: int,
    width: int,
    height: int,
    fps: float,
) -> None:
    content = (
        "[Sequence]\n"
        f"name={seq_name}\n"
        "imDir=img1\n"
        f"frameRate={fps:g}\n"
        f"seqLength={int(num_frames)}\n"
        f"imWidth={int(width)}\n"
        f"imHeight={int(height)}\n"
        "imExt=.jpg\n"
    )
    path.write_text(content, encoding="utf-8")


def _write_mot_gt(
    path: Path,
    gt_tracks: dict[int, tuple[np.ndarray, np.ndarray]],
    num_frames: int,
) -> None:
    lines: list[str] = []
    for frame_idx in sorted(gt_tracks):
        if frame_idx < 0 or frame_idx >= num_frames:
            raise ValueError(
                f"GT frame_idx {frame_idx} out of range [0, {num_frames - 1}]"
            )
        ids, boxes_xyxy = gt_tracks[frame_idx]
        if len(ids) == 0:
            continue
        boxes_xywh = xyxy_to_xywh(boxes_xyxy)
        frame_1 = frame_idx + 1
        for tid, (x, y, w, h) in zip(ids.tolist(), boxes_xywh.tolist()):
            # MOTChallenge GT requires conf=1 (zero_marked), class=1 (pedestrian), visibility=1
            lines.append(f"{frame_1},{int(tid)},{x:.4f},{y:.4f},{w:.4f},{h:.4f},1,1,1")
    path.write_text("\n".join(lines) + ("\n" if lines else ""), encoding="utf-8")


def _write_mot_preds(
    path: Path,
    pred_tracks: dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]],
    num_frames: int,
) -> None:
    lines: list[str] = []
    for frame_idx in sorted(pred_tracks):
        if frame_idx < 0 or frame_idx >= num_frames:
            raise ValueError(
                f"Prediction frame_idx {frame_idx} out of range [0, {num_frames - 1}]"
            )
        ids, boxes_xyxy, scores = pred_tracks[frame_idx]
        if len(ids) == 0:
            continue
        boxes_xywh = xyxy_to_xywh(boxes_xyxy)
        frame_1 = frame_idx + 1
        for tid, (x, y, w, h), score in zip(
            ids.tolist(), boxes_xywh.tolist(), scores.tolist()
        ):
            tid_int = int(tid)
            if tid_int < 0:
                raise ValueError(
                    f"Negative track_id {tid_int} at frame {frame_idx}; filter unconfirmed tracks before eval."
                )
            # Class=1 (pedestrian) to match MotChallenge2DBox pedestrian validation
            lines.append(
                f"{frame_1},{tid_int},{x:.4f},{y:.4f},{w:.4f},{h:.4f},{float(score):.6f},1,-1,-1"
            )
    path.write_text("\n".join(lines) + ("\n" if lines else ""), encoding="utf-8")


def evaluate_tracking(
    gt_tracks: dict[int, tuple[np.ndarray, np.ndarray]],
    pred_tracks: dict[int, tuple[np.ndarray, np.ndarray, np.ndarray]],
    num_frames: int,
    width: int,
    height: int,
    fps: float = 25.0,
    seq_name: str = "seq",
    tracker_name: str = "tracker",
) -> TrackingMetrics:
    """Evaluate 0-based `gt_tracks` vs `pred_tracks` with TrackEval MotChallenge2DBox."""
    if num_frames <= 0:
        raise ValueError(f"num_frames must be positive, got {num_frames}")

    num_gt_dets = sum(int(len(ids)) for ids, _ in gt_tracks.values())
    num_pred_dets = sum(int(len(ids)) for ids, _, _ in pred_tracks.values())

    with tempfile.TemporaryDirectory(prefix="sptb_trackeval_") as tmp:
        root = Path(tmp)
        gt_root = root / "gt"
        tr_root = root / "trackers"
        seq_dir = gt_root / seq_name
        (seq_dir / "gt").mkdir(parents=True, exist_ok=True)
        (tr_root / tracker_name / "data").mkdir(parents=True, exist_ok=True)

        _write_seqinfo_ini(
            seq_dir / "seqinfo.ini",
            seq_name=seq_name,
            num_frames=num_frames,
            width=width,
            height=height,
            fps=fps,
        )
        _write_mot_gt(seq_dir / "gt" / "gt.txt", gt_tracks, num_frames=num_frames)
        _write_mot_preds(
            tr_root / tracker_name / "data" / f"{seq_name}.txt",
            pred_tracks,
            num_frames=num_frames,
        )

        eval_config = {
            "USE_PARALLEL": False,
            "BREAK_ON_ERROR": True,
            "RETURN_ON_ERROR": False,
            "LOG_ON_ERROR": None,
            "PRINT_RESULTS": False,
            "PRINT_ONLY_COMBINED": False,
            "PRINT_CONFIG": False,
            "TIME_PROGRESS": False,
            "DISPLAY_LESS_PROGRESS": False,
            "OUTPUT_SUMMARY": False,
            "OUTPUT_EMPTY_CLASSES": True,
            "OUTPUT_DETAILED": False,
            "PLOT_CURVES": False,
        }
        dataset_config = {
            "GT_FOLDER": str(gt_root),
            "TRACKERS_FOLDER": str(tr_root),
            "OUTPUT_FOLDER": str(root / "output"),
            "TRACKERS_TO_EVAL": [tracker_name],
            "CLASSES_TO_EVAL": ["pedestrian"],
            "BENCHMARK": "SPTB",
            "SPLIT_TO_EVAL": "eval",
            "INPUT_AS_ZIP": False,
            "PRINT_CONFIG": False,
            "DO_PREPROC": False,
            "SKIP_SPLIT_FOL": True,
            "SEQ_INFO": {seq_name: None},
            "GT_LOC_FORMAT": "{gt_folder}/{seq}/gt/gt.txt",
        }

        sink = io.StringIO()
        with contextlib.redirect_stdout(sink):
            evaluator = trackeval.Evaluator(eval_config)
            dataset = trackeval.datasets.MotChallenge2DBox(dataset_config)
            metrics_list = [
                trackeval.metrics.HOTA(),
                trackeval.metrics.CLEAR({"PRINT_CONFIG": False}),
                trackeval.metrics.Identity({"PRINT_CONFIG": False}),
            ]
            output_res, output_msg = evaluator.evaluate([dataset], metrics_list)

        dataset_name = dataset.get_name()
        status = output_msg[dataset_name][tracker_name]
        if status != "Success":
            raise RuntimeError(f"TrackEval failed for {tracker_name}: {status}")

        seq_res = output_res[dataset_name][tracker_name][seq_name]["pedestrian"]
        hota_res = seq_res["HOTA"]
        clear_res = seq_res["CLEAR"]
        id_res = seq_res["Identity"]

        return TrackingMetrics(
            hota=float(np.mean(hota_res["HOTA"])),
            deta=float(np.mean(hota_res["DetA"])),
            assa=float(np.mean(hota_res["AssA"])),
            idf1=float(id_res["IDF1"]),
            idsw=int(clear_res["IDSW"]),
            mota=float(clear_res["MOTA"]),
            clr_tp=int(clear_res["CLR_TP"]),
            clr_fp=int(clear_res["CLR_FP"]),
            clr_fn=int(clear_res["CLR_FN"]),
            num_gt_dets=num_gt_dets,
            num_pred_dets=num_pred_dets,
        )
