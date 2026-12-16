"""Red-first tests for T28 WideAngleShotClassifier, hysteresis, flash rejection, and shot-filter CLI."""

from __future__ import annotations

import json
from pathlib import Path

import cv2
import numpy as np
import pytest

from sptb_cv import __main__ as cli_main
from sptb_cv.camera.grass import (
    ShotDecision,
    WideAngleShotClassifier,
    scan_video_shots,
)


def _wide_frame(w: int = 320, h: int = 180) -> np.ndarray:
    img = np.full((h, w, 3), (35, 35, 35), dtype=np.uint8)
    poly = np.array([[30, 45], [290, 45], [312, 170], [8, 170]], dtype=np.int32)
    cv2.fillConvexPoly(img, poly, (40, 145, 45))
    return img


def _closeup_frame(w: int = 320, h: int = 180) -> np.ndarray:
    img = np.full((h, w, 3), (40, 140, 45), dtype=np.uint8)
    cv2.rectangle(img, (25, 8), (295, 176), (80, 70, 200), -1)
    return img


def _graphic_frame(w: int = 320, h: int = 180) -> np.ndarray:
    img = np.full((h, w, 3), (180, 60, 20), dtype=np.uint8)
    cv2.rectangle(img, (30, 30), (290, 150), (240, 240, 240), -1)
    return img


def test_wide_classifier_accepts_wide_and_rejects_closeup_and_graphics() -> None:
    clf = WideAngleShotClassifier()
    d_wide = clf.update(_wide_frame())
    assert isinstance(d_wide, ShotDecision)
    assert d_wide.is_wide_shot is True

    clf2 = WideAngleShotClassifier()
    d_close = clf2.update(_closeup_frame())
    assert d_close.is_wide_shot is False

    clf3 = WideAngleShotClassifier()
    d_gfx = clf3.update(_graphic_frame())
    assert d_gfx.is_wide_shot is False


def test_wide_classifier_rejects_one_frame_flash_in_both_directions() -> None:
    clf = WideAngleShotClassifier(min_confirm_frames=2)
    wide = _wide_frame()
    gfx = _graphic_frame()
    close = _closeup_frame()

    # Steady wide shot with a 1-frame graphic flash -> never drops wide shot
    seq = [wide, wide, wide, gfx, wide, wide]
    decisions = [clf.update(f).is_wide_shot for f in seq]
    assert decisions == [True, True, True, True, True, True]

    # Real cut to close-up (4 frames) -> switches to False after confirmation
    cut = [close, close, close, close]
    cut_decisions = [clf.update(f).is_wide_shot for f in cut]
    assert cut_decisions[-1] is False
    assert cut_decisions.count(False) >= 3

    # 1-frame wide flash during close-up -> stays False
    assert clf.update(wide).is_wide_shot is False
    assert clf.update(close).is_wide_shot is False

    # Sustained return to wide shot -> switches back to True
    back = [wide, wide, wide]
    back_decisions = [clf.update(f).is_wide_shot for f in back]
    assert back_decisions[-1] is True


def test_wide_classifier_hysteresis_and_player_height_closeup_check() -> None:
    clf = WideAngleShotClassifier(
        enter_below=0.35,
        resume_above=0.45,
        min_coverage_ratio=0.25,
        resume_coverage_ratio=0.32,
        max_player_height_ratio=0.22,
        min_confirm_frames=1,
    )
    # Start wide
    assert clf.update_metrics(0.60, 0.55).is_wide_shot is True
    # Hysteresis band: 0.38 is above enter_below (0.35), stays wide
    assert clf.update_metrics(0.38, 0.35).is_wide_shot is True
    # Drops below enter_below -> leaves wide
    assert clf.update_metrics(0.20, 0.18).is_wide_shot is False
    # 0.40 is below resume_above (0.45) -> stays non-wide
    assert clf.update_metrics(0.40, 0.38).is_wide_shot is False
    # Above resume_above -> returns to wide
    assert clf.update_metrics(0.55, 0.50).is_wide_shot is True

    # Green background but huge player bbox (40% of frame height) -> close-up!
    decision = clf.update(_wide_frame(320, 180), player_bboxes=[(100, 30, 180, 120)])
    assert decision.is_wide_shot is False
    assert decision.reason == "closeup_player_size"


def test_scan_video_shots_and_cli(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    video_path = tmp_path / "shots.avi"
    w, h = 320, 180
    writer = cv2.VideoWriter(str(video_path), cv2.VideoWriter_fourcc(*"MJPG"), 10.0, (w, h))
    assert writer.isOpened()

    wide = _wide_frame(w, h)
    close = _closeup_frame(w, h)
    gfx = _graphic_frame(w, h)

    # 8 wide frames (with 1-frame flash at index 4), then 6 closeup frames, then 6 wide frames
    frames = (
        [wide] * 4
        + [gfx]
        + [wide] * 3
        + [close] * 6
        + [wide] * 6
    )
    for f in frames:
        writer.write(f)
    writer.release()

    report = scan_video_shots(video_path, sample_stride=1, min_segment_frames=3)
    assert report["frames_scanned"] == len(frames)
    assert len(report["segments"]) == 2
    assert report["segments"][0]["start_frame"] == 0
    assert report["segments"][0]["end_frame"] >= 7
    assert report["segments"][1]["start_frame"] >= 14

    out_json = tmp_path / "shots.json"
    code = cli_main.main(["shot-filter", "--video", str(video_path), "--out", str(out_json)])
    assert code == 0
    cli_payload = json.loads(capsys.readouterr().out)
    assert len(cli_payload["segments"]) == 2
    assert json.loads(out_json.read_text(encoding="utf-8"))["frames_scanned"] == len(frames)


def test_shot_filter_cli_rejects_inverted_thresholds_with_usage_exit_code(tmp_path: Path) -> None:
    code = cli_main.main(
        ["shot-filter", "--video", str(tmp_path / "missing.avi"), "--enter-below", "0.6", "--resume-above", "0.4"]
    )
    assert code == 64
