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
    return EXIT_USAGE


if __name__ == "__main__":
    sys.exit(main())
