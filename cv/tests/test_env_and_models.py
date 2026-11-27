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

    def test_doctor_detects_silent_provider_fallback_and_exits_nonzero(
        self, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
    ) -> None:
        import numpy as np
        from sptb_cv import __main__ as cli

        fake_session = MagicMock()
        fake_session.get_providers.return_value = ["CPUExecutionProvider"]
        fake_session.run.return_value = [np.ones((1, 4), dtype=np.float32)]

        fake_ort = MagicMock()
        fake_ort.get_available_providers.return_value = [
            "CUDAExecutionProvider",
            "CPUExecutionProvider",
        ]
        fake_ort.InferenceSession.return_value = fake_session

        monkeypatch.setattr(runtime, "import_onnxruntime", lambda: fake_ort)
        monkeypatch.setattr(runtime, "register_cuda_dll_directories", lambda: [])

        report = runtime.doctor()
        assert report["selected_provider"] == "CUDAExecutionProvider"
        assert report["active_session_providers"] == ["CPUExecutionProvider"]
        assert report["provider_fallback"] is True

        exit_code = cli.main(["doctor"])
        captured = capsys.readouterr()
        payload = json.loads(captured.out)
        assert exit_code != 0
        assert payload["provider_fallback"] is True

    def test_doctor_reports_no_fallback_when_primary_provider_active(
        self, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
    ) -> None:
        import numpy as np
        from sptb_cv import __main__ as cli

        fake_session = MagicMock()
        fake_session.get_providers.return_value = [
            "CUDAExecutionProvider",
            "CPUExecutionProvider",
        ]
        fake_session.run.return_value = [np.ones((1, 4), dtype=np.float32)]

        fake_ort = MagicMock()
        fake_ort.get_available_providers.return_value = [
            "CUDAExecutionProvider",
            "CPUExecutionProvider",
        ]
        fake_ort.InferenceSession.return_value = fake_session

        monkeypatch.setattr(runtime, "import_onnxruntime", lambda: fake_ort)
        monkeypatch.setattr(runtime, "register_cuda_dll_directories", lambda: [])

        report = runtime.doctor()
        assert report["selected_provider"] == "CUDAExecutionProvider"
        assert report["provider_fallback"] is False

        exit_code = cli.main(["doctor"])
        captured = capsys.readouterr()
        payload = json.loads(captured.out)
        assert exit_code == 0
        assert payload["provider_fallback"] is False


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

    @pytest.mark.parametrize(
        "license_text",
        [
            "GPLv3",
            "GPLv2+",
            "GNU General Public License v3 (GPLv3)",
            "GNU General Public License",
            "AGPLv3",
            "GNU Affero General Public License v3",
        ],
    )
    def test_rejects_gpl_and_agpl_variants(self, license_text: str) -> None:
        pkg = license_report.PackageLicense(
            name="forbidden-pkg",
            version="1.0.0",
            license_raw=license_text,
            license_source="License",
        )
        assert license_report.is_forbidden_license(pkg) is not None
        assert license_report.evaluate_packages([pkg]) == [pkg]

    @pytest.mark.parametrize(
        "license_text",
        [
            "LGPL-3.0-or-later",
            "GNU Lesser General Public License v2 or later (LGPLv2+)",
            "LGPLv3",
            "MIT",
            "Apache-2.0",
            "BSD-3-Clause",
        ],
    )
    def test_allows_lgpl_and_permissive_variants(self, license_text: str) -> None:
        pkg = license_report.PackageLicense(
            name="allowed-pkg",
            version="1.0.0",
            license_raw=license_text,
            license_source="License",
        )
        assert license_report.is_forbidden_license(pkg) is None
        assert license_report.evaluate_packages([pkg]) == []

    def test_av_prints_warning_and_exits_zero(
        self, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
    ) -> None:
        av_pkg = license_report.PackageLicense(
            name="av",
            version="19.0.2",
            license_raw="BSD-3-Clause",
            license_source="License-Expression",
        )
        table, failures = license_report.format_report([av_pkg])
        assert failures == []
        assert "WARNING" in table
        assert "ALLOWLIST" not in table
        assert "ห้ามแจกจ่าย ต้องแก้ก่อน v1.0" in table

        monkeypatch.setattr(license_report, "collect_installed_packages", lambda: [av_pkg])
        exit_code = license_report.main([])
        captured = capsys.readouterr()
        assert exit_code == 0
        assert "WARNING" in captured.out
        assert "ห้ามแจกจ่าย ต้องแก้ก่อน v1.0" in captured.out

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
