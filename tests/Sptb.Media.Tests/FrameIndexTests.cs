using Sptb.Media.Indexing;
using Xunit;

namespace Sptb.Media.Tests;

public sealed class FrameIndexTests
{
    // Decode order of a closed-GOP B-frame stream: I0 P3 B1 B2 | I4 P7 B5 B6 (pts in ticks of 512).
    private static PacketEntry P(long pts, long dts, bool key = false, bool discard = false, long duration = 512) =>
        new(pts, dts, key, discard, duration);

    private static List<PacketEntry> BFrameStream() =>
    [
        P(0, -1024, key: true), P(1536, -512), P(512, 0), P(1024, 512),
        P(2048, 1024, key: true), P(3584, 1536), P(2560, 2048), P(3072, 2560),
    ];

    [Fact]
    public void Index_is_packet_pts_in_presentation_order()
    {
        var index = FrameIndex.FromPackets(BFrameStream());
        Assert.Equal(8, index.FrameCount);
        Assert.Equal(new long[] { 0, 512, 1024, 1536, 2048, 2560, 3072, 3584 }, index.FramePts.ToArray());
        Assert.Equal(2, index.Keyframes.Count);
        Assert.Equal(new KeyframeEntry(2048, 1024), index.Keyframes[1]);
    }

    [Fact]
    public void Discarded_packets_are_not_frames_but_their_keyframes_remain_seek_points()
    {
        var packets = new List<PacketEntry>
        {
            P(-1024, -2048, key: true, discard: true), P(-512, -1536, discard: true),
            P(0, -1024), P(512, -512), P(1024, 0, key: true), P(1536, 512),
        };
        var index = FrameIndex.FromPackets(packets);
        Assert.Equal(4, index.FrameCount);
        Assert.Equal(0, index.FramePts[0]);
        Assert.True(index.IsDiscardedPts(-512));
        Assert.False(index.IsDiscardedPts(0));
        Assert.Equal(new KeyframeEntry(-1024, -2048), index.KeyframeFor(0));
        Assert.Equal(new KeyframeEntry(-1024, -2048), index.KeyframeFor(1));
        Assert.Equal(new KeyframeEntry(1024, 0), index.KeyframeFor(2));
        Assert.Equal(0, index.FirstFrameAtOrAfter(-1024));
        Assert.Equal(2, index.FirstFrameAtOrAfter(1024));
    }

    [Fact]
    public void Pts_lookup_is_exact_never_nearest()
    {
        var index = FrameIndex.FromPackets(BFrameStream());
        Assert.Equal(3, index.IndexOfPts(1536));
        Assert.Equal(-1, index.IndexOfPts(1535));
        Assert.Equal(-1, index.IndexOfPts(1537));
        Assert.Equal(-1, index.IndexOfPts(99999));
    }

    [Fact]
    public void Keyframe_for_a_frame_is_the_last_keyframe_presented_at_or_before_it()
    {
        var index = FrameIndex.FromPackets(BFrameStream());
        Assert.Equal(new KeyframeEntry(0, -1024), index.KeyframeFor(3));
        Assert.Equal(new KeyframeEntry(2048, 1024), index.KeyframeFor(4));
        Assert.Equal(new KeyframeEntry(2048, 1024), index.KeyframeFor(7));
    }

    [Fact]
    public void Missing_pts_duplicate_pts_and_empty_streams_are_refused()
    {
        Assert.Throws<FrameIndexMismatchException>(() => FrameIndex.FromPackets([P(0, 0, key: true), new PacketEntry(null, 512, false, false, 512)]));
        Assert.Throws<FrameIndexMismatchException>(() => FrameIndex.FromPackets([P(0, 0, key: true), P(0, 512)]));
        Assert.Throws<FrameIndexMismatchException>(() => FrameIndex.FromPackets([P(0, 0, key: true, discard: true)]));
    }

    [Fact]
    public void A_frame_before_every_keyframe_has_no_seek_point()
    {
        var index = FrameIndex.FromPackets([P(0, 0), P(512, 512, key: true)]);
        Assert.Throws<FrameIndexMismatchException>(() => index.KeyframeFor(0));
        Assert.Equal(new KeyframeEntry(512, 512), index.KeyframeFor(1));
    }

    [Fact]
    public void Last_frame_duration_comes_from_the_packet_presented_last()
    {
        var index = FrameIndex.FromPackets([P(0, 0, key: true, duration: 512), P(512, 512, duration: 700)]);
        Assert.Equal(700, index.LastFrameDuration);
    }

    [Fact]
    public void Pts_hash_is_sha256_of_decimal_lines_as_in_cv_io_v1()
    {
        // Expected values computed independently with Python hashlib.sha256 over the UTF-8 text "0\n512\n1024\n" etc.
        Assert.Equal("33bd6788101cadc59acfd056b68a8499a89719d10709b35a3ee68253106e44cc", FrameIndexHash.Compute([0, 512, 1024]));
        Assert.Equal("889457152e7c721c548ee0bd32e624b5a14fe2981ee98fb14acfaee032265db0", FrameIndexHash.Compute([-1024, 0, long.MaxValue]));
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", FrameIndexHash.Compute([]));
    }

    [Fact]
    public void Index_pts_hash_uses_the_shared_helper()
    {
        var index = FrameIndex.FromPackets(BFrameStream());
        Assert.Equal(FrameIndexHash.Compute(index.CopyFramePts()), index.PtsSha256());
        Assert.NotEqual(index.PtsSha256(), FrameIndex.FromPackets([P(0, 0, key: true), P(512, 512)]).PtsSha256());
    }
}
