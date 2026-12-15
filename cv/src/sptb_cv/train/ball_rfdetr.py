"""Single-class (ball) fine-tune of RF-DETR-N on tiles, without pytorch-lightning (T17a). Needs torch + rfdetr (cv/.venv-cuda).

Why a small own loop: ``RFDETR.train()`` imports pytorch_lightning, which is not in ``requirements-cuda.lock``, and its GPU
Hungarian matcher needs ``torch_linear_assignment`` (also not in the lock). We reuse rfdetr's own model, loss
(``SetCriterion``) and weight loading, and swap only the batched assignment solver for SciPy's
``linear_sum_assignment`` (SciPy is in the lock; this is what rfdetr itself does off CUDA).

Labels: class index 1 = ball (rfdetr heads have ``num_classes + 1`` outputs; the COCO checkpoint head is re-initialised).
Boxes are a fixed ``BALL_BOX_PX`` square around the labelled centre (a label has no size).
"""

from __future__ import annotations

import copy
import json
import math
import random
import time
from pathlib import Path
from typing import Any, Sequence

import numpy as np
import torch

from sptb_cv.ball.metrics import FrameResult, summarize
from sptb_cv.train import ball_data as bd
from sptb_cv.train import ball_tiles as bt

BALL_CLASS = 1
_IMAGENET_MEAN = np.array([0.485, 0.456, 0.406], dtype=np.float32)
_IMAGENET_STD = np.array([0.229, 0.224, 0.225], dtype=np.float32)


# ------------------------------------------------------------------------------------------ rfdetr glue


def install_scipy_assignment() -> None:
    """Replace rfdetr's CUDA batched solver (needs ``torch_linear_assignment``) by SciPy's Hungarian solver."""
    from scipy.optimize import linear_sum_assignment

    import rfdetr.models._assignment as asg

    def _solve(stacked: torch.Tensor, num_matches: int) -> tuple[torch.Tensor, torch.Tensor]:
        costs = stacked.detach().float().cpu().numpy()
        rows = np.zeros((costs.shape[0], num_matches), np.int64)
        cols = np.zeros_like(rows)
        for i, c in enumerate(costs):
            r, cc = linear_sum_assignment(c)
            rows[i], cols[i] = r[:num_matches], cc[:num_matches]
        return torch.from_numpy(rows), torch.from_numpy(cols)

    asg._solve_to_indices = _solve


def set_seed(seed: int) -> None:
    random.seed(seed)
    np.random.seed(seed)
    torch.manual_seed(seed)
    torch.cuda.manual_seed_all(seed)


def build(weights: Path, device: str = "cuda", resolution: int = bt.TILE):
    """``(wrapper, net, criterion)``: RF-DETR-N from the registered COCO weights with a fresh 1-class head."""
    from rfdetr import RFDETRNano
    from rfdetr.config import TrainConfig
    from rfdetr.models.lwdetr import build_criterion_from_config

    wrapper = RFDETRNano(pretrain_weights=str(weights), num_classes=1, device=device, resolution=resolution)
    net = wrapper.model.model.to(device)
    criterion, _ = build_criterion_from_config(wrapper.model_config, TrainConfig(dataset_dir=".", output_dir="."))
    return wrapper, net, criterion.to(device)


def to_input(imgs: Sequence[np.ndarray], device: str) -> torch.Tensor:
    """BGR uint8 tiles -> normalised RGB float tensor ``(B, 3, H, W)`` (same as the ONNX pre-processing of T03)."""
    arr = np.stack([im[:, :, ::-1] for im in imgs]).astype(np.float32) / 255.0
    arr = (arr - _IMAGENET_MEAN) / _IMAGENET_STD
    return torch.from_numpy(np.ascontiguousarray(arr.transpose(0, 3, 1, 2))).to(device)


def to_targets(balls: Sequence[tuple[float, float] | None], tile: int, device: str) -> list[dict[str, torch.Tensor]]:
    out = []
    for b in balls:
        if b is None:
            out.append({"labels": torch.zeros(0, dtype=torch.long, device=device),
                        "boxes": torch.zeros(0, 4, dtype=torch.float32, device=device)})
        else:
            out.append({"labels": torch.tensor([BALL_CLASS], dtype=torch.long, device=device),
                        "boxes": torch.tensor([bt.ball_box_norm(b[0], b[1], tile)], dtype=torch.float32, device=device)})
    return out


class Ema:
    """Exponential moving average of the weights (evaluation and the saved checkpoint use the EMA)."""

    def __init__(self, net: torch.nn.Module, decay: float) -> None:
        self.decay = decay
        self.module = copy.deepcopy(net).eval()
        for p in self.module.parameters():
            p.requires_grad_(False)

    @torch.no_grad()
    def update(self, net: torch.nn.Module, steps: int) -> None:
        d = min(self.decay, (1 + steps) / (10 + steps))
        for e, m in zip(self.module.state_dict().values(), net.state_dict().values()):
            if e.dtype.is_floating_point:
                e.mul_(d).add_(m.detach(), alpha=1 - d)
            else:
                e.copy_(m)


