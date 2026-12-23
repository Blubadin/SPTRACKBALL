"""T37a synthetic accuracy sweep and added-time measurement.

    PYTHONPATH=cv/src python cv/benchmarks/T37/bench_shots.py [--seeds 8] [--out cv/benchmarks/T37]

Seeds start at 1000, away from the ones used by the tests. Synthetic pictures only: the numbers say
nothing about real matches.
"""

from __future__ import annotations

import argparse
import json
import platform
import sys
import tempfile
import time
from pathlib import Path

import cv2
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tests"))

from test_shots_synth import Camera, CloseUp, Scene, Stadium, cuts, dissolve, shot, through, write_video  # noqa: E402

from sptb_cv.camera.grass import WideAngleShotClassifier  # noqa: E402
from sptb_cv.camera.shots import ShotCollector, analyze_video  # noqa: E402

SIZES = [(320, 180), (640, 360), (426, 240)]
TYPES = {"wide": "wide", "close": "close", "graphic": "replay_graphic", "crowd": "unknown", "black": "unknown"}


def _pan(rng, size_low=0.0, size_high=60.0):
    v0, v1, sign = rng.uniform(size_low, size_high), rng.uniform(size_low, size_high), rng.choice([-1, 1])
    pos = np.concatenate([[0.0], np.cumsum(np.linspace(v0, v1, 40))])
    return lambda k: (sign * float(pos[min(k, 40)]), 0.0)


def cases(seed):
    """(group, frames, expected transitions) for one seed."""
    rng = np.random.default_rng(seed)
    size = SIZES[seed % len(SIZES)]
    kinds = ["wide", "close", "crowd", "graphic"]

    def scene(kind, offset, **kw):
        return Scene(kind, seed * 10 + offset, size, **kw)

    a, b = rng.choice(kinds, 2)
    n = int(rng.integers(12, 45))
    frames, marks = cuts(shot(scene(a, 1), n), shot(scene(b, 2), 30))
    yield f"cut", frames, [("cut", m, m) for m in marks]
    for group, same in (("cut_two_stadiums_wide", "wide"), ("cut_close_close", "close")):
        # Scene derives the shirt colour from its seed: a random second seed gives a random hue gap
        second = scene(same, int(rng.integers(2, 9)))
        frames, marks = cuts(shot(scene(same, 1), n), shot(second, 30))
        yield group, frames, [("cut", m, m) for m in marks]
    stadium = Stadium(seed)
    yaw, turn = float(rng.uniform(-20, 20)), float(rng.uniform(-15, 15))
    first = shot(Camera(stadium, "main", seed, size, yaw=yaw), n)
    other = Camera(stadium, str(rng.choice(["low", "end"])), seed + 50, size, yaw=yaw + turn)
    frames, marks = cuts(first, shot(other, 30))
    yield "cut_same_pitch_two_cameras", frames, [("cut", m, m) for m in marks]
    later = Camera(stadium, "main", seed + 60, size, yaw=yaw + turn, t0=500)
    frames, marks = cuts(first, shot(later, 30))
    yield "cut_same_camera_other_moment", frames, [("cut", m, m) for m in marks]
    frames, marks = cuts(shot(CloseUp(stadium, seed, size), n), shot(CloseUp(stadium, seed + 40, size), 30))
    yield "cut_close_close_same_kit", frames, [("cut", m, m) for m in marks]
    length = int(rng.integers(6, 51))
    a, b = rng.choice(["wide", "close", "graphic"], 2)
    frames, span = dissolve(scene(a, 3), scene(b, 4), 25, length, 25)
    yield "dissolve", frames, [("fade", *span)]
    n_f, hold = int(rng.integers(4, 26)), int(rng.integers(0, 12))
    frames, span = through(scene("wide", 5), scene("close", 6), 25, n_f, hold, n_f, 25, int(rng.choice([0, 255])))
    yield "fade_through", frames, [("fade", *span)]
    yield "pan", shot(scene("wide", 7, pan=_pan(rng)), 40), []
    step = float(rng.uniform(0.92, 1.1))
    yield "zoom", shot(scene("wide", 8, zoom=lambda k: float(np.clip(step**k, 0.5, 3.0))), 30), []
    frames = shot(scene(str(rng.choice(["wide", "close"])), 9, pan=_pan(rng, 0, 25)), 40)
    frames[int(rng.integers(8, 30))] = scene(str(rng.choice(["white", "black", "graphic"])), 10).frame(0)
    yield "flash", frames, []
    frames = shot(scene(str(rng.choice(["wide", "close"])), 11), 50)
    gain, offset = rng.uniform(0.4, 1.7), rng.uniform(-30, 40)
    frames = frames[:25] + [np.clip(f * gain + offset, 0, 255).astype(np.uint8) for f in frames[25:]]
    yield "lighting", frames, []


