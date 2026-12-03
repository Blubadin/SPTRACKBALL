"""Compact pitch-metre export of a moving-camera run for a separate 3D viewer.

    python cv/benchmarks/T30/export_tracks_pitch.py --run-out <out dir> --name fra-usa_010

Writes %SPTB_DATA_DIR%\reports\T30\<name>\tracks_pitch.json:
    {"fps": 60.0, "pitch": {"length": 105, "width": 68, "status": "assumed"}, "far_goal": "G2",
     "teams": {"a": {"color": "#e63c3c"}, ...},
     "frames": [{"f": 123, "players": [{"id": 4, "team": "a", "role": "player", "x": 31.2, "y": 40.7}, ...]}, ...]}
Pitch metres per domain-v1 section 3 (X from G1 to G2, Y from T1). Rows whose position is UNKNOWN (null pitch_x / pitch_y)
are left out; frames without any known position are left out. `team` / `role` come from teams/ (`unknown` if absent).
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

from common import load_run, report_dir, spec_of


def build(run: dict) -> dict:
    man = run["manifest"]
    spec = spec_of(man)
    tr = run["tracks"]
    teams = {}
    if run["teams"] is not None:
        t = run["teams"]
        teams = {int(i): (str(a), str(b)) for i, a, b in zip(t.column("track_id").to_pylist(), t.column("team").to_pylist(), t.column("role").to_pylist())}
    frames: dict[int, list[dict]] = {}
    if tr is not None:
        cols = {n: tr.column(n).to_pylist() for n in ("track_id", "frame", "pitch_x", "pitch_y")}
        for i in range(tr.num_rows):
            x, y = cols["pitch_x"][i], cols["pitch_y"][i]
            if x is None or y is None:
                continue
            tid = int(cols["track_id"][i])
            team, role = teams.get(tid, ("unknown", "unknown"))
            frames.setdefault(int(cols["frame"][i]), []).append(
                {"id": tid, "team": team, "role": role, "x": round(float(x), 2), "y": round(float(y), 2)})
    cam = man["config_effective"]["camera"]
    from common import TEAM_BGR

    teams_meta = {k: {"color": "#%02x%02x%02x" % (c[2], c[1], c[0])} for k, c in TEAM_BGR.items()}
    return {
        "fps": man["video"]["fps_num"] / man["video"]["fps_den"],
        "teams": teams_meta,
        "pitch": {"length": spec.length_m, "width": spec.width_m, "status": spec.status},
        "far_goal": cam.get("orientation", {}).get("far_goal"),
        "frames": [{"f": f, "players": sorted(p, key=lambda d: d["id"])} for f, p in sorted(frames.items())],
    }


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--run-out", type=Path, required=True)
    ap.add_argument("--name", required=True)
    args = ap.parse_args(argv)
    data = build(load_run(args.run_out))
    out = report_dir(args.name) / "tracks_pitch.json"
    out.write_text(json.dumps(data, separators=(",", ":")), encoding="utf-8")
    print(f"wrote {out}: {len(data['frames'])} frames")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
