"""Video identity and frame-exact decoding for cv-io-v1 §3.

* `sha256_file` - VideoId (domain-v1 §2).
* `build_frame_index` - frames of the primary video stream from a demux packet index (no decoding), same rule as
  T05m `FrameIndex.FromPackets`: packets flagged AV_PKT_FLAG_DISCARD (outside the MP4 edit list) are not frames,
  shown packets sorted by PTS, a missing or duplicated PTS is refused.
* `pts_sha256` - same text as T05m `FrameIndexHash.Compute`: every PTS as a decimal integer followed by "\\n",
  UTF-8, SHA-256, lower-case hex.
* `classify_timing` - the CFR rule of `VideoInfo.IsConstantFrameRate`: every PTS step within +-1 tick of the lower
  median step.
* `FrameReader` - decodes with PyAV (real PTS of every frame, no auto-rotation) and checks that decoded frame N has
  exactly PTS index[N]; any gap, extra frame or decoder error fails with the frame number instead of a silent stop.

Decoder choice: PyAV (`av`, already installed as a dependency of supervision/trackers). OpenCV cannot give the
stream-time-base PTS (CAP_PROP_PTS is in FPS units) nor the demux discard flag. Note for distribution: the `av`
wheel bundles libx264/libx265 DLLs (GPL) - see docs/licenses.md; decoding does not use them but the wheel must be
rebuilt/stripped before v1.0 distribution.
"""

from __future__ import annotations

import bisect
import hashlib
from collections.abc import Callable, Iterator, Sequence
from dataclasses import dataclass, field
from fractions import Fraction
from math import gcd
from pathlib import Path

import av
import numpy as np

from sptb_cv.cvio.errors import CvError

ProgressFn = Callable[[int, int | None], None]

# Raw elementary-stream demuxers have no timestamps (same list as T05m VideoDecoder.RawFormats).
RAW_FORMATS = frozenset(
    {"h264", "hevc", "vvc", "m4v", "mpegvideo", "rawvideo", "mjpeg", "cavsvideo", "dirac", "vc1", "obu"}
)


def sha256_file(path: Path, progress: ProgressFn | None = None, chunk_size: int = 8 * 1024 * 1024) -> str:
    """Lower-case hex SHA-256 of the whole file; `progress(done_bytes, total_bytes)` after every chunk."""
    p = Path(path)
    total = p.stat().st_size
    digest = hashlib.sha256()
    done = 0
    with p.open("rb") as fh:
        while True:
            chunk = fh.read(chunk_size)
            if not chunk:
                break
            digest.update(chunk)
            done += len(chunk)
            if progress is not None:
                progress(done, total)
    if progress is not None and total == 0:
        progress(0, 0)
    return digest.hexdigest()


def pts_sha256(pts: Sequence[int] | np.ndarray) -> str:
    """SHA-256 of the PTS list as decimal lines (cv-io-v1 §3, T05m FrameIndexHash)."""
    digest = hashlib.sha256()
    buf: list[str] = []
    for i, value in enumerate(pts):
        buf.append(f"{int(value)}\n")
        if len(buf) >= 65536:
            digest.update("".join(buf).encode("utf-8"))
            buf.clear()
        _ = i
    if buf:
        digest.update("".join(buf).encode("utf-8"))
    return digest.hexdigest()


@dataclass(frozen=True)
class FrameTiming:
    is_constant: bool
    median_step: int
    min_step: int
    max_step: int
    fps_num: int
    fps_den: int


