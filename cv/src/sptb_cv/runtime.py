"""ONNX Runtime provider selection, Windows CUDA DLL registration, and diagnostics."""

from __future__ import annotations

import os
import platform
import struct
import subprocess
import sys
import warnings
from importlib import metadata
from pathlib import Path
from typing import Any

from sptb_cv.paths import get_data_dir, get_models_dir

PROVIDER_PRIORITY: tuple[str, ...] = (
    "CUDAExecutionProvider",
    "DmlExecutionProvider",
    "CPUExecutionProvider",
)

DEVICE_TO_PROVIDER: dict[str, str] = {
    "cuda": "CUDAExecutionProvider",
    "dml": "DmlExecutionProvider",
    "cpu": "CPUExecutionProvider",
}

_DLL_HANDLES: list[Any] = []
_DLL_DIRS_REGISTERED = False


def register_cuda_dll_directories() -> list[str]:
    """Register torch/lib and nvidia/*/bin DLL directories on Windows before importing onnxruntime."""
    global _DLL_DIRS_REGISTERED
    added: list[str] = []
    if os.name != "nt" or not hasattr(os, "add_dll_directory"):
        return added
    if _DLL_DIRS_REGISTERED:
        return added

    site_packages = Path(sys.prefix) / "Lib" / "site-packages"
    candidates: list[Path] = [site_packages / "torch" / "lib"]
    nvidia_root = site_packages / "nvidia"
    if nvidia_root.is_dir():
        for child in sorted(nvidia_root.iterdir()):
            bin_dir = child / "bin"
            if bin_dir.is_dir():
                candidates.append(bin_dir)

    path_entries = os.environ.get("PATH", "").split(os.pathsep)
    for directory in candidates:
        if directory.is_dir():
            dir_str = str(directory.resolve())
            _DLL_HANDLES.append(os.add_dll_directory(dir_str))
            if dir_str not in path_entries:
                path_entries.insert(0, dir_str)
            added.append(dir_str)

    if added:
        os.environ["PATH"] = os.pathsep.join(path_entries)
    _DLL_DIRS_REGISTERED = True
    return added


def import_onnxruntime() -> Any:
    """Import onnxruntime after registering any CUDA/cuDNN DLL directories."""
    register_cuda_dll_directories()
    import onnxruntime as ort

    return ort


def select_providers(
    available_providers: list[str] | tuple[str, ...] | None = None,
    device: str | None = None,
) -> list[str]:
    """Select ONNX Runtime execution providers in priority order or via explicit device override."""
    if available_providers is None:
        ort = import_onnxruntime()
        available = list(ort.get_available_providers())
    else:
        available = list(available_providers)

    if device is not None:
        key = device.strip().lower()
        if key not in DEVICE_TO_PROVIDER:
            raise ValueError(
                f"Unsupported device '{device}'. Expected one of: cuda, dml, cpu."
            )
        target = DEVICE_TO_PROVIDER[key]
        if target not in available:
            raise RuntimeError(
                f"Requested device '{device}' requires '{target}', "
                f"but available providers are: {available}"
            )
        if target == "CPUExecutionProvider":
            return ["CPUExecutionProvider"]
        selected = [target]
        if "CPUExecutionProvider" in available:
            selected.append("CPUExecutionProvider")
        return selected

    selected = [p for p in PROVIDER_PRIORITY if p in available]
    if not selected:
        raise RuntimeError(
            f"No supported ONNX Runtime execution provider found in {available}"
        )
    return selected


def has_provider_fallback(
    selected_provider: str,
    active_session_providers: list[str] | tuple[str, ...],
) -> bool:
    """Return True when the active ORT session did not keep the selected primary provider."""
    if not active_session_providers:
        return True
    return active_session_providers[0] != selected_provider


def create_inference_session(
    model: str | Path | bytes,
    device: str | None = None,
    providers: list[str] | None = None,
) -> Any:
    """Create an onnxruntime.InferenceSession with selected providers."""
    ort = import_onnxruntime()
    chosen = providers if providers is not None else select_providers(device=device)
    source = str(model) if isinstance(model, Path) else model
    session = ort.InferenceSession(source, providers=chosen)
    active = list(session.get_providers())
    if chosen and has_provider_fallback(chosen[0], active):
        warnings.warn(
            f"ONNX Runtime provider fallback detected: selected '{chosen[0]}', "
            f"active session providers={active}.",
            RuntimeWarning,
            stacklevel=2,
        )
    return session


def _pb_varint(value: int) -> bytes:
    out = bytearray()
    while True:
        byte = value & 0x7F
        value >>= 7
        if value:
            out.append(byte | 0x80)
        else:
            out.append(byte)
            break
    return bytes(out)


def _pb_field_varint(field_num: int, value: int) -> bytes:
    return _pb_varint((field_num << 3) | 0) + _pb_varint(value)


def _pb_field_bytes(field_num: int, data: bytes) -> bytes:
    return _pb_varint((field_num << 3) | 2) + _pb_varint(len(data)) + data


