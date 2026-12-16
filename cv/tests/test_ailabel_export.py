"""T35b: ``ailabel export`` merges validated answers into one labels.jsonl + manifest.json (split by clip)."""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np
import pytest

pytest.importorskip("cv2")

from sptb_cv.ailabel import export, packets, schema  # noqa: E402

W, H = 400, 200
PROPS = [
    {"id": 0, "x1": 10.0, "y1": 20.0, "x2": 30.0, "y2": 70.0, "score": 0.9},
    {"id": 1, "x1": 100.0, "y1": 20.0, "x2": 120.0, "y2": 70.0, "score": 0.8},
    {"id": 2, "x1": 200.0, "y1": 20.0, "x2": 220.0, "y2": 70.0, "score": 0.7},
    {"id": 3, "x1": 300.0, "y1": 20.0, "x2": 320.0, "y2": 70.0, "score": 0.6},
]
CFG = packets.PacketConfig(zoom_cols=2, overview_width=200, cell_w=48, cell_h=72, sheet_cols=2, sheet_rows=2)


def _answer(packet: dict, **over) -> dict:
    ans = {
        "schema": schema.ANSWER_SCHEMA,
        "packet_hash": packet["packet_hash"],
        "labeler": "AI (Claude Sonnet 5.5)",
        "prompt_version": schema.PROMPT_VERSION,
        "labeled_at": "2026-12-16T10:00:00Z",
        "frame": packet["frame"],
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
            {"id": 2, "verdict": "wrong"},
            {"id": 3, "verdict": "unknown"},
        ],
        "missed": [{"box": {"x1": 250.0, "y1": 30.0, "x2": 265.0, "y2": 70.0}, "role": "goalkeeper", "team": "B",
                    "confidence": "high"}],
        "ball": {"state": "not_visible"},
        "landmarks": [],
        "notes": "",
    }
    ans.update(over)
    return ans


@pytest.fixture()
def make_run(tmp_path, monkeypatch):
    """Factory: ``make_run(clip, frames, mutate=None)`` writes a packet run folder with answers for each frame."""
    monkeypatch.setenv("SPTB_DATA_DIR", str(tmp_path / "data"))

    def factory(clip: str, frames: list[int], run_id: str = "r", answers: bool = True, arm: str = "adjudicate"):
        root = tmp_path / "runs" / clip / run_id
        pk = {}
        for f in frames:
            frame = np.full((H, W, 3), 90 + f % 50, np.uint8)
            pk[f] = packets.build_packet(frame, f, clip, run_id, root / f"f{f:06d}", PROPS, CFG,
                                         video_info={"name": f"{clip}.mp4", "sha256": "0"}, arm=arm)
            if answers:
                (root / f"f{f:06d}" / "answer.json").write_text(json.dumps(_answer(pk[f])), encoding="utf-8")
        return root, pk

    return factory


def _rows(out: Path) -> list[dict]:
    return [json.loads(line) for line in (out / "labels.jsonl").read_text(encoding="utf-8").splitlines() if line]


def test_only_ok_adjust_and_missed_are_exported(make_run, tmp_path):
    root, pk = make_run("117093", [5])
    out = tmp_path / "out"
    export.export_labels([root], out)
    rows = _rows(out)
    assert [r["source"] for r in rows] == ["ok", "adjust", "missed"]  # wrong and unknown proposals are dropped
    assert {r["proposal_id"] for r in rows if r["source"] != "missed"} == {0, 1}


def test_ok_uses_cv_box_adjust_uses_corrected_box(make_run, tmp_path):
    root, pk = make_run("117093", [5])
    export.export_labels([root], tmp_path / "out")
    ok, adj, missed = _rows(tmp_path / "out")
    assert ok["box"] == {"x1": 10.0, "y1": 20.0, "x2": 30.0, "y2": 70.0}
    assert ok["cv_score"] == 0.9
    assert adj["box"] == {"x1": 99.0, "y1": 18.0, "x2": 121.0, "y2": 72.0}  # not the CV box (100, 20, 120, 70)
    assert missed["box"] == {"x1": 250.0, "y1": 30.0, "x2": 265.0, "y2": 70.0}
    assert missed["proposal_id"] is None and missed["cv_score"] is None
    assert (ok["role"], ok["team"], ok["confidence"]) == ("player", "A", "high")
    assert (adj["role"], adj["team"], adj["confidence"]) == ("referee", "unknown", "low")
    assert (missed["role"], missed["team"]) == ("goalkeeper", "B")


