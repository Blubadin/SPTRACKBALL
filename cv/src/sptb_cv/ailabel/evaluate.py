"""Evaluator: AI answers vs the human MOT boxes, and agreement between two labelers.

Semantics (MASTER invariant 1, F-41, F-46):
- A frame without an answer file, or whose answer fails ``validate``, is UNKNOWN. It is counted separately and is
  neither right nor wrong (it is excluded from every precision/recall below).
- MOT ground truth (``frame,id,x,y,w,h,...`` 0-based) contains the 22 players + goalkeepers only: NO referees, NO ball.
  So AI boxes with role referee/other cannot be checked against it; they are reported separately.
- Every number about AI labels is "vs a human reference" only for the MOT box part. Agreement between two AI labelers
  says nothing about being right. All labels here are made by AI (Claude), not by a human.
"""

from __future__ import annotations

import json
import math
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path

import numpy as np

from sptb_cv import paths
from sptb_cv.ailabel import schema
from sptb_cv.ailabel.geometry import iou
from sptb_cv.ailabel.validate import ANSWER_NAME, load_packet, packet_dirs, validate_answer_file

SECOND_ANSWER_NAME = "answer.second.json"
LANDMARK_PASS_PX = 8.0  # AI-LABELING.md pilot target

LIMITATIONS = [
    "ป้ายทุกอันในรายงานนี้ติดโดย AI (Claude) ไม่ใช่คน (F-41/F-46): ตัวเลขส่วน AI คือผลของ AI เทียบกับเฉลย MOT ของคน "
    "ไม่ใช่ความจริงที่คนยืนยัน",
    "MOT มีเฉพาะผู้เล่นและผู้รักษาประตู 22 คน ไม่มีกรรมการและบอล: กล่องบทบาท referee/other และบอล ตรวจกับ MOT ไม่ได้ "
    "(ใช้ดูเฉพาะความเห็นตรงกันของผู้ติดสองตัว ซึ่งไม่ได้แปลว่าถูก)",
    "เฟรมที่ไม่มีคำตอบหรือคำตอบไม่ผ่าน validate = UNKNOWN ไม่นับถูกหรือผิด",
    "อัตราที่คนกดยอมรับร่างของ AI ไม่ใช่ความแม่นยำ (งานอื่นพบคนยอมรับ 99% แต่ IoU ที่เห็นตรงกับผู้ติดอิสระเพียง 0.66): "
    "มีแต่การเทียบกับเฉลยของคนที่เป็นอิสระเท่านั้นที่นับเป็นคุณภาพ ห้ามรายงานอัตรายอมรับเป็นคุณภาพ",
    "ค่า P/R คิดเฉพาะเฟรมที่ AI ไม่ข้าม (skip_unusable): ถ้า AI ข้ามเฟรมยาก ๆ มาก ตัวเลขจะดูดีเกินจริง ต้องอ่านคู่กับอัตรา skip_unusable "
    "ที่แสดงข้างตัวเลข",
    "recall และ F1 ของชุดย่อยตาม confidence (high/low) เทียบกับเฉลยทั้งหมด ไม่ใช่เฉพาะคนที่ AI ติดระดับนั้น จึงไม่แสดงเป็นตัวเลขใน .md (n/a): "
    "ใช้ precision และ mean IoU ของชุดย่อยเท่านั้น",
    "ตัวอย่างน้อย (นำร่อง) ค่าที่ได้เป็นเพียงสัญญาณ ไม่ใช่ข้อสรุปทางสถิติ",
]


def default_report_dir() -> Path:
    return paths.get_data_dir() / "reports" / "T35a"


# ----------------------------------------------------------------------------------------------- box scoring
def match_boxes(gt: list, pred: list, thr: float = 0.5) -> list[tuple[int, int, float]]:
    """Greedy one-to-one matching by descending IoU (ties: lower gt index, then lower pred index).

    Returns ``(gt_index, pred_index, iou)`` for matches with IoU >= thr.
    """
    cand = []
    for gi, g in enumerate(gt):
        for pi, p in enumerate(pred):
            v = iou(g, p)
            if v >= thr:
                cand.append((-v, gi, pi))
    cand.sort()
    used_g: set[int] = set()
    used_p: set[int] = set()
    out = []
    for nv, gi, pi in cand:
        if gi in used_g or pi in used_p:
            continue
        used_g.add(gi)
        used_p.add(pi)
        out.append((gi, pi, -nv))
    return out


