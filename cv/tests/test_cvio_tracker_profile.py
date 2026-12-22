"""T38 phase 2b: per-detector tracker defaults. A detector spec may carry tracker defaults that apply only when that detector
is selected and the config does not set the key itself; every other detector keeps the cv-io-v1 defaults byte for byte."""

from __future__ import annotations

import dataclasses
import json

import pytest

from sptb_cv.cvio.config import DEFAULTS, parse_config
from sptb_cv.detect.onnx_detector import DETECTOR_SPECS, tracker_profile_for
from sptb_cv.track.v2 import V2_RUN_DEFAULTS

TRACKER_KEYS = {"op_threshold", "low_conf_threshold", "lost_buffer", "min_consec"}

# what parse_config(...).as_dict()["tracker"] gave for a config without a tracker section before phase 2b
LEGACY_DEFAULT_TRACKER = {"name": "bytetrack", "op_threshold": 0.75, "low_conf_threshold": 0.35, "lost_buffer": 60, "min_consec": 2}
LEGACY_V2_TRACKER = {"name": "v2", "op_threshold": 0.75, "low_conf_threshold": 0.30, "lost_buffer": 25, "min_consec": 3}
LEGACY_MODELS = ("yolox-s", "yolox-m", "rf-detr-n", "rf-detr-s", "rf-detr-m")


def _cfg(model: str, tracker: dict | None = None) -> dict:
    raw = {"contract": "cv-io-v1", "detector": {"model": model}}
    if tracker is not None:
        raw["tracker"] = tracker
    return raw


@pytest.mark.parametrize("model", LEGACY_MODELS)
def test_existing_detectors_keep_the_default_tracker_settings_byte_for_byte(model):
    assert DETECTOR_SPECS[model].tracker_profile == ()
    got = parse_config(_cfg(model)).as_dict()
    assert got["tracker"] == LEGACY_DEFAULT_TRACKER
    assert json.dumps(got["tracker"], sort_keys=True) == json.dumps(LEGACY_DEFAULT_TRACKER, sort_keys=True)
    assert parse_config(_cfg(model, {"name": "v2"})).as_dict()["tracker"] == LEGACY_V2_TRACKER
    # the whole effective config of an existing detector differs from yolox-m's only by the model name
    assert {**got, "detector": {**got["detector"], "model": "yolox-m"}} == parse_config(_cfg("yolox-m")).as_dict()


def test_defaults_table_is_still_the_cv_io_v1_one():
    assert DEFAULTS["tracker"] == {"name": "bytetrack", "op_threshold": 0.75, "low_conf_threshold": 0.35, "lost_buffer": 60, "min_consec": 2}
    assert V2_RUN_DEFAULTS == {"op_threshold": 0.75, "low_conf_threshold": 0.30, "lost_buffer": 25, "min_consec": 3}


def _with_profile(monkeypatch, profile):
    spec = dataclasses.replace(DETECTOR_SPECS["yolox-m"], name="profiled", tracker_profile=profile)
    monkeypatch.setitem(DETECTOR_SPECS, "profiled", spec)


def test_a_profile_replaces_the_defaults_of_its_detector_only_and_the_config_still_wins(monkeypatch):
    _with_profile(monkeypatch, (("bytetrack", (("op_threshold", 0.8), ("low_conf_threshold", 0.5), ("lost_buffer", 90))),))
    t = parse_config(_cfg("profiled")).tracker
    assert (t.name, t.op_threshold, t.low_conf_threshold, t.lost_buffer, t.min_consec) == ("bytetrack", 0.8, 0.5, 90, 2)
    # a key the config sets itself is never replaced
    t = parse_config(_cfg("profiled", {"op_threshold": 0.6, "lost_buffer": 10})).tracker
    assert (t.op_threshold, t.low_conf_threshold, t.lost_buffer) == (0.6, 0.5, 10)
    # another detector next to it is unaffected
    assert parse_config(_cfg("yolox-m")).as_dict()["tracker"] == LEGACY_DEFAULT_TRACKER


def test_a_profile_is_per_tracker_name(monkeypatch):
    _with_profile(monkeypatch, (("bytetrack", (("op_threshold", 0.8),)), ("v2", (("min_consec", 2),))))
    assert parse_config(_cfg("profiled")).tracker.op_threshold == 0.8
    v2 = parse_config(_cfg("profiled", {"name": "v2"})).tracker
    assert (v2.op_threshold, v2.low_conf_threshold, v2.lost_buffer, v2.min_consec) == (0.75, 0.30, 25, 2)  # v2 defaults + its profile
    assert parse_config(_cfg("profiled", {"name": "botsort"})).as_dict()["tracker"] == {**LEGACY_DEFAULT_TRACKER, "name": "botsort"}


def test_profile_that_breaks_the_low_le_op_rule_is_a_usage_error(monkeypatch):
    from sptb_cv.cvio.errors import CvError

    _with_profile(monkeypatch, (("bytetrack", (("low_conf_threshold", 0.9),)),))
    with pytest.raises(CvError):
        parse_config(_cfg("profiled"))  # low 0.9 > op 0.75: same check as for a hand-written config


def test_every_registered_profile_uses_known_keys_and_valid_numbers():
    for name, spec in DETECTOR_SPECS.items():
        for tracker_name, items in spec.tracker_profile:
            assert tracker_name in ("bytetrack", "botsort", "v2"), name
            keys = [k for k, _ in items]
            assert set(keys) <= TRACKER_KEYS and len(keys) == len(set(keys)), (name, keys)
            assert parse_config(_cfg(name, {"name": tracker_name})).tracker is not None  # parses without a usage error


def test_tracker_profile_for_unknown_model_or_tracker_is_empty():
    assert tracker_profile_for("no-such-model", "bytetrack") == {}
    assert tracker_profile_for("yolox-m", "bytetrack") == {}


def test_t38_profile_applies_only_to_the_t38_detector_and_only_where_the_config_is_silent():
    p = parse_config(_cfg("person-rfdetr-s-t38")).tracker
    assert (p.name, p.op_threshold, p.low_conf_threshold, p.lost_buffer, p.min_consec) == ("bytetrack", 0.9, 0.1, 60, 2)
    v2 = parse_config(_cfg("person-rfdetr-s-t38", {"name": "v2"})).tracker
    assert (v2.op_threshold, v2.low_conf_threshold, v2.lost_buffer, v2.min_consec) == (0.9, 0.1, 25, 3)  # v2 defaults for the rest
    own = parse_config(_cfg("person-rfdetr-s-t38", {"op_threshold": 0.75, "low_conf_threshold": 0.35})).tracker
    assert (own.op_threshold, own.low_conf_threshold) == (0.75, 0.35)  # what the config says always wins
    assert parse_config(_cfg("person-rfdetr-s-t38", {"name": "botsort"})).as_dict()["tracker"] == {**LEGACY_DEFAULT_TRACKER, "name": "botsort"}
