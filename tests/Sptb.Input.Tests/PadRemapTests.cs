using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T34: the pad bindings can be changed (and saved, and reset) without ever leaving a layer with a clash or a command with no way to press it.</summary>
public sealed class PadRemapTests
{
    private static PadChord Chord(string label) => PadChord.TryParse(label, out var chord) ? chord : throw new ArgumentException(label);

    // ---------- chords as text ----------

    [Fact]
    public void Every_bindable_chord_reads_back_from_its_label()
    {
        var count = 0;
        for (var holdBits = 0; holdBits <= 7; holdBits++)
        {
            var hold = (PadHold)holdBits;
            foreach (var control in Enum.GetValues<PadControl>())
            {
                var chord = new PadChord(hold, control);
                if (!chord.IsBindable) continue;
                count++;
                Assert.True(PadChord.TryParse(chord.Label, out var back), chord.Label);
                Assert.Equal(chord, back);
            }
        }

        Assert.True(count > 150);
    }

    [Theory]
    [InlineData("LB")]
    [InlineData("View")]
    [InlineData("Menu")]
    [InlineData("LB+View+Menu+")]
    [InlineData("A+LB")]
    [InlineData("LB+LB+A")]
    [InlineData("Nope")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("LB+A+B")]
    public void Text_that_is_not_a_binding_the_pad_can_make_is_refused(string? text) => Assert.False(PadChord.TryParse(text, out _));

    [Fact]
    public void Two_hold_buttons_together_parse_in_either_order()
    {
        Assert.True(PadChord.TryParse("View+LB", out var chord));
        Assert.Equal(new PadChord(PadHold.LeftBumper | PadHold.View, PadControl.None), chord);
        Assert.Equal("LB+View", chord.Label);
    }

    [Fact]
    public void A_hold_button_alone_is_not_bindable_but_two_together_are()
    {
        Assert.False(new PadChord(PadHold.None, PadControl.LeftBumper).IsBindable);
        Assert.False(new PadChord(PadHold.LeftBumper, PadControl.None).IsBindable);
        Assert.False(new PadChord(PadHold.View, PadControl.Menu).IsBindable);
        Assert.False(new PadChord(PadHold.None, PadControl.None).IsBindable);
        Assert.True(new PadChord(PadHold.View | PadHold.Menu, PadControl.None).IsBindable);
        Assert.True(new PadChord(PadHold.LeftBumper, PadControl.RightBumper).IsBindable);
    }

    // ---------- the table ----------

