using System.Diagnostics;
using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T34: two readers share the four XInput slots: the first pad found is controller 1, the next is controller 2, nobody reads the other's slot.</summary>
public sealed class XInputPairTests
{
    private static readonly long Ms = Stopwatch.Frequency / 1000;

    private sealed class FakeSlots
    {
        public Dictionary<int, GamepadState?> Slots { get; } = new() { [0] = null, [1] = null, [2] = null, [3] = null };
        public long Ticks { get; set; }
        public List<(int Slot, string Who)> Asked { get; } = [];

        public XInputGamepadSource Reader(XInputSlotClaims claims, int reader) =>
            new(slot => { Asked.Add((slot, reader == 0 ? "first" : "second")); return Slots[slot]; }, () => Ticks, claims, reader);

        public void Advance(long ms) => Ticks += ms * Ms;
    }

    private static GamepadState Pad(GamepadButtons buttons = GamepadButtons.None) => GamepadState.Neutral with { Buttons = buttons };

    [Fact]
    public void The_first_pad_found_is_controller_1_and_the_next_is_controller_2_and_each_reads_only_its_own_slot()
    {
        var fake = new FakeSlots();
        var claims = new XInputSlotClaims();
        var first = fake.Reader(claims, 0);
        var second = fake.Reader(claims, 1);
        fake.Slots[1] = Pad(GamepadButtons.A);
        fake.Slots[3] = Pad(GamepadButtons.B);

        Assert.False(second.Read().IsConnected); // controller 2 does not look until controller 1 has a pad
        Assert.Empty(fake.Asked);
        Assert.Equal(GamepadButtons.A, first.Read().Buttons); // slot 1 is the first pad found
        fake.Advance(1100);
        Assert.Equal(GamepadButtons.B, second.Read().Buttons); // slot 3 is the next one; slot 1 is skipped
        fake.Asked.Clear();
        for (var i = 0; i < 5; i++)
        {
            fake.Advance(8);
            Assert.Equal(GamepadButtons.A, first.Read().Buttons);
            Assert.Equal(GamepadButtons.B, second.Read().Buttons);
        }

        Assert.All(fake.Asked, a => Assert.Equal(a.Who == "first" ? 1 : 3, a.Slot));
    }

    [Fact]
    public void A_single_pad_is_always_controller_1_and_controller_2_stays_empty()
    {
        var fake = new FakeSlots();
        var claims = new XInputSlotClaims();
        var first = fake.Reader(claims, 0);
        var second = fake.Reader(claims, 1);
        fake.Slots[2] = Pad();
        Assert.True(first.Read().IsConnected);
        fake.Advance(1100);
        Assert.False(second.Read().IsConnected);
        Assert.DoesNotContain(fake.Asked, a => a.Who == "second" && a.Slot == 2);
    }

    [Fact]
    public void A_pad_that_comes_back_inside_the_retry_window_is_still_controller_1_and_not_taken_by_controller_2()
    {
        var fake = new FakeSlots();
        var claims = new XInputSlotClaims();
        var first = fake.Reader(claims, 0);
        var second = fake.Reader(claims, 1);
        fake.Slots[0] = Pad();
        fake.Slots[1] = Pad(GamepadButtons.B);
        Assert.True(first.Read().IsConnected);
        fake.Advance(1100);
        Assert.True(second.Read().IsConnected);

        fake.Slots[0] = null; // pad 1 flickers away for 100 ms
        fake.Advance(8);
        Assert.False(first.Read().IsConnected);
        fake.Advance(100);
        Assert.False(first.Read().IsConnected);
        fake.Slots[0] = Pad(GamepadButtons.X);
        fake.Advance(8);
        Assert.Equal(GamepadButtons.X, first.Read().Buttons);
        Assert.Equal(GamepadButtons.B, second.Read().Buttons); // controller 2 never moved
    }

