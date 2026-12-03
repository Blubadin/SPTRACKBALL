"""T14 team classification (pure logic, synthetic colours): groups, UNKNOWN on mixed colours, human references win."""

from __future__ import annotations

import numpy as np
import pytest

from sptb_cv.team.classify import TeamParams, TrackEvidence, classify_tracks, rgb_to_lab

LAB = TeamParams(space="lab")  # the synthetic colours below are CIELAB
WHITE = np.array([75.0, 0.0, -5.0])
BLUE = np.array([47.0, 5.0, -33.0])
BLACK = np.array([18.0, 0.0, 0.0])
RED_GK = np.array([59.0, 27.0, 15.0])
YELLOW_GK = np.array([80.0, -5.0, 70.0])


def _track(tid, centre, rng, n=20, sigma=2.0, x_range=(0.2, 0.8), in_pitch=True):
    lab = np.asarray(centre) + rng.normal(0, sigma, size=(n, 3))
    x = rng.uniform(*x_range, size=n) * 1000.0
    return TrackEvidence(tid, lab, x, np.full(n, in_pitch, dtype=bool))


def _match(rng, with_referee=True, with_gk=True):
    tracks, truth = [], {}
    tid = 0
    for _ in range(10):
        tid += 1
        tracks.append(_track(tid, WHITE, rng, sigma=3.0, x_range=(0.0, 1.0)))
        truth[tid] = "w"
    for _ in range(10):
        tid += 1
        tracks.append(_track(tid, BLUE, rng, sigma=3.0, x_range=(0.0, 1.0)))
        truth[tid] = "b"
    if with_referee:
        tid += 1
        tracks.append(_track(tid, BLACK, rng, n=40, x_range=(0.1, 0.9)))
        truth[tid] = "ref"
    if with_gk:
        tid += 1
        tracks.append(_track(tid, RED_GK, rng, n=40, x_range=(0.0, 0.05)))
        truth[tid] = "gk"
        tid += 1
        tracks.append(_track(tid, YELLOW_GK, rng, n=40, x_range=(0.95, 1.0)))
        truth[tid] = "gk"
    return tracks, truth


def test_three_clear_groups_are_separated_100_percent() -> None:
    rng = np.random.default_rng(1)
    tracks, truth = _match(rng)
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    white = {res[t].team for t, k in truth.items() if k == "w"}
    blue = {res[t].team for t, k in truth.items() if k == "b"}
    assert len(white) == 1 and len(blue) == 1 and white != blue and white | blue == {"a", "b"}
    for t, kind in truth.items():
        r = res[t]
        if kind in ("w", "b"):
            assert r.role == "player" and r.team in ("a", "b") and r.confidence > 0.5
        elif kind == "ref":
            assert r.role == "referee" and r.team == "none"
        else:
            assert r.role == "goalkeeper"
    # a/b labelling rule without references: team "a" is the lighter kit
    assert {res[t].team for t, k in truth.items() if k == "w"} == {"a"}


def test_referee_without_goalkeepers() -> None:
    rng = np.random.default_rng(2)
    tracks, truth = _match(rng, with_gk=False)
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    refs = [t for t, k in truth.items() if k == "ref"]
    assert all(res[t].role == "referee" and res[t].team == "none" for t in refs)
    assert sum(1 for r in res.values() if r.role == "player") == 20


def test_mixed_colours_give_unknown() -> None:
    rng = np.random.default_rng(3)
    # every player wears a colour drawn from one smeared cloud: there are no two teams to find
    tracks = [
        TrackEvidence(i, np.array([60.0, 0.0, -15.0]) + rng.normal(0, 1, (20, 3)) + rng.normal(0, 8, 3),
                      rng.uniform(0, 1000, 20), np.ones(20, dtype=bool))
        for i in range(1, 21)
    ]
    res = classify_tracks(tracks, LAB)
    assert all(r.team == "unknown" and r.role in ("unknown", "player") for r in res)
    assert all(r.confidence <= 0.5 for r in res)


