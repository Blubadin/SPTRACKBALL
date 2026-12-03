using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T11a acceptance 2: clip range maths (spec tagging-and-gamepad §6): lead/lag are milliseconds, rounded OUT to whole frames with exact integer maths.</summary>
public sealed class ClipPlannerTests
{
    private static ClipVideoTiming Timing(int num, int den, long frames = 100_000) => new(frames, num, den);

    [Theory]
    [InlineData(25, 1, 5000, 125)]
    [InlineData(25, 1, 3000, 75)]
    [InlineData(50, 1, 5000, 250)]
    [InlineData(50, 1, 3000, 150)]
    [InlineData(60, 1, 5000, 300)]
    [InlineData(60, 1, 3000, 180)]
    [InlineData(30000, 1001, 5000, 150)] // 149.85 frames -> rounded out to 150
    [InlineData(30000, 1001, 3000, 90)] // 89.91 -> 90
    [InlineData(30000, 1001, 1000, 30)] // 29.97 -> 30
    [InlineData(30000, 1001, 1, 1)] // 0.02997 -> 1 (never rounds to nothing)
    [InlineData(25, 1, 40, 1)] // exactly one frame: must NOT become 2
    [InlineData(60, 1, 100, 6)] // 0.1 * 60 is 6.000000000000001 in double: exact maths gives 6
    [InlineData(25, 1, 0, 0)]
    [InlineData(30000, 1001, 0, 0)]
    public void Milliseconds_are_rounded_up_to_whole_frames_with_exact_maths(int num, int den, int ms, long expectedFrames)
    {
        Assert.Equal(expectedFrames, ClipPlanner.MillisecondsToFramesRoundedUp(ms, num, den));
    }

    [Theory]
    [InlineData(25, 1, 500, 5000, 3000, 375, 575)]
    [InlineData(30000, 1001, 1000, 5000, 3000, 850, 1090)]
    [InlineData(50, 1, 500, 5000, 3000, 250, 650)]
    [InlineData(60, 1, 1000, 5000, 3000, 700, 1180)]
    public void An_instant_event_is_widened_by_lead_and_lag(int num, int den, long frame, int leadMs, int lagMs, long start, long end)
    {
        var range = ClipPlanner.Plan(FrameSpan.Instant(frame), leadMs, lagMs, Timing(num, den));
        Assert.Equal(new FrameSpan(start, end), range.Span);
        Assert.False(range.StartClamped);
        Assert.False(range.EndClamped);
    }

    [Fact]
    public void Lead_and_lag_zero_give_exactly_the_event_span()
    {
        var instant = ClipPlanner.Plan(FrameSpan.Instant(300), 0, 0, Timing(25, 1));
        Assert.Equal(new FrameSpan(300, 300), instant.Span);
        var range = ClipPlanner.Plan(new FrameSpan(300, 340), 0, 0, Timing(30000, 1001));
        Assert.Equal(new FrameSpan(300, 340), range.Span);
        Assert.Equal(0, range.LeadFrames);
        Assert.Equal(0, range.LagFrames);
    }

    [Fact]
    public void A_ranged_event_keeps_its_length_and_is_widened_on_both_sides()
    {
        var range = ClipPlanner.Plan(new FrameSpan(200, 260), 1000, 1000, Timing(50, 1));
        Assert.Equal(new FrameSpan(150, 310), range.Span);
        Assert.Equal(50, range.LeadFrames);
        Assert.Equal(50, range.LagFrames);
    }

    [Theory]
    [InlineData(0)] // the very first frame
    [InlineData(10)] // lead would reach before frame 0
    [InlineData(124)] // one frame short of the full lead
    public void A_clip_near_the_start_of_the_video_is_cut_at_frame_zero(long frame)
    {
        var range = ClipPlanner.Plan(FrameSpan.Instant(frame), 5000, 3000, Timing(25, 1));
        Assert.Equal(0, range.Span.Start);
        Assert.True(range.StartClamped);
        Assert.Equal(frame + 75, range.Span.End);
    }

    [Fact]
    public void A_lead_that_lands_exactly_on_frame_zero_is_not_reported_as_cut()
    {
        var range = ClipPlanner.Plan(FrameSpan.Instant(125), 5000, 0, Timing(25, 1));
        Assert.Equal(0, range.Span.Start);
        Assert.False(range.StartClamped);
    }