def score_boxes(per_frame: list[tuple[list, list]], thr: float = 0.5) -> dict:
    """Pooled precision / recall / mean IoU of matched pairs over frames; each item is ``(gt_boxes, pred_boxes)``."""
    tp = fp = fn = 0
    ious: list[float] = []
    for gt, pred in per_frame:
        m = match_boxes(gt, pred, thr)
        tp += len(m)
        fp += len(pred) - len(m)
        fn += len(gt) - len(m)
        ious.extend(v for _, _, v in m)
    prec = tp / (tp + fp) if tp + fp else None
    rec = tp / (tp + fn) if tp + fn else None
    return {
        "tp": tp, "fp": fp, "fn": fn, "n_gt": tp + fn, "n_pred": tp + fp,
        "precision": prec, "recall": rec,
        "f1": (2 * prec * rec / (prec + rec)) if prec is not None and rec is not None and prec + rec > 0 else (
            0.0 if prec is not None and rec is not None else None),
        "mean_iou": float(np.mean(ious)) if ious else None,
    }


def cohen_kappa(pairs: list[tuple]) -> dict:
    """Cohen's kappa of two raters' labels. ``kappa`` is None when undefined (no pairs, or chance agreement = 1)."""
    n = len(pairs)
    if n == 0:
        return {"n": 0, "observed_agreement": None, "kappa": None}
    po = sum(1 for a, b in pairs if a == b) / n
    ca, cb = Counter(a for a, _ in pairs), Counter(b for _, b in pairs)
    pe = sum(ca[k] * cb.get(k, 0) for k in ca) / (n * n)
    kappa = None if pe >= 1.0 else (po - pe) / (1.0 - pe)
    return {"n": n, "observed_agreement": po, "kappa": kappa}


def load_mot(path: Path | str) -> dict[int, list[tuple[float, float, float, float]]]:
    """MOT file -> ``{frame: [(x1, y1, x2, y2), ...]}`` (0-based frames, ``x,y,w,h`` top-left)."""
    out: dict[int, list] = {}
    with Path(path).open("r", encoding="utf-8") as fh:
        for line in fh:
            line = line.strip()
            if not line:
                continue
            p = line.split(",")
            f, x, y, w, h = int(p[0]), float(p[2]), float(p[3]), float(p[4]), float(p[5])
            out.setdefault(f, []).append((x, y, x + w, y + h))
    return out


# ----------------------------------------------------------------------------------------------- answer -> boxes
def _prop_box(p: dict) -> tuple[float, float, float, float]:
    return (p["x1"], p["y1"], p["x2"], p["y2"])


def _box_tuple(b: dict) -> tuple[float, float, float, float]:
    return (float(b["x1"]), float(b["y1"]), float(b["x2"]), float(b["y2"]))


def final_people(packet: dict, answer: dict) -> tuple[list[dict], int]:
    """The people an answer ends up with: ``[{"box", "role", "team", "confidence"}]`` and the number of
    proposals the AI left unknown.

    ok -> raw box kept; adjust -> the AI's box; wrong -> dropped; unknown -> excluded (counted, not decided);
    missed people are added (in arm "scratch" every person the AI drew is a "missed" entry).
    """
    by_id = {p["id"]: p for p in packet["proposals"]}
    out: list[dict] = []
    n_unknown = 0
    for a in answer["proposals"]:
        v = a["verdict"]
        if v in ("ok", "adjust"):
            box = _prop_box(by_id[a["id"]]) if v == "ok" else _box_tuple(a["box"])
            out.append({"box": box, "role": a["role"], "team": a["team"], "confidence": a.get("confidence", "unknown")})
        elif v == "unknown":
            n_unknown += 1
    for m in answer.get("missed", []):
        out.append({"box": _box_tuple(m["box"]), "role": m["role"], "team": m["team"],
                    "confidence": m.get("confidence", "unknown")})
    return out, n_unknown


def adjudicated_boxes(packet: dict, answer: dict) -> tuple[list[tuple[tuple, str, str]], int]:
    """``final_people`` as ``[(box, role, confidence)]`` plus the unknown-proposal count."""
    people, n_unknown = final_people(packet, answer)
    return [(p["box"], p["role"], p["confidence"]) for p in people], n_unknown


