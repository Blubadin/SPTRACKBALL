"""Absolute path resolution for SPTRACKBALL data, models, and repository files."""

from __future__ import annotations

import os
from pathlib import Path

DEFAULT_DATA_DIR = Path(r"C:\SPTRACKBALL\data")
DEFAULT_MODELS_DIR = Path(r"C:\SPTRACKBALL\models")


def _resolve_env_dir(env_var: str, default: Path) -> Path:
    raw = os.environ.get(env_var, "").strip()
    target = Path(raw) if raw else default
    return target.resolve()


def get_data_dir() -> Path:
    """Return the absolute path to the data directory from SPTB_DATA_DIR."""
    return _resolve_env_dir("SPTB_DATA_DIR", DEFAULT_DATA_DIR)


def get_models_dir() -> Path:
    """Return the absolute path to the models directory from SPTB_MODELS_DIR."""
    return _resolve_env_dir("SPTB_MODELS_DIR", DEFAULT_MODELS_DIR)


def get_repo_root() -> Path:
    """Return the absolute path to the git repository root containing cv/."""
    return Path(__file__).resolve().parents[3]


def get_registry_path() -> Path:
    """Return the absolute path to models/registry.json inside the repository."""
    return get_repo_root() / "models" / "registry.json"