def test_same_kit_both_teams_gives_unknown_team() -> None:
    rng = np.random.default_rng(4)
    tracks = [_track(i, WHITE, rng, sigma=2.5, x_range=(0, 1)) for i in range(1, 21)]
    res = classify_tracks(tracks, LAB)
    assert all(r.team == "unknown" for r in res)


def test_track_that_mixes_both_teams_is_unknown() -> None:
    rng = np.random.default_rng(5)
    tracks, _ = _match(rng, with_referee=False, with_gk=False)
    lab = np.vstack([WHITE + rng.normal(0, 2, (10, 3)), BLUE + rng.normal(0, 2, (10, 3))])
    tracks.append(TrackEvidence(99, lab, rng.uniform(0, 1000, 20), np.ones(20, dtype=bool)))  # id switch between teams
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert res[99].team == "unknown"
    assert all(r.team in ("a", "b") for t, r in res.items() if t != 99)


def test_too_few_samples_is_unknown_not_a_guess() -> None:
    rng = np.random.default_rng(6)
    tracks, _ = _match(rng, with_referee=False, with_gk=False)
    tracks.append(TrackEvidence(77, np.array([[47.0, 5.0, -33.0]]), np.array([500.0]), np.array([True])))
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert res[77].role == "unknown" and res[77].team == "unknown"


def test_track_without_any_valid_colour_is_unknown() -> None:
    rng = np.random.default_rng(7)
    tracks, _ = _match(rng, with_referee=False, with_gk=False)
    tracks.append(TrackEvidence(88, np.zeros((0, 3)), np.zeros(0), np.zeros(0, dtype=bool)))
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert res[88].role == "unknown" and res[88].team == "unknown" and res[88].colour is None


def test_track_outside_the_pitch_is_other() -> None:
    rng = np.random.default_rng(8)
    tracks, _ = _match(rng, with_referee=False, with_gk=False)
    tracks.append(_track(55, BLUE, rng, in_pitch=False))  # bench player in a blue bib
    tracks.append(_track(56, np.array([30.0, 40.0, 40.0]), rng, in_pitch=False))
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert res[55].role == "other" and res[55].team == "none"
    assert res[56].role == "other" and res[56].team == "none"


def test_human_references_override_automatic_result() -> None:
    rng = np.random.default_rng(9)
    tracks, truth = _match(rng)
    auto = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    white_auto = next(auto[t].team for t, k in truth.items() if k == "w")
    # the human says: team a wears BLUE, team b wears WHITE, the keeper of b wears yellow, the referee wears black
    refs = {
        "a": {"kit": _rgb(BLUE), "goalkeeper": None},
        "b": {"kit": _rgb(WHITE), "goalkeeper": _rgb(YELLOW_GK)},
        "referee": [_rgb(BLACK)],
    }
    res = {r.track_id: r for r in classify_tracks(tracks, LAB, references=refs)}
    assert white_auto == "a"  # without references white would be "a"
    for t, kind in truth.items():
        if kind == "w":
            assert res[t].team == "b" and res[t].role == "player"
        if kind == "b":
            assert res[t].team == "a" and res[t].role == "player"
        if kind == "ref":
            assert res[t].role == "referee" and res[t].team == "none"
    yellow = [t for t, k in truth.items() if k == "gk"][1]
    assert res[yellow].role == "goalkeeper" and res[yellow].team == "b" and res[yellow].confidence > 0.5
    # the other (red) keeper has no reference colour: still found by position, team not guessed from colour
    red = [t for t, k in truth.items() if k == "gk"][0]
    assert res[red].role == "goalkeeper"


