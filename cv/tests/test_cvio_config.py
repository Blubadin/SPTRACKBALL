"""cv-io-v1 §2 config parsing, auto tiles, and the effective config written to the manifest."""

from __future__ import annotations

import copy

import pytest

from sptb_cv.cvio.config import (
    CONTRACT,
    parse_config,
    resolve_batch,
    resolve_tiles,
)
from sptb_cv.cvio.errors import CvError

EXAMPLE = {
    "contract": "cv-io-v1",
    "detector": {
        "model": "yolox-m",
        "strategy": "tiled",
        "tiles": "auto",
        "min_score": 0.1,
        "batch": "auto",
        "detect_stride": 1,
    },
    "tracker": {
        "name": "bytetrack",
        "op_threshold": 0.75,
        "low_conf_threshold": 0.35,
        "lost_buffer": 60,
        "min_consec": 2,
    },
    "pitch_polygon": [[0, 0], [100, 0], [100, 50]],
    "team": {"enabled": False, "references": None},
    "frames": {"start": 0, "end": None},
    "checkpoint_every": 500,
}


def _usage(raw: dict) -> CvError:
    with pytest.raises(CvError) as err:
        parse_config(raw)
    assert err.value.code == "usage"
    assert err.value.exit_code == 64
    return err.value


class TestParse:
    def test_contract_example_parses(self) -> None:
        cfg = parse_config(copy.deepcopy(EXAMPLE))
        assert CONTRACT == "cv-io-v1"
        assert cfg.detector.model == "yolox-m"
        assert cfg.detector.detect_stride == 1
        assert cfg.tracker.op_threshold == 0.75
        assert cfg.pitch_polygon == [[0.0, 0.0], [100.0, 0.0], [100.0, 50.0]]
        assert cfg.frames_start == 0 and cfg.frames_end is None
        assert cfg.checkpoint_every == 500

    def test_missing_optional_keys_get_recorded_defaults(self) -> None:
        cfg = parse_config({"contract": "cv-io-v1"})
        req = cfg.as_dict()
        # every default is visible (no hidden defaults)
        assert req["detector"]["model"] == "yolox-m"
        assert req["detector"]["tiles"] == "auto"
        assert req["tracker"]["name"] == "bytetrack"
        assert req["pitch_polygon"] is None
        assert req["frames"] == {"start": 0, "end": None}
        assert req["checkpoint_every"] == 500

    @pytest.mark.parametrize(
        "mutate",
        [
            lambda c: c.update(contract="cv-io-v2"),
            lambda c: c.update(unknown_key=1),
            lambda c: c["detector"].update(bogus=True),
            lambda c: c["detector"].update(strategy="pyramid"),
            lambda c: c["detector"].update(detect_stride=0),
            lambda c: c["detector"].update(min_score=1.5),
            lambda c: c["detector"].update(batch="sometimes"),
            lambda c: c["tracker"].update(name="sort"),
            lambda c: c["tracker"].update(lost_buffer=-1),
            lambda c: c.update(pitch_polygon=[[0, 0], [1, 1]]),
            lambda c: c.update(frames={"start": 10, "end": 5}),
            lambda c: c.update(frames={"start": -1, "end": None}),
            lambda c: c.update(checkpoint_every=0),
            lambda c: c["team"].update(enabled="yes"),
            lambda c: c["team"].update(references=[1, 2]),
            lambda c: c["team"].update(references={"a": {"kit": [1, 2]}}),
            lambda c: c["team"].update(references={"a": {"kit": [1, 2, 300]}}),
            lambda c: c["team"].update(references={"a": {"kit": [1, 2, 3], "shorts": [1, 2, 3]}}),
            lambda c: c["team"].update(references={"c": {"kit": [1, 2, 3]}}),
            lambda c: c["team"].update(references={"referee": [[0, 0]]}),
        ],
    )
    def test_invalid_values_are_usage_errors(self, mutate) -> None:
        raw = copy.deepcopy(EXAMPLE)
        mutate(raw)
        _usage(raw)

    def test_explicit_tiles_object(self) -> None:
        raw = copy.deepcopy(EXAMPLE)
        raw["detector"]["tiles"] = {"rows": 2, "cols": 3}
        cfg = parse_config(raw)
        assert cfg.detector.tiles == {"rows": 2, "cols": 3}


