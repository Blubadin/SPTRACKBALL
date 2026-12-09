using System.Diagnostics;
using System.Windows.Input;
using Sptb.Desktop.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Pages;
using Sptb.Domain;
using Sptb.Input;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests;

/// <summary>T09: tagging with an Xbox / XInput pad through the same commands as the keyboard (fake pad, real Tag view model).</summary>
public sealed class GamepadTaggingTests(ITestOutputHelper output)
{
    /// <summary>A Tag page with a pad service in front of it. Nothing here touches the real controller.</summary>
    internal sealed class PadRig : IDisposable
    {
        private readonly TagPageViewModelTests.TagRig _rig;
        private long _ms = 10_000;

        private PadRig(TagPageViewModelTests.TagRig rig)
        {
            _rig = rig;
            Service = new GamepadInputService(rig.Vm, () => TagPageCurrent, () => WindowActive, () => TextEntry);
        }

        public TagPageViewModelTests.TagRig Rig => _rig;

        public TagPageViewModel Vm => _rig.Vm;

        public GamepadInputService Service { get; }

        public bool TagPageCurrent { get; set; } = true;

        public bool WindowActive { get; set; } = true;

        public bool TextEntry { get; set; }

        public static async Task<PadRig> CreateAsync(TemplateLevel? level = null, bool connect = true)
        {
            var rig = await TagPageViewModelTests.TagRig.CreateAsync();
            if (level is { } l) rig.Vm.SelectedTemplate = rig.Vm.Templates.Single(t => t.Level == l);
            var pad = new PadRig(rig);
            if (connect) pad.Send(GamepadState.Neutral);
            return pad;
        }

        public void Send(GamepadState state, long advanceMs = 8)
        {
            _ms += advanceMs;
            Service.Process(new GamepadSnapshot(state, _ms, Stopwatch.GetTimestamp()));
        }

        public void Hold(GamepadState state, long durationMs)
        {
            for (long t = 0; t < durationMs; t += 8) Send(state);
        }

        /// <summary>Like <see cref="Hold"/> but lets the UI thread run between readings, as it does with the real pad (the player answers a step between two readings).</summary>
        public async Task HoldAsync(GamepadState state, long durationMs)
        {
            for (long t = 0; t < durationMs; t += 8)
            {
                Send(state);
                await Task.Delay(8);
            }
        }

