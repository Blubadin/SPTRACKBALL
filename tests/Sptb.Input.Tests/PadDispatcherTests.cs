using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T09: the pad becomes commands with an edge, hold buttons that change the meaning, thresholds with hysteresis, and nothing fires while input is blocked or the pad was just plugged in.</summary>
public sealed class PadDispatcherTests
{
    private static readonly GamepadState A = PadHarness.Pressed(GamepadButtons.A);

    // ---------- the spec table, every row, through the pad ----------

    [Theory]
    [MemberData(nameof(RegistryTests.SpecRows), MemberType = typeof(RegistryTests))]
    public void Every_spec_row_fires_from_its_pad_chord_in_each_of_its_layers_and_ends_cleanly(string id, CommandLayer[] layers, string[] keys, string pad)
    {
        Assert.NotEmpty(keys);
        foreach (var layer in layers)
        {
            var h = new PadHarness { Layer = layer };
            var press = h.Press(pad);
            var command = h.Registry.Get(id);
            var mine = press.Where(r => r.Command.Id == id).ToList();
            Assert.True(mine.Count > 0, $"{id} ({pad}) did not react in layer {layer}");
            var first = mine[0];
            Assert.Equal(command.PadPressure ? PadDispatchKind.Analog : PadDispatchKind.Fired, first.Kind);
            if (command.PadPressure) Assert.All(mine, r => Assert.Equal(PadDispatchKind.Analog, r.Kind));
            else Assert.Single(mine, r => r.Kind == PadDispatchKind.Fired);

            // Nothing else fired from the same chord (no accidental second command), except repeats of the same one.
            Assert.All(press.Where(r => r.Kind == PadDispatchKind.Fired), r => Assert.Equal(id, r.Command.Id));

            var release = h.ReleaseLast();
            Assert.DoesNotContain(release, r => r.Kind is PadDispatchKind.Fired or PadDispatchKind.Repeated);
            if (command.PadPressure) Assert.Contains(release, r => r.Kind == PadDispatchKind.Ended && r.Command.Id == id);
            else Assert.DoesNotContain(release, r => r.Kind == PadDispatchKind.Ended);
        }
    }

    [Theory]
    [MemberData(nameof(RegistryTests.SpecRows), MemberType = typeof(RegistryTests))]
    public void A_spec_chord_does_nothing_in_a_layer_the_command_does_not_live_in(string id, CommandLayer[] layers, string[] keys, string pad)
    {
        Assert.NotEmpty(keys);
        foreach (var layer in Enum.GetValues<CommandLayer>().Except(layers))
        {
            var h = new PadHarness { Layer = layer };
            var press = h.Press(pad);
            Assert.DoesNotContain(press, r => r.Command.Id == id);
        }
    }

    // ---------- edge, hold buttons, repeat ----------

