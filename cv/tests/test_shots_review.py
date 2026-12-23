"""T37a: cases found by the second review (flash in a pan, short-shot chains, partition, dark clips)."""

from __future__ import annotations

import json
import warnings

import numpy as np
import pytest

from sptb_cv.camera.shots import analyze_video
from test_shots_detect import collect
from test_shots_synth import Camera, CloseUp, Scene, Stadium, blend, shot, write_video


def report(frames, stride=1, **kwargs):
    from sptb_cv.camera.shots import ShotCollector

    collector = ShotCollector(sample_stride=stride, **kwargs)
    for frame in frames[::stride]:
        collector.update(frame)
    return collector.finalize(len(frames))


def assert_partition(out, total):
    """Shots and fades cover every frame exactly once, in order."""
    cover = np.zeros(total, int)
    for s in out["shots"]:
        cover[s["start_frame"] : s["end_frame"] + 1] += 1
        assert (s["confidence"] is None) == (s["type"] == "unknown"), s
    last = -1
    for t in out["transitions"]:
        assert last < t["start_frame"] <= t["end_frame"] < total, out["transitions"]
        last = t["end_frame"]
        if t["type"] == "fade":
            cover[t["start_frame"] : t["end_frame"] + 1] += 1
    assert (cover == 1).all(), out["transitions"]
    json.dumps(out, allow_nan=False)


@pytest.mark.parametrize("seed,pan", [(200, 0.5), (200, 1.2), (202, 0.8), (203, 1.5)])
def test_one_frame_flash_in_a_pan_is_not_a_fade(seed, pan):
    base = shot(Camera(Stadium(seed), "main", seed, yaw=-18, pan=pan), 40)
    for at in (9, 22, 33):
        for colour in (250, 0):
            frames = list(base)
            frames[at] = np.full_like(base[0], colour)
            assert collect(frames) == [], (at, colour)


def test_flat_grey_picture_beside_black_does_not_divide_by_zero():
    grey = [np.full((180, 320, 3), 120, np.uint8)] * 20
    black = [np.zeros((180, 320, 3), np.uint8)] * 10
    with warnings.catch_warnings():
        warnings.simplefilter("error")
        report(grey + black + grey)


def test_chain_of_short_shots_does_not_move_the_first_cut():
    wide, close = shot(Scene("wide", 91), 60), shot(Scene("close", 92), 4)
    crowd, board = shot(Scene("crowd", 93), 4), shot(Scene("graphic", 94), 4)
    frames = wide[:30] + close + crowd + board + wide[30:]
    out = report(frames)
    assert_partition(out, len(frames))
    assert abs(out["shots"][0]["end_frame"] - 29) <= 1, out["transitions"]


def test_chain_of_shots_shorter_than_a_large_min_shot():
    parts = [shot(Scene(kind, 95 + i), n) for i, (kind, n) in
             enumerate([("wide", 40), ("close", 24), ("crowd", 24), ("graphic", 24), ("wide", 40)])]
    frames = [f for part in parts for f in part]
    out = report(frames, min_shot_frames=25)
    assert_partition(out, len(frames))
    assert abs(out["shots"][0]["end_frame"] - 39) <= 1, out["transitions"]


def test_overlapping_fades_are_merged():
    from sptb_cv.camera.shots import ShotCollector

    collector = ShotCollector(sample_stride=3, max_fade_frames=4)
    for frame in shot(Scene("wide", 96), 20):
        collector.update(frame)
    collector.detector.finish()
    collector.detector.flat_fades = [(13, 38), (15, 23)]
    collector.detector.finish = lambda: None
    out = collector.finalize(60)
    assert_partition(out, 60)
    assert [(t["start_frame"], t["end_frame"], t["approximate"]) for t in out["transitions"]] == [(13, 38, True)]


@pytest.mark.parametrize("seed", range(6))
def test_partition_holds_on_random_edits(seed):
    rng = np.random.default_rng(seed)
    size = (160, 90)
    pool = [shot(Scene(kind, 10 * seed + i, size), 20) for i, kind in enumerate(["wide", "close", "crowd", "graphic"])]
    flats = [np.full_like(pool[0][0], v) for v in (0, 255, 120)]
    for _ in range(12):
        frames = []
        for _ in range(int(rng.integers(1, 7))):
            part = pool[int(rng.integers(4))][: int(rng.choice([1, 2, 4, 6, 12, 20]))]
            how = rng.choice(["cut", "mix", "flat"])
            if frames and how != "cut":
                middle = part[0] if how == "mix" else flats[int(rng.integers(3))]
                n = int(rng.integers(2, 12))
                last = frames[-1]
                frames += [blend(last, middle, k / (n + 1)) for k in range(1, n + 1)]
                if how == "flat":
                    frames += [middle] * int(rng.integers(0, 5))
                    frames += [blend(middle, part[0], k / (n + 1)) for k in range(1, n + 1)]
            frames += part
        args = {
            "stride": int(rng.choice([1, 2, 3, 5, 50])),
            "min_shot_frames": int(rng.choice([1, 5, 12, 50])),
            "max_fade_frames": int(rng.choice([4, 10, 60, 250])),
        }
        assert_partition(report(frames, **args), len(frames))


def dimmed(frames, gain):
    return [(f * gain).astype(np.uint8) for f in frames]


