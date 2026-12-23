"""T37a: hard cuts and fades on synthetic videos whose transitions are known."""

from __future__ import annotations

from functools import lru_cache

import numpy as np
import pytest

from sptb_cv.camera.shots import ShotCollector, analyze_video
from test_shots_synth import Camera, CloseUp, Scene, Stadium, blend, cuts, dissolve, shot, through, write_video


def run(tmp_path, frames, stride=1, **kwargs):
    return analyze_video(write_video(tmp_path / "v.avi", frames), sample_stride=stride, **kwargs)


def found(report, kind=None):
    return [(t["start_frame"], t["end_frame"]) for t in report["transitions"] if kind in (None, t["type"])]


def assert_cuts(report, marks, tol=2):
    got = report["transitions"]
    assert [t["type"] for t in got] == ["cut"] * len(marks), got
    for t, mark in zip(got, marks):
        assert t["start_frame"] == t["end_frame"]
        assert abs(t["start_frame"] - mark) <= tol, got


def assert_fade(report, span, tol=2):
    got = report["transitions"]
    assert [t["type"] for t in got] == ["fade"], got
    assert abs(got[0]["start_frame"] - span[0]) <= tol, (got, span)
    assert abs(got[0]["end_frame"] - span[1]) <= tol, (got, span)


CUT_PAIRS = [("wide", "close"), ("close", "wide"), ("wide", "wide"), ("wide", "graphic"),
             ("close", "close"), ("crowd", "wide"), ("graphic", "close"), ("wide", "black")]


@pytest.mark.parametrize("seed", [1, 2])
@pytest.mark.parametrize("a,b", CUT_PAIRS)
def test_hard_cut_found_once(tmp_path, a, b, seed):
    frames, marks = cuts(shot(Scene(a, seed), 30), shot(Scene(b, seed + 100), 30))
    assert_cuts(run(tmp_path, frames), marks)


def test_several_cuts_including_two_close_together(tmp_path):
    frames, marks = cuts(shot(Scene("wide", 4), 25), shot(Scene("close", 5), 8),
                         shot(Scene("wide", 6), 30), shot(Scene("graphic", 7), 20))
    assert_cuts(run(tmp_path, frames), marks)


def test_cut_between_same_structure_different_colour(tmp_path):
    a = shot(Scene("wide", 8, players=False), 30)
    b = [np.ascontiguousarray(f[:, :, [1, 2, 0]]) for f in shot(Scene("wide", 8, players=False), 30)]
    frames, marks = cuts(a, b)
    assert_cuts(run(tmp_path, frames), marks)


@pytest.mark.parametrize("length", [6, 8, 12, 25, 50])
@pytest.mark.parametrize("a,b,seed", [("wide", "close", 11), ("wide", "wide", 12), ("close", "graphic", 13)])
def test_dissolve(tmp_path, a, b, seed, length):
    frames, span = dissolve(Scene(a, seed), Scene(b, seed + 100), 30, length, 30)
    assert_fade(run(tmp_path, frames), span)


@pytest.mark.parametrize("colour", [0, 255])
@pytest.mark.parametrize("n,hold", [(4, 1), (6, 0), (12, 10), (25, 3)])
def test_fade_through_flat(tmp_path, colour, n, hold):
    frames, span = through(Scene("wide", 21), Scene("close", 22), 30, n, hold, n, 30, colour)
    assert_fade(run(tmp_path, frames), span)


@pytest.mark.parametrize("length", [8, 25])
def test_fade_in_at_start_and_out_at_end(tmp_path, length):
    a = Scene("wide", 31)
    black = np.zeros_like(a.frame(0))
    head = [blend(black, a.frame(k), k / (length + 1)) for k in range(0, length + 1)]
    frames = head + shot(a, 40, length + 1)
    assert_fade(run(tmp_path, frames), (0, length))
    tail = [blend(a.frame(40 + k - 1), black, k / (length + 1)) for k in range(1, length + 2)]
    frames = shot(a, 40) + tail
    assert_fade(run(tmp_path, frames), (40, len(frames) - 1))