def box_agreement(pairs: list[tuple[list[dict], list[dict]]], thresholds: tuple[float, ...]) -> dict:
    """Agreement of two labelers' FINAL boxes (kept/adjusted proposals + missed), not tied to proposal ids.

    Per frame, labeler A's people are matched greedily to labeler B's at each IoU threshold. A is the reference side
    only by convention: tp = matched, fp = B boxes unmatched, fn = A boxes unmatched (swap A/B swaps precision and
    recall; F1 is symmetric). Role/team kappa use the pairs matched at the lowest threshold, both known.
    """
    by_iou = {
        f"{t:.2f}": score_boxes([([p["box"] for p in a], [p["box"] for p in b]) for a, b in pairs], t)
        for t in thresholds
    }
    role_pairs, team_pairs = [], []
    for a, b in pairs:
        for gi, pi, _ in match_boxes([p["box"] for p in a], [p["box"] for p in b], thresholds[0]):
            if a[gi]["role"] != "unknown" and b[pi]["role"] != "unknown":
                role_pairs.append((a[gi]["role"], b[pi]["role"]))
            if a[gi]["team"] != "unknown" and b[pi]["team"] != "unknown":
                team_pairs.append((a[gi]["team"], b[pi]["team"]))
    swap = {"A": "B", "B": "A"}
    team_k = cohen_kappa(team_pairs)
    team_k["kappa_if_team_names_swapped"] = cohen_kappa([(x, swap[y]) for x, y in team_pairs])["kappa"]
    return {
        "iou_thresholds": list(thresholds), "by_iou": by_iou, "matched_at_iou": thresholds[0],
        "role": cohen_kappa(role_pairs), "team": team_k,
    }


def _dist(a: dict, b: dict) -> float:
    return math.hypot(a["x"] - b["x"], a["y"] - b["y"])


def _landmark_map(answer: dict) -> dict[str, dict]:
    lms = answer.get("landmarks")
    return {} if lms == "unknown" or lms is None else {lm["name"]: lm for lm in lms}


def _dist_stats(d: list[float]) -> dict:
    if not d:
        return {"n": 0, "mean_px": None, "median_px": None, "max_px": None, f"frac_le_{int(LANDMARK_PASS_PX)}px": None}
    a = np.asarray(d)
    return {
        "n": len(d), "mean_px": float(a.mean()), "median_px": float(np.median(a)), "max_px": float(a.max()),
        f"frac_le_{int(LANDMARK_PASS_PX)}px": float((a <= LANDMARK_PASS_PX).mean()),
    }


