"""T30 acceptance 1: synthetic pan/zoom with exact ground truth. Propagation, line refinement, lost -> UNKNOWN."""

from __future__ import annotations

import numpy as np
import pytest

from sptb_cv.camera.grass import ShotFilter, grass_ratio
from sptb_cv.camera.homography import apply_h, mean_pitch_error_m
from sptb_cv.camera.pitch_model import PitchSpec
from sptb_cv.camera.synth import Players, camera_h, render_texture, render_view, trajectory
from sptb_cv.camera.tracker import CameraParams, CameraTracker

SIZE = (640, 360)
SPEC = PitchSpec(105.0, 68.0, "assumed")


@pytest.fixture(scope="module")
def scene():
    tex, ppm = render_texture(SPEC, ppm=14)
    return tex, ppm


def _frames(scene, n, **kw):
    tex, ppm = scene
    hs = trajectory(n, **kw)
    players = Players(SPEC)
    for i, h in enumerate(hs):
        players.step()
        img = render_view(tex, ppm, h, SIZE, noise_seed=i)
        boxes = players.draw(img, h)
        yield i, img, boxes, np.linalg.inv(h)


def _params(**kw) -> CameraParams:
    return CameraParams(work_width=640, **kw)


def test_grass_ratio_and_shot_filter() -> None:
    green = np.full((360, 640, 3), (40, 140, 50), np.uint8)
    black = np.zeros((360, 640, 3), np.uint8)
    half = green.copy()
    half[:200] = (30, 30, 30)
    assert grass_ratio(green) > 0.95
    assert grass_ratio(black) < 0.01
    assert 0.3 < grass_ratio(half) < 0.5
    f = ShotFilter(enter_below=0.35, resume_above=0.45)
    assert f.is_pitch_view(0.9)
    assert not f.is_pitch_view(0.2)
    assert not f.is_pitch_view(0.40)  # hysteresis: stays off until the ratio recovers above 0.45
    assert f.is_pitch_view(0.5)
    assert f.is_pitch_view(0.40)


@pytest.mark.parametrize("refine", [True, False])
def test_pan_zoom_300_frames_stays_within_half_metre(scene, refine) -> None:
    n = 300
    first = True
    errs = []
    tr = None
    for i, img, boxes, h_true in _frames(scene, n):
        if first:
            tr = CameraTracker(SPEC, anchors={0: h_true}, params=_params(refine=refine), frame_size=SIZE)
            first = False
        row = tr.update(i, img, boxes)
        assert row.state in ("ok", "uncertain"), (i, row.state)
        errs.append(mean_pitch_error_m(row.h, h_true, (SIZE[1], SIZE[0])))
    assert errs[0] < 1e-6  # human anchor frame is exact
    assert max(errs) < 0.5, f"max error {max(errs):.3f} m at frame {int(np.argmax(errs))}"
    if refine:
        assert np.mean(errs[10:]) < 0.25


def test_sources_and_anchor_frame(scene) -> None:
    rows = []
    tr = None
    for i, img, boxes, h_true in _frames(scene, 40):
        if tr is None:  # a slightly sloppy anchor (6 px off): the line fit must correct it on the frames after it
            sloppy = h_true @ np.linalg.inv(np.array([[1.0, 0, 6.0], [0, 1.0, -5.0], [0, 0, 1.0]]))
            tr = CameraTracker(SPEC, anchors={0: sloppy}, params=_params(), frame_size=SIZE)
        rows.append(tr.update(i, img, boxes))
    assert rows[0].source == "human_anchor" and rows[0].anchor_frame == 0
    assert all(r.source in ("propagated", "refined") for r in rows[1:])
    assert all(r.anchor_frame == 0 for r in rows)
    assert any(r.source == "refined" for r in rows[1:])
    assert all(r.residual_px is not None for r in rows)


def test_line_refinement_pulls_back_a_drifted_homography(scene) -> None:
    tex, ppm = scene
    h_p2i = camera_h(78.0, 0.9, SIZE)  # a view with the box, the circle and several lines (well constrained)
    img = render_view(tex, ppm, h_p2i, SIZE, noise_seed=3)
    h_true = np.linalg.inv(h_p2i)
    # drift: 12 px shift, 3 % scale and a little rotation of the image -> several metres of error
    drift = np.array([[1.03, 0.008, 12.0], [-0.008, 1.03, -9.0], [0.0, 0.0, 1.0]])
    h_bad = h_true @ np.linalg.inv(drift)
    err_bad = mean_pitch_error_m(h_bad, h_true, (SIZE[1], SIZE[0]))
    assert err_bad > 1.0
    tr = CameraTracker(SPEC, anchors={}, params=_params(refine_max_shift_px=80.0), frame_size=SIZE)
    h_fix, info = tr.refine_with_lines(img, h_bad)
    assert info["applied"]
    err = mean_pitch_error_m(h_fix, h_true, (SIZE[1], SIZE[0]))
    assert err < 0.3, f"{err:.3f} m after refinement (before {err_bad:.2f} m)"
    assert info["residual_px"] < info["residual_before_px"]


