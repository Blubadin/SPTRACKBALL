"""cv-io-v1 §4 JSON Lines on stdout with a heartbeat, and §5 cancel requests (stdin line / cancel file / Ctrl+C)."""

from __future__ import annotations

import json
import os
import signal
import sys
import threading
import time
from pathlib import Path
from typing import Any, BinaryIO

HEARTBEAT_IDLE_S = 1.0  # contract: at least one message every 2 s


class Emitter:
    """Thread-safe writer of one JSON object per line; repeats the last `progress` when nothing else was sent."""

    def __init__(self, stream: BinaryIO) -> None:
        self._out = stream
        self._lock = threading.Lock()
        self._last_sent = time.monotonic()
        self._last_progress: dict[str, Any] | None = None
        self._stop = threading.Event()
        self._thread: threading.Thread | None = None

    def emit(self, obj: dict[str, Any]) -> None:
        line = (json.dumps(obj, ensure_ascii=False, allow_nan=False) + "\n").encode("utf-8")
        with self._lock:
            try:
                self._out.write(line)
                self._out.flush()
            except (BrokenPipeError, OSError, ValueError):
                pass  # the app went away; keep working so the checkpoint is still written
            self._last_sent = time.monotonic()
            if obj.get("type") == "progress":
                self._last_progress = obj

    def progress(self, **fields: Any) -> None:
        self.emit({"type": "progress", **fields})

    def warning(self, code: str, message: str) -> None:
        self.emit({"type": "warning", "code": code, "message": message})

    def start_heartbeat(self) -> None:
        if self._thread is not None:
            return
        self._thread = threading.Thread(target=self._beat, name="cvio-heartbeat", daemon=True)
        self._thread.start()

    def stop_heartbeat(self) -> None:
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=2.0)

    def _beat(self) -> None:
        while not self._stop.wait(0.2):
            with self._lock:
                idle = time.monotonic() - self._last_sent
                last = self._last_progress
            if last is not None and idle >= HEARTBEAT_IDLE_S:
                self.emit(last)


class Throttle:
    """True at most once per `interval` seconds (first call always True)."""

    def __init__(self, interval: float) -> None:
        self.interval = interval
        self._next = 0.0

    def ready(self, force: bool = False) -> bool:
        now = time.monotonic()
        if force or now >= self._next:
            self._next = now + self.interval
            return True
        return False


class CancelWatcher:
    """Cancel on a stdin line `cancel` (primary), a `<out>/cancel` file (fallback) or Ctrl+C/Ctrl+Break."""

    def __init__(self, cancel_file: Path, stdin_fd: int | None) -> None:
        self.cancel_file = Path(cancel_file)
        self.event = threading.Event()
        self._last_file_check = 0.0
        if stdin_fd is not None:
            threading.Thread(target=self._read_stdin, args=(stdin_fd,), name="cvio-stdin", daemon=True).start()
        for sig_name in ("SIGINT", "SIGBREAK"):
            sig = getattr(signal, sig_name, None)
            if sig is not None and threading.current_thread() is threading.main_thread():
                try:
                    signal.signal(sig, lambda *_: self.event.set())
                except (ValueError, OSError):
                    pass

    def _read_stdin(self, fd: int) -> None:
        # Raw os.read on the file descriptor: a daemon thread blocked here holds no Python-level buffer lock, so
        # interpreter shutdown is not blocked (a blocked sys.stdin.buffer read aborts the process at exit).
        pending = b""
        while True:
            try:
                chunk = os.read(fd, 4096)
            except OSError:
                return
            if not chunk:
                return
            pending += chunk
            *lines, pending = pending.split(b"\n")
            for raw in lines:
                if raw.decode("utf-8", errors="replace").strip().lower() == "cancel":
                    self.event.set()
                    return

    def requested(self) -> bool:
        if self.event.is_set():
            return True
        now = time.monotonic()
        if now - self._last_file_check >= 0.25:
            self._last_file_check = now
            if self.cancel_file.exists():
                self.event.set()
        return self.event.is_set()


def take_stdout() -> BinaryIO:
    """Reserve the real stdout for JSON Lines and send everything else written to fd 1 / sys.stdout to stderr."""
    sys.stdout.flush()
    fd = os.dup(1)
    os.dup2(2, 1)
    sys.stdout = sys.stderr
    return os.fdopen(fd, "wb", buffering=0)
