"""Speed of the real `sptb_cv run` command on a segment of 132877 (acceptance 3 of T13).

Every configuration is a separate CLI process (fresh ONNX session). Measured from the `started` message to the
`completed` message (decode + detect + track + writing parts/checkpoints); `wall_s` also includes hashing the
file, the packet index and model loading. `x_realtime` = processing time / segment duration; <= 2.0 meets the
MASTER §7 target.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

from sptb_cv import paths
from sptb_cv.eval.pitch import load_pitch_masks

T03_DIR = paths.get_repo_root() / "cv" / "benchmarks" / "T03"
SRC = paths.get_repo_root() / "cv" / "src"


def base_config(clip: str, frames: int, stride: int, batch) -> dict:
    return {
        "contract": "cv-io-v1",
        "detector": {"model": "yolox-m", "strategy": "tiled", "tiles": "auto", "min_score": 0.1,
                     "batch": batch, "detect_stride": stride},
        "tracker": {"name": "bytetrack", "op_threshold": 0.75, "low_conf_threshold": 0.35, "lost_buffer": 60,
                    "min_consec": 2},
        "pitch_polygon": load_pitch_masks(T03_DIR / "pitch_masks.json")[clip],
        "team": {"enabled": False, "references": None},
        "frames": {"start": 0, "end": frames - 1},
        "checkpoint_every": 500,
    }


def run_one(python: str, video: Path, device: str, env_extra: dict, cfg: dict) -> dict:
    work = Path(tempfile.mkdtemp(prefix="t13speed_"))
    try:
        cfg_path = work / "config.json"
        cfg_path.write_text(json.dumps(cfg), encoding="utf-8")
        env = dict(os.environ, PYTHONPATH=str(SRC), **env_extra)
        t0 = time.monotonic()
        proc = subprocess.Popen(
            [python, "-m", "sptb_cv", "run", "--video", str(video), "--out", str(work / "out"),
             "--config", str(cfg_path), "--device", device],
            stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, stdin=subprocess.PIPE, env=env,
        )
        t_started = t_done = None
        started = done = None
        warnings = []
        for raw in proc.stdout:
            msg = json.loads(raw)
            if msg["type"] == "started":
                t_started, started = time.monotonic(), msg
            elif msg["type"] == "warning":
                warnings.append(msg)
            elif msg["type"] in ("completed", "failed", "cancelled"):
                t_done, done = time.monotonic(), msg
        rc = proc.wait()
        manifest = json.loads((work / "out" / "manifest.json").read_text(encoding="utf-8")) if (work / "out" / "manifest.json").exists() else {}
        frames = cfg["frames"]["end"] - cfg["frames"]["start"] + 1
        proc_s = (t_done - t_started) if (t_started and t_done) else None
        fps_num = manifest.get("video", {}).get("fps_num", 25)
        fps_den = manifest.get("video", {}).get("fps_den", 1)
        seg_s = frames * fps_den / fps_num
        return {
            "rc": rc, "end_message": done, "warnings": warnings,
            "device_requested": device, "env": env_extra,
            "device": started and started["device"], "providers": started and started["providers"],
            "provider_options": manifest.get("runtime", {}).get("provider_options"),
            "batch_size": manifest.get("config_effective", {}).get("detector", {}).get("batch", {}).get("batch_size"),
            "detect_stride": cfg["detector"]["detect_stride"], "frames": frames,
            "processing_s": proc_s and round(proc_s, 2), "wall_s": round(time.monotonic() - t0, 2),
            "fps": proc_s and round(frames / proc_s, 3),
            "x_realtime": proc_s and round(proc_s / seg_s, 3),
        }
    finally:
        shutil.rmtree(work, ignore_errors=True)


def main(argv=None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--label", required=True, help="e.g. dml-rtx, dml-680m, cpu, cuda")
    ap.add_argument("--device", required=True, choices=["auto", "dml", "cuda", "cpu"])
    ap.add_argument("--dml-device-id", default=None)
    ap.add_argument("--frames", type=int, default=750)
    ap.add_argument("--strides", type=int, nargs="+", default=[1, 2, 3])
    ap.add_argument("--batches", nargs="+", default=["auto", "false"])
    ap.add_argument("--clip", default="132877")
    ap.add_argument("--jsonl", type=Path, required=True)
    args = ap.parse_args(argv)
    video = paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips" / f"{args.clip}.mp4"
    env_extra = {"SPTB_DML_DEVICE_ID": args.dml_device_id} if args.dml_device_id is not None else {}
    for batch_s in args.batches:
        batch = False if batch_s == "false" else batch_s
        for stride in args.strides:
            res = run_one(sys.executable, video, args.device, env_extra, base_config(args.clip, args.frames, stride, batch))
            res.update(label=args.label, clip=args.clip, batch_requested=batch_s)
            print(json.dumps(res), flush=True)
            with args.jsonl.open("a", encoding="utf-8") as fh:
                fh.write(json.dumps(res) + "\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
