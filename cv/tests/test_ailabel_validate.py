"""T35a: answer validator (schema, image bounds, landmark names, packet hash). Malformed -> reject the whole frame."""

from __future__ import annotations

import copy
import json
from pathlib import Path

import numpy as np
import pytest

pytest.importorskip("cv2")

from sptb_cv.ailabel import packets, schema, validate  # noqa: E402

W, H = 400, 200
PROPS = [
    {"id": 0, "x1": 10.0, "y1": 20.0, "x2": 30.0, "y2": 70.0, "score": 0.9},
    {"id": 1, "x1": 100.0, "y1": 20.0, "x2": 120.0, "y2": 70.0, "score": 0.8},
]


@pytest.fixture()
def packet(tmp_path, monkeypatch):
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))
    frame = np.full((H, W, 3), 90, np.uint8)
    cfg = packets.PacketConfig(zoom_cols=2, overview_width=200, cell_w=48, cell_h=72, sheet_cols=2, sheet_rows=1)
    fdir = tmp_path / "f000007"
    return packets.build_packet(frame, 7, "synth", "r", fdir, PROPS, cfg, video_info={"name": "x.avi", "sha256": "0"})


def good_answer(packet) -> dict:
    return {
        "schema": schema.ANSWER_SCHEMA,
        "packet_hash": packet["packet_hash"],
        "labeler": "AI (Claude Sonnet 5.5)",
        "prompt_version": schema.PROMPT_VERSION,
        "labeled_at": "2026-12-16T10:00:00Z",
        "frame": 7,
        "status": "done",
        "image_sha256": packet["image_sha256"],
        "image_width": W,
        "image_height": H,
        "is_wide_shot": True,
        "pitch_orientation": "unknown",
        "proposals": [
            {"id": 0, "verdict": "ok", "role": "player", "team": "A", "confidence": "high"},
            {"id": 1, "verdict": "adjust", "role": "referee", "team": "unknown", "confidence": "low",
             "box": {"x1": 99.0, "y1": 18.0, "x2": 121.0, "y2": 72.0}},
        ],
        "missed": [{"box": {"x1": 200.0, "y1": 30.0, "x2": 215.0, "y2": 70.0}, "role": "player", "team": "B",
                    "confidence": "low"}],
        "ball": {"state": "visible", "x": 250.5, "y": 120.0},
        "landmarks": [{"name": "centre_spot", "x": 200.0, "y": 100.0}],
        "notes": "",
    }


def test_good_answer_is_accepted(packet):
    res = validate.validate_answer(good_answer(packet), packet)
    assert res.ok, res.errors


def test_unknown_everywhere_is_accepted(packet):
    a = good_answer(packet)
    a["is_wide_shot"] = "unknown"
    a["proposals"] = [{"id": 0, "verdict": "unknown"}, {"id": 1, "verdict": "unknown"}]
    a["missed"] = []
    a["ball"] = {"state": "unknown"}
    a["landmarks"] = "unknown"
    res = validate.validate_answer(a, packet)
    assert res.ok, res.errors


@pytest.mark.parametrize(
    "mutate, needle",
    [
        (lambda a: a["ball"].update(x=W + 5.0), "ball"),  # outside the image
        (lambda a: a["ball"].update(y=-1.0), "ball"),
        (lambda a: a["landmarks"][0].update(name="penalty_spot_middle"), "landmark"),  # not in the fixed list
        (lambda a: a["landmarks"][0].update(x=W + 1.0), "landmark"),
        (lambda a: a["proposals"][1]["box"].update(x2=W + 0.5), "box"),
        (lambda a: a["proposals"][1]["box"].update(x1=-3.0), "box"),
        (lambda a: a["proposals"][1]["box"].update(x1=125.0), "box"),  # x1 >= x2
        (lambda a: a["proposals"][1].pop("box"), "box"),  # adjust needs a box
        (lambda a: a["missed"][0]["box"].update(y2=H + 1.0), "box"),
        (lambda a: a.update(packet_hash="0" * 64), "hash"),
        (lambda a: a.update(frame=8), "frame"),
        (lambda a: a["proposals"][0].update(role="coach"), "role"),
        (lambda a: a["proposals"][0].update(team="C"), "team"),
        (lambda a: a["proposals"][0].update(verdict="maybe"), "verdict"),
        (lambda a: a["proposals"].pop(), "proposal"),  # an unanswered proposal is not silently UNKNOWN
        (lambda a: a["proposals"].append({"id": 1, "verdict": "unknown"}), "proposal"),  # duplicate id
        (lambda a: a["proposals"].append({"id": 9, "verdict": "unknown"}), "proposal"),  # id not in packet
        (lambda a: a.update(labeler=""), "labeler"),
        (lambda a: a.pop("prompt_version"), "prompt_version"),
        (lambda a: a.update(labeled_at="yesterday"), "labeled_at"),
        (lambda a: a.update(schema="other"), "schema"),
        (lambda a: a["ball"].update(x=float("nan")), "ball"),
        (lambda a: a.update(is_wide_shot="yes"), "is_wide_shot"),
        (lambda a: a["landmarks"].append(dict(a["landmarks"][0])), "landmark"),  # duplicate name
        (lambda a: a.update(image_sha256="0" * 64), "image"),  # answer must echo the image identity
        (lambda a: a.update(image_width=W + 1), "image"),
        (lambda a: a.update(image_height=None), "image"),
        (lambda a: a.pop("image_sha256"), "image"),
        (lambda a: a.update(status="maybe"), "status"),
        (lambda a: a.pop("status"), "status"),
        (lambda a: a["proposals"][0].pop("confidence"), "confidence"),  # kept boxes need a confidence
        (lambda a: a["proposals"][0].update(confidence="medium"), "confidence"),
        (lambda a: a["missed"][0].pop("confidence"), "confidence"),
        (lambda a: a.pop("missed"), "missed"),  # an empty list is fine, a missing key is not (looked and found none)
    ],
)
def test_bad_answers_are_rejected(packet, mutate, needle):
    a = copy.deepcopy(good_answer(packet))
    mutate(a)
    res = validate.validate_answer(a, packet)
    assert not res.ok
    assert any(needle in e for e in res.errors), res.errors


