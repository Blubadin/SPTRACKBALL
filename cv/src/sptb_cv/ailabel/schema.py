"""Constants of the ailabel-v1 contract and the packet hash."""

from __future__ import annotations

import hashlib
import json

PACKET_SCHEMA = "ailabel-packet-v1"
ANSWER_SCHEMA = "ailabel-answer-v1"
PROMPT_VERSION = "ailabel-prompt-v1"
PROMPT_FILE = "cv/tools/ailabel_prompt.md"  # relative to the repository root

STATUSES = ("done", "skip_unusable")  # skip_unusable: replay / close-up / unreadable frame
CONFIDENCES = ("high", "low")
ARMS = ("adjudicate", "scratch")
DEFAULT_IOU_THRESHOLDS = (0.5, 0.75)
VERDICTS = ("ok", "adjust", "wrong", "unknown")
ROLES = ("player", "goalkeeper", "referee", "other", "unknown")
TEAMS = ("A", "B", "unknown")
BALL_STATES = ("visible", "not_visible", "unknown")
PITCH_ORIENTATIONS = ("standard", "mirrored", "unknown")

# Fixed landmark list. Names are exactly those of ``camera.pitch_model.landmarks`` (a test keeps them in sync).
# Convention for a side-on camera (standard orientation): g1 = goal at the LEFT end of the image, g2 = RIGHT end,
# t1 = FAR touchline (top of the image), t2 = NEAR touchline (bottom). For a mirrored view say "mirrored" in
# ``pitch_orientation`` and still use the same names as if the picture were flipped back (see the contract).
LANDMARK_NAMES: tuple[str, ...] = (
    "corner_g1_t1", "corner_g1_t2", "corner_g2_t1", "corner_g2_t2",
    "halfway_t1", "halfway_t2", "centre_spot", "centre_circle_t1", "centre_circle_t2",
    "pen_g1_t1_goalline", "pen_g1_t1_outer", "goalarea_g1_t1_goalline", "goalarea_g1_t1_outer",
    "pen_arc_g1_t1", "goalpost_g1_t1",
    "pen_g1_t2_goalline", "pen_g1_t2_outer", "goalarea_g1_t2_goalline", "goalarea_g1_t2_outer",
    "pen_arc_g1_t2", "goalpost_g1_t2", "penalty_spot_g1",
    "pen_g2_t1_goalline", "pen_g2_t1_outer", "goalarea_g2_t1_goalline", "goalarea_g2_t1_outer",
    "pen_arc_g2_t1", "goalpost_g2_t1",
    "pen_g2_t2_goalline", "pen_g2_t2_outer", "goalarea_g2_t2_goalline", "goalarea_g2_t2_outer",
    "pen_arc_g2_t2", "goalpost_g2_t2", "penalty_spot_g2",
)

# keys that name places on disk are not part of the hash, so moving a packet folder does not change its identity
_UNHASHED_KEYS = frozenset({"packet_hash", "path", "answer_path", "video_path"})


def _strip(obj):
    if isinstance(obj, dict):
        return {k: _strip(v) for k, v in obj.items() if k not in _UNHASHED_KEYS}
    if isinstance(obj, list):
        return [_strip(v) for v in obj]
    return obj


def compute_packet_hash(packet: dict) -> str:
    """sha256 of the canonical JSON of the packet without its location fields and its own hash.

    The packet lists the sha256 of every image, so this hash also covers the image bytes.
    """
    blob = json.dumps(_strip(packet), sort_keys=True, separators=(",", ":"), ensure_ascii=True)
    return hashlib.sha256(blob.encode("ascii")).hexdigest()