        /// <summary>Waits until the picture shows a frame that satisfies <paramref name="condition"/> (or 3 seconds pass) and returns it.</summary>
        public async Task<long> WaitFrameAsync(Func<long, bool> condition)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000 && !condition(Rig.Video.PresentedFrame)) await Task.Delay(10);
            return Rig.Video.PresentedFrame;
        }

        /// <summary>Presses a pad binding like a person: holds first, then the control, then lets go of the control and the holds.</summary>
        public void Tap(PadChord chord, long holdMs = 24)
        {
            var held = HoldButtons(chord.Hold, out var steps);
            foreach (var step in steps) Send(GamepadState.Neutral with { Buttons = step }, 16);
            var pressed = Apply(chord.Control, held);
            Send(pressed, 16);
            if (holdMs > 0) Hold(pressed, holdMs);
            Send(GamepadState.Neutral with { Buttons = held }, 16);
            foreach (var step in steps.AsEnumerable().Reverse().Skip(1)) Send(GamepadState.Neutral with { Buttons = step }, 16);
            Send(GamepadState.Neutral, 16);
        }

        public void TapCommand(string commandId) => Tap(Vm.Registry.Get(commandId).Pad!.Value);

        public static GamepadButtons HoldButtons(PadHold hold, out List<GamepadButtons> steps)
        {
            steps = [];
            var held = GamepadButtons.None;
            if (hold.HasFlag(PadHold.LeftBumper)) { held |= GamepadButtons.LeftBumper; steps.Add(held); }
            if (hold.HasFlag(PadHold.View)) { held |= GamepadButtons.View; steps.Add(held); }
            if (hold.HasFlag(PadHold.Menu)) { held |= GamepadButtons.Menu; steps.Add(held); }
            return held;
        }

        public static GamepadState Apply(PadControl control, GamepadButtons held)
        {
            var state = GamepadState.Neutral with { Buttons = held };
            return control switch
            {
                PadControl.A => state with { Buttons = held | GamepadButtons.A },
                PadControl.B => state with { Buttons = held | GamepadButtons.B },
                PadControl.X => state with { Buttons = held | GamepadButtons.X },
                PadControl.Y => state with { Buttons = held | GamepadButtons.Y },
                PadControl.RightBumper => state with { Buttons = held | GamepadButtons.RightBumper },
                PadControl.DPadUp => state with { Buttons = held | GamepadButtons.DPadUp },
                PadControl.DPadDown => state with { Buttons = held | GamepadButtons.DPadDown },
                PadControl.DPadLeft => state with { Buttons = held | GamepadButtons.DPadLeft },
                PadControl.DPadRight => state with { Buttons = held | GamepadButtons.DPadRight },
                PadControl.LeftStickPress => state with { Buttons = held | GamepadButtons.LeftStickPress },
                PadControl.RightStickPress => state with { Buttons = held | GamepadButtons.RightStickPress },
                PadControl.LeftTrigger => state with { LeftTrigger = 1.0 },
                PadControl.RightTrigger => state with { RightTrigger = 1.0 },
                PadControl.LeftStickLeft => state with { LeftX = -1.0 },
                PadControl.LeftStickRight => state with { LeftX = 1.0 },
                PadControl.LeftStickUp => state with { LeftY = 1.0 },
                PadControl.LeftStickDown => state with { LeftY = -1.0 },
                PadControl.RightStickLeft => state with { RightX = -1.0 },
                PadControl.RightStickRight => state with { RightX = 1.0 },
                PadControl.RightStickUp => state with { RightY = 1.0 },
                PadControl.RightStickDown => state with { RightY = -1.0 },
                _ => state,
            };
        }

        /// <summary>Presses a command with the first keyboard key of the registry.</summary>
        public void KeyCommand(string commandId)
        {
            var chord = Vm.Registry.KeysOf(commandId)[0];
            var key = KeyInterop.KeyFromVirtualKey((int)chord.Key);
            var modifiers = ModifierKeys.None;
            if (chord.Modifiers.HasFlag(KeyModifiers.Shift)) modifiers |= ModifierKeys.Shift;
            if (chord.Modifiers.HasFlag(KeyModifiers.Control)) modifiers |= ModifierKeys.Control;
            Vm.HandlePreviewKeyDown(key, modifiers, isTextEntry: false, isIme: false, isRepeat: false);
            Vm.HandleKeyUp(key, modifiers);
        }

        public IReadOnlyList<Event> Events() => Rig.Project.Store!.ListEvents(Vm.ActiveMatchId!.Value);

        public void Dispose()
        {
            Service.Dispose();
            _rig.Dispose();
        }
    }

    // ---------- the 50-event script, with the pad only and with the keyboard only ----------

    /// <summary>Plays the script with one device (everything is queued; the stores write in the background) and returns how many events it tagged.</summary>
    private static int PlayScript(PadRig pad, Action<string> press)
    {
        var vm = pad.Vm;
        var rig = pad.Rig;
        Assert.Equal(20, vm.VisibleButtons.Count);
        var expected = 0;
        for (var i = 0; i < 56; i++)
        {
            switch (i % 3)
            {
                case 0: press("team.a"); break;
                case 1: press("team.b"); break;
            }

            if (i % 4 == 1) press("player.next");
            if (i % 7 == 3) press("player.prev");
            if (i % 11 == 5) press("player.clear");

            var slot = 1 + (i * 7 % 20);
            var button = vm.VisibleButtons[slot - 1];
            var frame = 200 + (i * 40);
            rig.OverridePresentedFrame = frame;
            press($"event.{slot:D2}");
            if (button.IsDuration)
            {
                rig.OverridePresentedFrame = frame + 20;
                press($"event.{slot:D2}");
            }

            expected++;

            if (button.RequiresLocation)
            {
                Assert.True(vm.IsMiniPitchOpen, $"step {i}: {button.Code} should open the mini pitch");
                for (var k = 0; k < i % 4; k++) press("location.move.right");
                for (var k = 0; k < i % 3; k++) press("location.move.down");
                press(i % 5 == 0 ? "location.skip" : "location.confirm");
            }

            if (button.Button.Outcomes.Count > 0)
            {
                Assert.True(vm.IsOutcomePickerOpen, $"step {i}: {button.Code} should open the outcome picker");
                for (var k = 0; k < 1 + (i % 3); k++) press(i % 2 == 0 ? "outcome.cycle.down" : "outcome.cycle.up");
                if (i % 9 == 0) rig.OutcomeTimer.Fire();
                else press(i % 4 == 0 ? "outcome.unknown" : "outcome.confirm");
                Assert.False(vm.IsOutcomePickerOpen);
            }
        }

        Assert.True(expected >= 50);
        return expected;
    }

    private static async Task<List<string>> CollectAsync(PadRig pad, int expected)
    {
        await pad.Vm.FlushPendingWritesAsync();
        var events = pad.Events();
        Assert.Equal(expected, events.Count);
        return [.. events.OrderBy(e => e.Span.Start).Select(e => Describe(pad, e))];
    }

    private static string Describe(PadRig pad, Event e)
    {
        var store = pad.Rig.Project.Store!;
        var team = e.TeamId.IsKnown ? store.GetTeam(e.TeamId.Value)!.Name : e.TeamId.ToString();
        var player = e.PlayerId.IsKnown
            ? store.ListTeams().SelectMany(t => store.ListPlayers(t.Id)).Single(p => p.Id == e.PlayerId.Value).DisplayName
            : e.PlayerId.ToString();
        return $"{e.Code}|{e.Span.Start}-{e.Span.End}|{team}|{player}|{e.Outcome}|{e.Location}|{e.LocationSource}|{e.TimeQuality}";
    }

    [Fact]
    public Task Fifty_events_tagged_with_the_pad_only_equal_the_same_script_on_the_keyboard_only() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync(TemplateLevel.Standard);
        using var keys = await PadRig.CreateAsync(TemplateLevel.Standard, connect: false);

        // Both scripts are played first and written in the background at the same time (the stores are separate), then compared.
        var padCount = PlayScript(pad, pad.TapCommand);
        var keyCount = PlayScript(keys, keys.KeyCommand);
        Assert.Equal(keyCount, padCount);
        var withPad = await CollectAsync(pad, padCount);
        var withKeys = await CollectAsync(keys, keyCount);

        Assert.True(withPad.Count >= 50, $"only {withPad.Count} events");
        Assert.Equal(withKeys, withPad);

        // The script really exercised every kind of field (a guard against a script that compares only UNKNOWNs).
        Assert.True(withPad.Count(l => !l.Split('|')[5].StartsWith("UNKNOWN", StringComparison.Ordinal)) >= 10, "locations");
        Assert.True(withPad.Count(l => !l.Split('|')[3].StartsWith("UNKNOWN", StringComparison.Ordinal)) >= 10, "players");
        Assert.True(withPad.Count(l => !l.Split('|')[4].StartsWith("UNKNOWN", StringComparison.Ordinal)) >= 10, "outcomes");
        Assert.Contains(withPad, l => l.Contains("|Away SC|", StringComparison.Ordinal));
        Assert.Contains(withPad, l => l.Contains("|Home FC|", StringComparison.Ordinal));
        Assert.Contains(withPad, l => l.StartsWith("ATTACK|", StringComparison.Ordinal) && l.Split('|')[1].Split('-')[0] != l.Split('|')[1].Split('-')[1]);
        output.WriteLine($"{withPad.Count} events identical; first: {withPad[0]}; last: {withPad[^1]}");
    });

    // ---------- hold buttons, no double fire ----------

    [Fact]
    public Task A_hold_button_alone_makes_no_event_and_a_held_event_button_makes_exactly_one() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        pad.Rig.OverridePresentedFrame = 120;
        foreach (var hold in new[] { GamepadButtons.LeftBumper, GamepadButtons.View, GamepadButtons.Menu })
        {
            pad.Hold(GamepadState.Neutral with { Buttons = hold }, 1000);
            pad.Send(GamepadState.Neutral);
        }

        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());

        pad.Send(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper });
        pad.Hold(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.A }, 2000);
        pad.Send(GamepadState.Neutral);
        await pad.Vm.FlushPendingWritesAsync();
        var ev = Assert.Single(pad.Events());
        Assert.Equal("BALL_WON", ev.Code);
        Assert.Equal(FrameSpan.Instant(120), ev.Span);
    });

    [Fact]
    public Task The_hold_buttons_pick_the_event_group_and_the_video_buttons_do_not_tag() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        pad.Rig.OverridePresentedFrame = 50;
        pad.TapCommand("event.06");
        pad.Rig.OverridePresentedFrame = 60;
        pad.TapCommand("event.07");
        pad.TapCommand("playback.toggle");
        pad.TapCommand("step.forward");
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Equal(["BALL_WON", "BALL_LOST"], pad.Events().OrderBy(e => e.Span.Start).Select(e => e.Code));
    });

    // ---------- unplug and replug ----------

    [Fact]
    public Task Unplugging_pauses_the_video_keeps_the_draft_and_replugging_with_a_button_held_makes_no_extra_event() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        var vm = pad.Vm;
        pad.TapCommand("team.a");
        pad.TapCommand("player.next");
        var team = vm.SelectedTeam;
        var player = vm.SelectedPlayer;
        Assert.NotNull(team.TeamId);
        Assert.NotNull(player.PlayerId);

        pad.Rig.Video.TogglePlay();
        await Sta.DrainAsync();
        Assert.True(pad.Rig.Player.IsPlaying);
        pad.Rig.OverridePresentedFrame = 100;
        pad.TapCommand("event.06");
        await vm.FlushPendingWritesAsync();
        Assert.Single(pad.Events());
        Assert.False(vm.IsGamepadDisconnected);

        // The pad is pulled out while LB+A is held.
        pad.Send(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper });
        pad.Send(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.A });
        await vm.FlushPendingWritesAsync();
        Assert.Equal(2, pad.Events().Count);
        pad.Send(GamepadState.Disconnected);
        await Sta.DrainAsync();

        Assert.True(vm.IsGamepadDisconnected);
        Assert.False(pad.Rig.Player.IsPlaying);
        Assert.Equal(team.TeamId, vm.SelectedTeam.TeamId);
        Assert.Equal(player.PlayerId, vm.SelectedPlayer.PlayerId);
        Assert.NotEqual(string.Empty, vm.GamepadBannerText);

        // Nothing happens while it is away.
        pad.Hold(GamepadState.Disconnected, 500);
        await vm.FlushPendingWritesAsync();
        Assert.Equal(2, pad.Events().Count);

        // Plugged back in with LB+A still held: no new event until released and pressed again.
        pad.Hold(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.A }, 800);
        Assert.False(vm.IsGamepadDisconnected);
        pad.Send(GamepadState.Neutral);
        await vm.FlushPendingWritesAsync();
        Assert.Equal(2, pad.Events().Count);

        pad.Rig.OverridePresentedFrame = 140;
        pad.TapCommand("event.06");
        await vm.FlushPendingWritesAsync();
        var events = pad.Events().OrderBy(e => e.Span.Start).ToList();
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal(team.TeamId, e.TeamId.Value));
        Assert.All(events, e => Assert.Equal(player.PlayerId, e.PlayerId.Value));
    });

    [Fact]
    public Task Unplugging_with_the_mini_pitch_open_keeps_it_open_and_the_event_is_not_lost() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        var vm = pad.Vm;
        pad.Rig.OverridePresentedFrame = 90;
        pad.TapCommand("event.01"); // SHOT: opens the mini pitch
        Assert.True(vm.IsMiniPitchOpen);
        pad.TapCommand("location.move.right");

        pad.Send(GamepadState.Disconnected);
        await Sta.DrainAsync();
        Assert.True(vm.IsGamepadDisconnected);
        Assert.True(vm.IsMiniPitchOpen);

        pad.Send(GamepadState.Neutral);
        Assert.False(vm.IsGamepadDisconnected);
        pad.TapCommand("location.confirm");
        await vm.FlushPendingWritesAsync();
        var ev = Assert.Single(pad.Events());
        Assert.Equal("SHOT", ev.Code);
        Assert.True(ev.Location.IsKnown);
        Assert.Equal(53.5, ev.Location.Value.X, 3);
        Assert.True(vm.IsOutcomePickerOpen);
    });

    [Fact]
    public Task The_warning_bar_text_is_in_thai_and_english_and_a_pad_that_never_connected_shows_nothing() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync(connect: false);
        Assert.False(pad.Vm.IsGamepadDisconnected);
        pad.Send(GamepadState.Disconnected);
        Assert.False(pad.Vm.IsGamepadDisconnected);

        var original = Loc.Instance.Language;
        try
        {
            pad.Send(GamepadState.Neutral);
            pad.Send(GamepadState.Disconnected);
            Assert.True(pad.Vm.IsGamepadDisconnected);
            Loc.Instance.Language = AppLanguage.English;
            var english = pad.Vm.GamepadBannerText;
            Loc.Instance.Language = AppLanguage.Thai;
            var thai = pad.Vm.GamepadBannerText;
            Assert.NotEqual(english, thai);
            Assert.Matches("[฀-๿]", thai);
            Assert.DoesNotMatch("[฀-๿]", english);
        }
        finally
        {
            Loc.Instance.Language = original;
        }

        await Task.CompletedTask;
    });

    // ---------- when the pad must stay quiet ----------

    [Fact]
    public Task Nothing_is_tagged_when_the_window_is_not_active_when_typing_or_when_the_tag_page_is_not_showing() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        pad.WindowActive = false;
        pad.TapCommand("event.06");
        pad.WindowActive = true;

        pad.TextEntry = true;
        pad.TapCommand("event.06");
        pad.TextEntry = false;

        pad.TagPageCurrent = false;
        pad.TapCommand("event.06");
        pad.TagPageCurrent = true;

        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());

        // A button held through the return to the window does not fire either.
        pad.WindowActive = false;
        pad.Send(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper });
        pad.Hold(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.A }, 300);
        pad.WindowActive = true;
        pad.Hold(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.A }, 300);
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());
    });

    [Fact]
    public Task In_a_dialog_the_pad_confirms_cancels_and_moves_but_never_tags() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        var vm = pad.Vm;
        var moves = new List<FocusNavigationDirection>();
        vm.DialogMoveRequested += moves.Add;

        vm.OpenKeyBindingsCommand.Execute(null);
        Assert.True(vm.IsModalDialogOpen);
        pad.TapCommand("event.06");
        pad.TapCommand("dialog.move.down");
        pad.TapCommand("dialog.move.up");
        pad.TapCommand("dialog.move.left");
        pad.TapCommand("dialog.move.right");
        Assert.Equal([FocusNavigationDirection.Down, FocusNavigationDirection.Up, FocusNavigationDirection.Left, FocusNavigationDirection.Right], moves);
        Assert.True(vm.IsModalDialogOpen);

        pad.TextEntry = true; // the dialog layer works while a text box has the keyboard (a pad cannot type)
        pad.TapCommand("dialog.cancel");
        pad.TextEntry = false;
        Assert.False(vm.IsModalDialogOpen);

        vm.OpenKeyBindingsCommand.Execute(null);
        pad.TapCommand("dialog.ok");
        Assert.False(vm.IsModalDialogOpen);
        await vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());
    });

    // ---------- scrub and slow motion ----------

    [Fact]
    public Task The_left_stick_scrubs_with_the_push_and_stops_when_released() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        await pad.Rig.Video.GoToFrameAsync(300);
        await pad.WaitFrameAsync(f => f == 300);

        await pad.HoldAsync(GamepadState.Neutral with { LeftX = 1.0 }, 500);
        pad.Send(GamepadState.Neutral);
        var forward = await pad.WaitFrameAsync(f => f >= 335);
        await Task.Delay(100);
        forward = pad.Rig.Video.PresentedFrame;
        output.WriteLine($"full push 500 ms: 300 -> {forward}");
        Assert.InRange(forward, 335, 365); // 4x of 25 fps for half a second is about 50 frames

        await pad.HoldAsync(GamepadState.Neutral, 300);
        Assert.Equal(forward, pad.Rig.Video.PresentedFrame);

        await pad.HoldAsync(GamepadState.Neutral with { LeftX = -0.4 }, 1000);
        pad.Send(GamepadState.Neutral);
        await Task.Delay(150);
        var back = pad.Rig.Video.PresentedFrame;
        output.WriteLine($"light push back 1000 ms: {forward} -> {back}");
        Assert.InRange(forward - back, 8, 40);
    });

    [Fact]
    public Task The_left_trigger_slows_the_video_by_pressure_and_gives_the_speed_back_on_release() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        var video = pad.Rig.Video;
        Assert.Equal(1.0, video.SelectedSpeed.Value);

        pad.Send(GamepadState.Neutral with { LeftTrigger = 0.55 });
        Assert.Equal(1.0, video.SelectedSpeed.Value); // just past the press point: nearly normal speed (R1 nit: the whole range is reachable)
        pad.Send(GamepadState.Neutral with { LeftTrigger = 0.75 });
        Assert.Equal(0.5, video.SelectedSpeed.Value);
        pad.Send(GamepadState.Neutral with { LeftTrigger = 1.0 });
        Assert.Equal(0.25, video.SelectedSpeed.Value);
        pad.Send(GamepadState.Neutral);
        Assert.Equal(1.0, video.SelectedSpeed.Value);

        video.SelectedSpeed = video.Speeds.Single(s => s.Value == 1.5);
        pad.Send(GamepadState.Neutral with { LeftTrigger = 1.0 });
        Assert.Equal(0.25, video.SelectedSpeed.Value);
        pad.Send(GamepadState.Neutral);
        Assert.Equal(1.5, video.SelectedSpeed.Value);
        await Task.CompletedTask;
    });

    [Fact]
    public Task The_right_stick_steps_frames_and_changes_speed_and_the_right_trigger_plays_and_pauses() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        var video = pad.Rig.Video;
        await video.GoToFrameAsync(100);
        await pad.WaitFrameAsync(f => f == 100);

        pad.TapCommand("step.forward");
        Assert.Equal(101, await pad.WaitFrameAsync(f => f == 101));
        pad.TapCommand("step.back");
        Assert.Equal(100, await pad.WaitFrameAsync(f => f == 100));

        pad.TapCommand("speed.fast");
        Assert.Equal(1.5, video.SelectedSpeed.Value);
        pad.TapCommand("speed.normal");
        Assert.Equal(1.0, video.SelectedSpeed.Value);

        pad.TapCommand("playback.toggle");
        await Sta.DrainAsync();
        Assert.True(pad.Rig.Player.IsPlaying);
        pad.TapCommand("playback.toggle");
        await Sta.DrainAsync();
        Assert.False(pad.Rig.Player.IsPlaying);

        pad.TapCommand("seek.forward5");
        Assert.Equal(225, await pad.WaitFrameAsync(f => f == 225)); // 5 s at 25 fps
    });

    [Fact]
    public Task Undo_and_redo_from_the_pad_work_like_the_keyboard() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        pad.Rig.OverridePresentedFrame = 70;
        pad.TapCommand("event.06");
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Single(pad.Events());
        pad.TapCommand("undo");
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());
        pad.TapCommand("redo");
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Single(pad.Events());
    });

    [Fact]
    public Task The_drawer_and_the_button_map_open_from_the_pad() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        Assert.False(pad.Vm.IsKeyMapOverlayOpen);
        pad.TapCommand("overlay.toggle");
        Assert.True(pad.Vm.IsKeyMapOverlayOpen);
        pad.TapCommand("overlay.toggle");
        Assert.False(pad.Vm.IsKeyMapOverlayOpen);
        Assert.False(pad.Vm.IsRecentDrawerOpen);
        pad.TapCommand("events.list");
        Assert.True(pad.Vm.IsRecentDrawerOpen);
        await Task.CompletedTask;
    });

    // ---------- the on-screen pad map (spec section 7) ----------

    [Fact]
    public Task The_pad_map_names_the_events_of_each_hold_group_in_the_current_language_and_follows_the_held_button() => Sta.RunAsync(async () =>
    {
        var original = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            using var pad = await PadRig.CreateAsync(); // Basic: 8 buttons
            pad.Vm.IsKeyMapOverlayOpen = true;
            var cells = pad.Vm.PadMapCells;
            Assert.Equal(4, cells.Count(c => c.IsHeader));
            Assert.Equal(20, cells.Count(c => !c.IsHeader));

            var byControl = cells.Where(c => !c.IsHeader).ToDictionary(c => c.ControlText, c => c.EventText, StringComparer.Ordinal);
            Assert.Equal("Shot", byControl["A"]);
            Assert.Equal("Corner", byControl["B"]);
            Assert.Equal("Ball won", byControl["LB+A"]);
            Assert.Equal("Attack", byControl["LB+X"]);
            Assert.Equal("—", byControl["LB+Y"]); // slot 9 does not exist on the Basic page
            Assert.Equal("—", byControl["View+A"]);
            Assert.Equal("—", byControl["Menu+RB"]);
            Assert.All(cells.Where(c => !c.IsHeader), c => Assert.Equal(c.GroupIndex == 0, c.IsActive));

            pad.Send(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper });
            Assert.Equal(PadHold.LeftBumper, pad.Vm.ActivePadHold);
            Assert.All(cells, c => Assert.Equal(c.GroupIndex == 1, c.IsActive));
            pad.Send(GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.Menu });
            Assert.All(cells, c => Assert.False(c.IsActive)); // no group for two hold buttons
            pad.Send(GamepadState.Neutral);
            Assert.All(cells.Where(c => !c.IsHeader), c => Assert.Equal(c.GroupIndex == 0, c.IsActive));

            Loc.Instance.Language = AppLanguage.Thai;
            var thai = pad.Vm.PadMapCells.Where(c => !c.IsHeader).ToDictionary(c => c.ControlText, c => c.EventText, StringComparer.Ordinal);
            Assert.Equal("ยิง", thai["A"]);
            Assert.Equal("แย่งบอลได้", thai["LB+A"]);

            pad.Vm.SelectedTemplate = pad.Vm.Templates.Single(t => t.Level == TemplateLevel.Standard);
            var standard = pad.Vm.PadMapCells.Where(c => !c.IsHeader).ToDictionary(c => c.ControlText, c => c.EventText, StringComparer.Ordinal);
            Assert.DoesNotContain("—", standard.Values);
            Assert.Equal("ส่ง", standard["LB+Y"]);
            Assert.Equal("เลี้ยงผ่าน", standard["View+A"]);
        }
        finally
        {
            Loc.Instance.Language = original;
        }
    });

    // ---------- R1 ----------

    [Fact]
    public Task S1_1_the_pad_tags_nothing_once_the_shutdown_flush_has_started() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        pad.Rig.OverridePresentedFrame = 80;
        pad.TapCommand("event.06");
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Single(pad.Events());

        var failure = await pad.Vm.PrepareForShutdownAsync();
        Assert.Null(failure);
        pad.Rig.OverridePresentedFrame = 120;
        pad.TapCommand("event.06");
        pad.TapCommand("event.01"); // SHOT would open the mini pitch and the picker
        Assert.False(pad.Vm.IsMiniPitchOpen);
        Assert.False(pad.Vm.IsOutcomePickerOpen);
        Assert.False(pad.Vm.HasPendingWork);
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Single(pad.Events());
    });

    [Fact]
    public Task S1_1_a_disabled_or_inactive_window_does_not_allow_pad_input() => Sta.RunAsync(async () =>
    {
        var window = new System.Windows.Window { IsEnabled = false, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 100, Height = 100 };
        try
        {
            window.Show();
            await Sta.DrainAsync();
            Assert.False(GamepadInputService.WindowAllowsInput(window)); // disabled, whether or not it is active
            window.IsEnabled = true;
            if (!window.IsActive) Assert.False(GamepadInputService.WindowAllowsInput(window)); // not active
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task The_pad_losing_the_tag_page_does_not_pause_the_video_when_another_page_is_shown() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        pad.Rig.Video.TogglePlay();
        await Sta.DrainAsync();
        Assert.True(pad.Rig.Player.IsPlaying);
        pad.TagPageCurrent = false;
        pad.Send(GamepadState.Disconnected);
        await Sta.DrainAsync();
        Assert.True(pad.Rig.Player.IsPlaying); // the video of another page is not ours to pause
        Assert.True(pad.Vm.IsGamepadDisconnected); // but the bar waits for the person on the Tag page
    });

    [Fact]
    public Task Ending_a_slow_motion_or_scrub_still_gets_through_while_a_key_is_being_captured() => Sta.RunAsync(async () =>
    {
        using var pad = await PadRig.CreateAsync();
        var video = pad.Rig.Video;
        pad.Send(GamepadState.Neutral with { LeftTrigger = 1.0 });
        Assert.Equal(0.25, video.SelectedSpeed.Value);

        pad.Vm.OpenKeyBindingsCommand.Execute(null);
        var dialog = pad.Vm.KeyRebindDialog!;
        dialog.SelectedCommand = dialog.Commands[0];
        dialog.BeginCapture();
        Assert.True(dialog.IsCapturingKey);

        pad.Send(GamepadState.Neutral);
        Assert.Equal(1.0, video.SelectedSpeed.Value); // the trigger was let go: speed back, not stuck at 0.25
        await Task.CompletedTask;
    });

    // ---------- settings ----------

    [Fact]
    public void Pad_settings_round_trip_and_a_missing_or_wrong_file_gives_the_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sptb-t09-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "pad.json");
            var store = new PadSettingsStore(path);
            Assert.Equal(PadSettings.Default, store.Load());

            var custom = new PadSettings(Deadzone: 0.2, Activation: 0.4, StickHysteresis: 0.05, TriggerPress: 0.6, TriggerRelease: 0.25);
            store.Save(custom);
            Assert.Equal(custom, new PadSettingsStore(path).Load());

            File.WriteAllText(path, "{ not json");
            Assert.Equal(PadSettings.Default, store.Load());
            File.WriteAllText(path, "{\"Deadzone\":0.9,\"Activation\":0.1}");
            Assert.Equal(PadSettings.Default, store.Load());
            Assert.EndsWith("pad.json", PadSettingsStore.DefaultPath, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