def test_row_carries_identity_fields(make_run, tmp_path):
    root, pk = make_run("117093", [5])
    export.export_labels([root], tmp_path / "out")
    r = _rows(tmp_path / "out")[0]
    assert r["clip"] == "117093" and r["frame"] == 5
    assert r["prompt_version"] == schema.PROMPT_VERSION
    assert r["packet_hash"] == pk[5]["packet_hash"]
    assert r["frame_width"] == W and r["frame_height"] == H


def test_split_is_by_clip_not_by_frame(make_run, tmp_path):
    runs = [make_run(c, [3, 9])[0] for c in ("117093", "118578", "132877", "128057", "132831")]
    export.export_labels(runs, tmp_path / "out")
    by_clip: dict[str, set] = {}
    for r in _rows(tmp_path / "out"):
        by_clip.setdefault(r["clip"], set()).add(r["split"])
    assert by_clip == {"117093": {"eval"}, "118578": {"eval"}, "132877": {"eval"},
                       "128057": {"train"}, "132831": {"train"}}
    man = json.loads((tmp_path / "out" / "manifest.json").read_text(encoding="utf-8"))
    assert man["eval_clips"] == ["117093", "118578", "132877"]
    assert man["split_rule"].startswith("by clip")
    assert {c: v["split"] for c, v in man["clips"].items()} == {
        "117093": "eval", "118578": "eval", "132877": "eval", "128057": "train", "132831": "train"}


def test_labeler_is_copied_from_the_answer(make_run, tmp_path):
    root, pk = make_run("128057", [4])
    ap = root / "f000004" / "answer.json"
    ans = json.loads(ap.read_text(encoding="utf-8"))
    ans["labeler"] = "AI (Claude Sonnet 5.5, run 2)"
    ap.write_text(json.dumps(ans), encoding="utf-8")
    export.export_labels([root], tmp_path / "out")
    assert {r["labeler"] for r in _rows(tmp_path / "out")} == {"AI (Claude Sonnet 5.5, run 2)"}
    man = json.loads((tmp_path / "out" / "manifest.json").read_text(encoding="utf-8"))
    assert man["labelers"] == {"AI (Claude Sonnet 5.5, run 2)": 3}


def test_missing_and_invalid_frames_are_unknown_not_exported(make_run, tmp_path):
    root, pk = make_run("117093", [1, 2, 3, 4])
    (root / "f000002" / "answer.json").unlink()  # no answer
    (root / "f000003" / "answer.json").write_text("{not json", encoding="utf-8")  # malformed
    bad = _answer(pk[4])
    bad["proposals"] = bad["proposals"][:2]  # proposals 2 and 3 are not answered -> validate rejects
    (root / "f000004" / "answer.json").write_text(json.dumps(bad), encoding="utf-8")
    export.export_labels([root], tmp_path / "out")
    assert {r["frame"] for r in _rows(tmp_path / "out")} == {1}
    man = json.loads((tmp_path / "out" / "manifest.json").read_text(encoding="utf-8"))
    assert man["totals"]["frames"] == 4
    assert man["totals"]["frames_exported"] == 1
    assert man["totals"]["frames_unknown"] == 3
    status = {f["frame"]: f["status"] for f in man["frames"]}
    assert status == {1: "exported", 2: "unknown_missing_answer", 3: "unknown_invalid", 4: "unknown_invalid"}
    assert man["clips"]["117093"]["frames_unknown"] == 3
    assert man["unknown_policy"]  # explains that UNKNOWN frames are not "empty" frames


def test_skip_unusable_frame_is_not_exported_and_counted_apart(make_run, tmp_path):
    root, pk = make_run("117093", [1, 2])
    skip = {k: v for k, v in _answer(pk[2]).items()
            if k in ("schema", "packet_hash", "labeler", "prompt_version", "labeled_at", "frame", "image_sha256",
                     "image_width", "image_height")}
    skip["status"] = "skip_unusable"
    (root / "f000002" / "answer.json").write_text(json.dumps(skip), encoding="utf-8")
    export.export_labels([root], tmp_path / "out")
    assert {r["frame"] for r in _rows(tmp_path / "out")} == {1}
    man = json.loads((tmp_path / "out" / "manifest.json").read_text(encoding="utf-8"))
    assert man["totals"]["frames_skip_unusable"] == 1 and man["totals"]["frames_unknown"] == 0


