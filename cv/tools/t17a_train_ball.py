"""T17a steps 5-6: ball-detector data cache, RF-DETR-N single-class fine-tune, ONNX export and DirectML check.

Stages (run the first three in ``cv\\.venv-cuda`` and ``check-onnx`` in ``cv\\.venv``; see ``cv/scripts/t17a_train.ps1``):

  cache       decode each labelled train/val frame once into a context crop (``<data>/derived/t17a/<cache>/``)
  train       fine-tune on tiles; val only selects the checkpoint and the score threshold (``<data>/runs/t17a/<run>/``)
  export      checkpoint -> ONNX (+ a reference file with PyTorch outputs on fixed tiles)
  check-onnx  onnxruntime (DirectML) vs the PyTorch reference: top-detection centre / score differences and speed

Labels are confirmed by AI (Claude), not by a human (F-41). The test split is never read here.
"""

from __future__ import annotations

import argparse
import ctypes
import json
import os
import sys
import time
from ctypes import wintypes
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from sptb_cv import paths  # noqa: E402

THRESHOLDS = [round(0.05 * i, 2) for i in range(1, 20)]
DEFAULT_CFG = dict(seed=17, epochs=40, batch_size=8, lr=1e-4, lr_backbone=5e-5, weight_decay=1e-4, ema_decay=0.993,
                   warmup_steps=50, neg_per_pos=1.0, thresholds=THRESHOLDS, device="cuda", max_steps=None,
                   train_limit=None, val_limit=None)


def peak_rss_mb() -> float:
    """Peak working set of this process (Windows ``GetProcessMemoryInfo``), MB; NaN elsewhere."""
    if os.name != "nt":
        return float("nan")

    class PMC(ctypes.Structure):
        _fields_ = [("cb", wintypes.DWORD), ("PageFaultCount", wintypes.DWORD), ("PeakWorkingSetSize", ctypes.c_size_t),
                    ("WorkingSetSize", ctypes.c_size_t), ("QuotaPeakPagedPoolUsage", ctypes.c_size_t),
                    ("QuotaPagedPoolUsage", ctypes.c_size_t), ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t),
                    ("QuotaNonPagedPoolUsage", ctypes.c_size_t), ("PagefileUsage", ctypes.c_size_t),
                    ("PeakPagefileUsage", ctypes.c_size_t)]

    pmc = PMC()
    pmc.cb = ctypes.sizeof(PMC)
    h = ctypes.windll.kernel32.GetCurrentProcess()
    ctypes.windll.psapi.GetProcessMemoryInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(PMC), wintypes.DWORD]
    ctypes.windll.psapi.GetProcessMemoryInfo(h, ctypes.byref(pmc), pmc.cb)
    return pmc.PeakWorkingSetSize / 2**20


def _stride_sample(rows: list[dict], n: int | None) -> list[dict]:
    if not n or n >= len(rows):
        return rows
    idx = np.linspace(0, len(rows) - 1, n).round().astype(int)
    return [rows[i] for i in sorted(set(idx.tolist()))]


def cmd_cache(a) -> int:
    from sptb_cv.train import ball_data as bd

    data = paths.get_data_dir()
    video = data / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4"
    labels = a.labels or data / "labels" / "ball" / "117093_1st.csv"
    out = data / "derived" / "t17a" / a.cache
    for split in ("train", "val"):
        rows = _stride_sample(bd.read_label_rows(labels, split=split), a.max_per_split)
        t = time.time()
        info = bd.build_context_cache(rows, video, out, split)
        print(split, info["n"], "frames", f"{time.time() - t:.0f}s", flush=True)
    print("peak_rss_mb", round(peak_rss_mb()))
    return 0


def cmd_train(a) -> int:
    from sptb_cv.train import ball_rfdetr as br

    data, models = paths.get_data_dir(), paths.get_models_dir()
    cfg = dict(DEFAULT_CFG)
    cfg.update(cache_dir=str(data / "derived" / "t17a" / a.cache), weights=str(models / "sources" / "rf-detr-n.pth"),
               out_dir=str(data / "runs" / "t17a" / a.run), epochs=a.epochs, max_steps=a.max_steps, seed=a.seed,
               batch_size=a.batch_size, train_limit=a.train_limit, val_limit=a.val_limit)
    summary = br.train(cfg)
    (Path(cfg["out_dir"]) / "train_summary.json").write_text(json.dumps({**summary, "peak_rss_mb": peak_rss_mb()}, indent=1),
                                                             encoding="utf-8")
    print(json.dumps({k: v for k, v in summary.items() if k != "history"}, indent=1))
    for h in summary["history"]:
        print({k: (round(v, 4) if isinstance(v, float) else v) for k, v in h.items() if k != "val"}, "val",
              {k: round(v, 3) for k, v in h["val"].items()})
    print("peak_rss_mb", round(peak_rss_mb()))
    return 0


