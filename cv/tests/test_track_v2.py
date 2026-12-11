"""Tracker v2 (T29): Kalman, association cost, offline merge. Synthetic people walking in image coordinates (no
calibration: distances are in 'pixels per metre' units taken from the box heights) with known shirt colours."""

from __future__ import annotations

import pickle

import numpy as np
import pytest

from sptb_cv.track.runners import OnlineTracker, TrackerConfig
from sptb_cv.track.v2 import TrackerV2, TrackletSummary, V2Params, merge_tracklets

H_PX = 60.0  # box height of a 1.75 m person -> 34.3 px per metre
W_PX = 24.0
PPM = H_PX / 1.75
RED = np.array([40.0, 5.0, 30.0])  # team A shirt (HSV-circle feature)
BLUE = np.array([-10.0, 38.0, 25.0])  # team B shirt
YELLOW = np.array([8.0, -40.0, 55.0])  # referee


def box(foot_x: float, foot_y: float) -> list[float]:
    return [foot_x - W_PX / 2, foot_y - H_PX, foot_x + W_PX / 2, foot_y]


class Person:
    def __init__(self, name, path, colour, gone=()):
        self.name, self.path, self.colour, self.gone = name, path, colour, set(gone)


def straight(x0, y0, vx_mps, vy_mps=0.0):
    """Foot point of a person walking at (vx, vy) metres/second (25 fps)."""
    return lambda f: (x0 + vx_mps * PPM * f / 25.0, y0 + vy_mps * PPM * f / 25.0)


def simulate(people, frames, tracker, score=0.9, noise=0.0, seed=0):
    """Feed the detections of every person that is present; returns {frame: {person name: track id}} by nearest box."""
    rng = np.random.default_rng(seed)
    out = {}
    for f in range(frames):
        boxes, cols, who = [], [], []
        for p in people:
            if f in p.gone:
                continue
            x, y = p.path(f)
            x, y = x + rng.normal(0, noise), y + rng.normal(0, noise)
            boxes.append(box(x, y))
            cols.append(p.colour)
            who.append(p.name)
        b = np.asarray(boxes).reshape(-1, 4)
        s = np.full(len(b), score)
        if isinstance(tracker, TrackerV2):
            ids, tb, _ = tracker.update(b, s, colours=np.asarray(cols).reshape(-1, 3))
        else:
            ids, tb, _ = tracker.update(b, s)
        row = {}
        for i, tbox in zip(ids, tb):
            j = int(np.argmin(np.abs(b - tbox).sum(axis=1)))
            row[who[j]] = int(i)
        out[f] = row
    return out


def ids_of(res, name):
    return [r[name] for r in res.values() if name in r]


def bytetrack():
    return OnlineTracker(TrackerConfig("bytetrack", 25.0, 0.35, 100, 0.75, 60, 0.75, 0.75, 2))


# ---------------------------------------------------------------------------------------------------------------------
# Kalman


def test_kalman_estimates_speed_and_predicts_ground_position():
    """A person walking at 3 m/s: after a second the filter knows the speed and the predicted next foot point is
    within a few centimetres of the truth (in metres, through the box-height scale)."""
    tr = TrackerV2(V2Params(merge=False))
    path = straight(100.0, 400.0, 3.0, 0.0)
    for f in range(25):
        x, y = path(f)
        tr.update(np.array([box(x, y)]), np.array([0.9]), colours=RED.reshape(1, 3))
    t = tr.active[0]
    assert t.vx / PPM == pytest.approx(3.0, abs=0.15)  # m/s
    assert abs(t.vy / PPM) < 0.15
    tr._predict(t, 1 / 25.0)
    nx, ny = path(25)
    assert abs(t.x - nx) / PPM < 0.05 and abs(t.y - ny) / PPM < 0.05


def test_kalman_pitch_mode_runs_in_metres():
    """With a homography the filter works in metres on the pitch: 2 m/s along x is 2 m/s in the state."""
    h = np.array([[0.05, 0.0, 0.0], [0.0, 0.05, 0.0], [0.0, 0.0, 1.0]])  # 1 px = 0.05 m
    tr = TrackerV2(V2Params(merge=False))
    for f in range(40):
        x = 100.0 + 2.0 / 0.05 * f / 25.0  # 2 m/s
        tr.update(np.array([box(x, 300.0)]), np.array([0.9]), h_img2pitch=h)
    t = tr.active[0]
    assert t.s == pytest.approx(1.0)
    assert t.vx == pytest.approx(2.0, abs=0.1)