def test_references_rescue_a_match_with_one_visible_team() -> None:
    rng = np.random.default_rng(10)
    tracks = [_track(i, WHITE, rng, sigma=3.0, x_range=(0, 1)) for i in range(1, 9)]
    # without references there is no second team: unknown
    assert all(r.team == "unknown" for r in classify_tracks(tracks, LAB))
    refs = {"a": {"kit": _rgb(WHITE)}, "b": {"kit": _rgb(BLUE)}, "referee": []}
    res = classify_tracks(tracks, LAB, references=refs)
    assert all(r.team == "a" and r.role == "player" for r in res)


def test_deterministic_and_order_independent() -> None:
    rng = np.random.default_rng(11)
    tracks, _ = _match(rng)
    a = classify_tracks(tracks, LAB)
    b = classify_tracks(tracks, LAB)
    c = classify_tracks(list(reversed(tracks)), LAB)
    key = lambda rs: [(r.track_id, r.role, r.team, float(np.float32(r.confidence)),
                       None if r.colour is None else tuple(float(np.float32(v)) for v in r.colour)) for r in rs]  # noqa: E731
    assert key(a) == key(b) == key(c)
    assert [r.track_id for r in a] == sorted(r.track_id for r in a)


def _rgb(lab) -> list[int]:
    import cv2

    px = np.array([[lab]], dtype=np.float32)
    bgr = cv2.cvtColor(px, cv2.COLOR_LAB2BGR)[0, 0]
    return [int(round(float(np.clip(v, 0, 1)) * 255)) for v in bgr[::-1]]


def test_rgb_to_lab_roundtrip_is_close() -> None:
    lab = rgb_to_lab([255, 0, 0])
    assert 50 < lab[0] < 60 and lab[1] > 70
    white = rgb_to_lab([255, 255, 255])
    assert white[0] == pytest.approx(100.0, abs=0.5) and abs(white[1]) < 1 and abs(white[2]) < 1


def test_default_space_is_hsv_and_refs_use_the_same_space() -> None:
    from sptb_cv.team.classify import rgb_to_feature

    assert TeamParams().space == "hsv"
    white, blue, black = (235, 235, 240), (30, 70, 200), (20, 20, 20)
    rng = np.random.default_rng(12)

    def tr(tid, rgb, n=20, xr=(0, 1000)):
        c = rgb_to_feature(rgb, "hsv") + rng.normal(0, 2.0, (n, 3))
        return TrackEvidence(tid, c, rng.uniform(*xr, n), np.ones(n, dtype=bool))

    tracks = [tr(i, white, xr=(0, 1000)) for i in range(1, 9)] + [tr(i, blue) for i in range(9, 17)] + [tr(99, black, 30, (100, 900))]
    res = {r.track_id: r for r in classify_tracks(tracks)}
    assert {res[i].team for i in range(1, 9)} == {"a"} and {res[i].team for i in range(9, 17)} == {"b"}
    assert res[99].role == "referee"
    refs = {"a": {"kit": list(blue)}, "b": {"kit": list(white)}, "referee": []}
    res2 = {r.track_id: r for r in classify_tracks(tracks, references=refs)}
    assert {res2[i].team for i in range(1, 9)} == {"b"} and {res2[i].team for i in range(9, 17)} == {"a"}


def test_referee_and_keeper_are_decided_per_colour_group_not_per_fragment() -> None:
    rng = np.random.default_rng(13)
    tracks, truth = _match(rng, with_referee=False, with_gk=False)
    # the referee's colour appears in 4 short fragments, one of which happens to be near a goal end
    for k, xr in enumerate([(0.2, 0.8), (0.1, 0.9), (0.3, 0.7), (0.02, 0.08)]):
        tracks.append(_track(200 + k, BLACK, rng, n=8, x_range=xr))
    # the keeper's colour: fragments spread over the end zone, one wanders to 30%
    for k, xr in enumerate([(0.0, 0.05), (0.0, 0.1), (0.05, 0.3)]):
        tracks.append(_track(300 + k, RED_GK, rng, n=15, x_range=xr))
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert all(res[200 + k].role == "referee" for k in range(4))
    assert all(res[300 + k].role == "goalkeeper" for k in range(2))