def test_residual_is_high_for_a_wrong_homography(scene) -> None:
    tex, ppm = scene
    h_p2i = trajectory(100)[20]
    img = render_view(tex, ppm, h_p2i, SIZE)
    tr = CameraTracker(SPEC, anchors={}, params=_params(), frame_size=SIZE)
    good = tr.line_residual_px(img, np.linalg.inv(h_p2i))
    wrong = np.linalg.inv(h_p2i) @ np.array([[1, 0, 25.0], [0, 1, 18.0], [0, 0, 1.0]])
    bad = tr.line_residual_px(img, wrong)
    assert good is not None and good < 1.5
    assert bad is not None and bad > 8.0


def test_not_pitch_view_and_lost_frames_have_no_homography(scene) -> None:
    tr = None
    rows = {}
    frames = list(_frames(scene, 70))
    for i, img, boxes, h_true in frames:
        if tr is None:
            tr = CameraTracker(SPEC, anchors={0: h_true}, params=_params(), frame_size=SIZE)
        if 20 <= i < 30:
            img = np.zeros_like(img)  # no grass at all: close-up / graphic
        elif 40 <= i < 45:
            rng = np.random.default_rng(i)
            img = rng.integers(0, 255, img.shape, dtype=np.uint8)  # grass-coloured? no: noise -> not a pitch view
        rows[i] = tr.update(i, img, boxes)
    for i in range(20, 30):
        assert rows[i].state == "not_pitch_view" and rows[i].h is None and rows[i].residual_px is None
    assert rows[10].h is not None
    for i in range(40, 45):
        assert rows[i].h is None and rows[i].state in ("not_pitch_view", "lost")


def test_after_a_cut_the_camera_finds_the_pitch_again_by_itself(scene) -> None:
    """The picture jumps to a different pose: propagation breaks, then the automatic initialisation re-locks, with
    G1/G2 resolved by the heading of the last good homography (no anchor needed)."""
    tex, ppm = scene
    hs = trajectory(60)
    h_new = camera_h(76.0, 0.9, SIZE)
    tr = CameraTracker(SPEC, anchors={0: np.linalg.inv(hs[0])}, params=_params(init_every=3), frame_size=SIZE)
    for i in range(0, 30):
        tr.update(i, render_view(tex, ppm, hs[i], SIZE, noise_seed=i))
    rows = [tr.update(i, render_view(tex, ppm, h_new, SIZE, noise_seed=i)) for i in range(30, 60)]
    assert rows[0].info.get("auto_init"), "the jump cannot be followed frame to frame: the pitch is found from the lines"
    good = [r for r in rows if r.state in ("ok", "uncertain")]
    assert good, "automatic initialisation never re-locked"
    assert mean_pitch_error_m(good[-1].h, np.linalg.inv(h_new), (SIZE[1], SIZE[0])) < 0.5
    assert tr.auto_inits >= 1


def test_without_orientation_reference_the_fix_stays_unknown(scene) -> None:
    """Automatic fix without anchor and without a heading reference: geometry found, G1/G2 unknown -> H is UNKNOWN."""
    tex, ppm = scene
    h = camera_h(78.0, 0.9, SIZE)
    tr = CameraTracker(SPEC, anchors={}, params=_params(init_every=1), frame_size=SIZE)
    rows = [tr.update(i, render_view(tex, ppm, h, SIZE, noise_seed=i)) for i in range(8)]
    assert all(r.h is None and r.state == "lost" for r in rows)
    assert any(r.geom_state == "ok" for r in rows), "the geometry itself should have been found"
    assert any(r.info.get("reason") == "orientation_unknown" for r in rows)
    # with a heading reference the same view gives coordinates (either the true view or its half turn matches the hint)
    from sptb_cv.camera.autoinit import heading_deg
    hd = heading_deg(np.linalg.inv(h), SIZE)
    tr2 = CameraTracker(SPEC, anchors={}, params=_params(init_every=1), frame_size=SIZE, orientation_heading_deg=hd)
    rows2 = [tr2.update(i, render_view(tex, ppm, h, SIZE, noise_seed=i)) for i in range(8)]
    good = [r for r in rows2 if r.state == "ok"]
    assert good and mean_pitch_error_m(good[-1].h, np.linalg.inv(h), (SIZE[1], SIZE[0])) < 0.5


