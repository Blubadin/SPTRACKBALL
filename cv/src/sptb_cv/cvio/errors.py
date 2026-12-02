"""Error type carrying a cv-io-v1 §4 `code` and §5 exit code."""

from __future__ import annotations

EXIT_OK = 0
EXIT_FAILED = 1
EXIT_CANCELLED = 2
EXIT_USAGE = 64

KNOWN_CODES = frozenset(
    {
        "usage",
        "model_hash_mismatch",
        "decode_error",
        "frame_count_mismatch",
        "vfr_not_supported",
        "rotated_video_not_supported",
        "resume_mismatch",
        "provider_fallback",
        "internal",
    }
)


class CvError(Exception):
    """A failure reported to the app as a `failed` message with `code` (cv-io-v1 §4)."""

    def __init__(self, code: str, message: str, exit_code: int | None = None, resumable: bool = False) -> None:
        if code not in KNOWN_CODES:
            raise ValueError(f"unknown cv-io code {code!r}")
        super().__init__(message)
        self.code = code
        self.message = message
        if exit_code is None:
            exit_code = EXIT_USAGE if code in ("usage", "resume_mismatch") else EXIT_FAILED
        self.exit_code = exit_code
        self.resumable = resumable


def usage(message: str) -> CvError:
    return CvError("usage", message, EXIT_USAGE)