# ----------------------------------------------------------------------------------------------- evaluation
def evaluate_run(
    packets_dir: Path | str,
    mot_path: Path | str,
    out_dir: Path | str | None = None,
    primary: str = ANSWER_NAME,
    secondary: str = SECOND_ANSWER_NAME,
    iou_thresholds: tuple[float, ...] = schema.DEFAULT_IOU_THRESHOLDS,
    worst_n: int = 5,
    name: str | None = None,
) -> dict:
    thresholds = tuple(float(t) for t in iou_thresholds)
    root = Path(packets_dir)
    gt = load_mot(mot_path)
    index_path = root / "index.json"
    index = json.loads(index_path.read_text(encoding="utf-8")) if index_path.is_file() else {}

    rows = []  # one per packet dir
    for d in packet_dirs(root):
        packet = load_packet(d / "packet.json")
        row = {"frame": packet["frame"], "dir": d, "packet": packet, "primary": None, "second": None, "status": "missing",
               "errors": []}
        ap = d / primary
        if ap.is_file():
            res = validate_answer_file(ap)
            if res.ok and res.answer["status"] == "skip_unusable":
                row["status"] = "skipped"
            elif res.ok:
                row["status"], row["primary"] = "valid", res.answer
            else:
                row["status"], row["errors"] = "rejected", res.errors
        sp = d / secondary
        if sp.is_file():
            res2 = validate_answer_file(sp)
            if res2.ok and res2.answer["status"] == "done":
                row["second"] = res2.answer
        rows.append(row)

    valid = [r for r in rows if r["status"] == "valid"]
    frames = {
        "total": len(rows), "valid": len(valid),
        "rejected": sum(r["status"] == "rejected" for r in rows),
        "missing": sum(r["status"] == "missing" for r in rows),
        "skipped_unusable": sum(r["status"] == "skipped" for r in rows),
        "skipped_unusable_frames": sorted(r["frame"] for r in rows if r["status"] == "skipped"),
        # share of the frames the AI answered (valid + skipped) that it called unusable: read P/R next to this
        "skipped_unusable_rate": (sum(r["status"] == "skipped" for r in rows)
                                  / max(1, sum(r["status"] in ("valid", "skipped") for r in rows)))
        if any(r["status"] in ("valid", "skipped") for r in rows) else None,
        "unknown_frames": sorted(r["frame"] for r in rows if r["status"] in ("missing", "rejected")),
        "rejected_detail": [{"frame": r["frame"], "errors": r["errors"][:5]} for r in rows if r["status"] == "rejected"],
        "frames_without_gt": sorted(r["frame"] for r in valid if r["frame"] not in gt),
    }

    # ---- boxes vs MOT (valid frames that have GT), at every IoU threshold and confidence subset
    per_frame_sets = []  # (frame, gt, raw boxes, ai boxes [(box, role, conf)])
    flagged = flagged_on_gt = n_unknown_boxes = 0
    for r in valid:
        if r["frame"] not in gt:
            continue
        g = gt[r["frame"]]
        packet, ans = r["packet"], r["primary"]
        raw = [_prop_box(p) for p in packet["proposals"]]
        boxes, nu = adjudicated_boxes(packet, ans)
        n_unknown_boxes += nu
        per_frame_sets.append((r["frame"], g, raw, boxes))
        by_id = {p["id"]: p for p in packet["proposals"]}
        for a in ans["proposals"]:
            if a["verdict"] in ("ok", "adjust") and a["role"] in ("referee", "other"):
                flagged += 1
                if match_boxes(g, [_prop_box(by_id[a["id"]])], thresholds[0]):
                    flagged_on_gt += 1

    def ai_sel(boxes, players_only: bool, conf: str | None):
        return [
            b for b, role, c in boxes
            if (not players_only or role in ("player", "goalkeeper", "unknown")) and (conf is None or c == conf)
        ]

    boxes_vs_mot: dict = {"n_frames": len(per_frame_sets), "iou_thresholds": list(thresholds)}
    boxes_vs_mot["cv_raw"] = {
        f"{t:.2f}": score_boxes([(g, raw) for _, g, raw, _ in per_frame_sets], t) for t in thresholds
    }
    for key, players_only in (("ai_adjudicated_all", False), ("ai_adjudicated_players", True)):
        boxes_vs_mot[key] = {
            f"{t:.2f}": {
                sub: score_boxes([(g, ai_sel(bx, players_only, conf)) for _, g, _, bx in per_frame_sets], t)
                for sub, conf in (("all", None), ("high", "high"), ("low", "low"))
            }
            for t in thresholds
        }
    boxes_vs_mot["proposals_left_unknown_by_ai"] = n_unknown_boxes
    boxes_vs_mot["referee_other_flags"] = {"n_flagged": flagged, "n_overlapping_a_mot_player": flagged_on_gt}
    boxes_vs_mot["delta_players_vs_raw"] = {}
    for t in thresholds:
        k = f"{t:.2f}"
        raw_m, pl_m = boxes_vs_mot["cv_raw"][k], boxes_vs_mot["ai_adjudicated_players"][k]["all"]
        boxes_vs_mot["delta_players_vs_raw"][k] = {
            m: (pl_m[m] - raw_m[m]) if pl_m[m] is not None and raw_m[m] is not None else None
            for m in ("precision", "recall", "f1")
        }

    # ---- per-frame table + worst frames
    table = []
    for f, g, raw, bx in per_frame_sets:
        row = {"frame": f, "n_gt": len(g), "n_cv_raw": len(raw), "n_ai_players": len(ai_sel(bx, True, None))}
        for t in thresholds:
            k = f"{t:.2f}"
            row[f"cv_raw@{k}"] = _prf(score_boxes([(g, raw)], t))
            row[f"ai_players@{k}"] = _prf(score_boxes([(g, ai_sel(bx, True, None))], t))
        table.append(row)
    key0 = f"ai_players@{thresholds[0]:.2f}"
    worst = sorted(table, key=lambda r: (r[key0]["f1"] if r[key0]["f1"] is not None else -1.0, r["frame"]))[:max(0, worst_n)]
    frames_by_no = {r["frame"]: r for r in rows}
    outd = Path(out_dir) if out_dir else default_report_dir()
    arm = index.get("arm") or next((r["packet"].get("arm") for r in rows), None)
    stem = name or ("pilot" if arm in (None, "adjudicate") else f"pilot_{arm}")
    worst_files: list[str] = []
    if worst:
        wdir = outd / f"{stem}_worst"
        sets = {f: (g, bx) for f, g, _, bx in per_frame_sets}
        for w_row in worst:
            g, bx = sets[w_row["frame"]]
            worst_files += _write_overlays(frames_by_no[w_row["frame"]], g, ai_sel(bx, True, None), wdir)

    # ---- plain counts of what the primary labeler said
    verdict = Counter({k: 0 for k in schema.VERDICTS})
    role, team, conf = Counter(), Counter(), Counter()
    wide, ball, n_missed, n_landmarks = Counter(), Counter(), 0, 0
    for r in valid:
        a = r["primary"]
        for p in a["proposals"]:
            verdict[p["verdict"]] += 1
            if p["verdict"] in ("ok", "adjust"):
                role[p["role"]] += 1
                team[p["team"]] += 1
                conf[p["confidence"]] += 1
        for m in a.get("missed", []):
            conf[m["confidence"]] += 1
        n_missed += len(a.get("missed", []))
        wide[str(a["is_wide_shot"])] += 1
        ball[a["ball"]["state"]] += 1
        n_landmarks += len(_landmark_map(a))
    ai_counts = {
        "verdict": dict(verdict), "role": dict(role), "team": dict(team), "confidence": dict(conf),
        "missed": n_missed,
        "is_wide_shot": dict(wide), "ball_state": dict(ball), "landmarks": n_landmarks,
    }

    # ---- agreement between the two labelers on frames both answered validly
    both = [r for r in valid if r["second"] is not None]
    role_pairs, team_pairs, verdict_pairs, wide_pairs, ball_pairs = [], [], [], [], []
    lm_d: list[float] = []
    ball_d: list[float] = []
    people_pairs = []
    for r in both:
        a, b = r["primary"], r["second"]
        people_pairs.append((final_people(r["packet"], a)[0], final_people(r["packet"], b)[0]))
        pb = {p["id"]: p for p in b["proposals"]}
        for p in a["proposals"]:
            q = pb[p["id"]]
            if p["verdict"] != "unknown" and q["verdict"] != "unknown":
                verdict_pairs.append((p["verdict"], q["verdict"]))
            if p["verdict"] in ("ok", "adjust") and q["verdict"] in ("ok", "adjust"):
                if p["role"] != "unknown" and q["role"] != "unknown":
                    role_pairs.append((p["role"], q["role"]))
                if p["team"] != "unknown" and q["team"] != "unknown":
                    team_pairs.append((p["team"], q["team"]))
        if a["is_wide_shot"] != "unknown" and b["is_wide_shot"] != "unknown":
            wide_pairs.append((a["is_wide_shot"], b["is_wide_shot"]))
        ball_pairs.append((a["ball"]["state"], b["ball"]["state"]))
        if a["ball"]["state"] == "visible" and b["ball"]["state"] == "visible":
            ball_d.append(_dist(a["ball"], b["ball"]))
        la, lb = _landmark_map(a), _landmark_map(b)
        lm_d.extend(_dist(la[k], lb[k]) for k in sorted(set(la) & set(lb)))
    swap = {"A": "B", "B": "A"}
    team_k = cohen_kappa(team_pairs)
    swapped = cohen_kappa([(x, swap[y]) for x, y in team_pairs])
    team_k["kappa_if_team_names_swapped"] = swapped["kappa"]  # A/B naming may differ between two agents
    inter = {
        "frames_both_valid": len(both),
        "boxes": box_agreement(people_pairs, thresholds) if both else None,
        "verdict": cohen_kappa(verdict_pairs),
        "role": cohen_kappa(role_pairs),
        "team": team_k,
        "is_wide_shot": cohen_kappa(wide_pairs),
        "ball_state": cohen_kappa(ball_pairs),
        "ball_distance": _dist_stats(ball_d),
        "landmark": _dist_stats(lm_d),
    }

    prov_labelers = sorted({r["primary"]["labeler"] for r in valid} | {r["second"]["labeler"] for r in both})
    prov_prompts = sorted({r["primary"]["prompt_version"] for r in valid} | {r["second"]["prompt_version"] for r in both})
    report = {
        "schema": "ailabel-pilot-report-v1",
        "created_at": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "packets_dir": str(root.resolve()), "mot_path": str(Path(mot_path)),
        "clip": index.get("clip"), "run_id": index.get("run_id"), "arm": arm, "iou_thresholds": list(thresholds),
        "limitations": LIMITATIONS,
        "provenance": {"labelers": prov_labelers, "prompt_versions": prov_prompts},
        "frames": frames, "boxes_vs_mot": boxes_vs_mot, "ai_counts": ai_counts, "inter_labeler": inter,
        "per_frame": table, "worst_frames": {"frames": [w["frame"] for w in worst], "files": worst_files},
        "cost": _cost(rows),
    }
    outd.mkdir(parents=True, exist_ok=True)
    (outd / f"{stem}.json").write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding="utf-8")
    (outd / f"{stem}.md").write_text(render_markdown(report), encoding="utf-8")
    report["files"] = {"json": str(outd / f"{stem}.json"), "md": str(outd / f"{stem}.md")}
    return report