def ramp_pan(v0, v1, n, sign=1):
    speeds = np.linspace(v0, v1, n)
    pos = np.concatenate([[0.0], np.cumsum(speeds)])
    return lambda k: (sign * float(pos[min(k, n)]), 0.0)


@pytest.mark.parametrize("sign", [1, -1])
@pytest.mark.parametrize("v0,v1", [(5, 5), (20, 20), (45, 45), (60, 60), (0, 60), (60, 0)])
@pytest.mark.parametrize("seed", [41])
def test_no_transition_in_fast_pan(tmp_path, seed, v0, v1, sign):
    frames = shot(Scene("wide", seed, pan=ramp_pan(v0, v1, 40, sign)), 40)
    assert found(run(tmp_path, frames)) == []


def test_no_transition_when_a_pan_starts_abruptly(tmp_path):
    scene = Scene("wide", 43, pan=lambda k: (0.0 if k < 20 else 55.0 * (k - 19), 0.0))
    assert found(run(tmp_path, shot(scene, 40))) == []


@pytest.mark.parametrize("step", [1.03, 1.08, 0.93])
def test_no_transition_in_fast_zoom(tmp_path, step):
    scene = Scene("wide", 44, zoom=lambda k: float(np.clip(step ** k, 0.5, 3.0)))
    assert found(run(tmp_path, shot(scene, 30))) == []


@pytest.mark.parametrize("flash", ["white", "black", "graphic"])
@pytest.mark.parametrize("kind", ["wide", "close"])
def test_no_transition_for_one_frame_flash(tmp_path, kind, flash):
    frames = shot(Scene(kind, 45), 50)
    frames[15] = Scene(flash, 46).frame(0)
    frames[30] = Scene(flash, 47).frame(0)
    frames[32] = Scene(flash, 47).frame(0)
    assert found(run(tmp_path, frames)) == []


def test_no_transition_for_flash_during_pan(tmp_path):
    frames = shot(Scene("wide", 48, pan=ramp_pan(30, 30, 40)), 40)
    frames[20] = Scene("white", 1).frame(0)
    assert found(run(tmp_path, frames)) == []


def lit(frames, gains, offsets=None):
    offsets = offsets if offsets is not None else [0.0] * len(frames)
    return [np.clip(f.astype(np.float32) * g + o, 0, 255).astype(np.uint8)
            for f, g, o in zip(frames, gains, offsets)]


@pytest.mark.parametrize("kind", ["wide", "close"])
@pytest.mark.parametrize("name", ["up", "down", "ramp", "flicker", "offset"])
def test_no_transition_for_lighting_change(tmp_path, kind, name):
    frames = shot(Scene(kind, 49), 60)
    gains = {"up": [1.0] * 30 + [1.6] * 30, "down": [1.0] * 30 + [0.45] * 30,
             "ramp": list(np.linspace(1.0, 0.4, 60)), "flicker": [1.0, 1.3, 0.8] * 20,
             "offset": [1.0] * 60}[name]
    offsets = [0.0] * 30 + [50.0] * 30 if name == "offset" else None
    assert found(run(tmp_path, lit(frames, gains, offsets))) == []


def test_no_transition_for_pan_with_lighting_change(tmp_path):
    frames = shot(Scene("wide", 50, pan=ramp_pan(15, 25, 40)), 40)
    assert found(run(tmp_path, lit(frames, [1.0] * 20 + [1.4] * 20))) == []


@pytest.mark.parametrize("speed", [8, 22, 40])
def test_no_transition_when_a_big_player_crosses_a_close_up(tmp_path, speed):
    scene = Scene("close", 51)
    frames = []
    for k, f in enumerate(shot(scene, 40)):
        x = -100 + speed * k
        if x < 420:
            f[20:180, max(0, x):max(0, x + 90)] = (30, 30, 190)
        frames.append(f)
    assert found(run(tmp_path, frames)) == []


