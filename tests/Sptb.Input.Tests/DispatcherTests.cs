using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T08a acceptance 3: key press to command by layer, auto-repeat guard, no firing while typing / IME / dialog (spec 1.4).</summary>
public sealed class DispatcherTests
{
    private const CommandLayer Normal = CommandLayer.Normal;

    private static KeyDispatcher Make() => new(CommandRegistry.CreateDefault());

    private static DispatchResult Down(KeyDispatcher d, VirtualKey key, long t, CommandLayer layer = Normal, KeyModifiers mods = KeyModifiers.None,
        InputState? state = null, bool repeat = false) =>
        d.KeyDown(key, mods, t, layer, state ?? InputState.Idle, repeat);

    [Fact]
    public void A_key_becomes_the_command_of_the_current_layer()
    {
        var d = Make();
        Assert.Equal("event.01", Down(d, VirtualKey.D1, 0).Command?.Id);
        d.KeyUp(VirtualKey.D1);
        Assert.Equal("event.01", Down(d, VirtualKey.D1, 10, CommandLayer.OutcomePicker).Command?.Id);
        d.KeyUp(VirtualKey.D1);
        var none = Down(d, VirtualKey.D1, 20, CommandLayer.MiniPitch);
        Assert.Equal(DispatchStatus.Ignored, none.Status);
        Assert.Equal(IgnoreReason.NoBinding, none.Reason);
        Assert.False(none.Handled);
        d.KeyUp(VirtualKey.D1);

        Assert.Equal("outcome.confirm", Down(d, VirtualKey.Enter, 30, CommandLayer.OutcomePicker).Command?.Id);
        d.KeyUp(VirtualKey.Enter);
        Assert.Equal("location.confirm", Down(d, VirtualKey.Enter, 40, CommandLayer.MiniPitch).Command?.Id);
        d.KeyUp(VirtualKey.Enter);
        Assert.Equal("dialog.ok", Down(d, VirtualKey.Enter, 50, CommandLayer.Dialog).Command?.Id);
    }

    [Fact]
    public void Modifiers_must_match_exactly()
    {
        var d = Make();
        Assert.Equal("event.11", Down(d, VirtualKey.D1, 0, mods: KeyModifiers.Shift).Command?.Id);
        d.KeyUp(VirtualKey.D1);
        Assert.Equal(IgnoreReason.NoBinding, Down(d, VirtualKey.D1, 10, mods: KeyModifiers.Control).Reason);
        d.KeyUp(VirtualKey.D1);
        Assert.Equal("undo", Down(d, VirtualKey.Z, 20, mods: KeyModifiers.Control).Command?.Id);
        d.KeyUp(VirtualKey.Z);
        Assert.Equal(IgnoreReason.NoBinding, Down(d, VirtualKey.Z, 30, mods: KeyModifiers.Control | KeyModifiers.Shift).Reason);
    }