def _prf(m: dict) -> dict:
    return {k: m[k] for k in ("tp", "fp", "fn", "precision", "recall", "f1", "mean_iou")}


def _write_overlays(row: dict, gt: list, ai: list, out_dir: Path) -> list[str]:
    """Draw MOT GT (green) and AI player boxes (red) on the packet's zoom strips of one frame. Not for git."""
    import cv2

    from sptb_cv.ailabel.geometry import Transform

    out_dir.mkdir(parents=True, exist_ok=True)
    files = []
    for im in row["packet"]["images"]:
        if im["kind"] != "zoom":
            continue
        src = row["dir"] / im["file"]
        if not src.is_file():
            continue
        img = cv2.imdecode(np.fromfile(str(src), dtype=np.uint8), cv2.IMREAD_COLOR)
        tf = Transform.from_dict(im["regions"][0]["transform"])
        for boxes, color in ((gt, (0, 255, 0)), (ai, (0, 0, 255))):
            for x1, y1, x2, y2 in boxes:
                u1, v1 = tf.to_crop(x1, y1)
                u2, v2 = tf.to_crop(x2, y2)
                cv2.rectangle(img, (int(round(u1)), int(round(v1))), (int(round(u2)), int(round(v2))), color, 1)
        cv2.putText(img, "green=MOT (human)  red=AI boxes", (4, img.shape[0] - 6), cv2.FONT_HERSHEY_SIMPLEX, 0.5,
                    (255, 255, 255), 1, cv2.LINE_AA)
        dst = out_dir / f"f{row['frame']:06d}_{im['id']}.jpg"
        ok, buf = cv2.imencode(".jpg", img, [cv2.IMWRITE_JPEG_QUALITY, 90])
        if ok:
            dst.write_bytes(buf.tobytes())
            files.append(str(dst))
    return files


