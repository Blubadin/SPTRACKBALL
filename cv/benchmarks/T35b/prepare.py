"""T35b: build the adjudicate labelling packets (20 frames per clip, seed 36, whole clip) for every clip that has CV output.

It only decodes frames and draws images (no detection, no AI call). A clip is skipped (and listed in the report) until
its `sptb_cv run` folder from ``run_folders.json`` is complete. Frames already used in an earlier labelling run of the
same clip (``exclude_frames_from``, e.g. the T35a pilot) are never reused: a frame that collides is replaced by another
frame of the same stratum, drawn deterministically.

  python cv/benchmarks/T35b/prepare.py [--clips 117093 118578] [--n 20] [--seed 36] [--run-id t35b_s36] [--dry-run]

Packets go to ``%SPTB_DATA_DIR%\\labels\\ai\\<clip>\\<run-id>`` (never in git). Team hints come from ``team_hints.json``
(set by AI, not by a person); an empty colour sends no hint.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from unittest import mock

import cv2
import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "src"))
from sptb_cv import paths  # noqa: E402
from sptb_cv.ailabel import packets  # noqa: E402
from sptb_cv.ball.labels import sample_frames  # noqa: E402

N_DEFAULT, SEED_DEFAULT, RUN_ID_DEFAULT, MIN_SCORE = 20, 36, "t35b_s36", 0.3


def load_json(name: str) -> dict:
    return json.loads((HERE / name).read_text(encoding="utf-8"))


def data_path(p: str | Path) -> Path:
    """Paths in run_folders.json are relative to SPTB_DATA_DIR (an absolute path is kept as it is)."""
    return paths.get_data_dir() / p


def excluded_frames(clip: str, folders: dict) -> tuple[set[int], list[str]]:
    """Frames of ``clip`` already used by earlier packet runs listed under ``exclude_frames_from``, and those folders.

    A listed folder without ``index.json`` is an error: skipping it silently would let a labelled frame be reused.
    """
    out: set[int] = set()
    used: list[str] = []
    for d in folders.get("exclude_frames_from", {}).get(clip, []):
        idx = data_path(d) / "index.json"
        if not idx.is_file():
            raise FileNotFoundError(f"{clip}: excluded packet folder has no index.json: {idx}")
        out |= set(json.loads(idx.read_text(encoding="utf-8"))["frames"])
        used.append(str(data_path(d)))
    return out, used


def pick_excluding(n_frames: int, n: int, seed: int, excluded: set[int]) -> list[int]:
    """``sample_frames`` (stratified, deterministic) with frames in ``excluded`` replaced inside their own stratum."""
    base = sample_frames(n_frames, n, seed)
    if not excluded & set(base):
        return base
    n = min(n, n_frames)
    edges = np.linspace(0, n_frames, n + 1)
    rng = np.random.default_rng(seed + 1)
    taken = set(base)
    out = []
    for f in base:
        if f not in excluded:
            out.append(f)
            continue
        k = int(np.searchsorted(edges, f, side="right")) - 1
        lo, hi = int(np.ceil(edges[k])), int(np.ceil(edges[k + 1]))
        pool = [x for x in range(lo, max(lo + 1, hi)) if x not in excluded and x not in taken]
        if not pool:
            raise ValueError(f"stratum [{lo}, {hi}) has no frame left after excluding earlier labelling frames")
        g = int(pool[int(rng.integers(0, len(pool)))])
        taken.add(g)
        out.append(g)
    return sorted(out)


def run_ready(run_dir: Path, n_frames: int) -> str | None:
    """None when the run folder is complete for the whole clip, else the reason it is not usable yet."""
    mf = run_dir / "manifest.json"
    if not mf.is_file():
        return "no run folder yet"
    m = json.loads(mf.read_text(encoding="utf-8"))
    done = m.get("frames_done") or {}
    if m.get("status") != "completed":
        return f"run status is {m.get('status')!r}, not completed"
    if done.get("start") != 0 or done.get("end") != n_frames - 1:
        return f"run covers frames {done.get('start')}..{done.get('end')}, clip has {n_frames}"
    return None


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--clips", nargs="+", default=None, help="default: every clip in run_folders.json")
    ap.add_argument("--n", type=int, default=N_DEFAULT)
    ap.add_argument("--seed", type=int, default=SEED_DEFAULT)
    ap.add_argument("--run-id", default=RUN_ID_DEFAULT)
    ap.add_argument("--min-score", type=float, default=MIN_SCORE)
    ap.add_argument("--dry-run", action="store_true", help="list the chosen frames only; write nothing")
    ap.add_argument("--redo", action="store_true", help="rebuild a clip whose packet folder already has index.json")
    args = ap.parse_args(argv)

    folders, hints = load_json("run_folders.json"), load_json("team_hints.json")["clips"]
    clips = args.clips or list(folders["runs"])
    report = []
    for clip in clips:
        run_dir = data_path(folders["runs"][clip])
        video = packets.default_video_path(clip)
        cap = cv2.VideoCapture(str(video))
        n_frames = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
        cap.release()
        why = run_ready(run_dir, n_frames)
        out_dir = packets.default_packet_dir(clip, args.run_id)
        if why:
            report.append({"clip": clip, "status": "skipped", "reason": why, "run_dir": str(run_dir)})
            continue
        if (out_dir / "index.json").is_file() and not args.redo:
            report.append({"clip": clip, "status": "exists", "out_dir": str(out_dir)})
            continue
        excl, excl_dirs = excluded_frames(clip, folders)
        frames = pick_excluding(n_frames, args.n, args.seed, excl)
        hint = hints.get(clip, {})
        team_a, team_b = (hint.get("A") or None), (hint.get("B") or None)
        if args.dry_run:
            report.append({"clip": clip, "status": "dry-run", "frames": frames, "n_excluded": len(excl),
                           "excluded_from": excl_dirs, "team_a": team_a, "team_b": team_b})
            continue
        with mock.patch.object(packets, "pick_frames", lambda nf, n, seed, lo, hi, _f=frames: list(_f)):
            summary = packets.make_packets(
                clip=clip, n=len(frames), seed=args.seed, run_id=args.run_id, out_dir=out_dir,
                detections_run=run_dir, min_score=args.min_score, team_a=team_a, team_b=team_b, arm="adjudicate")
        if excl_dirs:  # record which earlier runs were excluded (index.json is not part of any packet hash)
            idx_path = Path(summary["out_dir"]) / "index.json"
            idx = json.loads(idx_path.read_text(encoding="utf-8"))
            idx["excluded_from"] = excl_dirs
            idx["n_excluded_frames"] = len(excl)
            idx_path.write_text(json.dumps(idx, indent=1), encoding="utf-8")
        report.append({"clip": clip, "status": "made", "out_dir": summary["out_dir"], "frames": summary["frames"],
                       "n_packets": summary["n_packets"], "n_images": summary["n_images"],
                       "total_bytes": summary["total_bytes"], "n_proposals_total": summary["n_proposals_total"],
                       "n_excluded_frames": len(excl), "excluded_from": excl_dirs, "team_a": team_a, "team_b": team_b})
    sys.stdout.write(json.dumps(report, indent=1) + "\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