    [Theory]
    [InlineData(999)] // the last frame
    [InlineData(990)]
    [InlineData(925)]
    public void A_clip_near_the_end_of_the_video_is_cut_at_the_last_frame(long frame)
    {
        var range = ClipPlanner.Plan(FrameSpan.Instant(frame), 5000, 3000, Timing(25, 1, frames: 1000));
        Assert.Equal(999, range.Span.End);
        Assert.True(range.EndClamped);
        Assert.Equal(frame - 125, range.Span.Start);
    }

    [Fact]
    public void A_clip_on_a_one_frame_video_is_that_frame()
    {
        var range = ClipPlanner.Plan(FrameSpan.Instant(0), 5000, 3000, Timing(25, 1, frames: 1));
        Assert.Equal(new FrameSpan(0, 0), range.Span);
        Assert.True(range.StartClamped);
        Assert.True(range.EndClamped);
    }

    [Fact]
    public void A_ranged_event_whose_end_is_past_the_last_frame_is_cut_there()
    {
        var range = ClipPlanner.Plan(new FrameSpan(990, 1005), 0, 0, Timing(25, 1, frames: 1000));
        Assert.Equal(new FrameSpan(990, 999), range.Span);
        Assert.True(range.EndClamped);
    }

    [Fact]
    public void An_event_that_starts_after_the_last_frame_has_no_clip()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipPlanner.Plan(FrameSpan.Instant(1000), 5000, 3000, Timing(25, 1, frames: 1000)));
        Assert.False(ClipPlanner.TryPlan(FrameSpan.Instant(1000), 5000, 3000, Timing(25, 1, frames: 1000), out _));
        Assert.True(ClipPlanner.TryPlan(FrameSpan.Instant(999), 5000, 3000, Timing(25, 1, frames: 1000), out var range));
        Assert.Equal(999, range!.Span.End);
    }

    [Fact]
    public void Planning_does_not_change_the_event_that_was_given()
    {
        var span = new FrameSpan(500, 500);
        _ = ClipPlanner.Plan(span, 1000, 1000, Timing(25, 1));
        Assert.Equal(new FrameSpan(500, 500), span); // spec §6: the stored Span is never shifted by lead/lag
    }

    [Fact]
    public void Bad_arguments_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipPlanner.Plan(FrameSpan.Instant(5), -1, 0, Timing(25, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipPlanner.Plan(FrameSpan.Instant(5), 0, -1, Timing(25, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClipVideoTiming(0, 25, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClipVideoTiming(10, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClipVideoTiming(10, 25, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipPlanner.MillisecondsToFramesRoundedUp(-1, 25, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipPlanner.Plan(FrameSpan.Instant(5), 0, 0, default));
    }

    [Fact]
    public void Huge_lead_does_not_overflow()
    {
        var range = ClipPlanner.Plan(FrameSpan.Instant(5), int.MaxValue, int.MaxValue, Timing(60, 1, frames: 1000));
        Assert.Equal(new FrameSpan(0, 999), range.Span);
    }

    // ---------------------------------------------------------------- file names

    [Theory]
    [InlineData(1, "SHOT", 2075, 25, 1, "001_SHOT_01-23.mp4")] // frame 2075 at 25 fps = 83 s
    [InlineData(12, "GOAL", 0, 25, 1, "012_GOAL_00-00.mp4")]
    [InlineData(1000, "PASS", 25, 25, 1, "1000_PASS_00-01.mp4")]
    [InlineData(3, "FOUL", 1798, 30000, 1001, "003_FOUL_00-59.mp4")] // 59.99 s: whole seconds are floored
    [InlineData(3, "FOUL", 1799, 30000, 1001, "003_FOUL_01-00.mp4")] // 60.03 s
    [InlineData(4, "SHOT", 150_000, 25, 1, "004_SHOT_100-00.mp4")] // 6000 s: minutes may pass 99
    public void The_file_name_is_sequence_code_minutes_seconds(int sequence, string code, long frame, int num, int den, string expected)
    {
        Assert.Equal(expected, ClipPlanner.FileName(sequence, code, frame, Timing(num, den, frames: 1_000_000)));
    }

    [Fact]
    public void Characters_windows_forbids_in_file_names_are_replaced()
    {
        var name = ClipPlanner.FileName(1, "A<B>:C\"/\\|?*D", 0, Timing(25, 1));
        Assert.Equal("001_A_B__C______D_00-00.mp4", name);
        Assert.Equal(-1, name.IndexOfAny(Path.GetInvalidFileNameChars()));
        Assert.Equal("001_a_b_00-00.mp4", ClipPlanner.FileName(1, "a" + '\u0009' + "b", 0, Timing(25, 1))); // control characters too
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    public void A_code_with_nothing_usable_gets_a_placeholder(string code)
    {
        Assert.Equal("001_event_00-00.mp4", ClipPlanner.FileName(1, code, 0, Timing(25, 1)));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("aux.")]
    [InlineData("LPT9")]
    public void Windows_device_names_as_a_code_still_give_a_valid_file_name(string code)
    {
        var name = ClipPlanner.FileName(1, code, 0, Timing(25, 1));
        var stem = Path.GetFileNameWithoutExtension(name);
        var reserved = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM9", "LPT1", "LPT9" };
        Assert.DoesNotContain(stem.Split('.')[0], reserved, StringComparer.OrdinalIgnoreCase); // the base name is not a device name
        Assert.StartsWith("001_", name, StringComparison.Ordinal); // so the whole name can never be one
        Assert.EndsWith("_00-00.mp4", name, StringComparison.Ordinal);
        Assert.Equal(-1, name.IndexOfAny(Path.GetInvalidFileNameChars()));
        Assert.False(name.EndsWith('.') || name.EndsWith(' '));
        Assert.DoesNotContain("._", name, StringComparison.Ordinal); // "aux." lost its trailing dot
    }

    [Fact]
    public void A_surrogate_pair_is_never_split_and_format_characters_are_replaced()
    {
        var emoji = char.ConvertFromUtf32(0x1F600); // two UTF-16 characters
        // 39 letters leave room for one character only: the pair does not fit, so it is left out whole (no lone half).
        var cut = ClipPlanner.FileName(1, new string('X', 39) + emoji, 0, Timing(25, 1));
        Assert.Equal("001_" + new string('X', 39) + "_00-00.mp4", cut);
        // With room, the pair is kept whole.
        Assert.Equal("001_a" + emoji + "b_00-00.mp4", ClipPlanner.FileName(1, "a" + emoji + "b", 0, Timing(25, 1)));
        // The result never holds a lone surrogate.
        var many = ClipPlanner.FileName(1, string.Concat(Enumerable.Repeat(emoji, 30)), 0, Timing(25, 1));
        for (var i = 0; i < many.Length; i++)
        {
            if (char.IsHighSurrogate(many[i])) Assert.True(i + 1 < many.Length && char.IsLowSurrogate(many[i + 1]));
            else Assert.False(char.IsLowSurrogate(many[i]) && (i == 0 || !char.IsHighSurrogate(many[i - 1])));
        }

        var rlo = char.ConvertFromUtf32(0x202E); // right-to-left override: could make "4pm.exe" read as "exe.mp4"
        Assert.Equal("001_a_b_00-00.mp4", ClipPlanner.FileName(1, "a" + rlo + "b", 0, Timing(25, 1)));
        var lone = new string((char)0xD800, 1);
        Assert.Equal("001_a_b_00-00.mp4", ClipPlanner.FileName(1, "a" + lone + "b", 0, Timing(25, 1)));
    }

    [Fact]
    public void A_very_long_code_is_shortened_and_the_name_stays_valid()
    {
        var name = ClipPlanner.FileName(1, new string('X', 500), 0, Timing(25, 1));
        Assert.True(name.Length < 80);
        Assert.EndsWith("_00-00.mp4", name, StringComparison.Ordinal);
        Assert.StartsWith("001_XXXX", name, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bad_sequence_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipPlanner.FileName(0, "SHOT", 0, Timing(25, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipPlanner.FileName(1, "SHOT", -1, Timing(25, 1)));
        Assert.Throws<ArgumentNullException>(() => ClipPlanner.FileName(1, null!, 0, Timing(25, 1)));
    }
}