    [Fact]
    public void A_held_button_fires_once_and_not_again_until_it_is_released_and_pressed_again()
    {
        var h = new PadHarness();
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Hold(A, 2000)));
        Assert.Empty(PadHarness.FiredIds(h.Release()));
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Step(A)));
    }

    [Fact]
    public void The_hold_button_only_changes_the_buttons_while_it_is_held()
    {
        var h = new PadHarness();
        Assert.Equal(["event.06"], PadHarness.FiredIds(h.Press("LB+A")));
        h.ReleaseLast();
        Assert.Equal(["event.11"], PadHarness.FiredIds(h.Press("View+A")));
        h.ReleaseLast();
        Assert.Equal(["event.16"], PadHarness.FiredIds(h.Press("Menu+A")));
        h.ReleaseLast();
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Press("A")));
    }

    [Fact]
    public void A_hold_button_pressed_and_released_without_another_button_does_nothing()
    {
        foreach (var hold in new[] { GamepadButtons.LeftBumper, GamepadButtons.View, GamepadButtons.Menu })
        {
            var h = new PadHarness();
            var results = h.Hold(PadHarness.Pressed(hold), 1500);
            results.AddRange(h.Release());
            Assert.Empty(results);
            Assert.Equal(PadHold.None, h.Dispatcher.CurrentHold);
        }
    }

    [Fact]
    public void The_current_hold_follows_the_buttons_so_the_button_map_can_change_at_once()
    {
        var h = new PadHarness();
        h.Step(PadHarness.Pressed(GamepadButtons.LeftBumper));
        Assert.Equal(PadHold.LeftBumper, h.Dispatcher.CurrentHold);
        h.Step(PadHarness.Pressed(GamepadButtons.View));
        Assert.Equal(PadHold.View, h.Dispatcher.CurrentHold);
        h.Step(PadHarness.Pressed(GamepadButtons.View | GamepadButtons.Menu));
        Assert.Equal(PadHold.View | PadHold.Menu, h.Dispatcher.CurrentHold);
        h.Release();
        Assert.Equal(PadHold.None, h.Dispatcher.CurrentHold);
    }

    [Fact]
    public void A_button_and_a_hold_in_the_same_reading_count_as_the_chord()
    {
        var h = new PadHarness();
        Assert.Equal(["event.06"], PadHarness.FiredIds(h.Step(PadHarness.Pressed(GamepadButtons.LeftBumper | GamepadButtons.A))));
    }

    [Fact]
    public void Pressing_a_hold_button_after_a_button_does_not_fire_a_second_event()
    {
        var h = new PadHarness();
        var results = h.Step(A);
        results.AddRange(h.Step(PadHarness.Pressed(GamepadButtons.A | GamepadButtons.LeftBumper)));
        results.AddRange(h.Hold(PadHarness.Pressed(GamepadButtons.A | GamepadButtons.LeftBumper), 800));
        Assert.Equal(["event.01"], PadHarness.FiredIds(results));
    }

    [Fact]
    public void View_and_Menu_together_fire_the_next_page_once_however_long_they_are_held()
    {
        var h = new PadHarness();
        var results = h.Press("View+Menu", holdMs: 1500);
        Assert.Equal(["page.next"], PadHarness.FiredIds(results));
        Assert.Empty(PadHarness.FiredIds(h.ReleaseLast()));
    }

    [Fact]
    public void View_and_Menu_do_not_fire_the_next_page_after_one_of_them_was_used_with_another_button()
    {
        var h = new PadHarness();
        var results = h.Step(PadHarness.Pressed(GamepadButtons.View));
        results.AddRange(h.Step(PadHarness.Pressed(GamepadButtons.View | GamepadButtons.A)));
        results.AddRange(h.Step(PadHarness.Pressed(GamepadButtons.View)));
        results.AddRange(h.Step(PadHarness.Pressed(GamepadButtons.View | GamepadButtons.Menu)));
        Assert.Equal(["event.11"], PadHarness.FiredIds(results));
    }

    [Fact]
    public void A_stick_press_with_a_hold_is_a_different_command_from_the_stick_press_alone()
    {
        var h = new PadHarness();
        Assert.Equal(["undo"], PadHarness.FiredIds(h.Press("RStickPress")));
        h.ReleaseLast();
        Assert.Equal(["redo"], PadHarness.FiredIds(h.Press("LB+RStickPress")));
    }

    [Fact]
    public void A_repeatable_direction_repeats_after_350_ms_and_then_every_70_ms()
    {
        var h = new PadHarness { Layer = CommandLayer.Dialog };
        var results = h.Step(PadHarness.Pressed(GamepadButtons.DPadLeft), 8);
        Assert.Equal(["dialog.move.left"], PadHarness.FiredIds(results));
        var held = h.Hold(PadHarness.Pressed(GamepadButtons.DPadLeft), 1000, stepMs: 5);
        var repeats = held.Where(r => r.Kind == PadDispatchKind.Repeated).ToList();
        Assert.All(repeats, r => Assert.Equal("dialog.move.left", r.Command.Id));
        Assert.InRange(repeats.Count, 8, 10); // (1000 - 350) / 70 = 9.3
        Assert.True(repeats[0].TimestampMs - results[0].TimestampMs >= 350);
        Assert.True(repeats[1].TimestampMs - repeats[0].TimestampMs >= 70);
    }

    [Fact]
    public void A_once_command_never_repeats()
    {
        var h = new PadHarness();
        Assert.Equal(["team.a"], PadHarness.FiredIds(h.Hold(PadHarness.Pressed(GamepadButtons.DPadLeft), 3000)));
    }

    // ---------- thresholds ----------

    [Fact]
    public void A_left_stick_in_the_cursor_layer_needs_the_activation_and_releases_with_hysteresis()
    {
        var h = new PadHarness { Layer = CommandLayer.MiniPitch };
        Assert.Empty(h.Step(PadHarness.Stick(leftX: 0.30)));
        Assert.Equal(["location.move.right"], PadHarness.FiredIds(h.Step(PadHarness.Stick(leftX: 0.36))));
        Assert.Empty(PadHarness.FirstFiredIds(h.Step(PadHarness.Stick(leftX: 0.30)))); // still held (release is below 0.27)
        Assert.Empty(PadHarness.FirstFiredIds(h.Step(PadHarness.Stick(leftX: 0.26)))); // released
        Assert.Empty(PadHarness.FirstFiredIds(h.Step(PadHarness.Stick(leftX: 0.30)))); // not pressed again below activation
        Assert.Equal(["location.move.right"], PadHarness.FiredIds(h.Step(PadHarness.Stick(leftX: 0.36))));
    }

    [Fact]
    public void A_stick_picks_one_direction_by_its_larger_axis_and_does_not_flip_on_a_small_diagonal()
    {
        var h = new PadHarness { Layer = CommandLayer.MiniPitch };
        var first = h.Step(PadHarness.Stick(leftX: 0.9, leftY: 0.2));
        Assert.Equal(["location.move.right"], PadHarness.FiredIds(first));
        Assert.Empty(PadHarness.FirstFiredIds(h.Step(PadHarness.Stick(leftX: 0.6, leftY: 0.5)))); // still right (up has not passed activation over right)
        Assert.Empty(PadHarness.FirstFiredIds(h.Step(PadHarness.Stick(leftX: 0.5, leftY: 0.4))));
        Assert.Equal(["location.move.up"], PadHarness.FirstFiredIds(h.Step(PadHarness.Stick(leftX: 0.1, leftY: 0.9))));
    }

    [Fact]
    public void A_trigger_presses_at_0_50_and_releases_below_0_30()
    {
        var h = new PadHarness();
        Assert.Empty(h.Step(PadHarness.Triggers(right: 0.49)));
        Assert.Equal(["playback.toggle"], PadHarness.FiredIds(h.Step(PadHarness.Triggers(right: 0.50))));
        Assert.Empty(h.Step(PadHarness.Triggers(right: 0.35)));
        Assert.Empty(h.Step(PadHarness.Triggers(right: 0.29)));
        Assert.Empty(h.Step(PadHarness.Triggers(right: 0.45)));
        Assert.Equal(["playback.toggle"], PadHarness.FiredIds(h.Step(PadHarness.Triggers(right: 0.6))));
    }

    [Fact]
    public void The_thresholds_come_from_the_settings()
    {
        var h = new PadHarness(settings: new PadSettings(Deadzone: 0.10, Activation: 0.60, StickHysteresis: 0.10, TriggerPress: 0.80, TriggerRelease: 0.20)) { Layer = CommandLayer.MiniPitch };
        Assert.Empty(h.Step(PadHarness.Stick(leftX: 0.59)));
        Assert.Equal(["location.move.right"], PadHarness.FiredIds(h.Step(PadHarness.Stick(leftX: 0.61))));
        h.Layer = CommandLayer.Normal;
        h.Release();
        Assert.Empty(h.Step(PadHarness.Triggers(right: 0.79)));
        Assert.Equal(["playback.toggle"], PadHarness.FiredIds(h.Step(PadHarness.Triggers(right: 0.81))));
    }

    [Fact]
    public void The_scrub_stick_reports_the_pressure_after_the_dead_zone_while_it_is_pushed_and_ends_when_it_is_let_go()
    {
        var h = new PadHarness();
        Assert.Empty(h.Step(PadHarness.Stick(leftX: 0.30)));
        var start = h.Step(PadHarness.Stick(leftX: 0.5));
        var analog = Assert.Single(start);
        Assert.Equal(PadDispatchKind.Analog, analog.Kind);
        Assert.Equal("scrub.forward", analog.Command.Id);
        Assert.Equal((0.5 - 0.18) / (1 - 0.18), analog.Pressure, 3);

        var more = h.Step(PadHarness.Stick(leftX: 1.0));
        Assert.Equal(1.0, Assert.Single(more).Pressure, 3);

        var back = h.Step(PadHarness.Stick(leftX: 0.0));
        var ended = Assert.Single(back);
        Assert.Equal(PadDispatchKind.Ended, ended.Kind);
        Assert.Equal("scrub.forward", ended.Command.Id);
    }

    [Fact]
    public void Pushing_the_scrub_stick_the_other_way_ends_one_direction_and_starts_the_other()
    {
        var h = new PadHarness();
        h.Step(PadHarness.Stick(leftX: 1.0));
        var flip = h.Step(PadHarness.Stick(leftX: -1.0));
        Assert.Contains(flip, r => r is { Kind: PadDispatchKind.Ended, Command.Id: "scrub.forward" });
        Assert.Contains(flip, r => r is { Kind: PadDispatchKind.Analog, Command.Id: "scrub.back" });
    }

    [Fact]
    public void The_slow_motion_trigger_reports_its_pressure_and_ends_on_release()
    {
        var h = new PadHarness();
        var down = h.Step(PadHarness.Triggers(left: 0.7));
        var analog = Assert.Single(down);
        Assert.Equal("speed.slow", analog.Command.Id);
        Assert.Equal(PadDispatchKind.Analog, analog.Kind);
        Assert.Equal((0.7 - 0.5) / 0.5, analog.Pressure, 3); // rescaled: 0 at the press threshold, 1 at the full stroke (R1 nit)
        Assert.Equal(1.0, Assert.Single(h.Step(PadHarness.Triggers(left: 1.0))).Pressure, 3);
        Assert.Equal(PadDispatchKind.Ended, Assert.Single(h.Step(PadHarness.Triggers(left: 0.1))).Kind);
    }

    // ---------- disconnect and reconnect ----------

    [Fact]
    public void Unplugging_while_a_button_is_held_fires_nothing_and_plugging_back_with_it_held_fires_nothing_until_it_is_pressed_again()
    {
        var h = new PadHarness();
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Step(A)));
        Assert.True(h.Dispatcher.IsConnected);

        Assert.Empty(PadHarness.FiredIds(h.Step(GamepadState.Disconnected)));
        Assert.False(h.Dispatcher.IsConnected);

        var back = h.Hold(A, 1000);
        Assert.True(h.Dispatcher.IsConnected);
        Assert.Empty(PadHarness.FiredIds(back));

        Assert.Empty(PadHarness.FiredIds(h.Release()));
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Step(A)));
    }

    [Fact]
    public void A_pad_that_is_already_pressing_when_it_first_appears_is_ignored_until_released()
    {
        var h = new PadHarness(connected: false);
        Assert.Empty(PadHarness.FiredIds(h.Hold(A, 400)));
        h.Release();
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Step(A)));
    }

    [Fact]
    public void A_hold_button_that_was_held_when_the_pad_came_back_does_not_count_until_it_is_released()
    {
        var h = new PadHarness();
        h.Step(GamepadState.Disconnected);
        h.Step(PadHarness.Pressed(GamepadButtons.LeftBumper));
        Assert.Equal(PadHold.None, h.Dispatcher.CurrentHold);
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Step(PadHarness.Pressed(GamepadButtons.LeftBumper | GamepadButtons.A))));
        h.Release();
        h.Step(PadHarness.Pressed(GamepadButtons.LeftBumper));
        Assert.Equal(PadHold.LeftBumper, h.Dispatcher.CurrentHold);
    }

    [Fact]
    public void Unplugging_during_a_scrub_ends_the_scrub_and_a_repeat_stops()
    {
        var h = new PadHarness();
        h.Step(PadHarness.Stick(leftX: 1.0));
        var lost = h.Step(GamepadState.Disconnected);
        Assert.Contains(lost, r => r is { Kind: PadDispatchKind.Ended, Command.Id: "scrub.forward" });

        var d = new PadHarness { Layer = CommandLayer.Dialog };
        d.Step(PadHarness.Pressed(GamepadButtons.DPadDown));
        d.Step(GamepadState.Disconnected);
        Assert.Empty(PadHarness.FiredIds(d.Hold(GamepadState.Disconnected, 2000)));
    }

    // ---------- blocked input ----------

    [Fact]
    public void Nothing_fires_while_the_window_is_not_active_and_a_button_held_through_the_return_does_not_fire()
    {
        var h = new PadHarness { WindowActive = false };
        Assert.Empty(h.Step(A));
        Assert.Empty(h.Hold(A, 500));
        h.WindowActive = true;
        Assert.Empty(PadHarness.FiredIds(h.Hold(A, 500)));
        h.Release();
        Assert.Equal(["event.01"], PadHarness.FiredIds(h.Step(A)));
    }

    [Fact]
    public void Nothing_fires_while_typing_except_in_the_dialog_layer()
    {
        var h = new PadHarness { TextEntry = true };
        Assert.Empty(h.Step(A));
        h.Release();
        h.Layer = CommandLayer.Dialog;
        Assert.Equal(["dialog.ok"], PadHarness.FiredIds(h.Step(A)));
    }

    [Fact]
    public void Nothing_fires_when_the_tag_page_is_not_current()
    {
        var h = new PadHarness { Layer = null };
        Assert.Empty(h.Step(A));
        Assert.Empty(h.Hold(A, 400));
        h.Layer = CommandLayer.Normal;
        Assert.Empty(PadHarness.FiredIds(h.Hold(A, 400)));
    }

    [Fact]
    public void Becoming_blocked_ends_a_scrub_that_is_running()
    {
        var h = new PadHarness();
        h.Step(PadHarness.Stick(leftX: 1.0));
        h.WindowActive = false;
        var results = h.Step(PadHarness.Stick(leftX: 1.0));
        Assert.Single(results, r => r is { Kind: PadDispatchKind.Ended, Command.Id: "scrub.forward" });
        Assert.Empty(h.Step(PadHarness.Stick(leftX: 1.0)));
    }

    [Fact]
    public void A_layer_change_ends_a_scrub_and_the_stick_that_is_still_held_does_not_move_the_cursor_until_pushed_again()
    {
        var h = new PadHarness();
        h.Step(PadHarness.Stick(leftX: 1.0));
        h.Layer = CommandLayer.MiniPitch;
        var results = h.Step(PadHarness.Stick(leftX: 1.0));
        Assert.Single(results, r => r is { Kind: PadDispatchKind.Ended, Command.Id: "scrub.forward" });
        Assert.Empty(PadHarness.FiredIds(h.Hold(PadHarness.Stick(leftX: 1.0), 100)));
        h.Release();
        Assert.Equal(["location.move.right"], PadHarness.FiredIds(h.Step(PadHarness.Stick(leftX: 1.0))));
    }

    [Fact]
    public void Results_carry_the_time_of_the_reading_that_caused_them()
    {
        var h = new PadHarness();
        h.Step(GamepadState.Neutral, 5);
        var result = Assert.Single(h.Step(A, 7));
        Assert.Equal(h.Ms, result.TimestampMs);
        Assert.Equal(h.Ms * 10_000, result.TimestampTicks);
    }

    [Fact]
    public void Registry_marks_scrub_and_slow_motion_as_pressure_and_nothing_else()
    {
        var pressure = CommandRegistry.CreateDefault().Commands.Where(c => c.PadPressure).Select(c => c.Id).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["present.scrub.back", "present.scrub.forward", "scrub.back", "scrub.forward", "speed.slow"], pressure);
    }

    // ---------- R1 S2-1: no direction flapping near a diagonal ----------

    [Fact]
    public void A_stick_jittering_across_the_diagonal_keeps_its_direction_and_fires_once()
    {
        var h = new PadHarness();
        var results = new List<PadDispatchResult>();
        for (var i = 0; i < 60; i++)
        {
            results.AddRange(h.Step(i % 2 == 0 ? PadHarness.Stick(rightX: 0.70, rightY: 0.72) : PadHarness.Stick(rightX: 0.72, rightY: 0.70)));
        }

        Assert.Single(results, r => r.Kind == PadDispatchKind.Fired);
        Assert.DoesNotContain(results, r => r.Kind == PadDispatchKind.Ended);
    }

    [Fact]
    public void A_scrub_stick_jittering_across_the_diagonal_keeps_scrubbing_without_restarting()
    {
        var h = new PadHarness();
        var results = new List<PadDispatchResult>();
        for (var i = 0; i < 60; i++)
        {
            results.AddRange(h.Step(i % 2 == 0 ? PadHarness.Stick(leftX: 0.80, leftY: 0.82) : PadHarness.Stick(leftX: 0.82, leftY: 0.80)));
        }

        // Left stick up has no command in the Normal layer, right has scrub.forward: whichever it settled on, it never ended and never changed.
        Assert.DoesNotContain(results, r => r.Kind == PadDispatchKind.Ended);
        Assert.True(results.Select(r => r.Command.Id).Distinct().Count() <= 1);
    }

    [Fact]
    public void A_clear_change_of_direction_still_switches()
    {
        var h = new PadHarness();
        h.Step(PadHarness.Stick(rightX: 0.7, rightY: 0.5));
        var switched = h.Step(PadHarness.Stick(rightX: 0.5, rightY: 0.7)); // up is 0.20 stronger than right: a real change
        Assert.Contains(switched, r => r.Kind == PadDispatchKind.Fired);
        var right = h.Step(PadHarness.Stick(rightX: 0.9, rightY: 0.1));
        Assert.Contains(right, r => r.Kind == PadDispatchKind.Fired);
    }
}
