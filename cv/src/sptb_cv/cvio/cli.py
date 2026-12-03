"""Entry point of `sptb_cv run`: takes stdout for JSON Lines and starts the heartbeat before heavy imports."""

from __future__ import annotations

import os
import sys
import traceback
from typing import Any

from sptb_cv.cvio.errors import EXIT_CANCELLED, EXIT_FAILED, CvError
from sptb_cv.cvio.messages import Emitter, take_stdout


def run_command(args: Any) -> int:
    """Run `sptb_cv run`; returns the cv-io-v1 §5 exit code."""
    stream = take_stdout()
    emitter = Emitter(stream)
    try:
        total = os.path.getsize(args.video) if args.video and os.path.isfile(args.video) else 0
    except OSError:
        total = 0
    # numpy/onnxruntime/supervision imports take seconds on a busy machine: say something first (§4 heartbeat)
    emitter.progress(stage="hash", done=0, total=total)
    emitter.start_heartbeat()
    run = None
    try:
        from sptb_cv.cvio.runner import CancelledBeforeStart, Run

        run = Run(args, emitter)
        try:
            return run.execute()
        except CancelledBeforeStart:
            emitter.emit({"type": "cancelled", "frames_done": 0, "resumable": False})
            return EXIT_CANCELLED
    except CvError as exc:
        emitter.emit({"type": "failed", "code": exc.code, "message": exc.message, "resumable": exc.resumable})
        return exc.exit_code
    except Exception as exc:  # noqa: BLE001
        traceback.print_exc(file=sys.stderr)
        resumable = bool(run is not None and run.manifest and run.manifest.get("checkpoint"))
        emitter.emit({"type": "failed", "code": "internal", "message": f"{type(exc).__name__}: {exc}", "resumable": resumable})
        return EXIT_FAILED
    finally:
        emitter.stop_heartbeat()