def test_new_anchor_recovers_lost_camera(scene) -> None:
    tex, ppm = scene
    hs = trajectory(80)
    tr = CameraTracker(SPEC, anchors={0: np.linalg.inv(hs[0]), 60: np.linalg.inv(hs[60])}, params=_params(), frame_size=SIZE)
    for i in range(0, 80):
        img = render_view(tex, ppm, hs[i], SIZE, noise_seed=i)
        if 20 <= i < 60:
            img = np.zeros_like(img)
        row = tr.update(i, img)
        if i == 60:
            assert row.state in ("ok", "uncertain") and row.source == "human_anchor" and row.h is not None
        if i == 70:
            assert mean_pitch_error_m(row.h, np.linalg.inv(hs[70]), (SIZE[1], SIZE[0])) < 0.5


def test_camera_state_is_picklable_and_resumable(scene) -> None:
    import pickle

    tex, ppm = scene
    hs = trajectory(60)
    imgs = [render_view(tex, ppm, h, SIZE, noise_seed=i) for i, h in enumerate(hs)]
    a = CameraTracker(SPEC, anchors={0: np.linalg.inv(hs[0])}, params=_params(), frame_size=SIZE)
    rows_a = [a.update(i, imgs[i]) for i in range(60)]
    b = CameraTracker(SPEC, anchors={0: np.linalg.inv(hs[0])}, params=_params(), frame_size=SIZE)
    for i in range(30):
        b.update(i, imgs[i])
    b = pickle.loads(pickle.dumps(b))
    rows_b = [b.update(i, imgs[i]) for i in range(30, 60)]
    for ra, rb in zip(rows_a[30:], rows_b):
        assert ra.state == rb.state
        assert np.array_equal(ra.h, rb.h)
        assert ra.residual_px == rb.residual_px
    assert a.summary()["frames"] == 60


def test_source_names_auto_init_and_relocalised(scene) -> None:
    from sptb_cv.camera.autoinit import heading_deg

    tex, ppm = scene
    h = camera_h(78.0, 0.9, SIZE)
    hd = heading_deg(np.linalg.inv(h), SIZE)
    # no anchor: the first frame is found from the lines
    tr = CameraTracker(SPEC, anchors={}, params=_params(init_every=1), frame_size=SIZE, orientation_heading_deg=hd)
    r0 = tr.update(0, render_view(tex, ppm, h, SIZE, noise_seed=0))
    assert r0.state == "ok" and r0.source == "auto_init"
    assert tr.update(1, render_view(tex, ppm, h, SIZE, noise_seed=1)).source in ("propagated", "refined")
    assert tr.summary()["sources"]["auto_init"] == 1
    # anchor, then a gap without grass, then the same view again: found again from a keyframe (no auto fit needed)
    tr2 = CameraTracker(SPEC, anchors={0: np.linalg.inv(h)}, params=_params(auto_init=False), frame_size=SIZE)
    rows = []
    for i in range(0, 20):
        img = render_view(tex, ppm, h, SIZE, noise_seed=i)
        rows.append(tr2.update(i, np.zeros_like(img) if 8 <= i < 13 else img))
    assert rows[0].source == "human_anchor"
    after = [r for r in rows[13:] if r.state in ("ok", "uncertain")]
    assert after and after[0].source == "relocalised", [r.source for r in rows[13:]]
    assert mean_pitch_error_m(after[0].h, np.linalg.inv(h), (SIZE[1], SIZE[0])) < 0.5


def test_ok_needs_two_line_directions(scene) -> None:
    """A view with only a touchline fits that line perfectly, but its position along the line is free: `uncertain`."""
    tex, ppm = scene
    h_one = camera_h(34.0, 2.0, SIZE, cy=0.0)  # looks along the touchline; no other marking in view
    h_many = camera_h(78.0, 0.9, SIZE)
    for h_p2i, expect in ((h_one, "uncertain"), (h_many, "ok")):
        tr = CameraTracker(SPEC, anchors={0: np.linalg.inv(h_p2i)}, params=_params(auto_init=False), frame_size=SIZE)
        row = tr.update(0, render_view(tex, ppm, h_p2i, SIZE))
        assert row.residual_px is not None and row.residual_px <= 2.0, row.residual_px
        assert row.state == expect, (expect, row.state, row.info)
    # the rule can be switched off
    tr = CameraTracker(SPEC, anchors={0: np.linalg.inv(h_one)}, params=_params(auto_init=False, require_two_directions=False),
                       frame_size=SIZE)
    assert tr.update(0, render_view(tex, ppm, h_one, SIZE)).state == "ok"