@pytest.mark.parametrize("at", [20, 19])
def test_flash_exactly_at_a_cut_gives_one_cut(tmp_path, at):
    frames, marks = cuts(shot(Scene("wide", 52), 20), shot(Scene("close", 53), 20))
    frames[at] = Scene("white", 1).frame(0)
    assert_cuts(run(tmp_path, frames), marks)


def test_cut_during_pan_and_cut_then_pan(tmp_path):
    a = shot(Scene("wide", 54, pan=ramp_pan(25, 25, 30)), 30)
    b = shot(Scene("wide", 55, pan=ramp_pan(35, 35, 30, -1)), 30)
    frames, marks = cuts(a, b, shot(Scene("close", 56), 20), shot(Scene("wide", 57, pan=ramp_pan(0, 50, 25)), 25))
    assert_cuts(run(tmp_path, frames), marks)


@pytest.mark.parametrize("stride", [2, 3, 5])
def test_stride_cuts_and_fades(tmp_path, stride):
    frames, marks = cuts(shot(Scene("wide", 61), 47), shot(Scene("close", 62), 41), shot(Scene("wide", 63), 40))
    assert_cuts(run(tmp_path, frames, stride), marks, tol=stride)
    frames, span = dissolve(Scene("wide", 64), Scene("close", 65), 41, 30, 40)
    assert_fade(run(tmp_path, frames, stride), span, tol=max(2, stride))
    frames, span = through(Scene("wide", 66), Scene("close", 67), 41, 20, 5, 20, 40)
    assert_fade(run(tmp_path, frames, stride), span, tol=max(2, stride))


@pytest.mark.parametrize("stride", [2, 3, 5])
def test_stride_no_false_cut_with_moderate_pan(tmp_path, stride):
    frames = shot(Scene("wide", 68, pan=ramp_pan(6, 8, 80)), 80)
    frames[30] = Scene("white", 1).frame(0)  # 30 is sampled at strides 2, 3 and 5
    assert found(run(tmp_path, frames, stride)) == []


def test_image_memory_is_bounded(tmp_path):
    collector = ShotCollector()
    scene = Scene("wide", 71)
    base = shot(scene, 20)
    for i in range(600):
        collector.update(base[i % 20])
    assert collector.max_buffered_images <= 130
    assert collector.buffered_images <= collector.max_buffered_images


# -- two cameras of one stadium, colour casts, dimming, flashes on a sampled frame --------------------

SEEDS = [3, 4, 5, 6]


def collect(frames, stride=1, **kwargs):
    """The detector on in-memory frames (no codec), transitions only."""
    collector = ShotCollector(sample_stride=stride, **kwargs)
    for frame in frames[::stride]:
        collector.update(frame)
    return collector.finalize(len(frames))["transitions"]


@pytest.mark.parametrize("seed", SEEDS)
@pytest.mark.parametrize("other,t0", [("low", 0), ("end", 0), ("main", 500)])
def test_cut_between_two_cameras_of_one_pitch(tmp_path, seed, other, t0):
    stadium, rng = Stadium(seed), np.random.default_rng(seed)
    yaw = float(rng.uniform(-20, 20))
    turn = float(rng.uniform(-15, 15))
    if other == "main":  # same camera: under about 3 degrees only the players differ, which looks like no cut
        turn = float(np.copysign(rng.uniform(5, 15), turn))
    second = Camera(stadium, other, seed + 50, yaw=yaw + turn, t0=t0)
    frames, marks = cuts(shot(Camera(stadium, "main", seed, yaw=yaw), 20), shot(second, 20))
    assert_cuts(run(tmp_path, frames), marks)


@pytest.mark.parametrize("seed", SEEDS + [7, 8])
def test_cut_between_close_ups_in_the_same_kit(tmp_path, seed):
    stadium = Stadium(seed)
    frames, marks = cuts(shot(CloseUp(stadium, seed), 25), shot(CloseUp(stadium, seed + 40), 25))
    assert_cuts(run(tmp_path, frames), marks)


def cast(frames, gains, alphas):
    gains = np.array(gains, np.float32)
    return [np.clip(f * (1 + (gains - 1) * a), 0, 255).astype(np.uint8) for f, a in zip(frames, alphas)]