@pytest.mark.parametrize("seed", [3, 5, 8])
def test_clip_that_starts_dim_is_not_black(seed):
    stadium = Stadium(seed)
    wide, close = shot(Camera(stadium, "main", seed), 42), shot(CloseUp(stadium, seed), 42)
    mixed = [blend(wide[29 + k], close[k - 1], k / 13) for k in range(1, 13)]
    for gain in (0.3, 0.2):
        got = collect(dimmed(wide[:30] + mixed + close[12:], gain))
        for t in got:
            assert t["start_frame"] >= 26, (gain, got)


def test_fade_in_from_true_black_still_found_with_noise():
    rng = np.random.default_rng(4)
    pictures = shot(Camera(Stadium(4), "main", 4), 50)
    black = [np.clip(rng.normal(0, 3, pictures[0].shape), 0, 255).astype(np.uint8) for _ in range(13)]
    frames = [blend(black[k], pictures[k], k / 13) for k in range(13)] + pictures[13:]
    got = collect(frames)
    assert [t["type"] for t in got] == ["fade"] and got[0]["start_frame"] <= 2 and abs(got[0]["end_frame"] - 12) <= 2, got


@pytest.mark.parametrize("colour", [(40, 140, 45), (45, 130, 50)])
def test_uniform_green_frame_is_unknown(colour):
    out = report([np.full((180, 320, 3), colour, np.uint8)] * 30)
    assert [(s["type"], s["confidence"]) for s in out["shots"]] == [("unknown", None)]


# -- dissolves between similar views ------------------------------------------------------------------


def pair(kind, seed):
    if kind == "close":
        return Scene("close", seed), Scene("close", seed + 101)
    if kind == "graphic_shifted":
        return Scene("graphic", seed), Scene("graphic", seed + 101)
    if kind == "graphic":  # another graphic: other colours, mirrored layout
        other = Scene("graphic", seed + 101)
        other.world = np.ascontiguousarray(other.world[:, ::-1, [1, 2, 0]])
        return Scene("graphic", seed), other
    stadium = Stadium(seed)
    return Camera(stadium, "main", seed, yaw=-8), Camera(stadium, "low", seed + 50, yaw=10)


KNOWN_MISS: dict[tuple[str, int], str] = {
    ("graphic_shifted", s): "the same graphic moved sideways looks like one camera motion" for s in (3, 4)
}


@pytest.mark.parametrize("kind,seed", [(k, s) for k in ("close", "graphic", "one_pitch") for s in (3, 4, 5, 6)]
                         + [("graphic_shifted", 3), ("graphic_shifted", 4)])
def test_dissolve_between_similar_views(request, kind, seed):
    if (kind, seed) in KNOWN_MISS:
        request.applymarker(pytest.mark.xfail(strict=False, reason=KNOWN_MISS[(kind, seed)]))
    a, b = pair(kind, seed)
    frames = shot(a, 30) + [blend(a.frame(30 + k - 1), b.frame(k - 1), k / 17) for k in range(1, 17)]
    frames += shot(b, 30, 16)
    got = collect(frames)
    assert [t["type"] for t in got] == ["fade"], got
    assert abs(got[0]["start_frame"] - 30) <= 2 and abs(got[0]["end_frame"] - 45) <= 2, got


# -- brightness ramps on a moving close-up -------------------------------------------------------------


@pytest.mark.parametrize("seed", [1, 26, 33, 59, 63])
def test_brightness_ramp_on_a_moving_close_up_is_not_a_fade(tmp_path, seed):
    close = CloseUp(Stadium(seed), seed)
    base = [close.frame(3 * k) for k in range(60)]
    wrong = []
    for first, last in ((1.0, 0.4), (1.0, 0.6), (0.5, 1.2)):
        for length in (10, 25, 45):
            gains = np.interp(np.arange(60), [3, 3 + length], [first, last])
            frames = [np.clip(f * g, 0, 255).astype(np.uint8) for f, g in zip(base, gains)]
            out = analyze_video(write_video(tmp_path / "v.avi", frames))["transitions"]
            if out:
                wrong.append((first, last, length, [(t["type"], t["start_frame"], t["end_frame"]) for t in out]))
    assert wrong == []


@pytest.mark.parametrize("gain", [0.6, 1.3])
@pytest.mark.parametrize("kind", ["close", "one_pitch"])
def test_dissolve_into_a_view_with_another_brightness_is_found(request, kind, gain):
    if (kind, gain) == ("close", 0.6):
        request.applymarker(pytest.mark.xfail(strict=False, reason="not found, also before the brightness rule"))
    if kind == "one_pitch":
        reason = "a brightness change with the same colours is never called a fade (plan: zero false on lighting change)"
        request.applymarker(pytest.mark.xfail(strict=False, reason=reason))
    a, b = pair(kind, 4)
    brighter = [np.clip(b.frame(k) * gain, 0, 255).astype(np.uint8) for k in range(46)]
    frames = shot(a, 30) + [blend(a.frame(30 + k - 1), brighter[k - 1], k / 17) for k in range(1, 17)]
    got = collect(frames + brighter[16:])
    assert [t["type"] for t in got] == ["fade"], got
    assert abs(got[0]["start_frame"] - 30) <= 2 and abs(got[0]["end_frame"] - 45) <= 2, got