    [Fact]
    public void A_free_binding_is_applied_and_the_old_one_is_free_again()
    {
        var registry = CommandRegistry.CreateDefault();
        var before = registry.PadRevision;
        var result = registry.TryRebindPad("player.clear", Chord("LB+LStickPress"));
        Assert.Equal(PadRebindStatus.Applied, result.Status);
        Assert.Equal("LB+LStickPress", registry.PadOf("player.clear")?.Label);
        Assert.True(registry.PadRevision > before);
        Assert.Empty(registry.FindPadConflicts());

        // LStickPress is free now: another Normal command may take it.
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("undo", Chord("LStickPress")).Status);
        Assert.Empty(registry.FindPadConflicts());
    }

    [Fact]
    public void A_binding_used_by_another_command_in_a_shared_layer_is_refused_and_nothing_changes()
    {
        var registry = CommandRegistry.CreateDefault();
        var before = registry.PadRevision;
        var result = registry.TryRebindPad("event.02", Chord("A")); // event.01 has A in the Normal and Picker layers
        Assert.Equal(PadRebindStatus.Conflict, result.Status);
        Assert.Equal("event.01", result.ConflictCommandId);
        Assert.Equal("B", registry.PadOf("event.02")?.Label);
        Assert.Equal("A", registry.PadOf("event.01")?.Label);
        Assert.Equal(before, registry.PadRevision);
    }

    [Fact]
    public void The_same_binding_in_layers_that_never_meet_is_not_a_clash()
    {
        var registry = CommandRegistry.CreateDefault();
        // present.add (Present layer only) may take B, the cancel of the dialog and the skip of the mini pitch.
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("present.add", Chord("B")).Status);
        Assert.Empty(registry.FindPadConflicts());
        // location.confirm (mini pitch only) may take DPadUp, which other layers use for player.prev, outcome.cycle.up and dialog.move.up.
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("location.confirm", Chord("DPadUp")).Status);
        Assert.Empty(registry.FindPadConflicts());
    }

    [Fact]
    public void A_dialog_command_cannot_take_what_another_dialog_command_uses_so_the_way_out_stays_pressable()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Equal(PadRebindStatus.Conflict, registry.TryRebindPad("dialog.cancel", Chord("A")).Status); // A is dialog.ok
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("dialog.cancel", Chord("Y")).Status);
        Assert.Equal("Y", registry.PadOf("dialog.cancel")?.Label);

        foreach (var id in new[] { "dialog.ok", "dialog.cancel", "outcome.confirm", "outcome.unknown", "location.confirm", "location.skip" })
        {
            Assert.NotNull(registry.PadOf(id)); // there is no call that clears a pad binding
        }
    }

    [Theory]
    [InlineData("LB")]
    [InlineData("View")]
    [InlineData("Menu")]
    public void A_hold_button_on_its_own_cannot_be_bound(string label)
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.False(PadChord.TryParse(label, out var chord));
        Assert.Equal(PadRebindStatus.Invalid, registry.TryRebindPad("undo", new PadChord(PadHold.None, PadControl.LeftBumper)).Status);
        Assert.Equal(PadRebindStatus.Invalid, registry.TryRebindPad("undo", chord).Status);
        Assert.Equal(PadRebindStatus.Invalid, registry.TryRebindPad("nope", Chord("A")).Status);
    }

    [Fact]
    public void Resetting_returns_every_pad_binding_to_the_spec_and_keeps_the_keyboard_keys()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("player.clear", Chord("LB+LStickPress")).Status);
        Assert.Equal(RebindStatus.Applied, registry.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.F7)).Status);
        registry.ResetPadToDefaults();
        Assert.Equal("LStickPress", registry.PadOf("player.clear")?.Label);
        Assert.Empty(registry.ExportPadOverrides());
        Assert.Equal(["F7"], registry.KeysOf("team.a").Select(k => k.Label));
        registry.ResetToDefaults(); // the keyboard reset does not touch the pad
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("player.clear", Chord("LB+LStickPress")).Status);
        registry.ResetToDefaults();
        Assert.Equal("LB+LStickPress", registry.PadOf("player.clear")?.Label);
    }

    [Fact]
    public void Overrides_export_only_what_changed_and_apply_back_to_a_fresh_registry()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Empty(registry.ExportPadOverrides());
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("player.clear", Chord("LB+LStickPress")).Status);
        Assert.Equal(PadRebindStatus.Applied, registry.TryRebindPad("present.add", Chord("LB+Y")).Status);
        var exported = registry.ExportPadOverrides();
        Assert.Equal(["player.clear", "present.add"], exported.Keys.Order(StringComparer.Ordinal));

        var fresh = CommandRegistry.CreateDefault();
        Assert.True(fresh.ApplyPadOverrides(exported));
        Assert.Equal("LB+LStickPress", fresh.PadOf("player.clear")?.Label);
        Assert.Equal("LB+Y", fresh.PadOf("present.add")?.Label);
        Assert.Equal("A", fresh.PadOf("event.01")?.Label);
    }

    [Fact]
    public void A_saved_set_with_a_clash_or_an_impossible_binding_is_refused_whole_and_the_table_stays()
    {
        var registry = CommandRegistry.CreateDefault();
        var before = registry.PadRevision;
        Assert.False(registry.ApplyPadOverrides(new Dictionary<string, PadChord> { ["event.02"] = Chord("A") })); // clashes with event.01
        Assert.False(registry.ApplyPadOverrides(new Dictionary<string, PadChord> { ["undo"] = new PadChord(PadHold.None, PadControl.View) }));
        Assert.Equal("B", registry.PadOf("event.02")?.Label);
        Assert.Equal(before, registry.PadRevision);

        // A command this version does not know is skipped, the rest applies.
        Assert.True(registry.ApplyPadOverrides(new Dictionary<string, PadChord> { ["future.command"] = Chord("A"), ["undo"] = Chord("LB+LStickPress") }));
        Assert.Equal("LB+LStickPress", registry.PadOf("undo")?.Label);
    }

    [Fact]
    public void Two_commands_may_swap_places_in_one_saved_set_even_though_each_step_alone_would_clash()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.True(registry.ApplyPadOverrides(new Dictionary<string, PadChord> { ["team.a"] = Chord("DPadRight"), ["team.b"] = Chord("DPadLeft") }));
        Assert.Equal("DPadRight", registry.PadOf("team.a")?.Label);
        Assert.Equal("DPadLeft", registry.PadOf("team.b")?.Label);
    }

    // ---------- the dispatcher follows the table ----------

    [Fact]
    public void After_a_rebind_the_new_binding_fires_and_the_old_one_does_not()
    {
        var h = new PadHarness();
        Assert.Equal(PadRebindStatus.Applied, h.Registry.TryRebindPad("player.clear", Chord("LB+LStickPress")).Status);
        Assert.Equal(["player.clear"], PadHarness.FirstFiredIds(h.Press("LB+LStickPress")));
        h.ReleaseLast();
        Assert.Empty(PadHarness.FirstFiredIds(h.Press("LStickPress")));
    }

    [Fact]
    public void A_rebind_made_while_a_pressure_command_runs_ends_it_and_it_starts_again_only_from_a_new_press()
    {
        var h = new PadHarness();
        var press = h.Press("LStickRight");
        Assert.Contains(press, r => r.Kind == PadDispatchKind.Analog && r.Command.Id == "scrub.forward");
        Assert.Equal(PadRebindStatus.Applied, h.Registry.TryRebindPad("undo", Chord("LB+LStickPress")).Status);
        var next = h.Step(PadHarness.Stick(leftX: 1.0));
        Assert.Contains(next, r => r.Kind == PadDispatchKind.Ended && r.Command.Id == "scrub.forward");
        Assert.DoesNotContain(next, r => r.Kind == PadDispatchKind.Analog);
    }

    [Fact]
    public void A_command_can_move_to_a_hold_chord_and_fires_from_it()
    {
        var h = new PadHarness();
        Assert.Equal(PadRebindStatus.Conflict, h.Registry.TryRebindPad("undo", Chord("RStickLeft")).Status); // step.back has it in the Normal layer
        Assert.Equal("RStickPress", h.Registry.PadOf("undo")?.Label);
        Assert.Equal(PadRebindStatus.Applied, h.Registry.TryRebindPad("step.back", Chord("LB+LStickPress")).Status);
        Assert.Equal(["step.back"], PadHarness.FirstFiredIds(h.Press("LB+LStickPress")));
    }

    // ---------- capture ----------

    private static List<PadChord> Capture(PadHarness h, Action press)
    {
        h.Dispatcher.CaptureMode = true;
        press();
        var chord = h.Dispatcher.TakeCapturedChord();
        return chord is { } c ? [c] : [];
    }

    [Theory]
    [InlineData("A", PadHold.None, PadControl.A)]
    [InlineData("RT", PadHold.None, PadControl.RightTrigger)]
    [InlineData("LStickLeft", PadHold.None, PadControl.LeftStickLeft)]
    [InlineData("LB+Y", PadHold.LeftBumper, PadControl.Y)]
    [InlineData("View+DPadUp", PadHold.View, PadControl.DPadUp)]
    [InlineData("View+Menu", PadHold.View | PadHold.Menu, PadControl.None)]
    public void Capture_mode_takes_the_binding_the_person_makes_and_runs_no_command(string label, PadHold hold, PadControl control)
    {
        var h = new PadHarness();
        h.Dispatcher.CaptureMode = true;
        var results = h.Press(label);
        Assert.Empty(results);
        Assert.Equal(new PadChord(hold, control), h.Dispatcher.TakeCapturedChord());
        Assert.Null(h.Dispatcher.TakeCapturedChord()); // taken once
    }

    [Fact]
    public void Capture_mode_takes_only_the_first_binding_and_ignores_a_hold_button_pressed_alone()
    {
        var h = new PadHarness();
        h.Dispatcher.CaptureMode = true;
        Assert.Empty(h.Step(PadHarness.Pressed(GamepadButtons.LeftBumper)));
        Assert.Null(h.Dispatcher.TakeCapturedChord()); // LB alone is not a binding
        h.Release();
        Assert.Null(h.Dispatcher.TakeCapturedChord());

        h.Press("B");
        Assert.Equal(new PadChord(PadHold.None, PadControl.B), h.Dispatcher.TakeCapturedChord());
    }

    [Fact]
    public void Leaving_capture_mode_keeps_the_pressed_control_from_firing_and_normal_reading_resumes()
    {
        var h = new PadHarness();
        h.Dispatcher.CaptureMode = true;
        h.Press("A");
        Assert.NotNull(h.Dispatcher.TakeCapturedChord());
        h.Dispatcher.CaptureMode = false;
        Assert.Empty(PadHarness.FirstFiredIds(h.Hold(PadHarness.Pressed(GamepadButtons.A), 200))); // A is still down: no command from it
        h.Release();
        Assert.Equal(["event.01"], PadHarness.FirstFiredIds(h.Press("A")));
    }

    [Fact]
    public void Turning_capture_on_ends_a_running_pressure_command()
    {
        var h = new PadHarness();
        h.Press("LStickLeft");
        h.Dispatcher.CaptureMode = true;
        var next = h.Step(PadHarness.Stick(leftX: -1.0));
        Assert.Contains(next, r => r.Kind == PadDispatchKind.Ended && r.Command.Id == "scrub.back");
    }

    // ---------- the Present layer ----------

    [Theory]
    [MemberData(nameof(RegistryTests.PresentRows), MemberType = typeof(RegistryTests))]
    public void Present_commands_fire_in_the_present_layer_only_and_never_in_a_tag_layer(string id, string pad, RepeatMode repeat)
    {
        var hold = new PadHarness { Layer = CommandLayer.Present };
        var press = hold.Press(pad);
        var mine = press.Where(r => r.Command.Id == id).ToList();
        Assert.NotEmpty(mine);
        Assert.Equal(repeat == RepeatMode.Hold ? PadDispatchKind.Analog : PadDispatchKind.Fired, mine[0].Kind);
        Assert.All(press, r => Assert.StartsWith("present.", r.Command.Id, StringComparison.Ordinal)); // nothing from a tag layer, so no event can be made

        foreach (var layer in new[] { CommandLayer.Normal, CommandLayer.OutcomePicker, CommandLayer.MiniPitch, CommandLayer.Dialog })
        {
            var other = new PadHarness { Layer = layer };
            Assert.DoesNotContain(other.Press(pad), r => r.Command.Id.StartsWith("present.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void In_the_present_layer_the_event_buttons_do_nothing()
    {
        var h = new PadHarness { Layer = CommandLayer.Present };
        foreach (var label in new[] { "B", "Y", "RB", "LB+A", "View+A", "Menu+A", "RStickPress", "LB+RStickPress", "DPadDown" })
        {
            var press = h.Press(label);
            Assert.DoesNotContain(press, r => r.Command.Id.StartsWith("event.", StringComparison.Ordinal) || r.Command.Id is "undo" or "redo");
            h.ReleaseLast();
        }
    }

    // ---------- two controllers: two dispatchers over one table ----------

    [Fact]
    public void Two_dispatchers_over_one_registry_do_not_disturb_each_other()
    {
        var registry = CommandRegistry.CreateDefault();
        var one = new PadHarness(registry);
        var two = new PadHarness(registry);

        // One holds A for a second (a latch-worthy long press), the other taps A twice meanwhile: each sees only its own presses.
        var first = one.Press("A", holdMs: 0);
        var second = two.Press("A", holdMs: 0);
        Assert.Equal(["event.01"], PadHarness.FirstFiredIds(first));
        Assert.Equal(["event.01"], PadHarness.FirstFiredIds(second));
        Assert.Empty(PadHarness.FiredIds(one.Hold(PadHarness.Pressed(GamepadButtons.A), 1000)));
        two.ReleaseLast();
        Assert.Equal(["event.01"], PadHarness.FirstFiredIds(two.Press("A", holdMs: 0)));
        Assert.Empty(PadHarness.FiredIds(one.Hold(PadHarness.Pressed(GamepadButtons.A), 200)));
    }

    [Fact]
    public void A_hold_button_on_one_pad_does_not_change_what_a_button_means_on_the_other()
    {
        var registry = CommandRegistry.CreateDefault();
        var one = new PadHarness(registry);
        var two = new PadHarness(registry);
        one.Step(PadHarness.Pressed(GamepadButtons.LeftBumper));
        Assert.Equal(["event.01"], PadHarness.FirstFiredIds(two.Press("A")));
        Assert.Equal(["event.06"], PadHarness.FirstFiredIds(one.Press("LB+A")));
    }

    [Fact]
    public void One_pad_unplugged_ends_only_its_own_running_commands()
    {
        var registry = CommandRegistry.CreateDefault();
        var one = new PadHarness(registry);
        var two = new PadHarness(registry);
        one.Press("LStickLeft");
        two.Press("LStickRight");
        var gone = one.Step(GamepadState.Disconnected);
        Assert.Contains(gone, r => r.Kind == PadDispatchKind.Ended && r.Command.Id == "scrub.back");
        var still = two.Step(PadHarness.Stick(leftX: 1.0));
        Assert.Contains(still, r => r.Kind == PadDispatchKind.Analog && r.Command.Id == "scrub.forward");
        Assert.False(one.Dispatcher.IsConnected);
        Assert.True(two.Dispatcher.IsConnected);
    }
}
