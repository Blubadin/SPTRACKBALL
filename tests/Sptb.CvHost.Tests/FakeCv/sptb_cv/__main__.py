"""Fake `python -m sptb_cv run ...` (T15 tests). The scenario comes from env SPTB_FAKE_SCENARIO.

Always writes <out>/args.json (argv, cwd, a marker env var) and, for the scenarios that start a grandchild, <out>/pids.txt.
Everything the real CLI would print to stdout is JSON Lines; stray text goes to stderr like the real one.
"""

import json
import os
import subprocess
import sys
import threading
import time


def emit(obj):
    sys.stdout.write(json.dumps(obj) + "\n")
    sys.stdout.flush()


def raw(text):
    sys.stdout.write(text)
    sys.stdout.flush()


def parse(argv):
    if not argv or argv[0] != "run":
        sys.stderr.write("fake: only 'run' is implemented\n")
        sys.exit(64)
    opts = {"resume": False, "device": "auto"}
    i = 1
    while i < len(argv):
        a = argv[i]
        if a == "--resume":
            opts["resume"] = True
            i += 1
        elif a in ("--video", "--out", "--config", "--device"):
            opts[a[2:]] = argv[i + 1]
            i += 2
        else:
            sys.stderr.write(f"fake: unknown argument {a}\n")
            sys.exit(64)
    return opts


def start_cancel_listener():
    event = threading.Event()

    def read():
        fd = sys.stdin.fileno()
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
            for line in lines:
                if line.decode("utf-8", errors="replace").strip().lower() == "cancel":
                    event.set()
                    return

    threading.Thread(target=read, daemon=True).start()
    return event


def hash_index_started(opts, total=60):
    emit({"type": "progress", "stage": "hash", "done": 0, "total": 1000})
    emit({"type": "progress", "stage": "hash", "done": 1000, "total": 1000})
    emit({"type": "progress", "stage": "index", "done": 60, "total": 60})
    emit({"type": "started", "contract": "cv-io-v1", "video_id": "ab" * 32, "total_frames": total,
          "device": "cpu", "providers": ["CPUExecutionProvider"], "resume_from": 0})


def spawn_grandchild(out):
    child = subprocess.Popen([sys.executable, "-c", "import time; time.sleep(600)"])
    with open(os.path.join(out, "pids.txt"), "w", encoding="ascii") as f:
        f.write(f"self {os.getpid()}\nchild {child.pid}\n")
    return child


