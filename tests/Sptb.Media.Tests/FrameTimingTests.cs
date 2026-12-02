using Sptb.Media.Indexing;
using Xunit;

namespace Sptb.Media.Tests;

public sealed class FrameTimingTests
{
    [Fact]
    public void Identical_steps_are_constant_with_rate_from_the_median_step()
    {
        var facts = FrameTiming.Classify([0, 512, 1024, 1536], 1, 12800);
        Assert.True(facts.IsConstant);
        Assert.Equal(512, facts.MedianStep);
        Assert.Equal((25, 1), (facts.RateNumerator, facts.RateDenominator));
    }

    [Fact]
    public void Steps_within_one_tick_of_the_median_are_constant()
    {
        // 29.97 fps in a 1/1000 time base: steps of 33 and 34 ticks.
        var facts = FrameTiming.Classify([0, 33, 67, 100, 133, 167], 1, 1000);
        Assert.True(facts.IsConstant);
        Assert.Equal(33, facts.MedianStep);
        Assert.Equal((1000, 33), (facts.RateNumerator, facts.RateDenominator));
    }

    [Fact]
    public void Steps_further_than_one_tick_from_the_median_are_variable()
    {
        var facts = FrameTiming.Classify([0, 256, 512, 1024, 1280, 1536, 2304], 1, 12800);
        Assert.False(facts.IsConstant);
        Assert.Equal(256, facts.MedianStep);
        Assert.Equal((50, 1), (facts.RateNumerator, facts.RateDenominator));
    }

    [Fact]
    public void Even_number_of_steps_uses_the_lower_median()
    {
        var facts = FrameTiming.Classify([0, 10, 30, 40, 70], 1, 1000);
        Assert.Equal(10, facts.MedianStep);
    }

    [Fact]
    public void A_single_frame_has_no_rate_and_is_not_constant()
    {
        var facts = FrameTiming.Classify([1234], 1, 12800);
        Assert.False(facts.IsConstant);
        Assert.Equal((0, 1), (facts.RateNumerator, facts.RateDenominator));
    }

    [Fact]
    public void Rate_is_reduced_and_large_values_do_not_overflow()
    {
        var facts = FrameTiming.Classify([0, 1001, 2002], 1, 30000);
        Assert.Equal((30000, 1001), (facts.RateNumerator, facts.RateDenominator));
        var big = FrameTiming.Classify([long.MaxValue - 4, long.MaxValue - 2, long.MaxValue], 1, 90000);
        Assert.Equal((45000, 1), (big.RateNumerator, big.RateDenominator));
    }
}
