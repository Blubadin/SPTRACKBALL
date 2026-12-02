"""Shared fixtures for T13 tests: frame-barcode fixtures (T05m), a small real-football clip, ffprobe reference.

ffmpeg.exe/ffprobe.exe (GPL build on this machine) are used here ONLY to create test files and as an independent
reference for the frame index (AGENTS.md rule 12). The program itself never calls them.
"""

from __future__ import annotations

import hashlib
import shutil
import subprocess
from pathlib import Path

import pytest

from sptb_cv import paths

FIXTURE_DIR = paths.get_data_dir() / "fixtures-video"
SOCCERTRACK_CLIPS = paths.get_data_dir() / "soccertrack-v2" / "mot" / "clips"
SMALL_CLIP_DIR = paths.get_data_dir() / "fixtures-cv"
SMALL_CLIP_NAME = "t13-crop-132877-60f.mp4"

# Decoded frame 0 of edit-list.mp4 shows barcode 112 (T05m scripts/make-frame-fixtures.ps1, $EditListBarcodeOffset).
BARCODE_FIXTURES = {
    "cfr-long-gop.mp4": {"offset": 0, "scale": 1},
    "cfr-bframes.mp4": {"offset": 0, "scale": 1},
    "edit-list.mp4": {"offset": 112, "scale": 1},
    "cfr-4k-60s.mp4": {"offset": 0, "scale": 2},
}


def fixture_path(name: str) -> Path:
    path = FIXTURE_DIR / name
    if not path.is_file():
        pytest.skip(f"fixture not present: {path}")
    return path


def _tool(name: str) -> str:
    exe = shutil.which(name)
    if exe is None:
        pytest.skip(f"{name} not on PATH (needed only as a test reference)")
    return exe


def ffprobe_shown_pts(path: Path) -> list[int]:
    """Reference frame index: PTS of every packet of the first video stream not flagged discard, sorted."""
    out = subprocess.run(
        [
            _tool("ffprobe"),
            "-v",
            "error",
            "-select_streams",
            "v:0",
            "-show_entries",
            "packet=pts,flags",
            "-of",
            "csv=p=0",
            str(path),
        ],
        capture_output=True,
        text=True,
        check=True,
    ).stdout
    pts: list[int] = []
    for line in out.splitlines():
        line = line.strip()
        if not line:
            continue
        value, flags = line.split(",", 1)
        if "D" in flags:
            continue
        pts.append(int(value))
    pts.sort()
    return pts


def reference_pts_sha256(pts: list[int]) -> str:
    return hashlib.sha256("".join(f"{p}\n" for p in pts).encode("utf-8")).hexdigest()


def read_barcode(luma, scale: int = 1) -> int:
    """Read the 16-bit barcode drawn by make-frame-fixtures.ps1 from a luma plane (H, W) uint8 array."""
    value = 0
    y0, y1 = 38 * scale, 42 * scale
    for bit in range(16):
        cx = (32 + bit * 40 + 16) * scale
        block = luma[y0:y1, cx - 2 * scale : cx + 2 * scale]
        if float(block.mean()) > 128.0:
            value |= 1 << bit
    return value


@pytest.fixture(scope="session")
def small_clip() -> Path:
    """60-frame 1280x384 crop of SoccerTrack 132877 (real players, B-frames, GOP 25), created once with ffmpeg."""
    target = SMALL_CLIP_DIR / SMALL_CLIP_NAME
    if target.is_file():
        return target
    source = SOCCERTRACK_CLIPS / "132877.mp4"
    if not source.is_file():
        pytest.skip(f"source clip missing: {source}")
    SMALL_CLIP_DIR.mkdir(parents=True, exist_ok=True)
    tmp = target.with_suffix(".tmp.mp4")
    subprocess.run(
        [
            _tool("ffmpeg"),
            "-hide_banner",
            "-loglevel",
            "error",
            "-y",
            "-i",
            str(source),
            "-frames:v",
            "60",
            "-vf",
            "crop=1280:384:1408:150",
            "-c:v",
            "libx264",
            "-preset",
            "veryfast",
            "-crf",
            "20",
            "-g",
            "25",
            "-bf",
            "2",
            "-pix_fmt",
            "yuv420p",
            "-an",
            str(tmp),
        ],
        check=True,
    )
    tmp.replace(target)
    return target
