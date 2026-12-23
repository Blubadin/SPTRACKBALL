"""CLI entrypoint for sptb_cv (`doctor`, and `run` per docs/contracts/cv-io-v1.md)."""

from __future__ import annotations

import argparse
import contextlib
import json
import sys

EXIT_USAGE = 64


class UsageError(Exception):
    pass


class _Parser(argparse.ArgumentParser):
    """argparse exits with 2 on bad arguments, but 2 means `cancelled` in cv-io-v1 §5; raise instead."""

    def error(self, message: str) -> None:  # type: ignore[override]
        raise UsageError(message)


def _build_parser() -> argparse.ArgumentParser:
    parser = _Parser(prog="sptb_cv")
    subparsers = parser.add_subparsers(dest="command", required=True, parser_class=_Parser)

    doc_parser = subparsers.add_parser("doctor", help="Inspect runtime and GPU providers")
    doc_parser.add_argument(
        "--device",
        choices=["cuda", "dml", "cpu"],
        default=None,
        help="Override provider selection",
    )

    run_parser = subparsers.add_parser("run", help="Detect and track players; write cv-io-v1 result files")
    run_parser.add_argument("--video", required=True, help="absolute path of the video")
    run_parser.add_argument("--out", required=True, help="absolute output folder")
    run_parser.add_argument("--config", required=True, help="absolute path of config.json (cv-io-v1 §2)")
    run_parser.add_argument("--device", choices=["auto", "dml", "cuda", "cpu"], default="auto")
    run_parser.add_argument("--resume", action="store_true", help="continue from the checkpoint in --out")

    from sptb_cv.ailabel.cli import add_subparsers as add_ailabel_subparsers

    add_ailabel_subparsers(subparsers)
    mask_parser = subparsers.add_parser("pitch-mask", help="Extract HSV grass pitch polygon proposal from an image or video frame")
    mask_src = mask_parser.add_mutually_exclusive_group(required=True)
    mask_src.add_argument("--image", help="path to an image file")
    mask_src.add_argument("--video", help="path to a video file")
    mask_parser.add_argument("--frame", type=int, default=0, help="frame index when --video is given (default: 0)")
    mask_parser.add_argument("--out", default=None, help="optional path to write JSON output")

    shot_parser = subparsers.add_parser("shot-filter", help="Scan a video and list wide-angle pitch shot segments")
    shot_parser.add_argument("--video", required=True, help="path to a video file")
    shot_parser.add_argument("--stride", type=int, default=1, help="sample every N frames (default: 1)")
    shot_parser.add_argument("--min-segment", type=int, default=3, help="minimum sampled frames per wide segment (default: 3)")
    shot_parser.add_argument("--enter-below", type=float, default=0.35, help="leave wide view when grass ratio drops below this")
    shot_parser.add_argument("--resume-above", type=float, default=0.45, help="resume wide view when grass ratio rises above this")
    shot_parser.add_argument("--min-shot", type=int, default=5, help="shorter changes are treated as flashes, in frames, 1..50 (default: 5)")
    shot_parser.add_argument("--max-fade", type=int, default=60, help="longest fade searched for, in frames, 4..250 (default: 60)")
    shot_parser.add_argument("--out", default=None, help="optional path to write JSON output")
    return parser


def main(argv: list[str] | None = None) -> int:
    args_list = list(sys.argv[1:] if argv is None else argv)
    try:
        if args_list[:1] == ["run"]:
            # stdout of `run` is JSON Lines only (cv-io-v1 §4): help text goes to stderr
            with contextlib.redirect_stdout(sys.stderr):
                args = _build_parser().parse_args(args_list)
        else:
            args = _build_parser().parse_args(args_list)
    except SystemExit as exc:  # --help
        return int(exc.code or 0)
    except UsageError as exc:
        if args_list[:1] == ["run"]:
            line = {"type": "failed", "code": "usage", "message": str(exc), "resumable": False}
            sys.stdout.write(json.dumps(line, ensure_ascii=False) + "\n")
            sys.stdout.flush()
        else:
            sys.stderr.write(f"sptb_cv: error: {exc}\n")
        return EXIT_USAGE

    if args.command == "doctor":
        from sptb_cv.runtime import doctor

        report = doctor(device=args.device)
        print(json.dumps(report, indent=2))
        if report.get("provider_fallback") or not report.get("inference_ok"):
            return 1
        return 0
    if args.command == "run":
        from sptb_cv.cvio.cli import run_command

        return run_command(args)
    if args.command == "ailabel":
        from sptb_cv.ailabel.cli import run_command as run_ailabel

        return run_ailabel(args)
    if args.command == "pitch-mask":
        from sptb_cv.camera.pitch_mask_cli import pitch_mask_command

        return pitch_mask_command(args)
    if args.command == "shot-filter":
        from sptb_cv.camera.pitch_mask_cli import shot_filter_command

        return shot_filter_command(args)
    return EXIT_USAGE


if __name__ == "__main__":
    sys.exit(main())
