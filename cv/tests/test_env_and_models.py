from __future__ import annotations

import hashlib
import json
import sys
from pathlib import Path
from unittest.mock import MagicMock, patch

import pytest

from sptb_cv import models, paths, runtime

# Ensure cv/scripts is importable for license_report tests
SCRIPTS_DIR = Path(__file__).resolve().parents[1] / "scripts"
if str(SCRIPTS_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPTS_DIR))

import license_report  # noqa: E402


class TestPaths:
    def test_defaults_when_env_unset(self, monkeypatch: pytest.MonkeyPatch) -> None:
        monkeypatch.delenv("SPTB_DATA_DIR", raising=False)
        monkeypatch.delenv("SPTB_MODELS_DIR", raising=False)

        data_dir = paths.get_data_dir()
        models_dir = paths.get_models_dir()

        assert data_dir == Path(r"C:\SPTRACKBALL\data")
        assert models_dir == Path(r"C:\SPTRACKBALL\models")
        assert data_dir.is_absolute()
        assert models_dir.is_absolute()

    def test_respects_env_overrides(
        self, monkeypatch: pytest.MonkeyPatch, tmp_path: Path
    ) -> None:
        custom_data = tmp_path / "custom_data"
        custom_models = tmp_path / "custom_models"
        monkeypatch.setenv("SPTB_DATA_DIR", str(custom_data))
        monkeypatch.setenv("SPTB_MODELS_DIR", str(custom_models))

        assert paths.get_data_dir() == custom_data.resolve()
        assert paths.get_models_dir() == custom_models.resolve()


class TestModels:
    def _write_registry(self, path: Path, entries: dict) -> Path:
        path.write_text(json.dumps(entries), encoding="utf-8")
        return path

    def test_ensure_source_hash_mismatch_deletes_file_and_raises(
        self, tmp_path: Path, monkeypatch: pytest.MonkeyPatch
    ) -> None:
        models_dir = tmp_path / "models"
        models_dir.mkdir()
        expected_bytes = b"valid-model-weights"
        expected_sha = hashlib.sha256(expected_bytes).hexdigest()

        reg_path = self._write_registry(
            tmp_path / "registry.json",
            {
                "models": {
                    "dummy-det": {
                        "name": "dummy-det",
                        "source_url": "https://example.invalid/dummy.pth",
                        "source_filename": "dummy-det.pth",
                        "source_sha256": expected_sha,
                        "weights_license": "Apache-2.0",
                        "export": {"script": "none"},
                        "onnx_sha256_local": None,
                    }
                }
            },
        )

        # Mock download returning corrupted bytes
        bad_bytes = b"corrupted-weights"
        monkeypatch.setattr(
            models,
            "_download_file",
            lambda url, dest, timeout=60: dest.write_bytes(bad_bytes),
        )

        with pytest.raises(models.HashMismatchError):
            models.ensure_source(
                "dummy-det", models_dir=models_dir, registry_path=reg_path
            )

        target = models_dir / "sources" / "dummy-det.pth"
        assert not target.exists(), "Corrupted downloaded file must be deleted"

    def test_load_onnx_hash_mismatch_raises(
        self, tmp_path: Path, monkeypatch: pytest.MonkeyPatch
    ) -> None:
        models_dir = tmp_path / "models"
        onnx_dir = models_dir / "onnx"
        onnx_dir.mkdir(parents=True)
        onnx_file = onnx_dir / "dummy-det.onnx"
        onnx_file.write_bytes(b"actual-onnx-bytes")

        wrong_sha = hashlib.sha256(b"different-onnx-bytes").hexdigest()
        reg_path = self._write_registry(
            tmp_path / "registry.json",
            {
                "models": {
                    "dummy-det": {
                        "name": "dummy-det",
                        "source_url": "https://example.invalid/dummy.pth",
                        "source_filename": "dummy-det.pth",
                        "source_sha256": "0" * 64,
                        "weights_license": "Apache-2.0",
                        "export": {"script": "none"},
                        "onnx_sha256_local": wrong_sha,
                    }
                }
            },
        )

        with pytest.raises(models.HashMismatchError):
            models.load_onnx(
                "dummy-det", models_dir=models_dir, registry_path=reg_path
            )

    def test_repo_registry_has_expected_apache_models(self) -> None:
        reg = models.load_registry()
        for key in ("rf-detr-n", "rf-detr-s", "rf-detr-m", "yolox-s", "yolox-m"):
            assert key in reg
            entry = reg[key]
            assert entry["weights_license"] == "Apache-2.0"
            assert len(entry["source_sha256"]) == 64
            int(entry["source_sha256"], 16)
            assert entry["source_url"].startswith("https://")


class TestRuntimeProviders:
    def test_provider_priority_order(self) -> None:
        all_providers = [
            "TensorrtExecutionProvider",
            "CPUExecutionProvider",
            "DmlExecutionProvider",
            "CUDAExecutionProvider",
        ]
        assert runtime.select_providers(all_providers) == [
            "CUDAExecutionProvider",
            "DmlExecutionProvider",
            "CPUExecutionProvider",
        ]

        dml_only = ["DmlExecutionProvider", "CPUExecutionProvider"]
        assert runtime.select_providers(dml_only) == [
            "DmlExecutionProvider",
            "CPUExecutionProvider",
        ]

        cpu_only = ["CPUExecutionProvider"]
        assert runtime.select_providers(cpu_only) == ["CPUExecutionProvider"]

    def test_device_override(self) -> None:
        both = ["CUDAExecutionProvider", "DmlExecutionProvider", "CPUExecutionProvider"]
        assert runtime.select_providers(both, device="dml") == [
            "DmlExecutionProvider",
            "CPUExecutionProvider",
        ]
        assert runtime.select_providers(both, device="cpu") == [
            "CPUExecutionProvider",
        ]
        assert runtime.select_providers(both, device="cuda") == [
            "CUDAExecutionProvider",
            "CPUExecutionProvider",
        ]

        with pytest.raises(RuntimeError):
            runtime.select_providers(["CPUExecutionProvider"], device="cuda")

        with pytest.raises(ValueError):
            runtime.select_providers(both, device="tpu")

    def test_minimal_onnx_bytes_runs_in_ort(self) -> None:
        ort = runtime.import_onnxruntime()
        model_bytes = runtime.build_minimal_onnx_bytes()
        sess = ort.InferenceSession(model_bytes, providers=["CPUExecutionProvider"])
        assert "CPUExecutionProvider" in sess.get_providers()


class TestLicenseReport:
    def test_rejects_gpl_package(self) -> None:
        records = [
            license_report.PackageLicense(
                name="good-pkg",
                version="1.0.0",
                license_raw="MIT",
                license_source="License",
            ),
            license_report.PackageLicense(
                name="evil-gpl-pkg",
                version="2.0.0",
                license_raw="GPL-3.0-only",
                license_source="License-Expression",
            ),
        ]
        failures = license_report.evaluate_packages(records)
        assert any(f.name == "evil-gpl-pkg" for f in failures)
        assert not any(f.name == "good-pkg" for f in failures)

    def test_rejects_unknown_license_package(self) -> None:
        records = [
            license_report.PackageLicense(
                name="mystery-pkg",
                version="0.1.0",
                license_raw="UNKNOWN",
                license_source="none",
            ),
        ]
        failures = license_report.evaluate_packages(records)
        assert len(failures) == 1
        assert failures[0].name == "mystery-pkg"
