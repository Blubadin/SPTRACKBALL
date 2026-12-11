"""T17a: time split, answer -> label conversion, tile <-> full-frame coordinates, seed projection, sheets."""

from __future__ import annotations

import csv
import math

import numpy as np
import pytest

from sptb_cv.ball import review as rv

FPS = 25.0
N = 67625


# ------------------------------------------------------------------------------------------ time split


def test_split_by_time_has_all_splits_gaps_and_contiguous_segments() -> None:
    s = rv.split_by_time(N, FPS, seed=3)
    assert s.shape == (N,)
    assert set(np.unique(s).tolist()) == {-1, 0, 1, 2}
    # segments are contiguous: the split id changes only a handful of times (20 segments -> <= ~40 changes)
    assert int((np.diff(s) != 0).sum()) <= 2 * 19 + 2
    # shares of used frames follow the fractions roughly (segment counts 11 / 3 / 6)
    used = s[s >= 0]
    shares = [float((used == i).mean()) for i in range(3)]
    assert shares == pytest.approx([0.55, 0.15, 0.30], abs=0.06)


def test_split_by_time_never_puts_frames_of_different_splits_within_10_seconds() -> None:
    s = rv.split_by_time(N, FPS, seed=11)
    frames = np.flatnonzero(s >= 0)
    gap = rv.check_split_gap(frames, s[frames], FPS, min_gap_seconds=10.0)
    assert gap >= 10.0
    # adjacent frames are never split across the train/val/test boundary
    for a, b in zip(frames[:-1], frames[1:]):
        if b == a + 1:
            assert s[a] == s[b]


def test_split_by_time_is_deterministic_and_seed_dependent() -> None:
    a = rv.split_by_time(N, FPS, seed=1)
    assert np.array_equal(a, rv.split_by_time(N, FPS, seed=1))
    assert not np.array_equal(a, rv.split_by_time(N, FPS, seed=2))


def test_check_split_gap_detects_close_frames() -> None:
    with pytest.raises(AssertionError):
        rv.check_split_gap([100, 200], [0, 2], FPS, min_gap_seconds=10.0)  # 4 s apart
    assert rv.check_split_gap([100, 100 + 250], [0, 2], FPS, min_gap_seconds=10.0) == pytest.approx(10.0)
    assert math.isinf(rv.check_split_gap([1, 2, 3], [0, 0, 0], FPS))


def test_split_by_time_rejects_bad_arguments() -> None:
    with pytest.raises(ValueError):
        rv.split_by_time(N, FPS, fractions=(0.5, 0.5, 0.5))
    with pytest.raises(ValueError):
        rv.split_by_time(0, FPS)


def test_stratified_sample_respects_split_quota_gap_and_eligibility() -> None:
    s = rv.split_by_time(N, FPS, seed=5)
    eligible = s >= 0
    rng = np.random.default_rng(0)
    strata = {
        "uniform": np.ones(N, bool),
        "status3": rng.random(N) < 0.05,
        "edge": rng.random(N) < 0.1,
        "near_player": (np.arange(N) % 5 == 0) & (rng.random(N) < 0.3),
    }
    got = rv.stratified_sample(eligible, s, strata, total=800, fractions=(0.55, 0.15, 0.30), seed=9)
    frames = np.array([f for f, _ in got])
    assert len(set(frames.tolist())) == len(frames)  # unique
    assert 760 <= len(frames) <= 800
    assert np.all(eligible[frames])
    assert np.all(np.diff(frames) >= 25)  # >= 1 s apart
    per_split = [int((s[frames] == i).sum()) for i in range(3)]
    assert per_split == pytest.approx([440, 120, 240], abs=15)
    assert {n for _, n in got} == {"uniform", "status3", "edge", "near_player"}
    # near_player frames really are in that stratum
    assert all(strata["near_player"][f] for f, n in got if n == "near_player")
    # the sample does not break the 10 s rule either
    rv.check_split_gap(frames, s[frames], FPS, 10.0)
    assert got == rv.stratified_sample(eligible, s, strata, 800, (0.55, 0.15, 0.30), 9)