@lru_cache(maxsize=None)
def sixty(kind, seed):
    """60 frames of one camera, rendered once for all the casts and gains tried on them. Do not edit them."""
    stadium = Stadium(seed)
    if kind == "close":
        return tuple(shot(CloseUp(stadium, seed), 60))
    return tuple(shot(Camera(stadium, "main", seed, yaw=(seed % 5 - 2) * 8.0 if kind == "dim" else 0.0), 60))


STEP = [0.0] * 25 + [1.0] * 35
RAMP = list(np.clip((np.arange(60) - 15) / 20, 0, 1))


@pytest.mark.parametrize("seed", [23, 27, 31, 34])
@pytest.mark.parametrize("gains", [(0.95, 1, 1.05), (0.88, 1, 1.1), (0.7, 1, 1.25)])
def test_no_transition_for_white_balance_shift(seed, gains):
    for kind in ("close", "wide"):
        for name, alphas in (("step", STEP), ("ramp", RAMP)):
            assert collect(cast(sixty(kind, seed), gains, alphas)) == [], (kind, name)


@pytest.mark.parametrize("seed", [40, 45, 48, 51])
@pytest.mark.parametrize("gain", [0.4, 0.35, 0.3])
def test_no_transition_for_dimming(seed, gain):
    frames = sixty("dim", seed)
    for name, gains in (("step", [1.0] * 25 + [gain] * 35), ("ramp", list(np.interp(range(60), [10, 35], [1.0, gain])))):
        assert collect(lit(frames, gains)) == [], name


@pytest.mark.parametrize("seed", [60, 61, 63, 66])
@pytest.mark.parametrize("stride", [2, 3, 5])
def test_no_transition_for_flash_on_a_sampled_frame(stride, seed):
    stadium = Stadium(seed)
    close = CloseUp(stadium, seed)
    fast = [close.frame(3 * k) for k in range(60)]  # the same close-up moving three times as fast
    for name, frames in (("close", shot(close, 60)), ("fast_close", fast),
                         ("gentle_pan", shot(Camera(stadium, "main", seed, yaw=-15.0, pan=0.5), 60))):
        for colour in (252, 0):
            flashed = list(frames)
            flashed[30] = np.full_like(frames[0], colour)  # sampled at every stride used here
            assert collect(flashed, stride) == [], (name, colour)


def test_every_transition_says_whether_it_is_approximate(tmp_path):
    frames, _ = cuts(shot(Scene("wide", 81), 30), shot(Scene("close", 82), 30))
    assert [t["approximate"] for t in run(tmp_path, frames)["transitions"]] == [False]
    frames, _ = dissolve(Scene("wide", 83), Scene("close", 84), 30, 16, 30)
    assert [t["approximate"] for t in run(tmp_path, frames)["transitions"]] == [False]


@pytest.mark.parametrize("length", [75, 100])
def test_fade_longer_than_max_fade_is_never_reported_as_exact_but_narrow(length):
    frames, span = dissolve(Scene("wide", 85), Scene("close", 86), 40, length, 40)
    for t in collect(frames):
        covers = t["start_frame"] <= span[0] + 2 and t["end_frame"] >= span[1] - 2
        assert t["type"] == "cut" or covers or t["approximate"], t


def test_change_shorter_than_min_shot_at_either_end_is_not_a_cut():
    a, b = shot(Scene("wide", 87), 40), shot(Scene("close", 88), 40)
    assert collect(a[:3] + b) == []
    assert collect(a + b[:3]) == []
    assert [t["start_frame"] for t in collect(a[:5] + b)] == [5]
    assert [t["start_frame"] for t in collect(a + b[:5])] == [40]


@pytest.mark.parametrize("seed", SEEDS)
def test_one_small_camera_jolt_that_stays_is_not_a_cut(seed):
    stadium = Stadium(seed)
    before = Camera(stadium, "main", seed, noise=1.5)
    after = Camera(stadium, "main", seed, yaw=0.6, noise=1.5)
    assert collect([before.frame(k) for k in range(20)] + [after.frame(k) for k in range(20, 40)]) == []