    [Fact]
    public void Controller_1_lost_for_good_leaves_controller_2_alone_and_the_next_pad_plugged_in_becomes_controller_1_again()
    {
        var fake = new FakeSlots();
        var claims = new XInputSlotClaims();
        var first = fake.Reader(claims, 0);
        var second = fake.Reader(claims, 1);
        fake.Slots[0] = Pad();
        fake.Slots[1] = Pad(GamepadButtons.B);
        _ = first.Read();
        fake.Advance(1100);
        _ = second.Read();

        fake.Slots[0] = null;
        for (var t = 0; t < 600; t += 8)
        {
            fake.Advance(8);
            Assert.False(first.Read().IsConnected);
            Assert.True(second.Read().IsConnected); // controller 2 keeps reading its pad the whole time
        }

        fake.Slots[2] = Pad(GamepadButtons.Y);
        fake.Advance(1100);
        Assert.Equal(GamepadButtons.Y, first.Read().Buttons); // a new pad becomes controller 1
        Assert.Equal(GamepadButtons.B, second.Read().Buttons);
    }

    [Fact]
    public void Two_readers_never_hold_the_same_slot_even_when_both_scan_in_the_same_moment()
    {
        var claims = new XInputSlotClaims();
        Assert.True(claims.TryClaim(1, 0));
        Assert.False(claims.TryClaim(1, 1));
        Assert.True(claims.IsTakenByOther(1, 1));
        Assert.False(claims.IsTakenByOther(1, 0));
        Assert.True(claims.MayScan(1));
        claims.Release(0);
        Assert.False(claims.MayScan(1));
        Assert.True(claims.TryClaim(1, 1));
    }

    [Fact]
    public void A_pad_that_dropped_out_keeps_its_slot_reserved_while_the_other_pad_works_and_gives_it_up_when_no_pad_works()
    {
        var fake = new FakeSlots();
        var claims = new XInputSlotClaims();
        var first = fake.Reader(claims, 0);
        var second = fake.Reader(claims, 1);
        fake.Slots[0] = Pad();
        fake.Slots[1] = Pad(GamepadButtons.B);
        _ = first.Read();
        fake.Advance(1100);
        _ = second.Read();

        fake.Slots[1] = null; // controller 2 is gone far longer than the quick retry window
        for (var t = 0; t < 3000; t += 8)
        {
            fake.Advance(8);
            Assert.True(first.Read().IsConnected);
            Assert.False(second.Read().IsConnected);
        }

        Assert.True(claims.IsHeldBy(1, 1));
        Assert.True(claims.IsTakenByOther(1, 0)); // still reserved for controller 2

        fake.Slots[0] = null; // now nobody works: the reservations go
        for (var t = 0; t < 1500; t += 8)
        {
            fake.Advance(8);
            _ = first.Read();
            _ = second.Read();
        }

        Assert.False(claims.IsHeldBy(1, 1));
        Assert.False(claims.AnyActive);
    }

    [Fact]
    public void A_pad_that_comes_back_in_its_reserved_slot_wins_over_a_stranger_in_a_lower_slot()
    {
        var fake = new FakeSlots();
        var claims = new XInputSlotClaims();
        var first = fake.Reader(claims, 0);
        var second = fake.Reader(claims, 1);
        fake.Slots[3] = Pad(GamepadButtons.A);
        Assert.Equal(GamepadButtons.A, first.Read().Buttons);
        fake.Slots[2] = Pad(GamepadButtons.B);
        fake.Advance(1100);
        Assert.Equal(GamepadButtons.B, second.Read().Buttons);

        fake.Slots[2] = null;
        for (var t = 0; t < 2000; t += 8)
        {
            fake.Advance(8);
            _ = first.Read();
            _ = second.Read();
        }

        fake.Slots[0] = Pad(GamepadButtons.Y); // a stranger in a lower slot ...
        fake.Slots[2] = Pad(GamepadButtons.X); // ... and the pad that was controller 2 coming back
        fake.Advance(1100);
        Assert.Equal(GamepadButtons.X, second.Read().Buttons);
        Assert.Equal(GamepadButtons.A, first.Read().Buttons);
    }

    [Fact]
    public void Without_a_native_library_the_pair_reads_as_no_pad_and_never_throws()
    {
        var (first, second) = XInputGamepadSource.CreatePair();
        for (var i = 0; i < 3; i++)
        {
            _ = first.Read();
            _ = second.Read();
        }
    }
}