# ------------------------------------------------------------------------------------------ answers


@pytest.mark.parametrize(
    "text,kind",
    [("ok", "ok"), (" OK ", "ok"), ("not_visible", "not_visible"), ("unclear", "unclear"), ("Unclear", "unclear")],
)
def test_parse_answer_simple(text: str, kind: str) -> None:
    assert rv.parse_answer(text) == rv.Answer(kind)


def test_parse_answer_moved() -> None:
    a = rv.parse_answer("moved 53 71.5")
    assert (a.kind, a.cx, a.cy) == ("moved", 53.0, 71.5)
    assert rv.parse_answer("moved 53, 71") == rv.Answer("moved", 53.0, 71.0)


@pytest.mark.parametrize(
    "text",
    ["", "moved", "moved 1", "moved 1 2 3", "moved a b", "moved 161 5", "moved -1 5", "moved nan 5", "ok 3 4",
     "okay", "not visible", "maybe"],
)
def test_parse_answer_rejects_malformed(text: str) -> None:
    with pytest.raises(ValueError):
        rv.parse_answer(text)


def test_answer_ok_keeps_seed_point() -> None:
    row = rv.answer_to_label(rv.Answer("ok"), frame=1234, seed_x=900.25, seed_y=410.5, x0=820, y0=330)
    assert row == rv.LabelRow(1234, True, 900.25, 410.5)


def test_answer_moved_converts_crop_to_full_frame() -> None:
    row = rv.answer_to_label(rv.parse_answer("moved 53 71"), frame=7, seed_x=900.0, seed_y=410.0, x0=820, y0=330)
    assert row == rv.LabelRow(7, True, 873.0, 401.0)


def test_answer_not_visible_is_a_visible_false_row_without_position() -> None:
    row = rv.answer_to_label(rv.Answer("not_visible"), 9, 1.0, 2.0, 0, 0)
    assert row == rv.LabelRow(9, False) and row.x is None and row.y is None


def test_answer_unclear_stays_unknown() -> None:
    assert rv.answer_to_label(rv.Answer("unclear"), 9, 1.0, 2.0, 0, 0) is None


def test_answer_unknown_kind_is_an_error() -> None:
    with pytest.raises(ValueError):
        rv.answer_to_label(rv.Answer("bogus"), 1, 0, 0, 0, 0)


# ------------------------------------------------------------------------------------------ coordinates


def test_tile_full_roundtrip_with_and_without_scale() -> None:
    for scale in (1.0, 3.0, 0.5):
        for x0, y0 in ((0, 0), (820, 330), (3936, 920)):
            cx, cy = rv.full_to_tile(4001.25, 1000.75, x0, y0, scale)
            assert rv.tile_to_full(cx, cy, x0, y0, scale) == pytest.approx((4001.25, 1000.75))
    assert rv.tile_to_full(10, 20, 100, 200) == (110.0, 220.0)
    assert rv.full_to_tile(110, 220, 100, 200) == (10.0, 20.0)
    assert rv.tile_to_full(30, 60, 100, 200, scale=3) == (110.0, 220.0)  # a point read off the 3x sheet


def test_crop_origin_centres_and_clamps() -> None:
    assert rv.crop_origin(1000, 500, 4096, 1080) == (920, 420)
    assert rv.crop_origin(10, 5, 4096, 1080) == (0, 0)
    assert rv.crop_origin(4090, 1075, 4096, 1080) == (4096 - 160, 1080 - 160)
    x0, y0 = rv.crop_origin(2000.4, 700.6, 4096, 1080)
    assert 0 <= 2000.4 - x0 <= 160 and 0 <= 700.6 - y0 <= 160  # the seed is always inside its crop


