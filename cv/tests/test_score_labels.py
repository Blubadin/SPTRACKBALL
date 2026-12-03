"""T14 acceptance-3 scorer: a labelled player predicted as referee/goalkeeper/other is a role error, not an unknown."""

from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "benchmarks" / "T14"))
from score_labels import score  # noqa: E402


def _p(role, team="unknown"):
    return {"role": role, "team": team}


def test_role_error_is_counted_apart_from_unknown_and_wrong() -> None:
    rows = [
        (1, "a", _p("player", "a")),
        (2, "a", _p("player", "a")),
        (3, "b", _p("player", "b")),
        (4, "b", _p("player", "unknown")),  # unknown: not decided
        (5, "a", _p("referee", "none")),  # harmful: a player cut as referee
        (6, "b", _p("goalkeeper", "unknown")),  # harmful
        (7, "a", _p("other", "none")),  # harmful
        (8, "gk", _p("goalkeeper", "unknown")),
        (9, "ref", _p("referee", "none")),
        (10, "other", _p("player", "a")),  # a non-player kept as a player: role miss, not a team error
    ]
    r = score(rows)
    assert (r["ok"], r["wrong"], r["unknown"], r["role_error"]) == (3, 0, 1, 3)
    assert r["role_ok"] == 2 and r["role_n"] == 3


def test_ab_names_are_scored_up_to_a_swap() -> None:
    rows = [(i, "a", _p("player", "b")) for i in range(5)] + [(10 + i, "b", _p("player", "a")) for i in range(5)]
    r = score(rows)
    assert r["ok"] == 10 and r["wrong"] == 0 and r["swapped"] is True