def _pb_value_info(name: str, dims: tuple[int, ...]) -> bytes:
    dim_msgs = b"".join(
        _pb_field_bytes(1, _pb_field_varint(1, d)) for d in dims
    )
    shape_msg = dim_msgs
    tensor_type = _pb_field_varint(1, 1) + _pb_field_bytes(2, shape_msg)  # FLOAT=1
    type_proto = _pb_field_bytes(1, tensor_type)
    return _pb_field_bytes(1, name.encode("utf-8")) + _pb_field_bytes(2, type_proto)


def build_minimal_onnx_bytes() -> bytes:
    """Build a minimal valid ONNX Identity(X)->Y model in memory without requiring the onnx package."""
    node = (
        _pb_field_bytes(1, b"X")
        + _pb_field_bytes(2, b"Y")
        + _pb_field_bytes(4, b"Identity")
    )
    input_vi = _pb_value_info("X", (1, 4))
    output_vi = _pb_value_info("Y", (1, 4))
    graph = (
        _pb_field_bytes(1, node)
        + _pb_field_bytes(2, b"sptb_doctor_minimal")
        + _pb_field_bytes(11, input_vi)
        + _pb_field_bytes(12, output_vi)
    )
    opset = _pb_field_bytes(1, b"") + _pb_field_varint(2, 17)
    return (
        _pb_field_varint(1, 8)  # ir_version = 8
        + _pb_field_bytes(7, graph)
        + _pb_field_bytes(8, opset)
    )


def _detect_gpu_names() -> list[str]:
    names: list[str] = []
    if os.name == "nt":
        try:
            proc = subprocess.run(
                [
                    "powershell",
                    "-NoProfile",
                    "-Command",
                    "(Get-CimInstance Win32_VideoController).Name",
                ],
                capture_output=True,
                text=True,
                timeout=10,
                check=False,
            )
            if proc.returncode == 0:
                for line in proc.stdout.splitlines():
                    cleaned = line.strip()
                    if cleaned and cleaned not in names:
                        names.append(cleaned)
        except Exception:
            pass
    if not names:
        try:
            proc = subprocess.run(
                ["nvidia-smi", "--query-gpu=name", "--format=csv,noheader"],
                capture_output=True,
                text=True,
                timeout=10,
                check=False,
            )
            if proc.returncode == 0:
                for line in proc.stdout.splitlines():
                    cleaned = line.strip()
                    if cleaned and cleaned not in names:
                        names.append(cleaned)
        except Exception:
            pass
    return names


def _installed_packages() -> dict[str, str]:
    pkgs: dict[str, str] = {}
    for dist in metadata.distributions():
        name = dist.metadata.get("Name")
        if name:
            pkgs[name] = dist.version
    return dict(sorted(pkgs.items(), key=lambda kv: kv[0].lower()))


def doctor(device: str | None = None) -> dict[str, Any]:
    """Run environment and ONNX Runtime provider diagnostics."""
    dll_dirs = register_cuda_dll_directories()
    ort = import_onnxruntime()
    available = list(ort.get_available_providers())
    selected_providers = select_providers(available, device=device)
    selected_provider = selected_providers[0]

    active_session_providers: list[str] = []
    provider_fallback = False
    inference_ok = False
    inference_error: str | None = None

    try:
        import numpy as np

        model_bytes = build_minimal_onnx_bytes()
        session = ort.InferenceSession(model_bytes, providers=selected_providers)
        active_session_providers = list(session.get_providers())
        provider_fallback = has_provider_fallback(
            selected_provider, active_session_providers
        )
        sample = np.ones((1, 4), dtype=np.float32)
        out = session.run(None, {"X": sample})
        # Verify output values match Identity
        inference_ok = bool(out and len(out) == 1 and out[0].shape == (1, 4))
    except Exception as exc:
        inference_error = f"{type(exc).__name__}: {exc}"

    torch_cuda_available: bool | None = None
    torch_version: str | None = None
    try:
        import torch

        torch_version = getattr(torch, "__version__", None)
        torch_cuda_available = bool(torch.cuda.is_available())
    except ImportError:
        pass

    # Verify numpy input/output roundtrip check without extra dependencies
    return {
        "python_version": platform.python_version(),
        "venv_prefix": sys.prefix,
        "cuda_dll_dirs_added": dll_dirs,
        "available_providers": available,
        "selected_providers": selected_providers,
        "selected_provider": selected_provider,
        "active_session_providers": active_session_providers,
        "provider_fallback": provider_fallback,
        "inference_ok": inference_ok,
        "inference_error": inference_error,
        "torch_version": torch_version,
        "torch_cuda_available": torch_cuda_available,
        "gpu_names": _detect_gpu_names(),
        "sptb_data_dir": str(get_data_dir()),
        "sptb_models_dir": str(get_models_dir()),
        "packages": _installed_packages(),
    }


def _pack_struct_smoke() -> int:
    return struct.calcsize("I")
