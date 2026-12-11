"""T17a: torch-side helpers (run in cv/.venv-cuda; skipped where torch/rfdetr are absent)."""

from __future__ import annotations

import numpy as np
import pytest

torch = pytest.importorskip("torch")
pytest.importorskip("rfdetr")
from scipy.optimize import linear_sum_assignment  # noqa: E402

from sptb_cv.train import ball_rfdetr as br  # noqa: E402


def test_scipy_assignment_replacement_matches_an_optimal_solution() -> None:
    import rfdetr.models._assignment as asg

    br.install_scipy_assignment()
    rng = np.random.default_rng(0)
    costs = torch.from_numpy(rng.random((5, 7, 3)).astype(np.float32))  # [problems, group_width, targets]
    rows, cols = asg._solve_to_indices(costs, 3)
    assert rows.shape == (5, 3) and cols.shape == (5, 3)
    for i in range(5):
        r, c = linear_sum_assignment(costs[i].numpy())
        got = costs[i][rows[i], cols[i]].sum().item()
        assert got == pytest.approx(costs[i].numpy()[r, c].sum(), rel=1e-6)
        assert len(set(rows[i].tolist())) == 3 and len(set(cols[i].tolist())) == 3
        assert rows[i].tolist() == sorted(rows[i].tolist())  # matched rows in ascending order, like the original


def test_to_input_normalises_like_the_onnx_preprocessing() -> None:
    from sptb_cv.detect.onnx_detector import preprocess_rfdetr

    img = np.random.default_rng(1).integers(0, 255, (384, 384, 3), dtype=np.uint8)
    ours = br.to_input([img], "cpu").numpy()
    ref = preprocess_rfdetr(img, 384, 384)
    assert np.abs(ours - ref).max() < 1e-5


def test_to_targets_uses_a_fixed_box_and_the_ball_class() -> None:
    t = br.to_targets([(192.0, 192.0), None], 384, "cpu")
    assert t[0]["labels"].tolist() == [1] and t[0]["boxes"].shape == (1, 4)
    assert t[0]["boxes"][0, 0].item() == pytest.approx(0.5) and t[1]["labels"].numel() == 0


def test_ema_follows_the_weights() -> None:
    net = torch.nn.Linear(2, 2)
    ema = br.Ema(net, 0.9)
    with torch.no_grad():
        net.weight.add_(1.0)
    before = ema.module.weight.clone()
    for s in range(50):
        ema.update(net, 1000 + s)
    assert (ema.module.weight - net.weight).abs().max() < (before - net.weight).abs().max() * 0.1
