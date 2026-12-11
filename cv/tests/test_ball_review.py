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


# ------------------------------------------------------------------------------------------ T17a phase 2: label building


def _key(sheet="S001", slot=1, frame=100, x0=1000, y0=300, size=160, sx=1080.5, sy=380.25, split="test"):
    return dict(sheet_id=sheet, slot=str(slot), video_frame=str(frame), npz_frame=str(frame + 1), crop_x0=str(x0),
                crop_y0=str(y0), crop_size=str(size), seed_x=f"{sx:.2f}", seed_y=f"{sy:.2f}",
                seed_cx=f"{sx - x0:.2f}", seed_cy=f"{sy - y0:.2f}", split=split, stratum="uniform", ball_status="1")


def _ans(sheet="S001", slot=1, answer="ok", note=""):
    return dict(sheet_id=sheet, frame_slot=str(slot), answer=answer, note=note)


def test_read_labels_csv_accepts_extra_columns_but_still_checks_the_first_four(tmp_path) -> None:
    from sptb_cv.ball.labels import read_labels_csv

    p = tmp_path / "ext.csv"
    p.write_text("frame,x,y,visible,confirmed_by,seed_source\n5,1.5,2.5,1,AI (Claude),seed\n6,,,0,AI (Claude),seed\n",
                 encoding="utf-8")
    labs = read_labels_csv(p)
    assert labs[5].visible and (labs[5].x, labs[5].y) == (1.5, 2.5) and not labs[6].visible
    bad = tmp_path / "bad.csv"
    bad.write_text("frame,y,x,visible\n1,2,3,1\n", encoding="utf-8")
    with pytest.raises(ValueError):
        read_labels_csv(bad)


def test_parse_answer_uses_the_crop_size() -> None:
    assert rv.parse_answer("moved 300 10", crop_size=320).cx == 300.0
    with pytest.raises(ValueError):
        rv.parse_answer("moved 300 10", crop_size=160)


def test_build_label_rows_converts_every_answer_kind() -> None:
    keys = [_key(slot=1, frame=10), _key(slot=2, frame=20), _key(slot=3, frame=30), _key(slot=4, frame=40),
            _key(slot=5, frame=50)]
    answers = [_ans(slot=1, answer="ok"), _ans(slot=2, answer="moved 53 71", note="airborne ball"),
               _ans(slot=3, answer="not_visible"), _ans(slot=4, answer="unclear", note="spare"),
               _ans(slot=5, answer="")]
    rows, stats = rv.build_label_rows(answers, keys, review_round=1)
    by = {r["frame"]: r for r in rows}
    assert sorted(by) == [10, 20, 30]  # unclear and blank are UNKNOWN: never written
    assert (by[10]["visible"], by[10]["x"], by[10]["y"]) == (1, 1080.5, 380.25)
    assert (by[20]["visible"], by[20]["x"], by[20]["y"]) == (1, 1053.0, 371.0)
    assert by[20]["tag"] == "airborne" and by[10]["tag"] == ""
    assert by[30]["visible"] == 0 and by[30]["x"] is None
    for r in rows:
        assert r["confirmed_by"] == "AI (Claude)" and r["seed_source"] and r["review_round"] == 1
        assert r["split"] == "test"
    assert stats[("test", "ok")] == 1 and stats[("test", "unclear")] == 1 and stats[("test", "blank")] == 1


def test_build_label_rows_uses_the_crop_size_and_origin_of_each_key_row() -> None:
    rows, _ = rv.build_label_rows([_ans(answer="moved 300 10")], [_key(size=320, x0=500, y0=200)], 2)
    assert (rows[0]["x"], rows[0]["y"]) == (800.0, 210.0)
    with pytest.raises(ValueError):  # 300 does not fit a 160 px crop
        rv.build_label_rows([_ans(answer="moved 300 10")], [_key(size=160)], 1)


def test_build_label_rows_rejects_unknown_malformed_and_duplicate_answers() -> None:
    k = [_key()]
    with pytest.raises(ValueError):
        rv.build_label_rows([_ans(sheet="S999")], k, 1)  # no key row: never guess a frame
    with pytest.raises(ValueError):
        rv.build_label_rows([_ans(answer="maybe")], k, 1)
    with pytest.raises(ValueError):
        rv.build_label_rows([_ans(), _ans()], k, 1)


def test_build_label_rows_tags_held_and_ignores_spare_on_unclear() -> None:
    rows, _ = rv.build_label_rows([_ans(answer="moved 10 10", note="Held for throw-in")], [_key()], 2)
    assert rows[0]["tag"] == "held"
    assert rv.tag_from_note("spare") == "spare" and rv.tag_from_note("two candidates") == ""
    assert rv.tag_from_note("ball in air") == "airborne" and rv.tag_from_note("Airborne header at crop edge") == "airborne"


def test_merge_rounds_later_confirmed_answer_wins_and_unknown_stays_unknown() -> None:
    r1, _ = rv.build_label_rows([_ans(slot=1, answer="ok"), _ans(slot=2, answer="unclear")],
                                [_key(slot=1, frame=10), _key(slot=2, frame=20)], 1)
    r2, _ = rv.build_label_rows([_ans(sheet="R001", slot=1, answer="moved 5 6"),
                                 _ans(sheet="R001", slot=2, answer="unclear")],
                                [_key(sheet="R001", slot=1, frame=20, size=320), _key(sheet="R001", slot=2, frame=10, size=320)], 2)
    merged = rv.merge_label_rounds([r1, r2])
    assert [r["frame"] for r in merged] == [10, 20]
    assert merged[0]["review_round"] == 1  # r2 'unclear' for frame 10 does not erase the r1 answer
    assert merged[1]["review_round"] == 2 and merged[1]["x"] == 1005.0
    again, _ = rv.build_label_rows([_ans(answer="moved 9 9")], [_key(frame=10)], 3)
    assert rv.merge_label_rounds([r1, again])[0]["review_round"] == 3  # later confirmed answer replaces the earlier