def test_iou_term_is_only_used_in_image_mode():
    """In pitch mode the track is in metres and the detection box in pixels: an IoU of the two is meaningless, so the term
    is skipped (it must not add anything, not even by chance overlap near the image origin)."""
    h = np.array([[0.05, 0.0, 0.0], [0.0, 0.05, 0.0], [0.0, 0.0, 1.0]])  # 1 px = 0.05 m
    det = np.array([box(10.0, 60.0)])  # near the pixel origin, where a metre-valued "box" would overlap it
    costs = {}
    for w_iou in (0.0, 4.0):
        tr = TrackerV2(V2Params(merge=False, w_iou=w_iou, min_hits=1))
        for _ in range(3):
            tr.update(det, np.array([0.9]), h_img2pitch=h)
        pos, sc, _ = tr._ground(det, h)
        costs[w_iou] = tr._cost(tr.active, pos, sc, np.array([60.0]), None, 3.5, det)
    assert np.isfinite(costs[0.0]).all()
    assert costs[4.0] == pytest.approx(costs[0.0])
    # in image mode the term is there: a detection shifted by half a box width costs more with it
    shifted = np.array([box(10.0 + W_PX / 2, 60.0)])
    img = {}
    for w_iou in (0.0, 4.0):
        tr = TrackerV2(V2Params(merge=False, w_iou=w_iou, min_hits=1))
        for _ in range(3):
            tr.update(det, np.array([0.9]), None)
        pos, sc, _ = tr._ground(shifted, None)
        img[w_iou] = tr._cost(tr.active, pos, sc, np.array([60.0]), None, 3.5, shifted)[0, 0]
    assert img[4.0] > img[0.0] + 1.0


# ---------------------------------------------------------------------------------------------------------------------
# association


def test_two_walkers_cross_in_front_of_each_other_keep_their_ids():
    """Two people with different shirts walk toward each other and cross with their boxes almost on top of each other."""
    a = Person("A", straight(100, 400, 1.6), RED)
    b = Person("B", straight(500, 404, -1.6), BLUE)
    res = simulate([a, b], 140, TrackerV2(), noise=0.6)
    for name in "AB":
        seq = ids_of(res, name)
        assert len(seq) > 100 and len(set(seq)) == 1, f"{name} changed id: {sorted(set(seq))}"
    assert ids_of(res, "A")[0] != ids_of(res, "B")[0]


def test_referee_walks_through_two_players_without_a_swap():
    """A referee (yellow) crosses a pair of players of the same team standing/walking close together."""
    p1 = Person("P1", straight(300, 400, 0.3), RED)
    p2 = Person("P2", straight(330, 402, 0.3), RED)
    ref = Person("R", straight(120, 401, 2.2), YELLOW)
    res = simulate([p1, p2, ref], 150, TrackerV2(), noise=0.6)
    for name in ("P1", "P2", "R"):
        seq = ids_of(res, name)
        assert len(set(seq)) == 1, f"{name} changed id: {sorted(set(seq))}"
    assert len({ids_of(res, n)[0] for n in ("P1", "P2", "R")}) == 3


def _bounce(t_meet=60, v=1.4):
    """Walk toward a meeting point (reached at frame t_meet), touch it, walk back: a straight-line motion model would
    swap the two people there."""
    reach = v * PPM * t_meet / 25.0  # pixels from the start to the meeting point

    def travelled(f):
        return v * PPM * (min(f, 2 * t_meet - f) if f < 2 * t_meet else 0) / 25.0

    def left(f):
        return (300.0 - reach + travelled(f), 400.0)

    def right(f):
        return (300.0 + reach - travelled(f), 402.0)

    return left, right


def test_two_people_who_meet_and_turn_back_keep_their_ids_by_shirt_colour():
    left, right = _bounce()
    a, b = Person("A", left, RED), Person("B", right, BLUE)
    res = simulate([a, b], 120, TrackerV2(), noise=0.5)
    assert len(set(ids_of(res, "A"))) == 1 and len(set(ids_of(res, "B"))) == 1
    assert ids_of(res, "A")[0] != ids_of(res, "B")[0]


def test_without_colour_the_same_meeting_is_ambiguous_and_colour_is_what_decides():
    """Documents why the colour term exists: motion alone follows the straight-line guess through the meeting point."""
    left, right = _bounce()
    a, b = Person("A", left, RED), Person("B", right, BLUE)
    res = simulate([a, b], 120, TrackerV2(V2Params(w_colour=0.0, colour_hard=1e9)), noise=0.5)
    assert len(set(ids_of(res, "A"))) > 1 or len(set(ids_of(res, "B"))) > 1


