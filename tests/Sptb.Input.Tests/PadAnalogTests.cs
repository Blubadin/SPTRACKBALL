using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T09: scrub speed and slow motion follow the push (spec section 5).</summary>
public sealed class PadAnalogTests
{
    private static readonly double[] Speeds = [0.25, 0.5, 1.0, 1.5, 2.0];

    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(0.30, 1.0)]
    [InlineData(0.50, 0.5)]
    [InlineData(0.70, 0.5)]
    [InlineData(0.90, 0.25)]
    [InlineData(1.0, 0.25)]
    public void Slow_motion_goes_from_1x_to_a_quarter_with_the_trigger_and_snaps_to_an_offered_speed(double pressure, double expected) =>
        Assert.Equal(expected, PadAnalog.SlowSpeed(pressure, Speeds));

    [Fact]
    public void Slow_motion_never_goes_above_1x_and_copes_with_odd_input()
    {
        Assert.Equal(1.0, PadAnalog.SlowSpeed(-3, Speeds));
        Assert.Equal(0.25, PadAnalog.SlowSpeed(9, Speeds));
        Assert.Equal(0.25, PadAnalog.SlowSpeed(double.NaN, [0.25]), 3); // no speed to choose from but one: that one
        Assert.Equal(1.5, PadAnalog.SlowSpeed(1.0, [1.5, 2.0]), 3);     // nothing slower than 1x offered: the slowest there is
        Assert.Equal(1.0, PadAnalog.SlowSpeed(0.5, []));                 // nothing offered: 1x
    }

    [Fact]
    public void The_scrubber_steps_one_frame_at_once_then_follows_the_frame_rate_times_the_push()
    {
        var s = new PadScrubber();
        long t = 0;
        Assert.Equal(1, s.Advance(1.0, t, 25)); // the start: one frame at once, like a key press
        var total = 0;
        for (var i = 0; i < 125; i++)
        {
            t += 8;
            total += s.Advance(1.0, t, 25);
        }

        // 1 second at full push = 4x of 25 fps = 100 frames
        Assert.InRange(total, 95, 101);
    }

    [Fact]
    public void A_light_push_is_slow_and_the_speed_grows_with_the_push()
    {
        static int FramesInOneSecond(double pressure)
        {
            var s = new PadScrubber();
            long t = 0;
            var total = s.Advance(pressure, t, 25);
            for (var i = 0; i < 125; i++)
            {
                t += 8;
                total += s.Advance(pressure, t, 25);
            }

            return total;
        }

        var light = FramesInOneSecond(0.1);
        var medium = FramesInOneSecond(0.5);
        var full = FramesInOneSecond(1.0);
        Assert.InRange(light, 5, 9);   // about 0.28x
        Assert.True(medium > light * 3);
        Assert.True(full > medium);
    }

    [Fact]
    public void Backward_pressure_steps_back_and_the_direction_change_forgets_the_carry()
    {
        var s = new PadScrubber();
        long t = 0;
        Assert.Equal(-1, s.Advance(-0.5, t, 25));
        var total = 0;
        for (var i = 0; i < 50; i++)
        {
            t += 8;
            total += s.Advance(-0.5, t, 25);
        }

        Assert.True(total < 0);
        t += 8;
        Assert.Equal(1, s.Advance(0.5, t, 25));
    }

    [Fact]
    public void The_scrubber_does_not_hand_out_steps_more_often_than_the_minimum_interval()
    {
        var s = new PadScrubber { MinIntervalMs = 33 };
        long t = 0;
        var times = new List<long>();
        if (s.Advance(1.0, t, 50) != 0) times.Add(t);
        for (var i = 0; i < 200; i++)
        {
            t += 4;
            if (s.Advance(1.0, t, 50) != 0) times.Add(t);
        }

        Assert.True(times.Count > 5);
        for (var i = 1; i < times.Count; i++) Assert.True(times[i] - times[i - 1] >= 33, $"{times[i] - times[i - 1]} ms");
    }

    [Fact]
    public void Reset_makes_the_next_push_start_with_a_single_frame_again()
    {
        var s = new PadScrubber();
        s.Advance(1.0, 0, 25);
        s.Advance(1.0, 100, 25);
        s.Reset();
        Assert.Equal(1, s.Advance(1.0, 5000, 25));
    }

    [Fact]
    public void Zero_pressure_or_a_bad_frame_rate_steps_nothing()
    {
        var s = new PadScrubber();
        Assert.Equal(0, s.Advance(0, 0, 25));
        Assert.Equal(0, s.Advance(1.0, 10, 0));
        Assert.Equal(0, s.Advance(1.0, 20, double.NaN));
    }
}