def test_label_csv_roundtrip_through_label_store_reader(tmp_path) -> None:
    from sptb_cv.ball.labels import read_labels_csv

    rows, _ = rv.build_label_rows([_ans(slot=1, answer="moved 53 71"), _ans(slot=2, answer="not_visible")],
                                  [_key(slot=1, frame=7), _key(slot=2, frame=3)], 1)
    p = tmp_path / "labels" / "117093_1st.csv"
    rv.write_label_csv(p, rv.merge_label_rounds([rows]))
    lines = p.read_text(encoding="utf-8").splitlines()
    assert lines[0] == "frame,x,y,visible,confirmed_by,seed_source,answer,review_round,tag,split,crop_x0,crop_y0,crop_size"
    assert lines[1].endswith(",test,1000,300,160") and lines[2].endswith(",test,1000,300,160")
    assert lines[1].startswith("3,,,0,AI (Claude),") and lines[2].startswith("7,1053.00,371.00,1,AI (Claude),")
    labs = read_labels_csv(p)
    assert labs[7].x == 1053.0 and not labs[3].visible and 5 not in labs


def test_count_answers_reports_split_by_kind() -> None:
    _, stats = rv.build_label_rows([_ans(slot=1, answer="ok"), _ans(slot=2, answer="moved 1 1"),
                                    _ans(slot=3, answer="unclear")],
                                   [_key(slot=1, frame=1), _key(slot=2, frame=2, split="val"), _key(slot=3, frame=3)], 1)
    assert dict(stats) == {("test", "ok"): 1, ("val", "moved"): 1, ("test", "unclear"): 1}


# ------------------------------------------------------------------------------------------ round 2 sampling / sheets


def test_stratified_sample_can_exclude_frames_and_take_custom_shares() -> None:
    s = rv.split_by_time(N, FPS, seed=5)
    eligible = s >= 0
    strata = {"uniform": np.ones(N, bool), "status3": np.zeros(N, bool), "edge": np.zeros(N, bool),
              "near_player": (np.arange(N) % 5 == 0)}
    first = rv.stratified_sample(eligible, s, strata, 300, (0.34, 0.13, 0.53), 1)
    taken = [f for f, _ in first]
    more = rv.stratified_sample(eligible, s, strata, 300, (0.34, 0.13, 0.53), 2, exclude=taken,
                                shares={"uniform": 0.5, "near_player": 0.5})
    got = np.array([f for f, _ in more])
    for f in got:  # never within 25 frames of an excluded frame
        assert np.abs(np.asarray(taken) - f).min() >= 25
    assert sum(1 for _, n in more if n == "near_player") > 100
    per = [int((s[got] == i).sum()) for i in range(3)]
    assert per == pytest.approx([102, 39, 159], abs=4)


def test_render_pair_for_a_320_crop_and_round2_instructions(tmp_path) -> None:
    crop = np.zeros((320, 320, 3), np.uint8)
    pair = rv.render_pair(crop, 160.0, 160.0, scale=2)
    assert pair.shape == (640, 640 * 2 + rv.GAP, 3)
    rv.write_instructions(tmp_path / "I.md", per_sheet=6, scale=2, crop=320, round2=True)
    text = (tmp_path / "I.md").read_text(encoding="utf-8")
    assert "320 x 320" in text and "0..320" in text
    for needle in ("spare", "airborne", "held"):
        assert needle in text
    r1 = rv.INSTRUCTIONS.format(per_sheet=12, scale=2, crop=160, extra="")
    assert "160 x 160" in r1 and "spare" not in r1


def test_seed_context_masks_placeholders_outside_and_strata() -> None:
    params = [10, 0, 0, 0, 10, 0, 0, 0, 1000.0, 540.0]  # plane = 10 * metres
    ball = {"frame": np.arange(1, 6), "x": np.array([0, 0, 40.0, 10, 51.0]), "y": np.array([0, 0, 0, 0, 0.0]),
            "status": np.array([0, 1, 3, 2, 3])}
    # persons only for frame index 3: one at (10.5, 0), i.e. within 2 m of the ball
    players = np.array([[3, 1, 1, 0, 0, 0, 0, 10.5, 0.0, 0, 0]], dtype=float)
    ctx = rv.seed_context(ball, params, (4096, 1080), players)
    assert ctx["ok_seed"].tolist() == [False, True, True, True, True]  # frame 0 is the (0,0,status 0) placeholder
    assert ctx["status3"].tolist() == [False, False, True, False, True]
    assert ctx["near_player"].tolist() == [False, False, False, True, False]
    assert ctx["edge"].tolist() == [False, False, False, False, True]  # 51 m is within 3 m of the goal line
    assert ctx["px"].shape == (5, 2) and ctx["uniform"].all()


def test_confirmed_position_with_a_spare_note_is_not_a_reference_label() -> None:
    """A 'moved' answer whose note says spare may point at a spare ball (not the ball in play): UNKNOWN, but counted."""
    keys = [_key(slot=1, frame=1), _key(slot=2, frame=2), _key(slot=3, frame=3)]
    answers = [_ans(slot=1, answer="moved 5 5", note="ball beyond touchline is spare"),
               _ans(slot=2, answer="moved 6 6", note="held"), _ans(slot=3, answer="not_visible", note="spare")]
    rows, stats = rv.build_label_rows(answers, keys, 2)
    assert [r["frame"] for r in rows] == [2]
    assert stats[("test", "excluded_spare_note")] == 2 and stats[("test", "moved")] == 2