def matches(report, expected, tol):
    got = [(t["type"], t["start_frame"], t["end_frame"]) for t in report["transitions"]]
    return len(got) == len(expected) and all(
        g[0] == e[0] and abs(g[1] - e[1]) <= tol and abs(g[2] - e[2]) <= tol for g, e in zip(got, expected)
    ), got


def accuracy(seeds, strides, tmp):
    results, failures = {}, []
    for seed in range(1000, 1000 + seeds):
        for group, frames, expected in cases(seed):
            path = write_video(tmp / "a.avi", frames)
            for stride in strides:
                ok, got = matches(analyze_video(path, sample_stride=stride), expected, max(2, stride))
                entry = results.setdefault(f"stride{stride}", {}).setdefault(group, [0, 0])
                entry[0] += ok
                entry[1] += 1
                if not ok:
                    failures.append({"seed": seed, "group": group, "stride": stride, "expected": expected, "got": got})
        for kind, expected_type in TYPES.items():
            report = analyze_video(write_video(tmp / "a.avi", shot(Scene(kind, seed, SIZES[seed % 3]), 30)))
            got = [s["type"] for s in report["shots"]]
            entry = results.setdefault("types", {}).setdefault(kind, [0, 0])
            entry[0] += got == [expected_type]
            entry[1] += 1
            if got != [expected_type]:
                failures.append({"seed": seed, "group": f"type_{kind}", "got": got})
    return results, failures


def speed(size):
    """Milliseconds per frame added by the collector over the plain classifier (no decoding)."""
    base = []
    for i, (kind, pan) in enumerate([("wide", None), ("wide", 20), ("close", None)]):
        scene = Scene(kind, 77 + i, pan=None if pan is None else (lambda k: (20.0 * k, 0.0)))
        base += [cv2.resize(f, size) for f in shot(scene, 60)]
    base += dissolve(Scene("wide", 80), Scene("close", 81), 10, 30, 20)[0]
    base = [cv2.resize(f, size) if f.shape[1] != size[0] else f for f in base]

    def timed(classifier):
        out = []
        for frame in base * 2:
            start = time.perf_counter()
            classifier.update(frame)
            out.append((time.perf_counter() - start) * 1000.0)
        return np.array(out)

    plain = timed(WideAngleShotClassifier())
    collector = ShotCollector()
    full = timed(collector)
    start = time.perf_counter()
    collector.finalize(len(base) * 2)
    tail = (time.perf_counter() - start) * 1000.0 / (len(base) * 2)
    return {
        "frames": len(base) * 2,
        "scan_median_ms": round(float(np.median(plain)), 3),
        "with_shots_median_ms": round(float(np.median(full)), 3),
        "added_median_ms": round(float(np.median(full) - np.median(plain)), 3),
        "added_mean_ms": round(float(full.mean() - plain.mean() + tail), 3),
        "added_p95_ms": round(float(np.percentile(full, 95) - np.percentile(plain, 95)), 3),
    }


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--seeds", type=int, default=8)
    parser.add_argument("--speed-runs", type=int, default=3)
    parser.add_argument("--out", default=str(Path(__file__).parent))
    args = parser.parse_args()
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        results, failures = accuracy(args.seeds, (1, 3), Path(tmp))
        args.out_note = "development seeds 1000+; thresholds were tuned on synthetic pictures like these"
    payload = {
        "machine": f"Linux cloud container, {platform.machine()}, not the target PC",
        "opencv": cv2.__version__,
        "seeds": args.seeds,
        "note": args.out_note,
        "accuracy_pass_total": results,
        "failures": failures,
        "speed": {},
        "speed_runs": args.speed_runs,
        "speed_range_over_runs_added_mean_ms": {},
    }
    for width, height in ((1920, 1080), (1280, 720)):
        name = f"{width}x{height}"
        runs = [speed((width, height)) for _ in range(args.speed_runs)]
        means = [r["added_mean_ms"] for r in runs]
        payload["speed"][name] = runs[-1]
        payload["speed_range_over_runs_added_mean_ms"][name] = [min(means), max(means)]
    (out / "results.json").write_text(json.dumps(payload, indent=1) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in payload.items() if k != "failures"}, indent=1))
    for f in failures:
        print(f)


if __name__ == "__main__":
    main()
