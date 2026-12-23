"""CLI handlers for `sptb_cv pitch-mask` and `sptb_cv shot-filter` (T28)."""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import cv2

from sptb_cv.camera.grass import (
    extract_pitch_polygon,
)
from sptb_cv.camera.shots import MAX_MAX_FADE_FRAMES, MAX_MIN_SHOT_FRAMES, analyze_video


def _read_video_frame(video_path: Path, frame_index: int):
    cap = cv2.VideoCapture(str(video_path))
    if hasattr(cv2, "CAP_PROP_ORIENTATION_AUTO"):
        cap.set(cv2.CAP_PROP_ORIENTATION_AUTO, 0)
    if not cap.isOpened():
        raise FileNotFoundError(f"Could not open video: {video_path}")
    try:
        idx = 0
        while True:
            ok, frame = cap.read()
            if not ok:
                raise ValueError(f"Frame {frame_index} could not be read from {video_path}")
            if idx == frame_index:
                return frame
            idx += 1
    finally:
        cap.release()


def _emit_json(payload: dict[str, object], out_path: str | None) -> None:
    text = json.dumps(payload, indent=2, ensure_ascii=False)
    if out_path:
        dest = Path(out_path)
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_text(text + "\n", encoding="utf-8")
    sys.stdout.write(text + "\n")
    sys.stdout.flush()


def pitch_mask_command(args: argparse.Namespace) -> int:
    """Execute `sptb_cv pitch-mask` on an image or video frame."""
    try:
        if args.image:
            img = cv2.imread(str(args.image), cv2.IMREAD_COLOR)
            if img is None:
                sys.stderr.write(f"sptb_cv pitch-mask: could not read image: {args.image}\n")
                return 1
        elif args.video:
            if args.frame < 0:
                sys.stderr.write("sptb_cv pitch-mask: --frame must be >= 0\n")
                return 64
            img = _read_video_frame(Path(args.video), int(args.frame))
        else:
            sys.stderr.write("sptb_cv pitch-mask: specify --image or --video\n")
            return 64
    except (OSError, ValueError) as exc:
        sys.stderr.write(f"sptb_cv pitch-mask: {exc}\n")
        return 1

    proposal = extract_pitch_polygon(img)
    h, w = img.shape[:2]
    payload: dict[str, object] = {
        "width": int(w),
        "height": int(h),
        "polygon": [[x, y] for x, y in proposal.polygon] if proposal.polygon is not None else None,
        "grass_ratio": round(proposal.grass_ratio, 6),
        "coverage_ratio": round(proposal.coverage_ratio, 6),
        "is_wide_shot": proposal.is_wide_shot,
        "reason": proposal.reason,
    }
    _emit_json(payload, args.out)
    return 0


def shot_filter_command(args: argparse.Namespace) -> int:
    """Execute `sptb_cv shot-filter` across a video."""
    if args.stride < 1 or args.min_segment < 1:
        sys.stderr.write("sptb_cv shot-filter: --stride and --min-segment must be >= 1\n")
        return 64
    if not args.enter_below <= args.resume_above:
        sys.stderr.write("sptb_cv shot-filter: --enter-below must not exceed --resume-above\n")
        return 64
    if not (1 <= args.min_shot <= MAX_MIN_SHOT_FRAMES and 4 <= args.max_fade <= MAX_MAX_FADE_FRAMES):
        sys.stderr.write(
            f"sptb_cv shot-filter: --min-shot must be 1..{MAX_MIN_SHOT_FRAMES}"
            f" and --max-fade 4..{MAX_MAX_FADE_FRAMES}\n"
        )
        return 64
    try:
        report = analyze_video(
            args.video,
            sample_stride=int(args.stride),
            min_segment_frames=int(args.min_segment),
            min_shot_frames=int(args.min_shot),
            max_fade_frames=int(args.max_fade),
            enter_below=args.enter_below,
            resume_above=args.resume_above,
        )
    except (OSError, ValueError) as exc:
        sys.stderr.write(f"sptb_cv shot-filter: {exc}\n")
        return 1

    _emit_json(report, args.out)
    return 0