def classify_timing(pts: Sequence[int] | np.ndarray, time_base: tuple[int, int]) -> FrameTiming:
    """CFR iff every PTS step is within one tick of the lower median step (T05m FrameTiming.Classify)."""
    num, den = int(time_base[0]), int(time_base[1])
    if num <= 0 or den <= 0:
        raise ValueError("time base must be positive")
    arr = np.asarray(pts, dtype=np.int64)
    if arr.size < 2:
        return FrameTiming(False, 0, 0, 0, 0, 1)
    steps = np.sort(np.diff(arr))
    if steps[0] <= 0:
        raise ValueError("PTS must strictly increase")
    median = int(steps[(steps.size - 1) // 2])
    lo, hi = int(steps[0]), int(steps[-1])
    constant = hi - median <= 1 and median - lo <= 1
    rate_num, rate_den = den, median * num
    g = gcd(rate_num, rate_den)
    rate_num //= g
    rate_den //= g
    if rate_num > 2**31 - 1 or rate_den > 2**31 - 1:
        rate_num, rate_den = 0, 1
    return FrameTiming(constant, median, lo, hi, rate_num, rate_den)


@dataclass(frozen=True)
class FrameIndex:
    """Shown frames of the primary video stream in presentation order (frame i has PTS frame_pts[i])."""

    path: Path
    stream_index: int
    time_base: tuple[int, int]
    width: int
    height: int
    frame_pts: np.ndarray
    keyframes: tuple[tuple[int, int], ...]  # (pts, dts) sorted by pts, including discarded keyframes
    discarded_pts: frozenset[int]
    packet_count: int
    header_frame_count: int
    codec: str
    pts_sha256: str = field(default="")

    @property
    def index_frame_count(self) -> int:
        return int(self.frame_pts.size)

    def keyframe_for(self, frame: int) -> tuple[int, int]:
        """The keyframe presented last at or before `frame` (decoding from it reaches the frame)."""
        target = int(self.frame_pts[frame])
        kpts = [k[0] for k in self.keyframes]
        pos = bisect.bisect_right(kpts, target) - 1
        if pos < 0:
            raise CvError("decode_error", f"frame {frame} (PTS {target}) has no keyframe at or before it")
        return self.keyframes[pos]


def _open(path: Path) -> av.container.InputContainer:
    try:
        return av.open(str(path), mode="r")
    except av.error.FFmpegError as exc:
        raise CvError("decode_error", f"cannot open video {path}: {exc}") from exc


def _time_base(tb: Fraction | None) -> tuple[int, int]:
    if tb is None or tb.numerator <= 0 or tb.denominator <= 0:
        raise CvError("decode_error", "the video stream has no valid time base")
    return int(tb.numerator), int(tb.denominator)


def build_frame_index(path: Path, progress: ProgressFn | None = None) -> FrameIndex:
    """Demux every packet of the primary video stream (no decoding) and build the frame index.

    Also decodes the first shown frame to refuse rotated video (display matrix) and to confirm the decoded
    (cropped) picture size equals the stream size.
    """
    path = Path(path)
    container = _open(path)
    try:
        names = set((container.format.name or "").split(","))
        if names & RAW_FORMATS:
            raise CvError(
                "decode_error",
                f"'{container.format.name}' is a raw elementary stream without timestamps; remux it to MP4 first",
            )
        stream = container.streams.best("video")
        if stream is None:
            raise CvError("decode_error", "the file has no video stream")
        tb = _time_base(stream.time_base)
        width = int(stream.codec_context.width)
        height = int(stream.codec_context.height)
        if width <= 0 or height <= 0:
            raise CvError("decode_error", "the video stream has no picture size")
        header_frames = int(stream.frames or 0)
        shown: list[int] = []
        discarded: list[int] = []
        keyframes: list[tuple[int, int]] = []
        ordinal = 0
        try:
            for packet in container.demux(stream):
                if packet.size == 0 and packet.pts is None and packet.dts is None:
                    continue  # PyAV end-of-stream flush packet, not a packet of the file
                pts = packet.pts
                if pts is None:
                    if packet.is_discard:
                        ordinal += 1
                        continue
                    raise CvError(
                        "decode_error",
                        f"packet {ordinal} of the video stream has no PTS; frame times would be guesses",
                    )
                if packet.is_keyframe:
                    keyframes.append((int(pts), int(packet.dts if packet.dts is not None else pts)))
                if packet.is_discard:
                    discarded.append(int(pts))
                else:
                    shown.append(int(pts))
                ordinal += 1
                if progress is not None and ordinal % 500 == 0:
                    progress(ordinal, header_frames or None)
        except av.error.FFmpegError as exc:
            raise CvError("decode_error", f"demux failed at packet {ordinal}: {exc}") from exc
        if progress is not None:
            progress(ordinal, header_frames or ordinal)
        stream_index = int(stream.index)
        codec = str(stream.codec_context.name)
    finally:
        container.close()

    if not shown:
        raise CvError("decode_error", "the video stream has no shown frames")
    frame_pts = np.asarray(sorted(shown), dtype=np.int64)
    dup = np.flatnonzero(np.diff(frame_pts) == 0)
    if dup.size:
        raise CvError("decode_error", f"two shown packets share PTS {int(frame_pts[dup[0]])}; frame order is ambiguous")
    keyframes.sort(key=lambda k: k[0])

    index = FrameIndex(
        path=path,
        stream_index=stream_index,
        time_base=tb,
        width=width,
        height=height,
        frame_pts=frame_pts,
        keyframes=tuple(keyframes),
        discarded_pts=frozenset(discarded),
        packet_count=ordinal,
        header_frame_count=header_frames,
        codec=codec,
        pts_sha256=pts_sha256(frame_pts),
    )
    _check_first_frame(index)
    return index


def _check_first_frame(index: FrameIndex) -> None:
    for _, frame in FrameReader(index.path, index, start=0, end=0, to_bgr=False):
        rotation = getattr(frame, "rotation", 0) or 0
        if round(float(rotation)) % 360 != 0:
            raise CvError(
                "rotated_video_not_supported",
                f"the video has a display rotation of {rotation} degrees; re-encode it upright first",
            )
        if (frame.width, frame.height) != (index.width, index.height):
            raise CvError(
                "decode_error",
                f"decoded picture {frame.width}x{frame.height} differs from stream size {index.width}x{index.height}",
            )


class _SeekOvershoot(Exception):
    pass


class FrameReader:
    """Iterate `(frame_index, image)` for frames `start..end` (inclusive), verifying every PTS against the index.

    `image` is a BGR uint8 array (`to_bgr=True`), the raw `av.VideoFrame` (`to_bgr=False`), or None when
    `want(frame_index)` returns False (the frame is still decoded and checked, only not converted).
    After a run that reached the last frame, `reached_clean_eof` tells whether the decoder ended without
    producing any frame beyond the index.
    """

    def __init__(
        self,
        path: Path,
        index: FrameIndex,
        start: int,
        end: int,
        to_bgr: bool = True,
        want: Callable[[int], bool] | None = None,
    ) -> None:
        n = index.index_frame_count
        if not (0 <= start <= end < n):
            raise ValueError(f"invalid frame range {start}..{end} for {n} frames")
        self.path = Path(path)
        self.index = index
        self.start = start
        self.end = end
        self.to_bgr = to_bgr
        self.want = want
        self.reached_clean_eof = False
        self.used_seek = False

    @property
    def decoded_whole_file(self) -> bool:
        return self.start == 0 and self.reached_clean_eof

    def __iter__(self) -> Iterator[tuple[int, object]]:
        if self.start > 0:
            try:
                yield from self._iterate(seek=True)
                return
            except _SeekOvershoot:
                pass  # container seek landed after the target: decode from the start instead
        yield from self._iterate(seek=False)

    def _convert(self, frame_idx: int, frame: av.VideoFrame) -> object:
        if self.want is not None and not self.want(frame_idx):
            return None
        if not self.to_bgr:
            return frame
        return frame.to_ndarray(format="bgr24")

    def _iterate(self, seek: bool) -> Iterator[tuple[int, object]]:
        index = self.index
        frame_pts = index.frame_pts
        last = index.index_frame_count - 1
        target_pts = int(frame_pts[self.start])
        expected = self.start
        warmup = True
        container = _open(self.path)
        try:
            stream = container.streams[index.stream_index]
            stream.thread_type = "AUTO"
            if seek:
                _, kf_dts = index.keyframe_for(self.start)
                self.used_seek = True
                container.seek(kf_dts, stream=stream, backward=True, any_frame=False)
            try:
                for packet in container.demux(stream):
                    for frame in packet.decode():
                        pts = frame.pts
                        if pts is None:
                            raise CvError("decode_error", f"the decoder produced a frame without PTS near frame {expected}")
                        pts = int(pts)
                        if pts in index.discarded_pts:
                            continue  # outside the edit list: decoded for reference, never shown
                        if warmup:
                            if pts < target_pts:
                                continue
                            if pts > target_pts:
                                if seek:
                                    raise _SeekOvershoot()
                                raise CvError(
                                    "decode_error",
                                    f"frame {expected}: decoder skipped PTS {target_pts} (got {pts})",
                                )
                            warmup = False
                        if expected > self.end:
                            if self.end == last:
                                raise CvError(
                                    "frame_count_mismatch",
                                    f"the decoder produced a frame (PTS {pts}) after the last indexed frame {last}",
                                )
                            return
                        want_pts = int(frame_pts[expected])
                        if pts != want_pts:
                            raise CvError(
                                "decode_error",
                                f"frame {expected}: decoded PTS {pts} but the index says {want_pts}",
                            )
                        if frame.is_corrupt:
                            raise CvError("decode_error", f"frame {expected}: the decoder marked the frame corrupt")
                        yield expected, self._convert(expected, frame)
                        expected += 1
                        if expected > self.end and self.end != last:
                            return
            except av.error.FFmpegError as exc:
                raise CvError("decode_error", f"frame {expected}: decoder error: {exc}") from exc
        finally:
            container.close()

        if warmup and seek:
            raise _SeekOvershoot()
        if expected <= self.end:
            raise CvError(
                "frame_count_mismatch",
                f"the decoder stopped after {expected} frames but the index has {index.index_frame_count}",
            )
        self.reached_clean_eof = self.end == last
