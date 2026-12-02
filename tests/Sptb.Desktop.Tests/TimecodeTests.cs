using Sptb.Desktop.Video;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>Shown time is computed from the frame index and the CFR rate (MASTER §3 invariant 2); anything not CFR is UNKNOWN (null), never guessed.</summary>
public sealed class TimecodeTests
{
    private static VideoInfo Info(int num, int den, bool cfr = true) => new(
        VideoId: "ab",
        Width: 1920,
        Height: 1080,
        FrameCount: 1_000_000,
        TimeBaseNumerator: 1,
        TimeBaseDenominator: 90000,
        FrameRateNumerator: num,
        FrameRateDenominator: den,
        IsConstantFrameRate: cfr,
        Duration: TimeSpan.FromHours(1),
        PtsSha256: "cd");

    [Theory]
    [InlineData(0L, 25, 1, "00:00:00.000")]
    [InlineData(25L, 25, 1, "00:00:01.000")]
    [InlineData(1L, 25, 1, "00:00:00.040")]
    [InlineData(30L, 30000, 1001, "00:00:01.001")]
    [InlineData(1L, 30000, 1001, "00:00:00.033")]
    [InlineData(90_000L, 25, 1, "01:00:00.000")]
    [InlineData(67_499L, 25, 1, "00:44:59.960")]
    [InlineData(2_700_000L, 50, 1, "15:00:00.000")]
    public void Frame_time_of_a_cfr_video(long frame, int num, int den, string expected)
    {
        var time = Timecode.FrameTime(frame, Info(num, den));
        Assert.NotNull(time);
        Assert.Equal(expected, Timecode.Format(time.Value));
    }

    [Fact]
    public void Unknown_when_nothing_is_open_before_the_first_frame_or_the_rate_is_not_usable()
    {
        Assert.Null(Timecode.FrameTime(10, null));
        Assert.Null(Timecode.FrameTime(-1, Info(25, 1)));
        Assert.Null(Timecode.FrameTime(10, Info(25, 1, cfr: false)));
        Assert.Null(Timecode.FrameTime(10, Info(0, 1)));
        Assert.Null(Timecode.FrameTime(10, Info(25, 0)));
    }

    [Fact]
    public void Very_large_frame_numbers_do_not_overflow()
    {
        var time = Timecode.FrameTime(1_000_000_000_000L, Info(60000, 1001));
        Assert.NotNull(time);
        Assert.True(time.Value > TimeSpan.Zero);
        Assert.Null(Timecode.FrameTime(long.MaxValue, Info(1, 1000))); // beyond TimeSpan: unknown, not a wrapped value
    }
}
