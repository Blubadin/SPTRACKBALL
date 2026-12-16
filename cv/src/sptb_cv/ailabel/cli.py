"""``sptb_cv ailabel make-packets | validate | evaluate`` (stdout = one JSON document)."""

from __future__ import annotations

import json
import sys
from pathlib import Path

from sptb_cv import paths


def add_subparsers(sub) -> None:
    """Register the ``ailabel`` command on the top-level subparsers (called from ``__main__``)."""
    p = sub.add_parser("ailabel", help="AI-assisted labelling tools (T35a): make-packets, validate, evaluate")
    ps = p.add_subparsers(dest="ailabel_command", required=True, parser_class=type(p))

    mk = ps.add_parser("make-packets", help="sample frames and write labelling packets for an AI agent")
    mk.add_argument("--clip", required=True, help="clip name, e.g. 117093")
    mk.add_argument("--video", default=None, help="absolute video path (default: SoccerTrack mot/clips/<clip>.mp4)")
    mk.add_argument("--n", type=int, required=True, help="number of frames")
    mk.add_argument("--seed", type=int, required=True)
    mk.add_argument("--run-id", default=None, help="folder name (default s<seed>_n<n>)")
    mk.add_argument("--range-frac", nargs=2, type=float, metavar=("LO", "HI"), default=[0.0, 1.0],
                    help="sample only this fraction of the clip, e.g. 0 0.6 for the train part")
    mk.add_argument("--out-dir", default=None, help="absolute output folder (default under SPTB_DATA_DIR/labels/ai)")
    mk.add_argument("--detections-run", default=None, help="absolute `sptb_cv run` output folder with CV proposals")
    mk.add_argument("--min-score", type=float, default=0.3)
    mk.add_argument("--arm", choices=["adjudicate", "scratch"], default="adjudicate",
                    help="adjudicate: AI judges --detections-run proposals; scratch: no proposals, AI draws every person")
    mk.add_argument("--zoom-cols", type=int, default=None, help="override zoom strip columns")
    mk.add_argument("--zoom-rows", type=int, default=None)
    mk.add_argument("--zoom-scale", type=float, default=None)
    mk.add_argument("--team-a", default=None, help="free text colour hint for team A, e.g. 'white shirts'")
    mk.add_argument("--team-b", default=None)

    va = ps.add_parser("validate", help="validate answer files; exit 1 if any frame is rejected or missing")
    va.add_argument("--packets-dir", default=None, help="run folder with f<frame>/packet.json")
    va.add_argument("--answer", default=None, help="a single answer.json (packet.json must be next to it)")
    va.add_argument("--answer-name", default="answer.json")

    ev = ps.add_parser("evaluate", help="compare answers with MOT ground truth and between two labelers")
    ev.add_argument("--packets-dir", required=True)
    ev.add_argument("--mot", default=None, help="MOT txt (default SoccerTrack mot/<clip>.txt)")
    ev.add_argument("--out-dir", default=None, help="default SPTB_DATA_DIR/reports/T35a")
    ev.add_argument("--answer-name", default="answer.json")
    ev.add_argument("--second-name", default="answer.second.json")
    ev.add_argument("--iou", type=float, nargs="+", default=[0.5, 0.75], help="IoU thresholds (default 0.5 0.75)")
    ev.add_argument("--worst", type=int, default=5, help="write overlay images for the N worst frames (0 = none)")
    ev.add_argument("--name", default=None, help="report file stem (default pilot, or pilot_scratch for arm scratch)")

    ex = ps.add_parser("export", help="merge validated answers of several packet folders into labels.jsonl + manifest.json")
    ex.add_argument("--packets-dir", nargs="+", required=True, help="one or more run folders with f<frame>/packet.json")
    ex.add_argument("--out-dir", default=None, help="absolute output folder (default SPTB_DATA_DIR/labels/ai/export)")
    ex.add_argument("--answer-name", default="answer.json")

    cp = ps.add_parser("compare", help="side-by-side of two pilot.json reports (e.g. adjudicate vs scratch)")
    cp.add_argument("--a", required=True)
    cp.add_argument("--b", required=True)
    cp.add_argument("--out", default=None)


def _dump(obj) -> None:
    sys.stdout.write(json.dumps(obj, indent=1, ensure_ascii=False) + "\n")


def run_command(args) -> int:
    cmd = args.ailabel_command
    if cmd == "make-packets":
        from dataclasses import replace

        from sptb_cv.ailabel.packets import PacketConfig, make_packets, scratch_config

        cfg = scratch_config() if args.arm == "scratch" else PacketConfig()
        over = {k: v for k, v in (("zoom_cols", args.zoom_cols), ("zoom_rows", args.zoom_rows),
                                  ("zoom_scale", args.zoom_scale)) if v is not None}
        summary = make_packets(
            video=args.video, clip=args.clip, n=args.n, seed=args.seed, run_id=args.run_id,
            lo_frac=args.range_frac[0], hi_frac=args.range_frac[1], out_dir=args.out_dir,
            detections_run=args.detections_run, min_score=args.min_score, team_a=args.team_a, team_b=args.team_b,
            cfg=replace(cfg, **over), arm=args.arm,
        )
        _dump(summary)
        return 0
    if cmd == "validate":
        from sptb_cv.ailabel import validate

        if bool(args.answer) == bool(args.packets_dir):
            sys.stderr.write("sptb_cv: ailabel validate needs exactly one of --packets-dir / --answer\n")
            return 64
        if args.answer:
            res = validate.validate_answer_file(args.answer)
            _dump({"answer": args.answer, "ok": res.ok, "errors": res.errors})
            return 0 if res.ok else 1
        rep = validate.validate_run(args.packets_dir, args.answer_name)
        _dump(rep)
        return 0 if rep["n_rejected"] == 0 and rep["n_missing"] == 0 else 1
    if cmd == "evaluate":
        from sptb_cv.ailabel.evaluate import evaluate_run

        pdir = Path(args.packets_dir)
        mot = args.mot
        if not mot:
            idx = pdir / "index.json"
            clip = json.loads(idx.read_text(encoding="utf-8")).get("clip") if idx.is_file() else None
            if not clip:
                sys.stderr.write("sptb_cv: pass --mot (no index.json with a clip name)\n")
                return 64
            mot = str(paths.get_data_dir() / "soccertrack-v2" / "mot" / f"{clip}.txt")
        rep = evaluate_run(pdir, mot, out_dir=args.out_dir, primary=args.answer_name, secondary=args.second_name,
                           iou_thresholds=tuple(args.iou), worst_n=args.worst, name=args.name)
        _dump({"report_json": rep["files"]["json"], "report_md": rep["files"]["md"], "arm": rep["arm"],
               "frames": rep["frames"], "boxes_vs_mot": rep["boxes_vs_mot"], "inter_labeler": rep["inter_labeler"]})
        return 0
    if cmd == "export":
        from sptb_cv.ailabel.export import export_labels

        _dump(export_labels(args.packets_dir, args.out_dir, args.answer_name))
        return 0
    if cmd == "compare":
        from sptb_cv.ailabel.evaluate import compare_reports

        _dump(compare_reports(args.a, args.b, args.out))
        return 0
    return 64
