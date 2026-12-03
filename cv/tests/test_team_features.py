"""T14 shirt-colour extraction, sampling state and the teams/ table."""

from __future__ import annotations

import pickle

import cv2
import numpy as np
import pyarrow.parquet as pq

from sptb_cv.team import TEAM_SCHEMA, TeamAccumulator, TeamResult, teams_table
from sptb_cv.team.features import crop_colour, non_grass_mask, torso_region

GRASS_BGR = (40, 140, 50)


def _scene(shirt_bgr, w=400, h=300, box=(150, 60, 190, 200)):
    img = np.zeros((h, w, 3), np.uint8)
    img[:] = GRASS_BGR
    x1, y1, x2, y2 = box
    img[y1 : y1 + int((y2 - y1) * 0.85), x1:x2] = shirt_bgr  # kit colour over most of the box
    img[y1 + int((y2 - y1) * 0.85) : y2, x1:x2] = (30, 30, 30)  # dark socks
    return img, np.array(box, dtype=np.float64)


def test_grass_mask_removes_green_but_keeps_white_red_black() -> None:
    px = np.array([[GRASS_BGR, (255, 255, 255), (0, 0, 220), (10, 10, 10)]], np.uint8)
    assert non_grass_mask(px).tolist() == [[False, True, True, True]]


def test_red_shirt_gives_red_lab_even_with_grass_in_the_box() -> None:
    img, box = _scene((0, 0, 220))
    img[100:130, 150:170] = GRASS_BGR  # part of the window is grass (background seen between players)
    lab = crop_colour(img, box)
    assert lab is not None and lab[1] > 50 and 40 < lab[0] < 60  # strongly red


def test_all_grass_box_has_no_colour() -> None:
    img = np.zeros((300, 400, 3), np.uint8)
    img[:] = GRASS_BGR
    assert crop_colour(img, np.array([150, 60, 190, 200.0])) is None


def test_tiny_or_offscreen_boxes_have_no_colour() -> None:
    img, _ = _scene((255, 255, 255))
    assert crop_colour(img, np.array([10, 10, 14, 20.0])) is None
    assert crop_colour(img, np.array([-50, -50, -10, -5.0])) is None


def test_torso_region_is_the_middle_of_the_box() -> None:
    x0, y0, x1, y1 = torso_region(np.array([100.0, 100.0, 140.0, 200.0]), 1000, 1000)
    # rows 20%..80% of 100 px = 120..180; columns trimmed 20% of 40 px = 8 px each side
    assert (x0, x1) == (108, 132) and (y0, y1) == (120, 180)


def _acc_frames(acc, tid_boxes_colour, n_frames, in_pitch=True):
    for _ in range(n_frames):
        for tid, box, colour in tid_boxes_colour:
            img, b = _scene(colour, box=box)
            acc.update(img, np.array([tid]), b[None, :], np.array([in_pitch]))


def test_accumulator_samples_every_fifth_frame_and_first_usable_one() -> None:
    acc = TeamAccumulator(sample_every=5)
    _acc_frames(acc, [(7, (150, 60, 190, 200), (255, 255, 255))], 21)
    ev = {e.track_id: e for e in acc.evidence()}
    assert len(ev[7].colours) == 5  # frames 0, 5, 10, 15, 20
    assert ev[7].in_pitch is not None and ev[7].in_pitch.all()
    assert np.allclose(ev[7].foot_x, 170.0)


def test_accumulator_registers_track_without_usable_sample() -> None:
    acc = TeamAccumulator()
    img = np.zeros((300, 400, 3), np.uint8)
    img[:] = GRASS_BGR
    acc.update(img, np.array([3]), np.array([[150.0, 60.0, 190.0, 200.0]]), None)
    (e,) = acc.evidence()
    assert e.track_id == 3 and len(e.colours) == 0 and e.in_pitch is None


def test_accumulator_skips_overlapped_boxes_once_it_has_a_sample() -> None:
    acc = TeamAccumulator(sample_every=1)
    img, _ = _scene((255, 255, 255))
    a = np.array([150.0, 60.0, 190.0, 200.0])
    b = np.array([152.0, 60.0, 192.0, 200.0])  # almost the same box: heavy overlap
    acc.update(img, np.array([1]), a[None, :], None)  # alone: sampled
    acc.update(img, np.array([1, 2]), np.vstack([a, b]), None)  # overlapped: track 1 skipped, track 2 is new (sampled)
    ev = {e.track_id: e for e in acc.evidence()}
    assert len(ev[1].colours) == 1 and len(ev[2].colours) == 1


def test_accumulator_caps_samples_and_state_pickles_identically() -> None:
    acc = TeamAccumulator(sample_every=1, max_samples=8)
    _acc_frames(acc, [(1, (150, 60, 190, 200), (200, 120, 0))], 40)
    (e,) = acc.evidence()
    assert 4 < len(e.colours) <= 8
    twin = pickle.loads(pickle.dumps(acc))
    _acc_frames(acc, [(1, (150, 60, 190, 200), (200, 120, 0))], 10)
    _acc_frames(twin, [(1, (150, 60, 190, 200), (200, 120, 0))], 10)
    assert np.array_equal(acc.evidence()[0].colours, twin.evidence()[0].colours)


def test_teams_table_matches_contract_columns(tmp_path) -> None:
    rows = [
        TeamResult(9, "referee", "none", 0.8, (18.0, 0.0, 0.0), 12),
        TeamResult(2, "player", "a", 0.9, (75.5, 0.25, -5.0), 40),
        TeamResult(5, "unknown", "unknown", 0.0, None, 0),
    ]
    t = teams_table(rows)
    assert t.schema.equals(TEAM_SCHEMA)
    assert t.column("track_id").to_pylist() == [2, 5, 9]
    assert t.column("team_source").to_pylist() == ["cv"] * 3
    assert t.column("colour_l").to_pylist()[1] is None
    pq.write_table(t, tmp_path / "x.parquet")
    assert pq.read_schema(tmp_path / "x.parquet").names == [
        "track_id", "role", "team", "team_confidence", "team_source", "colour_l", "colour_a", "colour_b",
    ]


def test_cv2_lab_is_true_cielab() -> None:
    # white sRGB must map to L = 100 (float conversion), not the 8-bit 0..255 scale
    px = np.full((4, 4, 3), 255, np.uint8)
    lab = cv2.cvtColor(px.astype(np.float32) / 255.0, cv2.COLOR_BGR2LAB)
    assert abs(float(lab[0, 0, 0]) - 100.0) < 0.5


def test_colour_rule_description_states_the_real_constants() -> None:
    from sptb_cv.team import features as F

    text = F.describe_colour_rule()
    assert f"{F.Y_LO:.0%}..{F.Y_HI:.0%}" in text and f"{F.X_TRIM:.0%}" in text
    assert "HSV" in text and "CIELAB" in text and "grass" in text
    assert str(F.GRASS_H[0]) in text and str(F.GRASS_H[1]) in text


def test_green_kit_is_masked_like_grass() -> None:
    """Known limit (documented in features.py): a green shirt falls in the grass hue range and is removed."""
    img = np.zeros((300, 400, 3), np.uint8)
    img[:] = GRASS_BGR
    img[60:200, 150:190] = (40, 170, 60)  # saturated green kit
    assert crop_colour(img, np.array([150, 60, 190, 200.0])) is None
