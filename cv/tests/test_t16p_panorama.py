"""T16p phase A tool: camera model maths and fit behaviour on synthetic data (no dataset needed)."""

from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import t16p_panorama as T  # noqa: E402

SIZE = (4096, 1080)


def _true_model(kind: str = "cylinder") -> T.Model:
    # pitch (m) -> ideal plane: a scale + tilt-like perspective, then the cylinder (f=1500, cy=500)
    hm = np.array([[30.0, 4.0, 40.0], [1.0, 12.0, -120.0], [0.0004, 0.012, 1.0]])
    if kind == "homography":
        hm = np.array([[30.0, 4.0, 2048.0], [1.0, 12.0, 400.0], [0.0004, 0.012, 1.0]])
        return T.Model("homography", hm, np.array([]), SIZE)
    return T.Model(kind, hm, np.array([1500.0, 500.0]) if kind == "cylinder" else np.array([-0.03, 0.01]), SIZE)


@pytest.mark.parametrize("kind", ["homography", "cylinder", "radial"])
def test_pixel_pitch_pixel_roundtrip_under_half_pixel(kind: str) -> None:
    m = _true_model(kind)
    rng = np.random.default_rng(1)
    pts = np.c_[rng.uniform(-50, 50, 200), rng.uniform(-30, 30, 200)]
    px = m.forward(pts)
    ok = np.isfinite(px).all(axis=1)
    back = m.forward(m.backward(px[ok]))
    assert np.abs(back - px[ok]).max() < 0.5


def test_cylinder_keeps_straight_pitch_lines_straight_in_the_plane_not_in_the_picture() -> None:
    m = _true_model("cylinder")
    t = np.linspace(-50, 50, 60)
    line = np.c_[t, np.full_like(t, 30.0)]  # a touchline
    px = m.forward(line)
    # in the picture the line is curved: deviation from the chord is clearly more than a pixel
    chord = px[0] + (px[-1] - px[0]) * np.linspace(0, 1, len(px))[:, None]
    assert np.abs(px - chord).max() > 5.0
    # but mapped back to the plane it is straight again
    plane = m.pixel_to_plane(px)
    # the projective image of a straight line is straight, and the undistort step recovers exactly that
    q = T.apply_h(m.hm, line)
    assert np.abs(plane - q).max() < 1e-6
    # (a straight pitch line is a straight line in the plane: collinear within 1e-6 px)
    d = q - q[0]
    cross = d[:, 0] * d[-1, 1] - d[:, 1] * d[-1, 0]
    assert np.abs(cross).max() / np.hypot(*d[-1]) < 1e-6


def _clicks_from(model: T.Model, a: float, b: float, noise: float, seed: int = 0) -> T.Clicks:
    rng = np.random.default_rng(seed)
    keys = FIT_KEYS
    known = [(tuple(model.forward(np.array([T.landmark(k, a, b)]))[0] + rng.normal(0, noise, 2)), k) for k in keys]
    online = []
    for k, line in (("touch-top#1", "touch-top"), ("touch-top#2", "touch-top"), ("touch-bot#1", "touch-bot"), ("touch-bot#2", "touch-bot")):
        s0, s1 = T.line_segment(line, a, b)
        t = rng.uniform(0.15, 0.85)
        p = model.forward(np.array([np.array(s0) * (1 - t) + np.array(s1) * t]))[0] + rng.normal(0, noise, 2)
        online.append((tuple(p), k))
    return T.Clicks(known=known, online=online)


FIT_KEYS = ["c-ctl", "c-ctr", "c-cbl", "c-cbr", "mid-top", "mid-bot", "spot", "circ-top", "circ-bot",
            "bigL-top", "bigL-bot", "bigR-top", "bigR-bot"]


def test_fit_recovers_a_synthetic_cylinder_and_pitch_size() -> None:
    truth = _true_model("cylinder")
    clicks = _clicks_from(truth, 52.0, 33.0, noise=0.5)
    m, (a, b), info = T.fit("cylinder", clicks, SIZE)
    assert abs(a - 52.0) < 0.6 and abs(b - 33.0) < 0.6
    rng = np.random.default_rng(5)
    pts = np.c_[rng.uniform(-45, 45, 300), rng.uniform(-28, 28, 300)]
    err = np.linalg.norm(m.backward(truth.forward(pts)) - pts, axis=1)
    assert np.median(err) < 0.5 and np.percentile(err, 95) < 1.0
    assert info["rms_px"] < 1.5


def test_single_homography_cannot_follow_a_curved_panorama() -> None:
    truth = _true_model("cylinder")
    clicks = _clicks_from(truth, 52.0, 33.0, noise=0.0)
    _, _, info = T.fit("homography", clicks, SIZE, fixed_ab=(52.0, 33.0))
    assert info["rms_px"] > 5.0  # a single homography leaves several pixels of curvature that the cylinder removes


def test_degenerate_clicks_do_not_give_a_model() -> None:
    truth = _true_model("cylinder")
    full = _clicks_from(truth, 52.0, 33.0, noise=0.0)
    with pytest.raises(ValueError):
        T.fit("cylinder", T.Clicks(known=full.known[:2], online=[]), SIZE)
    # NaN in a click must not silently produce a "valid" fit
    bad = T.Clicks(known=[((float("nan"), 1.0), full.known[0][1])] + full.known[1:], online=full.online)
    with pytest.raises(ValueError):
        T.fit("cylinder", bad, SIZE)


def test_zone_stats_splits_near_far_and_thirds() -> None:
    gt = np.array([[-40.0, -10.0], [0.0, -10.0], [40.0, -10.0], [-40.0, 10.0], [0.0, 10.0], [40.0, 10.0]])
    err = np.array([1.0, 2.0, 3.0, 4.0, 5.0, 6.0])
    z = T.zone_stats(err, gt, 52.5)
    assert z["far-left"]["median"] == 1.0 and z["far-centre"]["median"] == 2.0 and z["far-right"]["median"] == 3.0
    assert z["near-left"]["median"] == 4.0 and z["near-centre"]["median"] == 5.0 and z["near-right"]["median"] == 6.0
    assert z["all"]["n"] == 6


def test_foot_point_is_bottom_middle_of_the_box() -> None:
    row = np.zeros((1, 11))
    row[0, 3:7] = [100, 200, 40, 43]
    row[0, 7:9] = [1.5, -2.5]
    px, gt = T.foot_points(row)
    assert px.tolist() == [[120.0, 243.0]] and gt.tolist() == [[1.5, -2.5]]


def test_net13_reference_figure_reruns_from_committed_numbers_with_no_dataset() -> None:
    """The figure that tests/Sptb.Analytics.Tests/CylinderModelTests.cs checks: 13 fit points, 105 x 68 fixed, 12 held-out landmarks."""
    ref = T.net13_reference()
    assert (ref["n_fit"], ref["n_heldout"]) == (13, 12)
    assert ref["cylinder"]["median"] == pytest.approx(0.560, abs=0.005)
    assert ref["cylinder"]["max"] == pytest.approx(1.108, abs=0.005)
    assert ref["homography"]["median"] == pytest.approx(4.539, abs=0.01)  # geometric (reprojection-minimising) fit, not the DLT start
    assert ref["homography"]["median"] >= 3 * ref["cylinder"]["median"]