def main():
    opts = parse(sys.argv[1:])
    out = opts["out"]
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "args.json"), "w", encoding="utf-8") as f:
        json.dump({"argv": sys.argv[1:], "cwd": os.getcwd(), "mark": os.environ.get("SPTB_FAKE_MARK"),
                   "pythonhome": os.environ.get("PYTHONHOME"), "pythonpath": os.environ.get("PYTHONPATH")}, f)
    scenario = os.environ.get("SPTB_FAKE_SCENARIO", "ok")

    if scenario == "ok":
        hash_index_started(opts)
        for frame in (10, 20, 30):
            emit({"type": "progress", "stage": "detect", "frame": frame, "total": 60, "fps": 12.5, "eta_s": None if frame == 10 else 2.0})
        emit({"type": "warning", "code": "provider_fallback", "message": "asked for dml, session runs on cpu"})
        emit({"type": "progress", "stage": "write", "frame": 60, "total": 60, "fps": 11.0, "eta_s": 0.0})
        emit({"type": "completed", "out_dir": out, "frames_done": 60, "elapsed_s": 5.5})
        return 0

    if scenario == "cancel_resume":
        if not opts["resume"]:
            cancelled = start_cancel_listener()
            hash_index_started(opts)
            frame = 0
            while True:
                frame += 1
                emit({"type": "progress", "stage": "detect", "frame": frame, "total": 60, "fps": 5.0, "eta_s": None if frame == 1 else 10.0})
                if cancelled.wait(0.15):
                    manifest = {
                        "contract": "cv-io-v1", "status": "cancelled",
                        "video": {"video_id": os.environ["SPTB_FAKE_VIDEO_ID"], "width": 1280, "height": 384, "index_frame_count": 60,
                                  "decoded_frame_count": None, "pts_sha256": os.environ["SPTB_FAKE_PTS"]},
                        "frames_done": {"start": 0, "end": 6},
                        "parts": {"detections": [], "tracks": [], "teams": [], "ball": []},
                    }
                    with open(os.path.join(out, "manifest.json"), "w", encoding="utf-8") as f:
                        json.dump(manifest, f)
                    emit({"type": "cancelled", "frames_done": 7, "resumable": True})
                    return 2
        else:
            emit({"type": "progress", "stage": "hash", "done": 1000, "total": 1000})
            emit({"type": "progress", "stage": "index", "done": 60, "total": 60})
            emit({"type": "started", "contract": "cv-io-v1", "video_id": os.environ["SPTB_FAKE_VIDEO_ID"], "total_frames": 60,
                  "device": "cpu", "providers": ["CPUExecutionProvider"], "resume_from": 7})
            emit({"type": "progress", "stage": "detect", "frame": 30, "total": 60, "fps": 12.0, "eta_s": 2.5})
            emit({"type": "progress", "stage": "track", "frame": 60, "total": 60, "fps": 15.0, "eta_s": 0.0})
            emit({"type": "progress", "stage": "write", "frame": 60, "total": 60, "fps": 15.0, "eta_s": 0.0})
            manifest = {
                "contract": "cv-io-v1", "status": "completed",
                "video": {"video_id": os.environ["SPTB_FAKE_VIDEO_ID"], "width": 1280, "height": 384, "index_frame_count": 60,
                          "decoded_frame_count": 60, "pts_sha256": os.environ["SPTB_FAKE_PTS"]},
                "frames_done": {"start": 0, "end": 59},
                "parts": {"detections": [], "tracks": [], "teams": [], "ball": []},
            }
            with open(os.path.join(out, "manifest.json"), "w", encoding="utf-8") as f:
                json.dump(manifest, f)
            emit({"type": "completed", "out_dir": out, "frames_done": 60, "elapsed_s": 1.2})
            return 0

    if scenario == "ok_manifest":
        # a completed run with a valid manifest and no rows (parts empty): what the importer needs to accept a run
        hash_index_started(opts)
        manifest = {
            "contract": "cv-io-v1", "status": "completed",
            "video": {"video_id": os.environ["SPTB_FAKE_VIDEO_ID"], "width": 1280, "height": 384, "index_frame_count": 60,
                      "decoded_frame_count": 60, "pts_sha256": os.environ["SPTB_FAKE_PTS"]},
            "frames_done": {"start": 0, "end": 59},
            "parts": {"detections": [], "tracks": [], "teams": [], "ball": []},
        }
        with open(os.path.join(out, "manifest.json"), "w", encoding="utf-8") as f:
            json.dump(manifest, f)
        emit({"type": "completed", "out_dir": out, "frames_done": 60, "elapsed_s": 0.1})
        return 0

    if scenario == "echo_args":
        hash_index_started(opts)
        emit({"type": "completed", "out_dir": out, "frames_done": 60, "elapsed_s": 0.1})
        return 0

    if scenario == "stall":
        # Messages first, then the grandchild: the host's stall clock runs from launch, and starting a second interpreter can take
        # seconds on a loaded machine, so the test waits for pids.txt (written last) instead of racing it.
        hash_index_started(opts)
        spawn_grandchild(out)
        time.sleep(120)  # silent: no heartbeat
        return 0

    if scenario == "hash_heartbeat":
        # Only hash/index progress for longer than the host's stall timeout, then the normal end: those messages alone must keep the watchdog quiet.
        for i in range(12):
            emit({"type": "progress", "stage": "hash", "done": i, "total": 12})
            time.sleep(0.5)
        emit({"type": "progress", "stage": "index", "done": 60, "total": 60})
        emit({"type": "started", "contract": "cv-io-v1", "video_id": "ab" * 32, "total_frames": 60,
              "device": "cpu", "providers": ["CPUExecutionProvider"], "resume_from": 0})
        emit({"type": "completed", "out_dir": out, "frames_done": 60, "elapsed_s": 6.0})
        return 0

    if scenario in ("cancel", "cancel_ignored"):
        cancelled = start_cancel_listener()
        spawn_grandchild(out)
        hash_index_started(opts)
        frame = 0
        while True:
            frame += 1
            emit({"type": "progress", "stage": "detect", "frame": frame, "total": 6000, "fps": 5.0, "eta_s": 100.0})
            if scenario == "cancel" and cancelled.wait(0.2):
                emit({"type": "cancelled", "frames_done": 7, "resumable": True})
                return 2
            if scenario == "cancel_ignored":
                time.sleep(0.2)

    if scenario == "usage":
        emit({"type": "failed", "code": "usage", "message": "config.detector.model is unknown", "resumable": False})
        return 64

    if scenario == "failed":
        hash_index_started(opts)
        emit({"type": "failed", "code": "decode_error", "message": "frame 42 could not be decoded", "resumable": True})
        return 1

    if scenario == "bad_lines":
        emit({"type": "progress", "stage": "hash", "done": 1, "total": 2})
        raw("this is not json\n")
        raw('{"type": "progress", "stage": "hash", "done": \n')  # truncated
        raw("[1, 2, 3]\n")
        raw('{"stage": "hash"}\n')  # no type
        raw('{"type": "progress", "stage": "detect", "frame": "twelve", "total": 60}\n')  # wrong field type
        raw('{"type": "started", "contract": "cv-io-v1"}\n')  # missing fields
        raw("\n")  # empty: ignored without a report
        raw('{"type": "some_future_message", "x": 1}\n')  # valid JSON, unknown type: ignored without a report
        sys.stdout.buffer.write(b"\xff\xfe\x00junk\n")
        sys.stdout.buffer.flush()
        hash_index_started(opts)
        emit({"type": "completed", "out_dir": out, "frames_done": 60, "elapsed_s": 1.0})
        return 0

    if scenario == "crash":
        sys.stderr.write("Traceback (most recent call last):\n  boom from the fake\nRuntimeError: boom\n")
        sys.stderr.flush()
        return 3

    if scenario == "no_terminal":
        hash_index_started(opts)
        return 0

    if scenario == "hang_child":
        # kill test: heartbeat forever so the stall watchdog never fires, with a grandchild
        spawn_grandchild(out)
        hash_index_started(opts)
        while True:
            emit({"type": "progress", "stage": "detect", "frame": 1, "total": 60, "fps": 1.0, "eta_s": 1.0})
            time.sleep(0.3)

    sys.stderr.write(f"fake: unknown scenario {scenario}\n")
    return 64


if __name__ == "__main__":
    sys.exit(main())
