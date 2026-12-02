"""Model registry, source weight download/hash verification, and ONNX loading."""

from __future__ import annotations

import hashlib
import json
import urllib.request
from pathlib import Path
from typing import Any

from sptb_cv.paths import get_models_dir, get_registry_path
from sptb_cv.runtime import create_inference_session

ALLOWED_WEIGHTS_LICENSES = {"Apache-2.0", "MIT", "BSD-3-Clause", "BSD-2-Clause"}


class HashMismatchError(ValueError):
    """Raised when a model file's SHA-256 does not match the registry."""


def load_registry(registry_path: Path | None = None) -> dict[str, dict[str, Any]]:
    """Load model entries from models/registry.json keyed by model name."""
    path = Path(registry_path) if registry_path is not None else get_registry_path()
    data = json.loads(path.read_text(encoding="utf-8"))
    models_map = data.get("models", data)
    if not isinstance(models_map, dict):
        raise ValueError(f"Invalid registry format in {path}")
    return models_map


def sha256_file(path: Path, chunk_size: int = 1024 * 1024) -> str:
    """Compute lowercase hexadecimal SHA-256 digest of a file."""
    digest = hashlib.sha256()
    with path.open("rb") as fh:
        while True:
            chunk = fh.read(chunk_size)
            if not chunk:
                break
            digest.update(chunk)
    return digest.hexdigest()


def _download_file(url: str, dest: Path, timeout: int = 60) -> None:
    req = urllib.request.Request(url, headers={"User-Agent": "sptb-cv/0.1"})
    with urllib.request.urlopen(req, timeout=timeout) as resp, dest.open("wb") as out:
        while True:
            chunk = resp.read(1024 * 1024)
            if not chunk:
                break
            out.write(chunk)


def _get_entry(name: str, registry_path: Path | None = None) -> dict[str, Any]:
    registry = load_registry(registry_path)
    if name not in registry:
        raise KeyError(f"Unknown model '{name}'. Available: {sorted(registry.keys())}")
    entry = registry[name]
    lic = entry.get("weights_license", "")
    if lic not in ALLOWED_WEIGHTS_LICENSES:
        raise ValueError(
            f"Model '{name}' has non-permissive or unapproved weights_license: {lic!r}"
        )
    return entry


def _source_target_path(name: str, entry: dict[str, Any], models_dir: Path) -> Path:
    filename = entry.get("source_filename") or f"{name}.pth"
    return models_dir / "sources" / filename


def _onnx_target_path(name: str, entry: dict[str, Any], models_dir: Path) -> Path:
    filename = entry.get("onnx_filename") or f"{name}.onnx"
    return models_dir / "onnx" / filename


def onnx_variant_entry(name: str, variant: str = "static", registry_path: Path | None = None) -> dict[str, Any]:
    """Registry facts of one ONNX file of a model: `static` (batch-1, T03) or `dynamic_batch` (T13)."""
    entry = _get_entry(name, registry_path=registry_path)
    if variant == "static":
        return {
            "onnx_filename": entry.get("onnx_filename") or f"{name}.onnx",
            "onnx_sha256_local": (entry.get("onnx_sha256_local") or "").strip().lower(),
            "export": entry.get("export", {}),
        }
    sub = entry.get(variant)
    if not isinstance(sub, dict) or not sub.get("onnx_filename"):
        raise KeyError(f"Model '{name}' has no '{variant}' ONNX in the registry")
    return {
        "onnx_filename": sub["onnx_filename"],
        "onnx_sha256_local": (sub.get("onnx_sha256_local") or "").strip().lower(),
        "export": sub.get("export", {}),
    }


def resolve_onnx_path(
    name: str,
    variant: str = "static",
    models_dir: Path | None = None,
    registry_path: Path | None = None,
    verify: bool = True,
) -> tuple[Path, str]:
    """Return `(onnx_path, sha256)` after checking the file against the registry hash (HashMismatchError)."""
    facts = onnx_variant_entry(name, variant, registry_path=registry_path)
    base_dir = Path(models_dir).resolve() if models_dir is not None else get_models_dir()
    onnx_path = base_dir / "onnx" / facts["onnx_filename"]
    if not onnx_path.is_file():
        raise FileNotFoundError(f"Exported ONNX model not found for '{name}' ({variant}) at {onnx_path}")
    expected = facts["onnx_sha256_local"]
    if not expected:
        raise HashMismatchError(f"Registry has no onnx_sha256_local for '{name}' ({variant})")
    actual = sha256_file(onnx_path) if verify else expected
    if actual != expected:
        raise HashMismatchError(
            f"ONNX hash mismatch for '{name}' ({variant}, {onnx_path}): expected {expected}, got {actual}."
        )
    return onnx_path, actual


def ensure_source(
    name: str,
    models_dir: Path | None = None,
    registry_path: Path | None = None,
    timeout: int = 120,
) -> Path:
    """Ensure source weights exist in SPTB_MODELS_DIR and match source_sha256."""
    entry = _get_entry(name, registry_path=registry_path)
    expected_sha = (entry.get("source_sha256") or "").strip().lower()
    if not expected_sha or len(expected_sha) != 64:
        raise ValueError(
            f"Model '{name}' is missing a valid 64-char source_sha256 in registry."
        )

    base_dir = Path(models_dir).resolve() if models_dir is not None else get_models_dir()
    target = _source_target_path(name, entry, base_dir)
    target.parent.mkdir(parents=True, exist_ok=True)

    if target.exists():
        actual = sha256_file(target)
        if actual != expected_sha:
            target.unlink(missing_ok=True)
            raise HashMismatchError(
                f"Existing source file hash mismatch for '{name}': "
                f"expected {expected_sha}, got {actual}. File deleted."
            )
        return target

    url = entry.get("source_url")
    if not url:
        raise ValueError(f"Model '{name}' is missing source_url in registry.")

    try:
        _download_file(url, target, timeout=timeout)
        actual = sha256_file(target)
    except Exception:
        target.unlink(missing_ok=True)
        raise

    if actual != expected_sha:
        target.unlink(missing_ok=True)
        raise HashMismatchError(
            f"Downloaded source hash mismatch for '{name}': "
            f"expected {expected_sha}, got {actual}. File deleted."
        )
    return target


def load_onnx(
    name: str,
    models_dir: Path | None = None,
    registry_path: Path | None = None,
    device: str | None = None,
    providers: list[str] | None = None,
    variant: str = "static",
) -> Any:
    """Verify local ONNX hash (when populated) and return an onnxruntime.InferenceSession."""
    if variant != "static":
        path, _ = resolve_onnx_path(name, variant, models_dir=models_dir, registry_path=registry_path)
        return create_inference_session(path, device=device, providers=providers)
    entry = _get_entry(name, registry_path=registry_path)
    base_dir = Path(models_dir).resolve() if models_dir is not None else get_models_dir()
    onnx_path = _onnx_target_path(name, entry, base_dir)
    if not onnx_path.is_file():
        raise FileNotFoundError(
            f"Exported ONNX model not found for '{name}' at {onnx_path}"
        )

    expected_onnx_sha = (entry.get("onnx_sha256_local") or "").strip().lower()
    if expected_onnx_sha:
        actual = sha256_file(onnx_path)
        if actual != expected_onnx_sha:
            raise HashMismatchError(
                f"ONNX hash mismatch for '{name}' ({onnx_path}): "
                f"expected {expected_onnx_sha}, got {actual}."
            )

    return create_inference_session(onnx_path, device=device, providers=providers)