def test_unsure_cases_lean_away_from_referee() -> None:
    rng = np.random.default_rng(14)
    tracks, _ = _match(rng, with_referee=False, with_gk=False)
    # a keeper who steps up: narrow footprint in one half, not in the end zone -> goalkeeper, not referee
    tracks.append(_track(400, RED_GK, rng, n=40, x_range=(0.15, 0.4)))
    # a person who stands near the middle in a colour of their own -> other, not referee
    tracks.append(_track(401, YELLOW_GK, rng, n=40, x_range=(0.46, 0.54)))
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert res[400].role == "goalkeeper"
    assert res[401].role == "other" and res[401].team == "none"


def test_two_odd_colours_that_are_far_apart_do_not_share_a_group() -> None:
    rng = np.random.default_rng(15)
    tracks, _ = _match(rng, with_referee=False, with_gk=False)
    tracks.append(_track(500, RED_GK, rng, n=40, x_range=(0.0, 0.2)))  # keeper
    tracks.append(_track(501, np.array([30.0, 20.0, 10.0]), rng, n=40, x_range=(0.0, 1.0)))  # wide-roaming other colour
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert res[500].role == "goalkeeper" and res[501].role == "referee"


def test_single_kit_reference_names_the_cluster_nearest_to_it() -> None:
    rng = np.random.default_rng(16)
    tracks, truth = _match(rng, with_referee=False, with_gk=False)
    # the human picked only team a = blue (a colour a little off the true blue, so not every blue track is claimed by it)
    refs = {"a": {"kit": _rgb(BLUE + np.array([-4.0, 8.0, 10.0]))}, "b": None, "referee": []}
    res = {r.track_id: r for r in classify_tracks(tracks, LAB, references=refs)}
    assert {res[t].team for t, k in truth.items() if k == "b"} == {"a"}
    assert {res[t].team for t, k in truth.items() if k == "w"} == {"b"}
    # and the same with only team b = white: white is b, blue is a
    refs = {"a": None, "b": {"kit": _rgb(WHITE + np.array([3.0, 6.0, 6.0]))}, "referee": []}
    res = {r.track_id: r for r in classify_tracks(tracks, LAB, references=refs)}
    assert {res[t].team for t, k in truth.items() if k == "w"} == {"b"}
    assert {res[t].team for t, k in truth.items() if k == "b"} == {"a"}


def test_referee_group_that_is_too_big_is_unknown_not_referee() -> None:
    rng = np.random.default_rng(17)
    tracks, truth = _match(rng, with_referee=False, with_gk=False)
    # a third colour mode of a team (e.g. a lighting split): 2 long tracks in one colour, roaming the whole pitch
    for k in range(2):
        tracks.append(_track(600 + k, np.array([30.0, 40.0, 20.0]), rng, n=40, x_range=(0.0, 1.0)))
    # one real referee, short-lived
    tracks.append(_track(700, BLACK, rng, n=30, x_range=(0.0, 1.0)))
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert all(res[600 + k].role != "referee" for k in range(2))
    assert res[700].role == "referee"


def test_goalkeeper_team_is_unknown_without_a_goalkeeper_reference() -> None:
    rng = np.random.default_rng(18)
    tracks = []
    for i in range(1, 11):  # team white lives on the left, blue on the right: the old side guess would name a keeper's team
        tracks.append(_track(i, WHITE, rng, sigma=3.0, x_range=(0.0, 0.5)))
        tracks.append(_track(10 + i, BLUE, rng, sigma=3.0, x_range=(0.5, 1.0)))
    tracks.append(_track(99, RED_GK, rng, n=40, x_range=(0.0, 0.05)))
    res = {r.track_id: r for r in classify_tracks(tracks, LAB)}
    assert res[99].role == "goalkeeper" and res[99].team == "unknown"