# ------------------------------------------------------------------------------------------ inference / validation


@torch.no_grad()
def predict(net: torch.nn.Module, imgs: Sequence[np.ndarray], device: str, batch: int = 32, min_score: float = 0.01,
            nms_px: float = 6.0) -> list[np.ndarray]:
    """Ball detections per tile as ``(N, 3)`` ``(cx, cy, score)`` in tile pixels (score = sigmoid of the ball logit)."""
    from rfdetr.utilities.tensors import nested_tensor_from_tensor_list

    net.eval()
    out: list[np.ndarray] = []
    tile = imgs[0].shape[0]
    for i in range(0, len(imgs), batch):
        x = to_input(imgs[i : i + batch], device)
        with torch.autocast("cuda", dtype=torch.bfloat16, enabled=device.startswith("cuda")):
            o = net(nested_tensor_from_tensor_list(list(x)))
        logits = o["pred_logits"].float()[..., BALL_CLASS]
        boxes = o["pred_boxes"].float()
        sc = logits.sigmoid().cpu().numpy()
        bx = boxes.cpu().numpy()
        for s, b in zip(sc, bx):
            keep = np.flatnonzero(s >= min_score)
            d = np.column_stack((b[keep, 0] * tile, b[keep, 1] * tile, s[keep])) if len(keep) else np.empty((0, 3))
            out.append(bt.merge_detections(d, nms_px))
    return out


def validate(net: torch.nn.Module, tiles: Sequence[dict], device: str, thresholds: Sequence[float], tol_px: float = 10.0) -> dict:
    """Tile-level metrics over thresholds: recall@tol (positive tiles), false detections per tile, precision, F1; picks the best F1."""
    dets = predict(net, [t["img"] for t in tiles], device)
    frames = [FrameResult(t["ball"], d) for t, d in zip(tiles, dets)]
    rows = []
    for thr in thresholds:
        s = summarize(frames, tol_px, thr)
        hits, fps = s["hits"], s["false_positives"]
        prec = hits / (hits + fps) if hits + fps else 0.0
        rec = s["recall"] if not math.isnan(s["recall"]) else 0.0
        f1 = 2 * prec * rec / (prec + rec) if prec + rec else 0.0
        rows.append({"thr": float(thr), "recall": rec, "fp_per_tile": s["fp_per_frame"], "precision": prec, "f1": f1})
    best = max(rows, key=lambda r: (r["f1"], -r["thr"]))
    return {"best": best, "by_threshold": rows, "n_tiles": len(tiles), "n_pos": sum(t["ball"] is not None for t in tiles)}


# ------------------------------------------------------------------------------------------ training


def _param_groups(net: torch.nn.Module, lr: float, lr_backbone: float, wd: float) -> list[dict]:
    bb, rest = [], []
    for n, p in net.named_parameters():
        if p.requires_grad:
            (bb if "backbone" in n else rest).append(p)
    return [{"params": rest, "lr": lr, "weight_decay": wd}, {"params": bb, "lr": lr_backbone, "weight_decay": wd}]


def save_checkpoint(path: Path, net: torch.nn.Module, meta: dict) -> None:
    """RF-DETR-loadable checkpoint (``RFDETRNano(pretrain_weights=path, num_classes=1)`` and ``.export``)."""
    path.parent.mkdir(parents=True, exist_ok=True)
    sd = {k: v.detach().cpu() for k, v in net.state_dict().items()}
    torch.save({"model": sd, "args": {"class_names": ["ball"], "num_classes": 1, "resolution": bt.TILE, **meta}}, path)