def cmd_export(a) -> int:
    import torch

    from sptb_cv.train import ball_data as bd
    from sptb_cv.train import ball_rfdetr as br

    data, models = paths.get_data_dir(), paths.get_models_dir()
    run = data / "runs" / "t17a" / a.run
    ckpt = run / (a.checkpoint)
    onnx = br.export_onnx(ckpt, run / "onnx", a.name, dynamic_batch=not a.static)
    # reference: PyTorch fp32 outputs on fixed validation tiles
    br.install_scipy_assignment()
    _, net, _ = br.build(models / "sources" / "rf-detr-n.pth", "cuda")
    net.load_state_dict(torch.load(ckpt, map_location="cpu", weights_only=False)["model"])
    net.eval()
    ctx, meta = bd.load_cache(data / "derived" / "t17a" / a.cache, "val")
    tiles = bd.eval_tiles(ctx, meta["items"][: a.val_limit])
    pos = [t for t in tiles if t["ball"] is not None][: a.n_ref // 2]
    neg = [t for t in tiles if t["ball"] is None][: a.n_ref - len(pos)]
    sel = pos + neg
    imgs = np.stack([t["img"] for t in sel])
    from rfdetr.utilities.tensors import nested_tensor_from_tensor_list

    with torch.no_grad():
        o = net(nested_tensor_from_tensor_list(list(br.to_input(list(imgs), "cuda"))))
    np.savez_compressed(run / "onnx_reference.npz", imgs=imgs, logits=o["pred_logits"].float().cpu().numpy(),
                        boxes=o["pred_boxes"].float().cpu().numpy())
    from sptb_cv.models import sha256_file

    print(json.dumps({"onnx": str(onnx), "sha256": sha256_file(onnx), "n_ref_tiles": len(sel)}))
    print("peak_rss_mb", round(peak_rss_mb()))
    return 0


def cmd_ref_test(a) -> int:
    """PyTorch fp32 reference outputs on REAL test-split tiles (acceptance 5): n frames, a 384 px tile around the labelled ball
    (random but seeded placement), plus tiles of not_visible test frames. Parity check only; nothing is tuned on it."""
    import cv2
    import torch

    from sptb_cv.train import ball_data as bd
    from sptb_cv.train import ball_rfdetr as br
    from sptb_cv.train import ball_tiles as bt

    data, models = paths.get_data_dir(), paths.get_models_dir()
    run = data / "runs" / "t17a" / a.run
    rows = bd.read_label_rows(data / "labels" / "ball" / "117093_1st.csv", split="test")
    vis = [r for r in rows if r["visible"]]
    inv = [r for r in rows if not r["visible"]]
    pick = [vis[i] for i in np.linspace(0, len(vis) - 1, a.n_ref - a.n_neg).round().astype(int)] + inv[: a.n_neg]
    cap = cv2.VideoCapture(str(data / "soccertrack-v2" / "videos" / "117093" / "117093_panorama_1st_half.mp4"))
    fw, fh = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    rng = np.random.default_rng(a.seed)
    imgs, balls = [], []
    for r in sorted(pick, key=lambda r: r["frame"]):
        cap.set(cv2.CAP_PROP_POS_FRAMES, r["frame"])
        ok, img = cap.read()
        assert ok
        cx, cy = (r["x"], r["y"]) if r["visible"] else (r["crop_x0"] + r["crop_size"] / 2, r["crop_y0"] + r["crop_size"] / 2)
        wx, wy = bt.window_with_point(rng, cx, cy, fw, fh)
        imgs.append(img[wy : wy + bt.TILE, wx : wx + bt.TILE].copy())
        balls.append((cx - wx, cy - wy) if r["visible"] else (-1.0, -1.0))
    cap.release()
    br.install_scipy_assignment()
    _, net, _ = br.build(models / "sources" / "rf-detr-n.pth", "cuda")
    net.load_state_dict(torch.load(run / a.checkpoint, map_location="cpu", weights_only=False)["model"])
    net.eval()
    from rfdetr.utilities.tensors import nested_tensor_from_tensor_list

    with torch.no_grad():
        o = net(nested_tensor_from_tensor_list(list(br.to_input(imgs, "cuda"))))
    np.savez_compressed(run / "onnx_reference_test.npz", imgs=np.stack(imgs), balls=np.array(balls),
                        logits=o["pred_logits"].float().cpu().numpy(), boxes=o["pred_boxes"].float().cpu().numpy())
    print(json.dumps({"n_tiles": len(imgs), "frames": [r["frame"] for r in sorted(pick, key=lambda r: r["frame"])]}))
    return 0


def cmd_check_onnx(a) -> int:
    from sptb_cv import runtime
    from sptb_cv.detect.onnx_detector import preprocess_rfdetr

    data = paths.get_data_dir()
    run = data / "runs" / "t17a" / a.run
    onnx = next((run / "onnx").glob(f"{a.name}*.onnx"))
    ref = np.load(run / a.reference)
    ort = runtime.import_onnxruntime()
    so = ort.SessionOptions()
    so.add_session_config_entry("session.intra_op.allow_spinning", "0")
    so.add_session_config_entry("session.inter_op.allow_spinning", "0")
    prov = [("DmlExecutionProvider", {"device_id": a.device_id}), "CPUExecutionProvider"]
    sess = ort.InferenceSession(str(onnx), sess_options=so, providers=prov)
    active_providers = list(sess.get_providers())
    print("providers", active_providers, "inputs", [(i.name, i.shape) for i in sess.get_inputs()],
          "outputs", [(o.name, o.shape) for o in sess.get_outputs()])
    if "DmlExecutionProvider" not in active_providers:
        msg = f"DmlExecutionProvider not active for {onnx.name}; active providers={active_providers}"
        if getattr(a, "require_dml", False):
            raise RuntimeError(msg)
        print(f"WARNING: {msg}", file=sys.stderr)
    imgs = ref["imgs"]
    batch = np.concatenate([preprocess_rfdetr(im, 384, 384) for im in imgs])
    names = [o.name for o in sess.get_outputs()]
    out = dict(zip(names, sess.run(None, {sess.get_inputs()[0].name: batch})))
    boxes, logits = out.get("dets", out[names[0]]), out.get("labels", out[names[1]])

    def sigmoid(x: np.ndarray) -> np.ndarray:
        return 1.0 / (1.0 + np.exp(-np.clip(x, -88.0, 88.0)))

    def top(boxes_, logits_):
        sc = sigmoid(logits_[..., 1])
        q = sc.argmax(1)
        i = np.arange(len(q))
        return sc[i, q], boxes_[i, q, 0] * 384, boxes_[i, q, 1] * 384

    s_t, x_t, y_t = top(ref["boxes"], ref["logits"])
    s_o, x_o, y_o = top(boxes, logits)
    res = {
        "providers": active_providers,
        "n_tiles": int(len(imgs)),
        "max_abs_diff_centre_px": float(max(np.abs(x_t - x_o).max(), np.abs(y_t - y_o).max())),
        "max_abs_diff_score": float(np.abs(s_t - s_o).max()),
        "same_top_query_tiles": int((ref["logits"][..., 1].argmax(1) == logits[..., 1].argmax(1)).sum()),
        "max_abs_diff_prob_all_queries": float(np.abs(sigmoid(ref["logits"][..., 1]) - sigmoid(logits[..., 1])).max()),
    }
    # speed: batch 1 and batch 8, after warm-up
    for bs in (1, 8):
        x = batch[:bs]
        for _ in range(3):
            sess.run(None, {sess.get_inputs()[0].name: x})
        t = time.perf_counter()
        n = 10
        for _ in range(n):
            sess.run(None, {sess.get_inputs()[0].name: x})
        res[f"ms_per_tile_batch{bs}"] = (time.perf_counter() - t) / n / bs * 1000
    res["peak_rss_mb"] = peak_rss_mb()
    (run / a.reference.replace("reference", "check").replace(".npz", ".json")).write_text(json.dumps(res, indent=1), encoding="utf-8")
    print(json.dumps(res, indent=1))
    return 0


def main() -> int:
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    c = sub.add_parser("cache")
    c.add_argument("--cache", default="cache")
    c.add_argument("--labels", type=Path, default=None)
    c.add_argument("--max-per-split", type=int, default=None)
    t = sub.add_parser("train")
    t.add_argument("--cache", default="cache")
    t.add_argument("--run", required=True)
    t.add_argument("--epochs", type=int, default=DEFAULT_CFG["epochs"])
    t.add_argument("--max-steps", type=int, default=None)
    t.add_argument("--seed", type=int, default=DEFAULT_CFG["seed"])
    t.add_argument("--batch-size", type=int, default=DEFAULT_CFG["batch_size"])
    t.add_argument("--train-limit", type=int, default=None)
    t.add_argument("--val-limit", type=int, default=None)
    e = sub.add_parser("export")
    e.add_argument("--cache", default="cache")
    e.add_argument("--run", required=True)
    e.add_argument("--checkpoint", default="best.pth")
    e.add_argument("--name", default="ball-rfdetr-n")
    e.add_argument("--static", action="store_true", help="static batch-1 ONNX instead of dynamic batch")
    e.add_argument("--n-ref", type=int, default=16)
    e.add_argument("--val-limit", type=int, default=None)
    k = sub.add_parser("check-onnx")
    k.add_argument("--run", required=True)
    k.add_argument("--name", default="ball-rfdetr-n")
    k.add_argument("--reference", default="onnx_reference.npz")
    r = sub.add_parser("ref-test")
    r.add_argument("--run", required=True)
    r.add_argument("--checkpoint", default="best.pth")
    r.add_argument("--n-ref", type=int, default=24)
    r.add_argument("--n-neg", type=int, default=4)
    r.add_argument("--seed", type=int, default=2024)
    k.add_argument("--device-id", type=int, default=1, help="DirectML adapter (T03: 1 = RTX 4050)")
    k.add_argument("--require-dml", action="store_true", help="fail if DmlExecutionProvider is not active")
    a = ap.parse_args()
    return {"cache": cmd_cache, "train": cmd_train, "export": cmd_export, "check-onnx": cmd_check_onnx, "ref-test": cmd_ref_test}[a.cmd](a)


if __name__ == "__main__":
    raise SystemExit(main())