    [Fact]
    public void Holding_a_key_fires_once_even_when_the_caller_flags_the_repeat()
    {
        var d = Make();
        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.D1, 0).Status);
        for (var t = 500; t < 2000; t += 33)
        {
            var again = Down(d, VirtualKey.D1, t, repeat: true);
            Assert.Equal(DispatchStatus.Ignored, again.Status);
            Assert.Equal(IgnoreReason.AutoRepeat, again.Reason);
            Assert.True(again.Handled);
        }

        d.KeyUp(VirtualKey.D1);
        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.D1, 2100).Status);
    }

    [Fact]
    public void Holding_a_key_fires_once_even_when_the_caller_does_not_flag_the_repeat()
    {
        var d = Make();
        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.D1, 0).Status);
        Assert.Equal(IgnoreReason.AutoRepeat, Down(d, VirtualKey.D1, 500).Reason);
        Assert.Equal(IgnoreReason.AutoRepeat, Down(d, VirtualKey.D1, 533).Reason);
        d.KeyUp(VirtualKey.D1);
        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.D1, 600).Status);
    }

    [Fact]
    public void A_repeat_with_no_earlier_press_does_not_fire()
    {
        var d = Make();
        var r = Down(d, VirtualKey.D1, 0, repeat: true);
        Assert.Equal(DispatchStatus.Ignored, r.Status);
        Assert.Equal(IgnoreReason.AutoRepeat, r.Reason);
    }

    [Fact]
    public void Space_is_handled_on_every_repeat_so_it_never_reaches_a_focused_button()
    {
        var d = Make();
        var first = Down(d, VirtualKey.Space, 0);
        Assert.Equal("playback.toggle", first.Command?.Id);
        Assert.True(first.Handled);
        Assert.True(Down(d, VirtualKey.Space, 500, repeat: true).Handled);
    }

    [Theory]
    [InlineData(CommandLayer.OutcomePicker)]
    [InlineData(CommandLayer.MiniPitch)]
    public void Space_with_no_binding_in_the_layer_is_still_handled_so_it_cannot_press_a_focused_button(CommandLayer layer)
    {
        var d = Make();
        var down = Down(d, VirtualKey.Space, 0, layer);
        Assert.Equal(DispatchStatus.Ignored, down.Status);
        Assert.Equal(IgnoreReason.NoBinding, down.Reason);
        Assert.True(down.Handled);
        Assert.True(Down(d, VirtualKey.Space, 500, layer, repeat: true).Handled);
        Assert.True(d.KeyUp(VirtualKey.Space).Handled);
    }

    [Fact]
    public void Space_in_the_dialog_layer_is_left_to_the_dialog()
    {
        var d = Make();
        var down = Down(d, VirtualKey.Space, 0, CommandLayer.Dialog);
        Assert.Equal(IgnoreReason.NoBinding, down.Reason);
        Assert.False(down.Handled);
        Assert.False(d.KeyUp(VirtualKey.Space).Handled);
    }

    [Fact]
    public void Space_is_not_handled_when_typing_or_IME_suppresses_it()
    {
        var d = Make();
        var typing = new InputState(IsTextEntryActive: true, IsImeComposing: false, IsModalDialogOpen: false);
        Assert.False(Down(d, VirtualKey.Space, 0, CommandLayer.MiniPitch, state: typing).Handled);
        d.KeyUp(VirtualKey.Space);
        var ime = new InputState(IsTextEntryActive: false, IsImeComposing: true, IsModalDialogOpen: false);
        Assert.False(Down(d, VirtualKey.Space, 10, CommandLayer.MiniPitch, state: ime).Handled);
    }

    [Fact]
    public void A_repeatable_command_repeats_after_350_ms_then_every_70_ms()
    {
        var d = Make();
        var first = Down(d, VirtualKey.OemPeriod, 1000);
        Assert.Equal(DispatchStatus.Fired, first.Status);
        Assert.Equal("step.forward", first.Command?.Id);
        Assert.Equal(DispatchStatus.Ignored, Down(d, VirtualKey.OemPeriod, 1100, repeat: true).Status);
        Assert.Equal(DispatchStatus.Ignored, Down(d, VirtualKey.OemPeriod, 1349, repeat: true).Status);
        Assert.Equal(DispatchStatus.Repeated, Down(d, VirtualKey.OemPeriod, 1350, repeat: true).Status);
        Assert.Equal(DispatchStatus.Ignored, Down(d, VirtualKey.OemPeriod, 1400, repeat: true).Status);
        Assert.Equal(DispatchStatus.Ignored, Down(d, VirtualKey.OemPeriod, 1419, repeat: true).Status);
        Assert.Equal(DispatchStatus.Repeated, Down(d, VirtualKey.OemPeriod, 1420, repeat: true).Status);
        Assert.Equal(DispatchStatus.Repeated, Down(d, VirtualKey.OemPeriod, 1500, repeat: true).Status);
        Assert.Equal(DispatchStatus.Ignored, Down(d, VirtualKey.OemPeriod, 1560, repeat: true).Status);
        Assert.Equal(DispatchStatus.Repeated, Down(d, VirtualKey.OemPeriod, 1570, repeat: true).Status);
        d.KeyUp(VirtualKey.OemPeriod);
        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.OemPeriod, 1600).Status);
    }

    [Fact]
    public void A_hold_command_fires_on_press_and_ends_on_release()
    {
        var d = Make();
        var press = Down(d, VirtualKey.J, 0);
        Assert.Equal(DispatchStatus.Fired, press.Status);
        Assert.Equal("scrub.back", press.Command?.Id);
        Assert.Equal(IgnoreReason.AutoRepeat, Down(d, VirtualKey.J, 500, repeat: true).Reason);
        var release = d.KeyUp(VirtualKey.J);
        Assert.Equal(DispatchStatus.HoldEnded, release.Status);
        Assert.Equal("scrub.back", release.Command?.Id);
        Assert.Equal(DispatchStatus.Ignored, d.KeyUp(VirtualKey.J).Status);
    }

    [Fact]
    public void Releasing_a_once_command_gives_no_event()
    {
        var d = Make();
        Down(d, VirtualKey.D1, 0);
        var up = d.KeyUp(VirtualKey.D1);
        Assert.Equal(DispatchStatus.Ignored, up.Status);
        Assert.Equal(IgnoreReason.KeyUp, up.Reason);
    }

    [Fact]
    public void Nothing_fires_while_a_text_box_has_the_keyboard()
    {
        var d = Make();
        var typing = new InputState(IsTextEntryActive: true, IsImeComposing: false, IsModalDialogOpen: false);
        foreach (var key in new[] { VirtualKey.D1, VirtualKey.Space, VirtualKey.Q, VirtualKey.OemComma })
        {
            var r = Down(d, key, 0, state: typing);
            Assert.Equal(DispatchStatus.Ignored, r.Status);
            Assert.Equal(IgnoreReason.TextEntry, r.Reason);
            Assert.False(r.Handled);
            d.KeyUp(key);
        }

        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.D1, 10).Status);
    }

    [Fact]
    public void Nothing_fires_while_an_IME_is_composing_or_the_key_is_an_IME_key()
    {
        var d = Make();
        var ime = new InputState(IsTextEntryActive: false, IsImeComposing: true, IsModalDialogOpen: false);
        var r = Down(d, VirtualKey.D1, 0, state: ime);
        Assert.Equal(IgnoreReason.Ime, r.Reason);
        Assert.False(r.Handled);
        d.KeyUp(VirtualKey.D1);

        var processed = Down(d, VirtualKey.ProcessKey, 5);
        Assert.Equal(IgnoreReason.Ime, processed.Reason);
        Assert.False(processed.Handled);
    }

    [Fact]
    public void While_a_dialog_is_open_only_the_dialog_layer_fires()
    {
        var d = Make();
        var dialog = new InputState(IsTextEntryActive: false, IsImeComposing: false, IsModalDialogOpen: true);
        var blocked = Down(d, VirtualKey.D1, 0, Normal, state: dialog);
        Assert.Equal(IgnoreReason.DialogOpen, blocked.Reason);
        Assert.False(blocked.Handled);
        d.KeyUp(VirtualKey.D1);
        var blockedPicker = Down(d, VirtualKey.Enter, 5, CommandLayer.OutcomePicker, state: dialog);
        Assert.Equal(IgnoreReason.DialogOpen, blockedPicker.Reason);
        d.KeyUp(VirtualKey.Enter);
        Assert.Equal("dialog.ok", Down(d, VirtualKey.Enter, 10, CommandLayer.Dialog, state: dialog).Command?.Id);
    }

    [Fact]
    public void A_key_pressed_while_suppressed_does_not_fire_when_typing_ends_before_the_key_is_released()
    {
        var d = Make();
        var typing = new InputState(IsTextEntryActive: true, IsImeComposing: false, IsModalDialogOpen: false);
        Assert.Equal(DispatchStatus.Ignored, Down(d, VirtualKey.D1, 0, state: typing).Status);
        // The OS keeps sending repeats after focus returned to the video: still no firing.
        Assert.Equal(DispatchStatus.Ignored, Down(d, VirtualKey.D1, 500, repeat: true).Status);
        d.KeyUp(VirtualKey.D1);
        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.D1, 600).Status);
    }

    [Fact]
    public void Release_all_ends_every_held_hold_command_when_focus_is_lost()
    {
        var d = Make();
        Down(d, VirtualKey.J, 0);
        Down(d, VirtualKey.D1, 1);
        var ended = d.ReleaseAll();
        Assert.Equal(["scrub.back"], ended.Select(c => c.Id));
        Assert.Equal(DispatchStatus.Fired, Down(d, VirtualKey.D1, 10).Status);
    }

    [Fact]
    public void A_rebound_key_is_used_at_once()
    {
        var registry = CommandRegistry.CreateDefault();
        var d = new KeyDispatcher(registry);
        Assert.Equal(RebindStatus.Applied, registry.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.F5)).Status);
        Assert.Equal("team.a", Down(d, VirtualKey.F5, 0).Command?.Id);
        d.KeyUp(VirtualKey.F5);
        Assert.Equal(IgnoreReason.NoBinding, Down(d, VirtualKey.Q, 10).Reason);
    }

    [Fact]
    public void Every_default_key_of_every_command_fires_its_command_in_each_of_its_layers()
    {
        var registry = CommandRegistry.CreateDefault();
        var d = new KeyDispatcher(registry);
        var t = 0L;
        foreach (var command in registry.Commands)
        {
            foreach (var key in registry.KeysOf(command.Id))
            {
                foreach (var layer in command.Layers)
                {
                    var result = d.KeyDown(key.Key, key.Modifiers, t++, layer, InputState.Idle, false);
                    Assert.Equal(DispatchStatus.Fired, result.Status);
                    Assert.Equal(command.Id, result.Command?.Id);
                    d.KeyUp(key.Key);
                }
            }
        }
    }

    [Fact]
    public void MiniPitch_layer_blocks_event_hotkeys_and_allows_shift_arrow_repeat()
    {
        var d = Make();
        Assert.Equal(IgnoreReason.NoBinding, Down(d, VirtualKey.D1, 0, CommandLayer.MiniPitch).Reason);
        d.KeyUp(VirtualKey.D1);
        Assert.Equal(IgnoreReason.NoBinding, Down(d, VirtualKey.D6, 10, CommandLayer.MiniPitch).Reason);
        d.KeyUp(VirtualKey.D6);
        Assert.True(Down(d, VirtualKey.Space, 20, CommandLayer.MiniPitch).Handled);
        d.KeyUp(VirtualKey.Space);

        var first = Down(d, VirtualKey.Right, 100, CommandLayer.MiniPitch, KeyModifiers.Shift);
        Assert.Equal(DispatchStatus.Fired, first.Status);
        Assert.Equal("location.move.right", first.Command?.Id);
        Assert.Equal(DispatchStatus.Repeated, Down(d, VirtualKey.Right, 460, CommandLayer.MiniPitch, KeyModifiers.Shift, repeat: true).Status);
        d.KeyUp(VirtualKey.Right);
    }
}