def test_person_missing_for_one_second_comes_back_with_the_same_id():
    a = Person("A", straight(100, 400, 1.5), RED, gone=range(50, 75))  # 25 frames = 1 s
    b = Person("B", straight(400, 300, -1.0), BLUE)
    res = simulate([a, b], 140, TrackerV2(), noise=0.5)
    assert len(set(ids_of(res, "A"))) == 1
    assert 50 not in {f for f, r in res.items() if "A" in r}  # the gap is not filled (UNKNOWN stays a gap)


def test_far_away_new_person_does_not_inherit_a_lost_track():
    """A lost track must not take a box that is farther away than a person can run in the time since it was lost."""
    a = Person("A", straight(100, 400, 0.0), RED, gone=range(30, 200))
    c = Person("C", straight(560, 400, 0.0), RED)
    c.gone = set(range(0, 40))  # C appears at frame 40, 16 m away from where A vanished
    res = simulate([a, c], 100, TrackerV2(), noise=0.4)
    assert ids_of(res, "A")[0] != ids_of(res, "C")[0]


def test_unknown_colour_is_neutral_not_a_veto():
    """NaN colours (box too small to judge) neither help nor block: tracking works as with motion alone."""
    a = Person("A", straight(100, 400, 1.4), np.full(3, np.nan))
    res = simulate([a], 80, TrackerV2(), noise=0.4)
    assert len(set(ids_of(res, "A"))) == 1


# ---------------------------------------------------------------------------------------------------------------------
# merge


def _summary(tid, k0, k1, x0, x1, colour=RED, vx=0.0, y=400.0, rows=30):
    return TrackletSummary(tid, k0, k1, k0 / 25.0, k1 / 25.0, rows, (x0, y), (x1, y), (vx, 0.0), PPM, PPM,
                           tuple(colour), tuple(colour))


def test_merge_links_a_track_that_ended_with_one_that_started_nearby():
    s = [_summary(1, 0, 100, 100, 160), _summary(2, 150, 300, 175, 260)]
    assert merge_tracklets(s, V2Params()) == {1: 1, 2: 1}


def test_merge_never_links_tracks_that_exist_at_the_same_time():
    s = [_summary(1, 0, 200, 100, 160), _summary(2, 150, 300, 170, 260)]  # overlap frames 150..200
    assert merge_tracklets(s, V2Params()) == {1: 1, 2: 2}
    s = [_summary(1, 0, 100, 100, 160), _summary(2, 100, 300, 160, 260)]  # same frame (touching)
    assert merge_tracklets(s, V2Params()) == {1: 1, 2: 2}


def test_merge_refuses_an_impossible_run_and_a_different_shirt():
    far = [_summary(1, 0, 100, 100, 160), _summary(2, 110, 300, 100 + 60 * PPM * 3, 900)]  # ~60+ m in 0.4 s
    assert merge_tracklets(far, V2Params())[2] == 2
    colour = [_summary(1, 0, 100, 100, 160, RED), _summary(2, 150, 300, 175, 260, YELLOW)]
    assert merge_tracklets(colour, V2Params())[2] == 2


def test_merge_gap_longer_than_the_limit_is_not_linked():
    s = [_summary(1, 0, 100, 100, 160), _summary(2, 100 + 25 * 9, 500, 160, 260)]  # 9 s > max_gap_s 8
    assert merge_tracklets(s, V2Params()) == {1: 1, 2: 2}


def test_merge_one_successor_per_predecessor():
    """Two tracks end near each other and one starts: only one of them is continued; the other stays alone."""
    s = [_summary(1, 0, 100, 100, 160), _summary(2, 0, 100, 100, 162), _summary(3, 130, 300, 170, 260)]
    m = merge_tracklets(s, V2Params())
    assert sorted(m.values()).count(3) == 0
    assert len({m[1], m[2], m[3]}) == 2  # exactly one link


def test_merge_chain_of_three_gets_one_id():
    s = [_summary(1, 0, 100, 100, 150), _summary(2, 125, 200, 160, 200), _summary(3, 230, 300, 210, 260)]
    assert merge_tracklets(s, V2Params()) == {1: 1, 2: 1, 3: 1}


def test_merge_off_is_identity():
    s = [_summary(1, 0, 100, 100, 160), _summary(2, 150, 300, 175, 260)]
    assert merge_tracklets(s, V2Params(merge=False)) == {1: 1, 2: 2}


