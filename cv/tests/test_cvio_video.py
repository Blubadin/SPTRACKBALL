"""cv-io-v1 §3 frame identity: PTS index, pts_sha256, CFR rule, rotation, and decoded frame N == barcode N."""

from __future__ import annotations

import hashlib

import numpy as np
import pytest

from conftest import (
    BARCODE_FIXTURES,
    ffprobe_shown_pts,
    fixture_path,
    read_barcode,
    reference_pts_sha256,
)
from sptb_cv.cvio.errors import CvError
from sptb_cv.cvio.video import (
    FrameReader,
    build_frame_index,
    classify_timing,
    pts_sha256,
    sha256_file,
)


class TestPtsHash:
    def test_matches_dotnet_definition(self) -> None:
        # FrameIndexHash.cs example: [0, 512, 1024] hashes "0\n512\n1024\n"
        expected = hashlib.sha256(b"0\n512\n1024\n").hexdigest()
        assert pts_sha256([0, 512, 1024]) == expected

    def test_negative_and_large_values_are_plain_decimal(self) -> None:
        values = [-6144, 0, 2**40 + 7]
        expected = hashlib.sha256(b"-6144\n0\n1099511627783\n").hexdigest()
        assert pts_sha256(np.asarray(values, dtype=np.int64)) == expected

    def test_lower_case_hex(self) -> None:
        digest = pts_sha256([1, 2, 3])
        assert digest == digest.lower() and len(digest) == 64


class TestCfrRule:
    def test_constant_within_one_tick_of_lower_median(self) -> None:
        # 29.97 style rounding: steps alternate 3003/3004 ticks
        pts = [0, 3003, 6007, 9010, 12014]
        t = classify_timing(pts, (1, 90000))
        assert t.is_constant
        assert t.median_step == 3003

    def test_lower_median_is_used_for_even_step_count(self) -> None:
        # steps sorted [512, 512, 1024, 1024]: lower median = index (4-1)//2 = 1 -> 512 -> 1024 is off by 512
        pts = [0, 512, 1024, 2048, 3072]
        t = classify_timing(pts, (1, 12800))
        assert t.median_step == 512
        assert not t.is_constant

    def test_rate_from_median_step(self) -> None:
        t = classify_timing([0, 512, 1024, 1536], (1, 12800))
        assert t.is_constant
        assert (t.fps_num, t.fps_den) == (25, 1)

    def test_fewer_than_two_frames_is_not_constant(self) -> None:
        assert not classify_timing([0], (1, 25)).is_constant


class TestFileHash:
    def test_sha256_file_and_progress(self, tmp_path) -> None:
        data = b"x" * (3 * 1024 * 1024 + 17)
        p = tmp_path / "v.bin"
        p.write_bytes(data)
        seen: list[tuple[int, int]] = []
        assert sha256_file(p, progress=lambda d, t: seen.append((d, t)), chunk_size=1024 * 1024) == (
            hashlib.sha256(data).hexdigest()
        )
        assert seen[-1] == (len(data), len(data))


@pytest.mark.parametrize("name", sorted(BARCODE_FIXTURES))
def test_index_matches_ffprobe_reference(name: str) -> None:
    path = fixture_path(name)
    ref = ffprobe_shown_pts(path)
    index = build_frame_index(path)
    assert index.index_frame_count == len(ref)
    assert list(index.frame_pts) == ref
    assert index.pts_sha256 == reference_pts_sha256(ref)
    assert index.time_base[0] > 0 and index.time_base[1] > 0


def test_edit_list_discarded_packets_are_not_frames() -> None:
    index = build_frame_index(fixture_path("edit-list.mp4"))
    assert len(index.discarded_pts) == 12
    assert index.index_frame_count == 1388
    assert index.frame_pts[0] == 0


@pytest.mark.parametrize("name", sorted(BARCODE_FIXTURES))
def test_decoded_frame_n_shows_barcode_n(name: str) -> None:
    """Every decoded frame N carries PTS index[N] and shows barcode N (+offset); count == index count."""
    path = fixture_path(name)
    spec = BARCODE_FIXTURES[name]
    index = build_frame_index(path)
    reader = FrameReader(path, index, start=0, end=index.index_frame_count - 1, to_bgr=False)
    count = 0
    bad: list[tuple[int, int]] = []
    for frame_idx, frame in reader:
        assert frame_idx == count
        assert frame.pts == index.frame_pts[frame_idx]
        plane = frame.planes[0]
        luma = np.frombuffer(plane, dtype=np.uint8).reshape(plane.height, plane.line_size)[:, : plane.width]
        code = read_barcode(luma, scale=spec["scale"])
        if code != (frame_idx + spec["offset"]) & 0xFFFF:
            bad.append((frame_idx, code))
        count += 1
    assert bad == []
    assert count == index.index_frame_count
    assert reader.decoded_whole_file


