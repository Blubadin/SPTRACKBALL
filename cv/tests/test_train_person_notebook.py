"""T38: static checks of the Colab notebook (no outputs / images stored, pinned rfdetr, model size S only)."""

from __future__ import annotations

import ast
import json
import re
from pathlib import Path

import pytest

NB = Path(__file__).resolve().parents[1] / "tools" / "t38_colab_train.ipynb"


@pytest.fixture(scope="module")
def nb() -> dict:
    return json.loads(NB.read_text(encoding="utf-8"))


def _code(nb) -> list[str]:
    return ["".join(c["source"]) for c in nb["cells"] if c["cell_type"] == "code"]


def test_notebook_is_valid_nbformat4(nb):
    assert nb["nbformat"] == 4 and isinstance(nb["cells"], list) and nb["cells"]


def test_notebook_has_no_outputs_or_embedded_images(nb):
    for c in nb["cells"]:
        if c["cell_type"] == "code":
            assert c.get("outputs") == [] and c.get("execution_count") is None
        assert "attachments" not in c
    raw = NB.read_text(encoding="utf-8")
    assert "data:image" not in raw and "image/png" not in raw and "image/jpeg" not in raw


def test_rfdetr_is_pinned_to_1_12_1(nb):
    src = "\n".join(_code(nb))
    installs = [ln for ln in re.findall(r"pip install[^\n]*", src) if "rfdetr" in ln]
    assert installs, "no rfdetr install line"
    for ln in installs:
        assert re.search(r"rfdetr(\[[\w,]+\])?==1\.12\.1", ln), f"rfdetr not pinned to 1.12.1: {ln}"


def test_model_size_is_small_and_never_a_pml_size(nb):
    src = "\n".join(_code(nb))
    assert "RFDETRSmall" in src
    for banned in ("RFDETRBase", "RFDETRLarge", "RFDETRXLarge", "RFDETR2XLarge", "RFDETRMedium", "RFDETRNano",
                   "rfdetr_plus", "rfdetr[plus", "rfdetr-plus", "ultralytics"):
        assert banned not in src, banned


def test_code_cells_parse_as_python(nb):
    for s in _code(nb):
        lines = [("pass" if ln.lstrip().startswith(("!", "%")) else ln) for ln in s.splitlines()]
        ast.parse("\n".join(lines))


def test_notebook_covers_the_capsule_steps(nb):
    src = "\n".join(_code(nb))
    for needle in ("drive.mount", "/content/drive/MyDrive/SPTRACKBALL_T38/", "bundle_manifest.json", "sha256",
                   "pip freeze", "nvidia-smi", "seed", "early_stopping", "resume", "checkpoint_best",
                   "d81979a9213a2109345158ce9232668df4c1ae52e9b8db3f2ec0a8cbad959b33"):
        assert needle in src, needle


def test_notebook_has_a_separate_resume_cell(nb):
    cells = _code(nb)
    assert sum("RESUME" in c for c in cells) >= 2  # flag defined in one cell, used by the resume cell
    assert any(c.lstrip().startswith("# RESUME") for c in cells)