def _cost(rows: list[dict]) -> dict:
    """Images and bytes the agent had to read per frame (a proxy for tokens; real tokens are measured by the caller)."""
    n_img = [len(r["packet"]["images"]) for r in rows]
    n_bytes = [sum(im["bytes"] for im in r["packet"]["images"]) for r in rows]
    # Anthropic image tokens ~ width * height / 750 per image (published rule of thumb; before any downscaling)
    px = [sum(im["width"] * im["height"] for im in r["packet"]["images"]) for r in rows]
    return {
        "packets": len(rows),
        "images_per_frame_mean": float(np.mean(n_img)) if rows else None,
        "bytes_per_frame_mean": float(np.mean(n_bytes)) if rows else None,
        "approx_image_tokens_per_frame_mean": float(np.mean([p / 750.0 for p in px])) if rows else None,
        "note": "ประมาณจากพิกเซล/750 ต่อภาพ (ก่อนที่ระบบจะย่อภาพ) ใช้เทียบกันเท่านั้น ไม่ใช่โทเค็นจริง",
    }


def _pct(v) -> str:
    return "UNKNOWN" if v is None else f"{100 * v:.1f}%"


def _f(v, nd: int = 3) -> str:
    return "UNKNOWN" if v is None else f"{v:.{nd}f}"


def _row(name: str, m: dict, subset: bool = False) -> str:
    # a confidence subset's recall/F1 is against ALL GT (the other confidence level is missing), so it is not shown
    rec, f1 = ("n/a", "n/a") if subset else (_f(m["recall"]), _f(m["f1"]))
    return f"| {name} | {m['tp']} | {m['fp']} | {m['fn']} | {_f(m['precision'])} | {rec} | {f1} | {_f(m['mean_iou'])} |"


