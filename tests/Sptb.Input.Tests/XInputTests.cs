using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T09: the XInput raw values are scaled correctly, and the OS library can be called on this machine whether or not a pad is plugged in.</summary>
public sealed class XInputTests
{
    [Fact]
    public void Raw_values_are_scaled_to_0_1_for_triggers_and_minus_1_1_for_sticks()
    {
        var state = GamepadState.FromXInput(42, 0x1100, leftTrigger: 255, rightTrigger: 0, thumbLX: 32767, thumbLY: -32768, thumbRX: 0, thumbRY: 16384);
        Assert.True(state.IsConnected);
        Assert.Equal(42u, state.PacketNumber);
        Assert.Equal(GamepadButtons.A | GamepadButtons.LeftBumper, state.Buttons);
        Assert.Equal(1.0, state.LeftTrigger, 6);
        Assert.Equal(0.0, state.RightTrigger, 6);
        Assert.Equal(1.0, state.LeftX, 6);
        Assert.Equal(-1.0, state.LeftY, 6);
        Assert.Equal(0.0, state.RightX, 6);
        Assert.Equal(16384 / 32767.0, state.RightY, 6);
    }

    [Theory]
    [InlineData(0x0001, GamepadButtons.DPadUp)]
    [InlineData(0x0002, GamepadButtons.DPadDown)]
    [InlineData(0x0004, GamepadButtons.DPadLeft)]
    [InlineData(0x0008, GamepadButtons.DPadRight)]
    [InlineData(0x0010, GamepadButtons.Menu)]
    [InlineData(0x0020, GamepadButtons.View)]
    [InlineData(0x0040, GamepadButtons.LeftStickPress)]
    [InlineData(0x0080, GamepadButtons.RightStickPress)]
    [InlineData(0x0100, GamepadButtons.LeftBumper)]
    [InlineData(0x0200, GamepadButtons.RightBumper)]
    [InlineData(0x1000, GamepadButtons.A)]
    [InlineData(0x2000, GamepadButtons.B)]
    [InlineData(0x4000, GamepadButtons.X)]
    [InlineData(0x8000, GamepadButtons.Y)]
    public void The_button_bits_are_the_XInput_ones(int bit, GamepadButtons expected) =>
        Assert.Equal(expected, GamepadState.FromXInput(0, (ushort)bit, 0, 0, 0, 0, 0, 0).Buttons);

    [Fact]
    public void Reading_the_OS_library_works_and_never_throws_with_no_pad_plugged_in()
    {
        var source = new XInputGamepadSource();
        for (var i = 0; i < 5; i++)
        {
            var state = source.Read();
            if (!state.IsConnected)
            {
                Assert.Equal(GamepadState.Disconnected, state);
            }
        }

        // A second source works the same (no shared state), and the first can be read after a long pause (the scan is throttled, never an error).
        _ = new XInputGamepadSource().Read();
    }

    [Fact]
    public void A_state_is_active_only_when_something_is_away_from_rest()
    {
        Assert.False(GamepadState.Disconnected.IsActive);
        Assert.False(GamepadState.Neutral.IsActive);
        Assert.True((GamepadState.Neutral with { Buttons = GamepadButtons.A }).IsActive);
        Assert.True((GamepadState.Neutral with { LeftX = 0.5 }).IsActive);
        Assert.True((GamepadState.Neutral with { RightTrigger = 0.3 }).IsActive);
        Assert.False((GamepadState.Neutral with { LeftX = 0.05, RightY = -0.08, LeftTrigger = 0.02 }).IsActive);
    }

    [Fact]
    public void Pad_settings_validate_their_order_and_range()
    {
        Assert.Null(PadSettings.Default.Validate());
        Assert.NotNull(new PadSettings(Deadzone: 0.5, Activation: 0.4).Validate());
        Assert.NotNull(new PadSettings(TriggerPress: 0.3, TriggerRelease: 0.3).Validate());
        Assert.NotNull(new PadSettings(Deadzone: -0.1).Validate());
        Assert.NotNull(new PadSettings(Activation: double.NaN).Validate());
        Assert.NotNull(new PadSettings(Deadzone: 0.30, Activation: 0.35, StickHysteresis: 0.2).Validate());
        Assert.Equal(0.27, PadSettings.Default.StickRelease, 6);
    }

    // ---------- R1 S2-2: one failed read must not cost a second of deafness ----------

    private sealed class FakeSlots
    {
        public Dictionary<int, GamepadState?> Slots { get; } = new() { [0] = null, [1] = GamepadState.Neutral, [2] = null, [3] = null };
        public long Ticks { get; set; }
        public List<int> Asked { get; } = [];

        public GamepadState? Read(int slot)
        {
            Asked.Add(slot);
            return Slots[slot];
        }

        public XInputGamepadSource Source() => new(Read, () => Ticks);
    }

    [Fact]
    public void One_failed_read_of_the_known_pad_is_retried_at_once_and_the_pad_comes_back_without_a_scan_delay()
    {
        var fake = new FakeSlots();
        var source = fake.Source();
        Assert.True(source.Read().IsConnected);
        fake.Slots[1] = null;
        fake.Ticks += System.Diagnostics.Stopwatch.Frequency / 125; // 8 ms
        Assert.False(source.Read().IsConnected);
        fake.Slots[1] = GamepadState.Neutral;
        fake.Ticks += System.Diagnostics.Stopwatch.Frequency / 125;
        Assert.True(source.Read().IsConnected);
        fake.Asked.Clear();
        Assert.True(source.Read().IsConnected);
        Assert.Equal([1], fake.Asked); // still reading only its own slot
    }

    [Fact]
    public void A_pad_that_stays_away_is_retried_every_read_for_the_retry_window_and_then_scanned_at_most_once_a_second()
    {
        var fake = new FakeSlots();
        var source = fake.Source();
        _ = source.Read();
        fake.Slots[1] = null;
        var ms = System.Diagnostics.Stopwatch.Frequency / 1000;
        fake.Asked.Clear();
        for (var t = 8; t <= 200; t += 8)
        {
            fake.Ticks += 8 * ms;
            Assert.False(source.Read().IsConnected);
        }

        Assert.All(fake.Asked, slot => Assert.Equal(1, slot)); // only the lost slot for the first 200 ms
        Assert.True(fake.Asked.Count >= 20);

        fake.Ticks += 300 * ms; // past the retry window
        fake.Asked.Clear();
        _ = source.Read();
        Assert.Equal([0, 1, 2, 3], fake.Asked); // one scan of all slots
        fake.Asked.Clear();
        fake.Ticks += 100 * ms;
        _ = source.Read();
        Assert.Empty(fake.Asked); // throttled
        fake.Slots[3] = GamepadState.Neutral;
        fake.Ticks += 1000 * ms;
        Assert.True(source.Read().IsConnected);
    }
}