def test_visible_ball_requires_coordinates_and_hidden_ball_forbids_them(packet):
    a = good_answer(packet)
    a["ball"] = {"state": "visible"}
    assert not validate.validate_answer(a, packet).ok
    a["ball"] = {"state": "not_visible", "x": 10.0, "y": 10.0}
    assert not validate.validate_answer(a, packet).ok
    a["ball"] = {"state": "not_visible"}
    assert validate.validate_answer(a, packet).ok


def test_answer_files_malformed_json_and_hash_mismatch(packet, tmp_path):
    fdir = Path(packet["answer_path"]).parent
    ans = fdir / "answer.json"
    # malformed JSON -> whole frame rejected, never "repaired"
    ans.write_text('{"schema": "ailabel-answer-v1", "frame": 7,', encoding="utf-8")
    res = validate.validate_answer_file(ans)
    assert not res.ok and any("JSON" in e for e in res.errors)
    # not an object
    ans.write_text("[1, 2, 3]", encoding="utf-8")
    assert not validate.validate_answer_file(ans).ok
    # good file
    ans.write_text(json.dumps(good_answer(packet)), encoding="utf-8")
    assert validate.validate_answer_file(ans).ok
    # tampered packet.json (an image hash changed) -> packet hash no longer matches
    pj = fdir / "packet.json"
    pk = json.loads(pj.read_text(encoding="utf-8"))
    pk["images"][0]["sha256"] = "f" * 64
    pj.write_text(json.dumps(pk), encoding="utf-8")
    res = validate.validate_answer_file(ans)
    assert not res.ok and any("hash" in e for e in res.errors)


def test_validate_rehashes_image_files_on_disk(packet):
    fdir = Path(packet["answer_path"]).parent
    ans = fdir / "answer.json"
    ans.write_text(json.dumps(good_answer(packet)), encoding="utf-8")
    assert validate.validate_answer_file(ans).ok
    img = fdir / packet["images"][1]["file"]
    data = bytearray(img.read_bytes())
    data[-5] ^= 0xFF  # silent corruption / replaced image, packet.json untouched
    img.write_bytes(bytes(data))
    res = validate.validate_answer_file(ans)
    assert not res.ok and any("image file" in e and packet["images"][1]["file"] in e for e in res.errors)
    rep = validate.validate_run(fdir.parent)
    assert rep["n_rejected"] == 1 and rep["n_ok"] == 0
    img.unlink()  # missing image is rejected too
    assert any("image file" in e for e in validate.validate_answer_file(ans).errors)


def test_validate_run_directory_counts(packet, tmp_path):
    root = Path(packet["answer_path"]).parent.parent
    rep = validate.validate_run(root)
    assert rep["n_packets"] == 1 and rep["n_missing"] == 1 and rep["n_ok"] == 0
    Path(packet["answer_path"]).write_text(json.dumps(good_answer(packet)), encoding="utf-8")
    rep = validate.validate_run(root)
    assert rep["n_ok"] == 1 and rep["n_rejected"] == 0 and rep["n_missing"] == 0


def test_skip_unusable_needs_only_identity_and_provenance(packet):
    a = good_answer(packet)
    skip = {k: a[k] for k in ("schema", "packet_hash", "labeler", "prompt_version", "labeled_at", "frame",
                             "image_sha256", "image_width", "image_height")}
    skip["status"] = "skip_unusable"
    res = validate.validate_answer(skip, packet)
    assert res.ok, res.errors
    # but a skip that does not echo the right image is still rejected
    skip["image_sha256"] = "1" * 64
    assert not validate.validate_answer(skip, packet).ok


def test_prompt_file_carries_the_current_version_and_every_landmark_name():
    from sptb_cv import paths

    root = paths.get_repo_root()
    prompt = (root / schema.PROMPT_FILE).read_text(encoding="utf-8")
    assert f"`{schema.PROMPT_VERSION}`" in prompt and schema.ANSWER_SCHEMA in prompt
    contract = (root / "docs" / "contracts" / "ailabel-v1.md").read_text(encoding="utf-8")
    assert schema.ANSWER_SCHEMA in contract and schema.PACKET_SCHEMA in contract