def render_markdown(rep: dict) -> str:
    fr, bx, ic = rep["frames"], rep["boxes_vs_mot"], rep["inter_labeler"]
    L = [
        f"# T35a pilot: {rep.get('clip')} / {rep.get('run_id')} (arm: {rep.get('arm')})",
        "",
        f"สร้างเมื่อ {rep['created_at']} · packets `{rep['packets_dir']}` · เฉลย `{rep['mot_path']}` · IoU {rep['iou_thresholds']}",
        "",
        "## ข้อจำกัด (ต้องอ่านก่อน)",
        *[f"- {s}" for s in rep["limitations"]],
        "",
        f"## เฟรม: ทั้งหมด {fr['total']} · ใช้ได้ {fr['valid']} · AI ข้าม (skip_unusable) {fr['skipped_unusable']} · "
        f"ไม่ผ่าน validate {fr['rejected']} · ไม่มีคำตอบ {fr['missing']} (UNKNOWN {len(fr['unknown_frames'])} เฟรม)",
        f"**อัตรา skip_unusable = {_pct(fr['skipped_unusable_rate'])} ของเฟรมที่ AI ตอบ** (P/R ด้านล่างคิดเฉพาะเฟรมที่ไม่ถูกข้าม)",
        "",
        f"## กล่องเทียบ MOT ({bx['n_frames']} เฟรมที่มีทั้งคำตอบและเฉลย)",
    ]
    for t in rep["iou_thresholds"]:
        k = f"{t:.2f}"
        L += ["", f"### IoU >= {k}", "| ชุดกล่อง | TP | FP | FN | precision | recall | F1 | mean IoU |", "|---|---|---|---|---|---|---|---|",
              _row("CV ดิบ", bx["cv_raw"][k])]
        for key, name in (("ai_adjudicated_all", "AI ทุกบทบาท"), ("ai_adjudicated_players", "AI ผู้เล่น/GK/ไม่ทราบ")):
            for sub, sname in (("all", "ทุกระดับ"), ("high", "confidence=high"), ("low", "confidence=low")):
                L.append(_row(f"{name} ({sname})", bx[key][k][sub], subset=sub != "all"))
        d = bx["delta_players_vs_raw"][k]
        L.append(f"\n(n/a = recall/F1 ของชุดย่อย confidence เทียบกับเฉลยทั้งหมด ไม่เทียบเท่ากัน จึงไม่แสดง)\nผลต่าง (AI ผู้เล่น ทุกระดับ - CV ดิบ): precision {_f(d['precision'])} · recall {_f(d['recall'])} · F1 {_f(d['f1'])}")
    L += [
        "",
        f"- กล่องที่ AI ปล่อย unknown (ไม่นับในชุด AI): {bx['proposals_left_unknown_by_ai']}",
        f"- AI ติดป้าย referee/other: {bx['referee_other_flags']['n_flagged']} กล่อง, ในนั้นซ้อนกับผู้เล่น MOT "
        f"{bx['referee_other_flags']['n_overlapping_a_mot_player']} กล่อง (น่าจะผิด เพราะ MOT ไม่มีกรรมการ)",
        "",
        "## รายเฟรม (AI ผู้เล่น, ทุกระดับ)",
        "| เฟรม | GT | CV | AI | " + " | ".join(f"P/R/F1 @{t:.2f}" for t in rep["iou_thresholds"]) + " |",
        "|---|---|---|---|" + "---|" * len(rep["iou_thresholds"]),
    ]
    for r in rep["per_frame"]:
        cells = []
        for t in rep["iou_thresholds"]:
            m = r[f"ai_players@{t:.2f}"]
            cells.append(f"{_f(m['precision'], 2)}/{_f(m['recall'], 2)}/{_f(m['f1'], 2)}")
        L.append(f"| {r['frame']} | {r['n_gt']} | {r['n_cv_raw']} | {r['n_ai_players']} | " + " | ".join(cells) + " |")
    L += ["", f"ภาพซ้อนเฟรมที่แย่สุด {rep['worst_frames']['frames']} (เขียว=MOT, แดง=AI): "
          f"{len(rep['worst_frames']['files'])} ไฟล์ใน `{Path(rep['worst_frames']['files'][0]).parent if rep['worst_frames']['files'] else '-'}`"]
    L += [
        "",
        f"## ความเห็นตรงกันของผู้ติดสองตัว ({ic['frames_both_valid']} เฟรม)",
        "| หัวข้อ | n | ตรงกัน | Cohen's kappa |",
        "|---|---|---|---|",
    ]
    for key in ("verdict", "role", "team", "is_wide_shot", "ball_state"):
        s = ic[key]
        L.append(f"| {key} | {s['n']} | {_f(s['observed_agreement'])} | {_f(s['kappa'])} |")
    if ic["boxes"]:
        L += ["", "### ความเห็นตรงกันของกล่องสุดท้าย (จับคู่ด้วย IoU ไม่ผูกกับเลข proposal: ใช้ได้ทั้งสอง arm)",
              "| IoU | TP | FP | FN | F1 | mean IoU ของคู่ที่จับได้ |", "|---|---|---|---|---|---|"]
        for k, m in ic["boxes"]["by_iou"].items():
            L.append(f"| >= {k} | {m['tp']} | {m['fp']} | {m['fn']} | {_f(m['f1'])} | {_f(m['mean_iou'])} |")
        rb, tb = ic["boxes"]["role"], ic["boxes"]["team"]
        L.append(f"- role บนคู่ที่จับได้ที่ IoU {ic['boxes']['matched_at_iou']}: n={rb['n']} ตรงกัน {_f(rb['observed_agreement'])} "
                 f"kappa {_f(rb['kappa'])} · team: n={tb['n']} ตรงกัน {_f(tb['observed_agreement'])} kappa {_f(tb['kappa'])}")
    lm, bd = ic["landmark"], ic["ball_distance"]
    L += [
        "",
        f"- ระยะจุดสนามระหว่างผู้ติด: n={lm['n']} · median {_f(lm['median_px'], 1)} px · max {_f(lm['max_px'], 1)} px · "
        f"สัดส่วน <= {int(LANDMARK_PASS_PX)} px = {_f(lm[f'frac_le_{int(LANDMARK_PASS_PX)}px'])}",
        f"- ระยะบอลระหว่างผู้ติด: n={bd['n']} · median {_f(bd['median_px'], 1)} px",
        "",
        "## จำนวนที่ AI ตอบ (ผู้ติดหลัก)",
        f"- verdict {rep['ai_counts']['verdict']} · role {rep['ai_counts']['role']} · team {rep['ai_counts']['team']} · "
        f"confidence {rep['ai_counts']['confidence']}",
        f"- missed {rep['ai_counts']['missed']} · wide shot {rep['ai_counts']['is_wide_shot']} · ball {rep['ai_counts']['ball_state']} "
        f"· landmarks {rep['ai_counts']['landmarks']}",
        "",
        "## ต้นทุน (ประมาณ)",
        f"- ภาพต่อเฟรม {_f(rep['cost']['images_per_frame_mean'], 1)} · ไบต์ต่อเฟรม {_f(rep['cost']['bytes_per_frame_mean'], 0)} · "
        f"โทเค็นภาพประมาณต่อเฟรม {_f(rep['cost']['approx_image_tokens_per_frame_mean'], 0)} ({rep['cost']['note']})",
        "",
        f"ผู้ติด: {rep['provenance']['labelers']} · prompt: {rep['provenance']['prompt_versions']}",
        "",
    ]
    return "\n".join(L)