@pytest.mark.parametrize("name,start", [("cfr-bframes.mp4", 777), ("edit-list.mp4", 300), ("cfr-long-gop.mp4", 4321)])
def test_reader_started_mid_file_is_exact(name: str, start: int) -> None:
    """Resume path: seek to the keyframe before `start`, then the first frame given out is exactly frame `start`."""
    path = fixture_path(name)
    spec = BARCODE_FIXTURES[name]
    index = build_frame_index(path)
    got = []
    for frame_idx, frame in FrameReader(path, index, start=start, end=start + 59, to_bgr=False):
        plane = frame.planes[0]
        luma = np.frombuffer(plane, dtype=np.uint8).reshape(plane.height, plane.line_size)[:, : plane.width]
        got.append((frame_idx, frame.pts, read_barcode(luma, scale=spec["scale"])))
    assert [g[0] for g in got] == list(range(start, start + 60))
    assert [g[1] for g in got] == list(index.frame_pts[start : start + 60])
    assert [g[2] for g in got] == [f + spec["offset"] for f in range(start, start + 60)]


def test_reader_gives_bgr_display_size() -> None:
    path = fixture_path("edit-list.mp4")
    index = build_frame_index(path)
    assert (index.width, index.height) == (1920, 1080)
    frames = list(FrameReader(path, index, start=0, end=2))
    assert [f for f, _ in frames] == [0, 1, 2]
    img = frames[0][1]
    assert img.shape == (1080, 1920, 3) and img.dtype == np.uint8


def test_cropped_display_size_of_132877() -> None:
    from conftest import SOCCERTRACK_CLIPS

    path = SOCCERTRACK_CLIPS / "132877.mp4"
    if not path.is_file():
        pytest.skip("132877.mp4 missing")
    index = build_frame_index(path)
    assert (index.width, index.height) == (4096, 1084)
    assert index.index_frame_count == 5958


def test_rotated_video_is_refused() -> None:
    with pytest.raises(CvError) as err:
        build_frame_index(fixture_path("rotated.mp4"))
    assert err.value.code == "rotated_video_not_supported"


def test_vfr_fixture_is_not_constant() -> None:
    index = build_frame_index(fixture_path("vfr.mp4"))
    assert not classify_timing(index.frame_pts, index.time_base).is_constant


def test_cfr_fixture_is_constant_25fps() -> None:
    index = build_frame_index(fixture_path("edit-list.mp4"))
    t = classify_timing(index.frame_pts, index.time_base)
    assert t.is_constant and (t.fps_num, t.fps_den) == (25, 1)


# VideoInfo printed by the T05m .NET player (Sptb.Media FfmpegVideoPlayer.OpenAsync) on this machine, 2026-12-02,
# with cv/benchmarks/T13/dotnet_crosscheck (raw output: dotnet_pts.tsv). The Python index must match it exactly.
DOTNET_VIDEOINFO = {
    "edit-list.mp4": (1388, "82cc6c90a2e1e12fea0ab436be569e84bdd37a0c66d93e7e9e2c4bd51e808331", (1, 12800), (1920, 1080)),
    "cfr-bframes.mp4": (15000, "5e87b24afc45dfdc35089af144eb623e3d7a13a30e94659234e54666d564cf3c", (1, 12800), (1920, 1080)),
    "cfr-long-gop.mp4": (15000, "5e87b24afc45dfdc35089af144eb623e3d7a13a30e94659234e54666d564cf3c", (1, 12800), (1920, 1080)),
    "cfr-4k-60s.mp4": (1500, "68eb1dd380bff49d6ec1a11bd31c38646cc2e592fc333fb9b7f9972794cf6856", (1, 12800), (3840, 2160)),
    "132877.mp4": (5958, "a660426e4d95a47a76087a71aa5d22ceeee51a77468c3f177b3e58daa3c805f9", (1, 90000), (4096, 1084)),
    "118578.mp4": (6000, "c30f6e9e9b559864dee4154a950a9c5076c288976f90b2bb9b2eca09f1df0c99", (1, 90000), (4096, 1080)),
}


@pytest.mark.parametrize("name", sorted(DOTNET_VIDEOINFO))
def test_index_equals_dotnet_videoinfo(name: str) -> None:
    from conftest import SOCCERTRACK_CLIPS

    path = SOCCERTRACK_CLIPS / name if name[0].isdigit() else fixture_path(name)
    if not path.is_file():
        pytest.skip(f"missing {path}")
    count, sha, tb, size = DOTNET_VIDEOINFO[name]
    index = build_frame_index(path)
    assert index.index_frame_count == count
    assert index.pts_sha256 == sha
    assert index.time_base == tb
    assert (index.width, index.height) == size