def test_tracker_merge_map_on_a_person_whose_track_was_cut():
    """End to end: a person undetected for 6 s (longer than max_lost_s) is a new track online; the offline merge puts
    the two back together, and the frames in between stay without rows."""
    a = Person("A", straight(100, 400, 0.4), RED, gone=range(60, 210))  # 6 s gap
    res = simulate([a], 300, tr := TrackerV2(V2Params(max_lost_s=2.0)), noise=0.3)
    ids = ids_of(res, "A")
    assert len(set(ids)) == 2  # online: two tracks
    mp = tr.merge_map()
    assert len({mp[i] for i in ids}) == 1
    assert not any(60 <= f < 210 and "A" in r for f, r in res.items())  # nothing invented in the gap


# ---------------------------------------------------------------------------------------------------------------------
# plumbing


def test_deterministic_and_picklable():
    people = [Person("A", straight(100, 400, 1.6), RED), Person("B", straight(500, 404, -1.6), BLUE)]
    r1 = simulate(people, 80, TrackerV2(), noise=0.5, seed=4)
    r2 = simulate(people, 80, TrackerV2(), noise=0.5, seed=4)
    assert r1 == r2  # identical ids frame by frame

    tr = TrackerV2()
    simulate(people, 40, tr, noise=0.5, seed=4)
    clone = pickle.loads(pickle.dumps(tr))  # checkpoint round trip keeps the full state
    assert clone.k == tr.k and [t.out_id for t in clone.active] == [t.out_id for t in tr.active]
    b = np.array([box(250.0, 400.0)])
    a1 = tr.update(b, np.array([0.9]), colours=RED.reshape(1, 3))
    a2 = clone.update(b, np.array([0.9]), colours=RED.reshape(1, 3))
    assert np.array_equal(a1[0], a2[0]) and np.array_equal(a1[1], a2[1])


def test_output_contract_matches_online_tracker():
    tr = TrackerV2()
    ids, boxes, scores = tr.update(np.empty((0, 4)), np.empty((0,)))
    assert ids.dtype == np.int64 and boxes.shape == (0, 4) and scores.shape == (0,)
    for f in range(3):
        ids, boxes, scores = tr.update(np.array([box(100.0 + f, 300.0)]), np.array([0.9]))
    assert ids.tolist() == [1] and boxes.shape == (1, 4) and scores.tolist() == [0.9]


def test_timestamp_mode_requires_timestamp():
    tr = TrackerV2(timestamp_mode=True)
    with pytest.raises(ValueError):
        tr.update(np.empty((0, 4)), np.empty((0,)))


def test_hsv_feature_equals_the_t14_decision_colour_and_is_unknown_for_tiny_boxes():
    """The fast colour used inside the tracker must give the same numbers as T14's crop_features (called, not edited)."""
    from sptb_cv.team.features import crop_features
    from sptb_cv.track.v2 import hsv_feature

    rng = np.random.default_rng(7)
    img = rng.integers(0, 255, size=(300, 400, 3), dtype=np.uint8)
    img[:, :150] = (40, 160, 50)  # grass-green strip: removed as grass by both
    for box_ in ([20, 30, 60, 110], [200, 40, 232, 120], [100, 100, 140, 190], [250, 120, 300, 250]):
        want = crop_features(img, np.array(box_, float))
        got = hsv_feature(img, np.array(box_, float))
        assert (want is None) == (got is None)
        if want is not None:
            np.testing.assert_allclose(got, want[1], atol=1e-9)
    assert hsv_feature(img, np.array([10.0, 10.0, 14.0, 20.0])) is None  # smaller than the minimum box


def test_colour_is_only_measured_where_it_matters():
    """An isolated walker's detection needs no colour crop after the track has its first samples; a crowded one does."""
    calls = {"n": 0}
    img = np.zeros((600, 800, 3), dtype=np.uint8)

    import sptb_cv.track.v2 as v2mod

    real = v2mod.hsv_feature

    def counting(bgr, bx):
        calls["n"] += 1
        return real(bgr, bx)

    v2mod.hsv_feature = counting
    try:
        tr = TrackerV2(V2Params(colour_every=1000))
        for f in range(60):
            x, y = straight(100, 400, 1.2)(f)
            tr.update(np.array([box(x, y)]), np.array([0.9]), frame=img)
        alone = calls["n"]
        assert alone <= 6, alone  # birth + the first samples only, not one per frame
        calls["n"] = 0
        tr2 = TrackerV2(V2Params(colour_every=1000))
        for f in range(60):
            xa, ya = straight(100, 400, 1.2)(f)
            xb, yb = straight(100, 405, 1.2)(f)  # a second person walking right next to the first
            tr2.update(np.array([box(xa, ya), box(xb + 14, yb)]), np.array([0.9, 0.9]), frame=img)
        assert calls["n"] > 60  # ambiguous association: colour checked every frame
    finally:
        v2mod.hsv_feature = real