def compare_reports(report_a: Path | str, report_b: Path | str, out_path: Path | str | None = None) -> dict:
    """Side-by-side of two pilot reports (e.g. arm adjudicate vs arm scratch) on AI-player boxes, all confidences."""
    ra = json.loads(Path(report_a).read_text(encoding="utf-8"))
    rb = json.loads(Path(report_b).read_text(encoding="utf-8"))
    out = {"a": {"arm": ra.get("arm"), "run_id": ra.get("run_id")}, "b": {"arm": rb.get("arm"), "run_id": rb.get("run_id")},
           "by_iou": {}, "limitations": ra["limitations"]}
    for k in ra["boxes_vs_mot"]["ai_adjudicated_players"]:
        if k in rb["boxes_vs_mot"]["ai_adjudicated_players"]:
            out["by_iou"][k] = {
                "a": _prf(ra["boxes_vs_mot"]["ai_adjudicated_players"][k]["all"]),
                "b": _prf(rb["boxes_vs_mot"]["ai_adjudicated_players"][k]["all"]),
            }
    fa = {r["frame"] for r in ra["per_frame"]}
    fb = {r["frame"] for r in rb["per_frame"]}
    out["common_frames"] = sorted(fa & fb)
    out["note"] = "ถ้าชุดเฟรมไม่เท่ากัน ตัวเลขรวมเทียบกันตรง ๆ ไม่ได้: ใช้ per_frame ของเฟรมที่ซ้ำกัน"
    if out_path:
        Path(out_path).write_text(json.dumps(out, indent=1, ensure_ascii=False), encoding="utf-8")
    return out