class TestAutoTiles:
    def test_panorama_uses_t03_1x8_band(self) -> None:
        plan = resolve_tiles("auto", "tiled", width=4096, height=1084, model_input=(640, 640))
        assert (plan.rows, plan.cols) == (1, 8)
        assert (plan.y_min_frac, plan.y_max_frac, plan.overlap) == (0.06, 0.78, 0.18)
        assert len(plan.boxes) == 8
        assert "T03" in plan.reason

    def test_16_9_scales_players_like_the_validated_panorama(self) -> None:
        plan = resolve_tiles("auto", "tiled", width=1920, height=1080, model_input=(640, 640))
        assert plan.rows * plan.cols > 1
        assert plan.min_input_scale >= 0.8
        assert plan.y_min_frac == 0.0 and plan.y_max_frac == 1.0
        assert plan.reason

    def test_full_frame_strategy_has_one_region(self) -> None:
        plan = resolve_tiles("auto", "full_frame", width=1920, height=1080, model_input=(640, 640))
        assert plan.boxes == [(0, 0, 1920, 1080)]

    def test_explicit_grid_on_panorama(self) -> None:
        plan = resolve_tiles({"rows": 1, "cols": 2}, "tiled", width=1280, height=384, model_input=(640, 640))
        assert (plan.rows, plan.cols) == (1, 2)
        assert plan.boxes[0][0] == 0 and plan.boxes[-1][2] == 1280


class TestBatch:
    def test_auto_uses_dynamic_model_when_available(self) -> None:
        b = resolve_batch("auto", num_regions=8, has_dynamic_variant=True)
        assert b.batch_size == 8 and b.onnx_variant == "dynamic_batch"

    def test_off_runs_tile_by_tile_on_the_same_model(self) -> None:
        # only the batching differs between batch on and off (fair speed comparison)
        b = resolve_batch(False, num_regions=8, has_dynamic_variant=True)
        assert b.batch_size == 1 and b.onnx_variant == "dynamic_batch"

    def test_off_without_dynamic_variant_uses_static_model(self) -> None:
        b = resolve_batch(False, num_regions=8, has_dynamic_variant=False)
        assert b.batch_size == 1 and b.onnx_variant == "static"

    def test_auto_without_dynamic_variant_is_off(self) -> None:
        b = resolve_batch("auto", num_regions=8, has_dynamic_variant=False)
        assert b.batch_size == 1 and b.onnx_variant == "static"

    def test_on_without_dynamic_variant_is_usage(self) -> None:
        with pytest.raises(CvError) as err:
            resolve_batch(True, num_regions=8, has_dynamic_variant=False)
        assert err.value.code == "usage"

    def test_auto_is_tile_by_tile_on_cpu(self) -> None:
        # T13 speed table: on CPUExecutionProvider batch 8 was 2.4x slower than batch 1
        b = resolve_batch("auto", num_regions=8, has_dynamic_variant=True, device="cpu")
        assert b.batch_size == 1 and b.onnx_variant == "dynamic_batch"
        assert resolve_batch("auto", num_regions=8, has_dynamic_variant=True, device="dml").batch_size == 8

    def test_integer_batch(self) -> None:
        b = resolve_batch(4, num_regions=8, has_dynamic_variant=True)
        assert b.batch_size == 4 and b.onnx_variant == "dynamic_batch"


class TestTeamConfig:
    def test_enabled_without_references(self) -> None:
        raw = copy.deepcopy(EXAMPLE)
        raw["team"] = {"enabled": True, "references": None}
        cfg = parse_config(raw)
        assert cfg.team_enabled is True and cfg.team_references is None

    def test_references_are_validated_and_normalised(self) -> None:
        raw = copy.deepcopy(EXAMPLE)
        raw["team"] = {
            "enabled": True,
            "references": {"a": {"kit": [250, 250, 250], "goalkeeper": [200, 0, 0]}, "referee": [[0, 0, 0], [10, 10, 10]]},
        }
        cfg = parse_config(raw)
        assert cfg.team_references == {
            "a": {"kit": [250, 250, 250], "goalkeeper": [200, 0, 0]},
            "b": None,
            "referee": [[0, 0, 0], [10, 10, 10]],
        }
        assert cfg.as_dict()["team"]["references"] == cfg.team_references
