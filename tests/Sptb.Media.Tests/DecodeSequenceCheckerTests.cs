using Sptb.Media.Indexing;
using Xunit;

namespace Sptb.Media.Tests;

public sealed class DecodeSequenceCheckerTests
{
    private static FrameIndex Index() => FrameIndex.FromPackets(
    [
        new PacketEntry(0, 0, true, false, 1),
        new PacketEntry(1, 1, false, false, 1),
        new PacketEntry(2, 2, false, false, 1),
        new PacketEntry(3, 3, true, false, 1),
        new PacketEntry(4, 4, false, false, 1),
    ]);

    [Fact]
    public void Consecutive_frames_after_a_seek_are_accepted()
    {
        var checker = new DecodeSequenceChecker(Index());
        checker.ResetAfterSeek(expectedFirstFrame: 3);
        Assert.Equal(3, checker.Accept(3));
        Assert.Equal(4, checker.Accept(4));
        checker.AcceptEndOfStream();
        Assert.Equal(4, checker.LastFrame);
    }

    [Fact]
    public void A_first_frame_before_the_expected_one_is_an_error()
    {
        // Review S2: open-GOP leading frames are dropped by the decoder (PTS below the seek keyframe), so the checker
        // must see exactly the expected first frame; anything earlier could carry broken pixels.
        var checker = new DecodeSequenceChecker(Index());
        checker.ResetAfterSeek(expectedFirstFrame: 3);
        Assert.Throws<FrameIndexMismatchException>(() => checker.Accept(2));
    }

    [Fact]
    public void A_pts_that_is_not_in_the_index_is_an_error()
    {
        var checker = new DecodeSequenceChecker(Index());
        checker.ResetAfterSeek(0);
        var ex = Assert.Throws<FrameIndexMismatchException>(() => checker.Accept(17));
        Assert.Contains("17", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_skipped_frame_is_an_error()
    {
        var checker = new DecodeSequenceChecker(Index());
        checker.ResetAfterSeek(0);
        checker.Accept(0);
        Assert.Throws<FrameIndexMismatchException>(() => checker.Accept(2));
    }

    [Fact]
    public void First_frame_after_the_expected_one_is_an_error()
    {
        var checker = new DecodeSequenceChecker(Index());
        checker.ResetAfterSeek(0);
        Assert.Throws<FrameIndexMismatchException>(() => checker.Accept(1));
    }

    [Fact]
    public void End_of_stream_before_the_last_index_frame_is_an_error()
    {
        var checker = new DecodeSequenceChecker(Index());
        checker.ResetAfterSeek(0);
        checker.Accept(0);
        checker.Accept(1);
        var ex = Assert.Throws<FrameIndexMismatchException>(checker.AcceptEndOfStream);
        Assert.Contains("5", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void End_of_stream_with_no_frame_after_a_seek_is_an_error()
    {
        var checker = new DecodeSequenceChecker(Index());
        checker.ResetAfterSeek(4);
        Assert.Throws<FrameIndexMismatchException>(checker.AcceptEndOfStream);
    }
}
