"""Streaming reader for SoccerTrack v2 GSR annotation files (COCO-like, multi-GB, pretty-printed JSON).

The files are far too large for ``json.load`` (2.7 GB for half a match), and ``ijson`` is not part of
the approved dependency set, so this module decodes one top-level array element at a time with
``json.JSONDecoder.raw_decode`` over a sliding text buffer.
"""

from __future__ import annotations

import codecs
import json
import re
from dataclasses import dataclass
from pathlib import Path
from typing import IO, Any, Iterable, Iterator

_DEFAULT_CHUNK = 8 * 1024 * 1024
_WS = " \t\r\n"
_NUMBER_CONT = "0123456789.eE+-"
_DECODER = json.JSONDecoder()


@dataclass(frozen=True)
class BallPoint:
    """Ball annotation in image pixels (box centre plus box size), 0-based video frame index."""

    frame: int
    x: float
    y: float
    w: float
    h: float


def iter_json_array(fh: IO[bytes], chunk_size: int = _DEFAULT_CHUNK) -> Iterator[Any]:
    """Yield the elements of a JSON array whose opening bracket was just consumed from binary ``fh``.

    Stops after the closing bracket. Raises ``ValueError`` if the stream ends inside the array.
    """
    decoder = codecs.getincrementaldecoder("utf-8")()
    buf = ""
    pos = 0
    eof = False
    expect_value = True  # False right after a value (a comma or closing bracket must follow)

    def fill() -> bool:
        nonlocal buf, pos, eof
        if eof:
            return False
        data = fh.read(chunk_size)
        if not data:
            buf = buf[pos:] + decoder.decode(b"", final=True)
            pos = 0
            eof = True
            return False
        buf = buf[pos:] + decoder.decode(data)
        pos = 0
        return True

    while True:
        # skip whitespace
        while True:
            while pos < len(buf) and buf[pos] in _WS:
                pos += 1
            if pos < len(buf):
                break
            if not fill():
                raise ValueError("Unexpected end of JSON stream inside array")
        ch = buf[pos]
        if ch == "]":
            return
        if ch == ",":
            if expect_value:
                raise ValueError("Unexpected comma in JSON array")
            expect_value = True
            pos += 1
            continue
        if not expect_value:
            raise ValueError(f"Expected comma or closing bracket in JSON array, got {ch!r}")
        while True:
            try:
                value, end = _DECODER.raw_decode(buf, pos)
            except json.JSONDecodeError:
                if fill():
                    continue
                raise ValueError("Unexpected end of JSON stream or malformed element") from None
            # A number can still be growing when the buffer ends inside it (12|345, 1|.5, 1e|5): it is
            # complete only if a character that cannot continue a number follows it.
            if not isinstance(value, (dict, list, str)) and not eof:
                if end == len(buf) or buf[end] in _NUMBER_CONT:
                    if fill():
                        continue
            pos = end
            break
        yield value
        expect_value = False


class GsrStream:
    """Entry points into a (huge) GSR JSON file without loading it."""

    def __init__(self, path: Path | str, chunk_size: int = _DEFAULT_CHUNK) -> None:
        self.path = Path(path)
        self.chunk_size = int(chunk_size)

    def _seek_after_key(self, fh: IO[bytes], key: str, opener: bytes) -> bool:
        """Position ``fh`` just after the key, colon and opener. Returns False if not found."""
        needle = json.dumps(key).encode("utf-8")
        pattern = re.compile(re.escape(needle) + rb"\s*:\s*" + re.escape(opener))
        overlap = len(needle) + 64
        offset = 0
        carry = b""
        fh.seek(0)
        while True:
            data = fh.read(self.chunk_size)
            if not data:
                return False
            window = carry + data
            m = pattern.search(window)
            if m is not None:
                fh.seek(offset - len(carry) + m.end())
                return True
            carry = window[-overlap:]
            offset += len(data)

    def read_info(self) -> dict[str, Any]:
        """Return the (small) info object."""
        with self.path.open("rb") as fh:
            if not self._seek_after_key(fh, "info", b"{"):
                raise KeyError("info")
            start = fh.tell() - 1
            fh.seek(start)
            head = fh.read(1 << 20).decode("utf-8", errors="ignore")
        value, _ = _DECODER.raw_decode(head)
        return value

    def iter_array(self, key: str) -> Iterator[Any]:
        """Yield elements of the top-level array ``key`` one by one (constant memory)."""
        with self.path.open("rb") as fh:
            if not self._seek_after_key(fh, key, b"["):
                raise KeyError(key)
            yield from iter_json_array(fh, chunk_size=self.chunk_size)


def ball_points_from_annotations(
    annotations: Iterable[dict[str, Any]],
    image_id_to_frame: dict[str, int],
    ball_category_id: int,
) -> Iterator[BallPoint]:
    """Select ball annotations and convert their image box to a BallPoint (box centre)."""
    for ann in annotations:
        if ann.get("category_id") != ball_category_id:
            continue
        box = ann.get("bbox_image")
        if not box:
            continue
        frame = image_id_to_frame.get(str(ann.get("image_id")))
        if frame is None:
            continue
        yield BallPoint(
            frame=frame,
            x=float(box["x_center"]),
            y=float(box["y_center"]),
            w=float(box["w"]),
            h=float(box["h"]),
        )