def test_manifest_counts_and_hashes(make_run, tmp_path):
    root1, _ = make_run("117093", [1, 2])
    root2, _ = make_run("128057", [7])
    export.export_labels([root1, root2], tmp_path / "out")
    man = json.loads((tmp_path / "out" / "manifest.json").read_text(encoding="utf-8"))
    assert man["schema"] == "ailabel-export-v1"
    assert man["totals"]["boxes"] == 9  # 3 boxes per frame x 3 frames
    assert man["clips"]["117093"]["boxes"] == 6 and man["clips"]["128057"]["boxes"] == 3
    assert man["splits"] == {"eval": {"clips": 1, "frames_exported": 2, "boxes": 6},
                             "train": {"clips": 1, "frames_exported": 1, "boxes": 3}}
    assert man["prompt_versions"] == [schema.PROMPT_VERSION]
    import hashlib
    assert man["labels_sha256"] == hashlib.sha256((tmp_path / "out" / "labels.jsonl").read_bytes()).hexdigest()
    assert all(Path(p).is_absolute() for p in man["packets_dirs"])


def test_same_clip_frame_in_two_folders_is_refused(make_run, tmp_path):
    a, _ = make_run("117093", [5], run_id="a")
    b, _ = make_run("117093", [5], run_id="b")
    with pytest.raises(ValueError, match="117093.*5"):
        export.export_labels([a, b], tmp_path / "out")


def test_export_is_deterministic(make_run, tmp_path):
    roots = [make_run("128057", [9, 2])[0], make_run("117093", [4])[0]]
    export.export_labels(roots, tmp_path / "o1")
    export.export_labels(list(reversed(roots)), tmp_path / "o2")
    assert (tmp_path / "o1" / "labels.jsonl").read_bytes() == (tmp_path / "o2" / "labels.jsonl").read_bytes()


def test_default_out_dir_is_under_data_dir(make_run, tmp_path):
    root, _ = make_run("117093", [5])
    res = export.export_labels([root])
    assert Path(res["out_dir"]).is_absolute()
    assert str(tmp_path / "data") in res["out_dir"]
    assert (Path(res["out_dir"]) / "labels.jsonl").is_file()


def test_cli_export_writes_files(make_run, tmp_path, capsys):
    import argparse

    from sptb_cv.ailabel import cli

    root, _ = make_run("117093", [5])
    p = argparse.ArgumentParser()
    cli.add_subparsers(p.add_subparsers(dest="command", required=True))
    args = p.parse_args(["ailabel", "export", "--packets-dir", str(root), "--out-dir", str(tmp_path / "o")])
    assert cli.run_command(args) == 0
    out = json.loads(capsys.readouterr().out)
    assert out["totals"]["boxes"] == 3
    assert (tmp_path / "o" / "manifest.json").is_file()


def test_rows_and_manifest_record_the_arm(make_run, tmp_path):
    adj, _ = make_run("117093", [1], run_id="adj")
    scr, _ = make_run("128057", [2], run_id="scr", arm="scratch")
    export.export_labels([adj, scr], tmp_path / "out")
    arms = {r["clip"]: r["arm"] for r in _rows(tmp_path / "out")}
    assert arms == {"117093": "adjudicate", "128057": "scratch"}
    man = json.loads((tmp_path / "out" / "manifest.json").read_text(encoding="utf-8"))
    assert man["arms"] == ["adjudicate", "scratch"]
    assert {f["clip"]: f["arm"] for f in man["frames"]} == {"117093": "adjudicate", "128057": "scratch"}


def test_non_numeric_folder_names_are_skipped(make_run, tmp_path):
    root, _ = make_run("117093", [5])
    junk = root / "final"
    junk.mkdir()
    (junk / "packet.json").write_text("{}", encoding="utf-8")
    export.export_labels([root], tmp_path / "out")
    man = json.loads((tmp_path / "out" / "manifest.json").read_text(encoding="utf-8"))
    assert man["totals"]["frames"] == 1