def train(cfg: dict[str, Any]) -> dict:
    """Fine-tune and select the checkpoint on val. ``cfg`` is stored verbatim in ``<out_dir>/train_config.json``.

    Keys: cache_dir, weights, out_dir, seed, epochs, max_steps (None = no cap), batch_size, lr, lr_backbone,
    weight_decay, ema_decay, warmup_steps, neg_per_pos, thresholds, device, train_limit (None = all), val_limit.
    """
    device = cfg.get("device", "cuda")
    out = Path(cfg["out_dir"])
    out.mkdir(parents=True, exist_ok=True)
    (out / "train_config.json").write_text(json.dumps(cfg, indent=1), encoding="utf-8")
    install_scipy_assignment()
    set_seed(cfg["seed"])
    _, net, criterion = build(Path(cfg["weights"]), device)
    ema = Ema(net, cfg["ema_decay"])
    cache = Path(cfg["cache_dir"])
    tr_ctx, tr_meta = bd.load_cache(cache, "train")
    va_ctx, va_meta = bd.load_cache(cache, "val")
    tr_items = tr_meta["items"][: cfg.get("train_limit")]
    va_items = va_meta["items"][: cfg.get("val_limit")]
    val_tiles = bd.eval_tiles(va_ctx, va_items)
    opt = torch.optim.AdamW(_param_groups(net, cfg["lr"], cfg["lr_backbone"], cfg["weight_decay"]))
    base_lrs = [g["lr"] for g in opt.param_groups]
    bs, epochs = cfg["batch_size"], cfg["epochs"]
    steps_per_epoch = max(1, math.ceil(len(bd.epoch_plan(tr_items, cfg["seed"], 0, cfg["neg_per_pos"])) / bs))
    total = epochs * steps_per_epoch if not cfg.get("max_steps") else min(cfg["max_steps"], epochs * steps_per_epoch)
    log = (out / "train_log.jsonl").open("w", encoding="utf-8")
    best = {"f1": -1.0}
    step, t0 = 0, time.time()
    torch.cuda.reset_peak_memory_stats()
    history: list[dict] = []
    from rfdetr.utilities.tensors import nested_tensor_from_tensor_list

    for epoch in range(epochs):
        plan = bd.epoch_plan(tr_items, cfg["seed"], epoch, cfg["neg_per_pos"])
        batch_imgs, batch_balls, losses = [], [], []
        net.train()
        for (idx, kind, sub) in plan:
            s = bd.make_tile(tr_ctx[idx], tr_items[idx], kind, np.random.default_rng(sub))
            if s is None:
                continue
            batch_imgs.append(s["img"])
            batch_balls.append(s["ball"])
            if len(batch_imgs) < bs:
                continue
            lr_scale = min(1.0, (step + 1) / max(1, cfg["warmup_steps"])) * (
                0.5 * (1 + math.cos(math.pi * step / max(1, total))) * 0.95 + 0.05)
            for g, b in zip(opt.param_groups, base_lrs):
                g["lr"] = b * lr_scale
            x = to_input(batch_imgs, device)
            targets = to_targets(batch_balls, bt.TILE, device)
            with torch.autocast("cuda", dtype=torch.bfloat16, enabled=device.startswith("cuda")):
                outputs = net(nested_tensor_from_tensor_list(list(x)), targets)
                ld = criterion(outputs, targets)
            loss = sum(ld[k] * criterion.weight_dict[k] for k in ld if k in criterion.weight_dict)
            opt.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(net.parameters(), 0.1)
            opt.step()
            ema.update(net, step)
            losses.append(float(loss))
            batch_imgs, batch_balls = [], []
            step += 1
            if step >= total:
                break
        v = validate(ema.module, val_tiles, device, cfg["thresholds"])
        rec = {"epoch": epoch, "step": step, "train_loss": float(np.mean(losses)) if losses else None,
               "train_loss_first": losses[0] if losses else None, "train_loss_last": losses[-1] if losses else None,
               "val": v["best"], "seconds": time.time() - t0,
               "vram_peak_mb": torch.cuda.max_memory_allocated() / 2**20}
        history.append(rec)
        log.write(json.dumps(rec) + "\n")
        log.flush()
        if v["best"]["f1"] > best["f1"]:
            best = {**v["best"], "epoch": epoch, "step": step}
            save_checkpoint(out / "best.pth", ema.module, {"selected_on": "val F1", "val": v["best"], "epoch": epoch})
            (out / "val_selection.json").write_text(json.dumps({"best": best, "val_by_threshold": v["by_threshold"]}, indent=1),
                                                    encoding="utf-8")
        if step >= total:
            break
    save_checkpoint(out / "last.pth", ema.module, {"epoch": epoch})
    log.close()
    return {"steps": step, "epochs_run": len(history), "seconds": time.time() - t0, "best_val": best,
            "vram_peak_mb": torch.cuda.max_memory_allocated() / 2**20, "history": history, "steps_per_epoch": steps_per_epoch}


# ------------------------------------------------------------------------------------------ export


def export_onnx(checkpoint: Path, out_dir: Path, name: str, dynamic_batch: bool = True) -> Path:
    """Export a checkpoint written by ``save_checkpoint`` to ONNX (opset 17, same route as the T03 export)."""
    from rfdetr import RFDETRNano

    m = RFDETRNano(pretrain_weights=str(checkpoint), num_classes=1, device="cpu")
    out_dir.mkdir(parents=True, exist_ok=True)
    return Path(m.export(output_dir=str(out_dir), output_name=name, opset_version=17, dynamic_batch=dynamic_batch,
                         format="onnx", verbose=False))
