"""Red-first tests for T28 HSV pitch grass mask, polygon extraction, and pitch-mask CLI."""

from __future__ import annotations

import json
from pathlib import Path

import cv2
import numpy as np
import pytest

from sptb_cv import __main__ as cli_main
from sptb_cv.camera.grass import (
    GRASS_H_HI,
    GRASS_H_LO,
    GRASS_S_MIN,
    GRASS_V_MIN,
    PitchPolygonProposal,
    ShotFilter,
    extract_pitch_polygon,
    grass_mask,
    grass_ratio,
)


def _make_trapezoid_pitch_frame(
    width: int = 640,
    height: int = 360,
    *,
    grass_bgr: tuple[int, int, int] = (40, 145, 45),
    add_lines_and_players: bool = True,
    add_green_ad_patch: bool = True,
) -> tuple[np.ndarray, np.ndarray]:
    """Build a synthetic wide-angle pitch frame with a green trapezoid and return (img_bgr, gt_polygon)."""
    # Dark stadium stands background (non-grass)
    img = np.full((height, width, 3), (45, 38, 35), dtype=np.uint8)

    gt = np.array(
        [
            [int(width * 0.14), int(height * 0.28)],
            [int(width * 0.86), int(height * 0.28)],
            [int(width * 0.96), int(height * 0.92)],
            [int(width * 0.04), int(height * 0.92)],
        ],
        dtype=np.int32,
    )
    cv2.fillConvexPoly(img, gt, grass_bgr)

    if add_lines_and_players:
        # Mowing stripes (slightly lighter green)
        for stripe in range(0, width, 80):
            stripe_mask = np.zeros((height, width), dtype=np.uint8)
            cv2.fillConvexPoly(stripe_mask, gt, 255)
            band = np.zeros((height, width), dtype=np.uint8)
            band[:, stripe : stripe + 40] = 255
            sel = (stripe_mask > 0) & (band > 0)
            img[sel] = np.clip(np.array(grass_bgr, dtype=np.int32) + np.array([6, 16, 6]), 0, 255).astype(np.uint8)

        # White pitch lines (halfway line + centre circle)
        cv2.line(img, (width // 2, int(height * 0.28)), (width // 2, int(height * 0.92)), (240, 240, 240), 3)
        cv2.ellipse(img, (width // 2, int(height * 0.58)), (48, 22), 0, 0, 360, (240, 240, 240), 2)

        # Small player blobs on the pitch
        for px, py in [(200, 180), (310, 210), (420, 195), (270, 260), (480, 240)]:
            cv2.rectangle(img, (px - 5, py - 14), (px + 5, py + 4), (30, 30, 210), -1)

    if add_green_ad_patch:
        # Small green banner in top stands that morphological open + largest-component must ignore
        cv2.rectangle(img, (30, 12), (95, 30), (35, 150, 40), -1)

    return img, gt.astype(np.float64)


def _polygon_iou(poly_a: np.ndarray, poly_b: np.ndarray, width: int, height: int) -> float:
    mask_a = np.zeros((height, width), dtype=np.uint8)
    mask_b = np.zeros((height, width), dtype=np.uint8)
    cv2.fillPoly(mask_a, [np.round(poly_a).astype(np.int32)], 255)
    cv2.fillPoly(mask_b, [np.round(poly_b).astype(np.int32)], 255)
    inter = np.count_nonzero((mask_a > 0) & (mask_b > 0))
    union = np.count_nonzero((mask_a > 0) | (mask_b > 0))
    return float(inter) / float(union) if union > 0 else 0.0


def test_legacy_grass_api_stays_backward_compatible() -> None:
    assert (GRASS_H_LO, GRASS_H_HI, GRASS_S_MIN, GRASS_V_MIN) == (30, 90, 45, 35)
    img, _ = _make_trapezoid_pitch_frame()
    m = grass_mask(img)
    assert m.shape == img.shape[:2]
    assert m.dtype == np.uint8
    r = grass_ratio(img)
    assert r == pytest.approx(grass_ratio(img, m))
    assert 0.35 < r < 0.80

    sf = ShotFilter(enter_below=0.35, resume_above=0.45)
    assert sf.is_pitch_view(0.60) is True
    assert sf.is_pitch_view(0.36) is True
    assert sf.is_pitch_view(0.20) is False
    assert sf.is_pitch_view(0.40) is False
    assert sf.is_pitch_view(0.50) is True


def test_synthetic_green_trapezoid_returns_high_iou_polygon() -> None:
    img, gt = _make_trapezoid_pitch_frame(640, 360)
    proposal = extract_pitch_polygon(img)

    assert isinstance(proposal, PitchPolygonProposal)
    assert proposal.is_wide_shot is True
    assert proposal.polygon is not None
    assert 4 <= len(proposal.polygon) <= 16
    assert proposal.grass_ratio >= 0.40
    assert proposal.coverage_ratio >= 0.40

    # All vertices must be finite and clamped within image bounds
    for x, y in proposal.polygon:
        assert np.isfinite(x) and np.isfinite(y)
        assert 0.0 <= x <= 640.0
        assert 0.0 <= y <= 360.0

    iou = _polygon_iou(np.array(proposal.polygon, dtype=np.float64), gt, 640, 360)
    assert iou >= 0.90, f"expected polygon IoU >= 0.90, got {iou:.4f}"


@pytest.mark.parametrize(
    "name,grass_bgr",
    [
        ("natural_grass", (42, 138, 46)),
        ("artificial_turf_bluish", (72, 148, 35)),
        ("night_floodlight_dark", (28, 84, 34)),
    ],
)
def test_adaptive_grass_mask_handles_lighting_and_turf_variants(name: str, grass_bgr: tuple[int, int, int]) -> None:
    img, gt = _make_trapezoid_pitch_frame(640, 360, grass_bgr=grass_bgr)
    proposal = extract_pitch_polygon(img)
    assert proposal.is_wide_shot is True, f"failed on {name}: {proposal}"
    assert proposal.polygon is not None
    iou = _polygon_iou(np.array(proposal.polygon, dtype=np.float64), gt, 640, 360)
    assert iou >= 0.90, f"{name}: IoU {iou:.4f} < 0.90"


def test_non_grass_studio_frame_returns_unknown_never_fake_rectangle() -> None:
    # Red/blue scoreboard graphic, zero grass
    img = np.full((360, 640, 3), (120, 40, 25), dtype=np.uint8)
    cv2.rectangle(img, (80, 80), (560, 280), (220, 220, 230), -1)
    proposal = extract_pitch_polygon(img)

    assert proposal.polygon is None
    assert proposal.is_wide_shot is False
    assert proposal.grass_ratio < 0.05


def test_closeup_frame_with_small_green_background_returns_unknown() -> None:
    # Player close-up: skin/jersey occupies most of the frame, only ~12% green edges
    img = np.full((360, 640, 3), (40, 140, 45), dtype=np.uint8)
    cv2.rectangle(img, (60, 10), (580, 355), (165, 135, 195), -1)  # jersey + skin
    proposal = extract_pitch_polygon(img)

    assert proposal.polygon is None
    assert proposal.is_wide_shot is False


def test_pitch_mask_cli_outputs_valid_json_for_pitch_and_non_pitch(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    pitch_img, _ = _make_trapezoid_pitch_frame(640, 360)
    pitch_path = tmp_path / "pitch.png"
    cv2.imwrite(str(pitch_path), pitch_img)

    out_json = tmp_path / "mask.json"
    code = cli_main.main(["pitch-mask", "--image", str(pitch_path), "--out", str(out_json)])
    assert code == 0
    payload = json.loads(capsys.readouterr().out)
    assert payload["is_wide_shot"] is True
    assert isinstance(payload["polygon"], list) and len(payload["polygon"]) >= 4
    assert json.loads(out_json.read_text(encoding="utf-8"))["is_wide_shot"] is True

    # Non-grass frame returns exit 0 with polygon=None (UNKNOWN)
    dark_path = tmp_path / "dark.png"
    cv2.imwrite(str(dark_path), np.zeros((240, 320, 3), dtype=np.uint8))
    code2 = cli_main.main(["pitch-mask", "--image", str(dark_path)])
    assert code2 == 0
    payload2 = json.loads(capsys.readouterr().out)
    assert payload2["polygon"] is None
    assert payload2["is_wide_shot"] is False
