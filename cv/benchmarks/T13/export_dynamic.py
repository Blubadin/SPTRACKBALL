"""Export dynamic-batch YOLOX ONNX files for T13 (run in cv/.venv-cuda, which has torch).

Writes %SPTB_MODELS_DIR%/onnx/<model>-dynbatch.onnx from the registry-verified source weights, checks that batch-B
outputs equal the static batch-1 model on CPU, and prints the registry block to paste into models/registry.json.
"""

from __future__ import annotations

import argparse
import json
from importlib import metadata

import numpy as np

from sptb_cv import models, paths
from sptb_cv.detect.yolox_export import export_yolox_onnx
from sptb_cv.runtime import create_inference_session


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--models", nargs="+", default=["yolox-s", "yolox-m"])
    args = ap.parse_args(argv)
    rng = np.random.default_rng(0)
    blocks = {}
    for name in args.models:
        src = models.ensure_source(name)
        out = paths.get_models_dir() / "onnx" / f"{name}-dynbatch.onnx"
        export_yolox_onnx(name, src, out, dynamic_batch=True, uint8_nhwc_input=True)
        sha = models.sha256_file(out)
        dyn = create_inference_session(out, device="cpu")
        static = models.load_onnx(name, device="cpu")
        x8 = rng.integers(0, 256, size=(3, 640, 640, 3), dtype=np.uint8)
        x = x8.transpose(0, 3, 1, 2).astype(np.float32)
        yb = dyn.run(None, {"images": x8})[0]
        ys = np.concatenate([static.run(None, {"images": x[i : i + 1]})[0] for i in range(3)])
        diff = float(np.max(np.abs(yb - ys)))
        print(f"{name}: {out} sha256={sha} max|batch3 - static| = {diff:.3g}", flush=True)
        blocks[name] = {
            "dynamic_batch": {
                "onnx_filename": out.name,
                "onnx_sha256_local": sha,
                "export": {
                    "script": "sptb_cv.detect.yolox_export.export_yolox_onnx(dynamic_batch=True, uint8_nhwc_input=True) via cv/benchmarks/T13/export_dynamic.py",
                    "opset": 11,
                    "input": "images uint8 [batch, 640, 640, 3] BGR (letterboxed, pad 114)",
                    "packages": {
                        "torch": metadata.version("torch"),
                        "onnx": metadata.version("onnx"),
                    },
                    "check": f"max abs diff vs static batch-1 on 3 random uint8 inputs (CPU EP): {diff:.3g}",
                },
            }
        }
    print(json.dumps(blocks, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