# ------------------------------------------------------------------------------------------ projection


def test_project_cylinder_identity_like_params_follow_the_formula() -> None:
    # hm = scale 10 px/m about the origin: plane = 10 * p
    params = [10, 0, 0, 0, 10, 0, 0, 0, 1000.0, 540.0]
    pts = np.array([[0.0, 0.0], [20.0, 0.0], [-20.0, 10.0]])
    out = rv.project_cylinder(params, (4096, 1080), pts)
    f = 1000.0
    assert out[0] == pytest.approx([2048.0, 540.0])
    assert out[1] == pytest.approx([2048.0 + f * math.atan(200 / f), 540.0])
    assert out[2] == pytest.approx([2048.0 + f * math.atan(-200 / f), 540.0 + f * 100 / math.hypot(-200, f)])


def test_project_cylinder_matches_t16p_report_landmarks() -> None:
    """With the stored S19 cylinder params the centre spot lands near the middle of the 4096 px picture (values seen: spot 2049, left goal 786, right 3273)."""
    from sptb_cv import paths

    rep = paths.get_data_dir() / "reports" / "t16p" / "phaseA_S19.json"
    if not rep.is_file():
        pytest.skip(f"report not present: {rep}")
    params = rv.load_cylinder_params(rep)
    spot, left, right = rv.project_cylinder(params, (4096, 1080), np.array([[0, 0], [-52.5, 0], [52.5, 0]]))
    assert 1800 < spot[0] < 2300 and 100 < spot[1] < 1000
    assert left[0] < 1000 and right[0] > 3000 and left[0] < spot[0] < right[0]  # left goal at small image x


# ------------------------------------------------------------------------------------------ sheets


def test_render_pair_and_sheet_have_expected_shape_and_no_identifying_text() -> None:
    crop = np.zeros((rv.CROP, rv.CROP, 3), np.uint8)
    crop[80:86, 80:86] = 255
    pair = rv.render_pair(crop, 80.0, 80.0, scale=2)
    assert pair.shape == (rv.CROP * 2, rv.CROP * 4 + rv.GAP, 3)
    assert (pair[: rv.CROP * 2, : rv.CROP * 2] != pair[: rv.CROP * 2, rv.CROP * 2 + rv.GAP :]).any()  # marker differs
    sheet = rv.render_sheet([pair] * 4, ["S001-1", "S001-2", "S001-3", "S001-4"], cols=2)
    assert sheet.shape[1] == 2 * (pair.shape[1] + rv.GAP)
    assert sheet.shape[0] == 2 * (pair.shape[0] + rv.CAPTION_H + rv.GAP)
    assert rv.sheet_ids(3) == ["S001", "S002", "S003"]


def test_key_and_template_files(tmp_path) -> None:
    row = dict(sheet_id="S001", slot=1, video_frame=16, npz_frame=17, crop_x0=1, crop_y0=2, crop_size=160,
               seed_x=3.0, seed_y=4.0, seed_cx=2.0, seed_cy=2.0, split="test", stratum="edge", ball_status=2)
    rv.write_key(tmp_path / "key" / "key.csv", [row])
    rows = list(csv.DictReader((tmp_path / "key" / "key.csv").open(encoding="utf-8")))
    assert rows[0]["video_frame"] == "16" and rows[0]["split"] == "test"
    rv.write_answer_template(tmp_path / "answers.csv", [("S001", 1), ("S001", 2)])
    lines = (tmp_path / "answers.csv").read_text(encoding="utf-8").splitlines()
    assert lines == ["sheet_id,frame_slot,answer,note", "S001,1,,", "S001,2,,"]
    rv.write_instructions(tmp_path / "INSTRUCTIONS.md", per_sheet=12)
    text = (tmp_path / "INSTRUCTIONS.md").read_text(encoding="utf-8")
    for word in ("ok", "moved X Y", "not_visible", "unclear"):
        assert word in text
