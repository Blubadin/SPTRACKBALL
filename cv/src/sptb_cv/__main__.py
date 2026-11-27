"""CLI entrypoint for sptb_cv."""

from __future__ import annotations

import argparse
import json
import sys

from sptb_cv.runtime import doctor


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="sptb_cv")
    subparsers = parser.add_subparsers(dest="command", required=True)

    doc_parser = subparsers.add_parser("doctor", help="Inspect runtime and GPU providers")
    doc_parser.add_argument(
        "--device",
        choices=["cuda", "dml", "cpu"],
        default=None,
        help="Override provider selection",
    )

    args = parser.parse_args(argv)
    if args.command == "doctor":
        report = doctor(device=args.device)
        print(json.dumps(report, indent=2))
        if report.get("provider_fallback") or not report.get("inference_ok"):
            return 1
        return 0
    return 1


if __name__ == "__main__":
    sys.exit(main())
