using System.Diagnostics;
using Sptb.Desktop.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Pages;
using Sptb.Domain;
using Sptb.Input;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T34: two gamepads at once, the gamepad settings (remap, conflicts, bad files) and the Present gamepad layer. Fake pads and the real view models; nothing touches a real controller.</summary>
public sealed class TwoPadTests
{
    private static readonly PadChord FreeChord = new(PadHold.LeftBumper, PadControl.LeftStickPress);

    /// <summary>A Tag page (and optionally a Present page) with a pad service in front of it that has two fake pads.</summary>
    internal sealed class TwoPadRig : IDisposable
    {
        private readonly TagPageViewModelTests.TagRig _rig;
        private long _ms = 10_000;

        private TwoPadRig(TagPageViewModelTests.TagRig rig, Sptb.Desktop.Present.PresentPageViewModel? present)
        {
            _rig = rig;
            Service = new GamepadInputService(rig.Vm, () => TagPageCurrent, () => WindowActive, () => false, null, present, () => PresentPageCurrent);
        }

        public TagPageViewModel Vm => _rig.Vm;

        public TagPageViewModelTests.TagRig Rig => _rig;

        public GamepadInputService Service { get; }

        public bool TagPageCurrent { get; set; } = true;

        public bool PresentPageCurrent { get; set; }

        public bool WindowActive { get; set; } = true;

        public Guid HomeId => Vm.TeamOptions.First(t => t.IsHome).TeamId!.Value;

        public Guid AwayId => Vm.TeamOptions.First(t => t.IsAway).TeamId!.Value;

        public static async Task<TwoPadRig> CreateAsync(bool connectFirst = true, bool connectSecond = true, Sptb.Desktop.Present.PresentPageViewModel? present = null)
        {
            var rig = await TagPageViewModelTests.TagRig.CreateAsync();
            var pad = new TwoPadRig(rig, present);
            if (connectFirst) pad.Send(0, GamepadState.Neutral);
            if (connectSecond) pad.Send(1, GamepadState.Neutral);
            return pad;
        }

        public void Send(int lane, GamepadState state, long advanceMs = 8)
        {
            _ms += advanceMs;
            Service.Process(lane, new GamepadSnapshot(state, _ms, Stopwatch.GetTimestamp()));
        }

        public void Hold(int lane, GamepadState state, long durationMs)
        {
            for (long t = 0; t < durationMs; t += 8) Send(lane, state);
        }

        /// <summary>The readings of a person pressing a binding: holds first, then the control, then letting go.</summary>
        public static List<GamepadState> BuildTap(PadChord chord)
        {
            var steps = new List<GamepadState>();
            var held = GamepadTaggingTests.PadRig.HoldButtons(chord.Hold, out var holdSteps);
            steps.AddRange(holdSteps.Select(s => GamepadState.Neutral with { Buttons = s }));
            var pressed = GamepadTaggingTests.PadRig.Apply(chord.Control, held);
            steps.Add(pressed);
            steps.Add(pressed);
            steps.Add(pressed);
            steps.Add(GamepadState.Neutral with { Buttons = held });
            steps.Add(GamepadState.Neutral);
            return steps;
        }

        public void Tap(int lane, PadChord chord)
        {
            foreach (var state in BuildTap(chord)) Send(lane, state, 16);
        }

        public void TapCommand(int lane, string id) => Tap(lane, Vm.Registry.PadOf(id)!.Value);

        /// <summary>Both pads press at the very same moments (the readings of the two pads are interleaved one by one).</summary>
        public void TapTogether(PadChord first, PadChord second)
        {
            var a = BuildTap(first);
            var b = BuildTap(second);
            for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
            {
                Send(0, i < a.Count ? a[i] : GamepadState.Neutral, 16);
                Send(1, i < b.Count ? b[i] : GamepadState.Neutral, 16);
            }
        }

        public IReadOnlyList<Event> Events() => Rig.Project.Store!.ListEvents(Vm.ActiveMatchId!.Value);

        public void Dispose()
        {
            Service.Dispose();
            _rig.Dispose();
        }
    }

    private static async Task<T> InEnglishAsync<T>(Func<Task<T>> body)
    {
        var original = Loc.Instance.Language;
        Loc.Instance.Language = AppLanguage.English;
        try
        {
            return await body();
        }
        finally
        {
            Loc.Instance.Language = original;
        }
    }

    // ---------- two pads tag their own teams ----------

    [Fact]
    public Task Twenty_alternating_events_from_two_pads_each_get_the_team_of_their_pad() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        Assert.True(pad.Vm.IsMultiPad);
        for (var i = 0; i < 20; i++)
        {
            pad.Rig.OverridePresentedFrame = 100 + (i * 10);
            pad.TapCommand(i % 2, i % 4 < 2 ? "event.06" : "event.07");
        }

        await pad.Vm.FlushPendingWritesAsync();
        var events = pad.Events().OrderBy(e => e.Span.Start).ToList();
        Assert.Equal(20, events.Count);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(100 + (i * 10), events[i].Span.Start);
            Assert.Equal(i % 2 == 0 ? pad.HomeId : pad.AwayId, events[i].TeamId.Value);
        }
    });

    [Fact]
    public Task Presses_at_the_same_moment_neither_fire_twice_nor_get_lost() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        var chord = pad.Vm.Registry.PadOf("event.06")!.Value;
        for (var round = 0; round < 10; round++)
        {
            pad.Rig.OverridePresentedFrame = 200 + (round * 20);
            pad.TapTogether(chord, chord);
        }

        await pad.Vm.FlushPendingWritesAsync();
        var events = pad.Events();
        Assert.Equal(20, events.Count);
        Assert.Equal(10, events.Count(e => e.TeamId.Value == pad.HomeId));
        Assert.Equal(10, events.Count(e => e.TeamId.Value == pad.AwayId));
        foreach (var group in events.GroupBy(e => e.Span.Start)) Assert.Equal(2, group.Count());
    });

    [Fact]
    public Task Each_pad_has_its_own_draft_player_and_cannot_change_its_team() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        pad.TapCommand(0, "player.next");
        pad.TapCommand(0, "player.next");
        pad.TapCommand(1, "player.next");
        pad.TapCommand(0, "team.b"); // fixed while two pads are connected

        pad.Rig.OverridePresentedFrame = 120;
        pad.TapCommand(0, "event.06");
        pad.Rig.OverridePresentedFrame = 140;
        pad.TapCommand(1, "event.06");
        await pad.Vm.FlushPendingWritesAsync();
        var events = pad.Events().OrderBy(e => e.Span.Start).ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal(pad.HomeId, events[0].TeamId.Value);
        Assert.Equal(pad.AwayId, events[1].TeamId.Value);
        Assert.True(events[0].PlayerId.IsKnown);
        Assert.True(events[1].PlayerId.IsKnown);
        var store = pad.Rig.Project.Store!;
        Assert.Contains(store.ListPlayers(pad.HomeId), p => p.Id == events[0].PlayerId.Value);
        Assert.Contains(store.ListPlayers(pad.AwayId), p => p.Id == events[1].PlayerId.Value);
        Assert.Equal(store.ListPlayers(pad.HomeId)[1].Id, events[0].PlayerId.Value); // pad 1 pressed next twice
        Assert.Equal(store.ListPlayers(pad.AwayId)[0].Id, events[1].PlayerId.Value); // pad 2 pressed it once
    });

    [Fact]
    public Task Swapping_the_teams_in_the_settings_makes_pad_one_tag_the_away_team() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        pad.Vm.OpenPadSettingsCommand.Execute(null);
        pad.Vm.PadSettingsDialog!.SwapTeamsCommand.Execute(null);
        pad.Vm.PadSettingsDialog.CloseCommand.Execute(null);
        Assert.True(pad.Vm.PadTeamSwap);

        pad.Rig.OverridePresentedFrame = 100;
        pad.TapCommand(0, "event.06");
        pad.Rig.OverridePresentedFrame = 120;
        pad.TapCommand(1, "event.06");
        await pad.Vm.FlushPendingWritesAsync();
        var events = pad.Events().OrderBy(e => e.Span.Start).ToList();
        Assert.Equal(pad.AwayId, events[0].TeamId.Value);
        Assert.Equal(pad.HomeId, events[1].TeamId.Value);
    });

    [Fact]
    public Task One_pad_alone_works_as_in_t09_with_the_page_draft_and_a_second_pad_joining_or_leaving_hands_the_draft_over() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync(connectSecond: false);
        Assert.False(pad.Vm.IsMultiPad);
        pad.TapCommand(0, "team.b");
        pad.TapCommand(0, "player.next");
        Assert.Equal(pad.AwayId, pad.Vm.SelectedTeam.TeamId);
        var player = pad.Vm.SelectedPlayer.PlayerId;
        Assert.NotNull(player);
        pad.Rig.OverridePresentedFrame = 90;
        pad.TapCommand(0, "event.06");

        pad.Send(1, GamepadState.Neutral); // pad 2 plugs in: pad 1 is the home pad now
        Assert.True(pad.Vm.IsMultiPad);
        pad.Rig.OverridePresentedFrame = 110;
        pad.TapCommand(0, "event.06");
        pad.Rig.OverridePresentedFrame = 130;
        pad.TapCommand(1, "event.06");
        pad.Send(1, GamepadState.Disconnected); // and pad 2 leaves again: pad 1 carries on with its own team
        pad.Rig.OverridePresentedFrame = 150;
        pad.TapCommand(0, "event.06");
        await pad.Vm.FlushPendingWritesAsync();

        var events = pad.Events().OrderBy(e => e.Span.Start).ToList();
        Assert.Equal([pad.AwayId, pad.HomeId, pad.AwayId, pad.HomeId], events.Select(e => e.TeamId.Value));
        Assert.Equal(player, events[0].PlayerId.Value);
        Assert.False(events[1].PlayerId.IsKnown);
        Assert.Equal(pad.HomeId, pad.Vm.SelectedTeam.TeamId);
    });

    // ---------- the layer belongs to the pad that opened it ----------

    [Fact]
    public Task While_pad_one_has_the_mini_pitch_or_outcome_picker_open_pad_two_presses_do_nothing_to_it() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        var vm = pad.Vm;
        pad.Rig.OverridePresentedFrame = 90;
        pad.TapCommand(0, "event.01"); // SHOT: mini pitch, then the outcome picker
        Assert.True(vm.IsMiniPitchOpen);

        pad.TapCommand(1, "location.move.right");
        pad.TapCommand(1, "location.confirm");
        pad.TapCommand(1, "location.skip");
        Assert.True(vm.IsMiniPitchOpen);

        pad.TapCommand(0, "location.confirm");
        Assert.False(vm.IsMiniPitchOpen);
        Assert.True(vm.IsOutcomePickerOpen);
        pad.TapCommand(1, "outcome.cycle.down");
        pad.TapCommand(1, "outcome.confirm");
        pad.TapCommand(1, "outcome.unknown");
        pad.TapCommand(1, "event.06");
        Assert.True(vm.IsOutcomePickerOpen);

        pad.TapCommand(0, "outcome.confirm");
        Assert.False(vm.IsOutcomePickerOpen);
        await vm.FlushPendingWritesAsync();
        var ev = Assert.Single(pad.Events());
        Assert.Equal("SHOT", ev.Code);
        Assert.Equal(pad.HomeId, ev.TeamId.Value);

        // The picker is closed: the other pad tags again.
        pad.Rig.OverridePresentedFrame = 150;
        pad.TapCommand(1, "event.06");
        await vm.FlushPendingWritesAsync();
        Assert.Equal(2, pad.Events().Count);
    });

    [Fact]
    public Task When_the_pad_that_owns_the_layer_is_lost_the_other_pad_can_finish_it() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        pad.Rig.OverridePresentedFrame = 90;
        pad.TapCommand(0, "event.01");
        Assert.True(pad.Vm.IsMiniPitchOpen);
        pad.Send(0, GamepadState.Disconnected);
        await Sta.DrainAsync();
        Assert.True(pad.Vm.IsMiniPitchOpen);

        pad.TapCommand(1, "location.skip");
        Assert.False(pad.Vm.IsMiniPitchOpen);
    });

    // ---------- unplug and replug one pad ----------

    [Fact]
    public Task Losing_one_pad_names_it_keeps_the_video_going_and_replugging_fires_nothing_extra() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        await InEnglishAsync(async () =>
        {
            pad.Rig.Video.TogglePlay();
            await Sta.DrainAsync();
            Assert.True(pad.Rig.Player.IsPlaying);

            // Pad 2 is pulled out with LB+A held.
            pad.Send(1, GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper });
            pad.Rig.OverridePresentedFrame = 100;
            pad.Send(1, GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.A });
            await pad.Vm.FlushPendingWritesAsync();
            Assert.Single(pad.Events());
            pad.Send(1, GamepadState.Disconnected);
            await Sta.DrainAsync();

            Assert.True(pad.Vm.IsGamepadDisconnected);
            Assert.True(pad.Rig.Player.IsPlaying); // pad 1 is still there
            Assert.Contains("Gamepad 2", pad.Vm.GamepadBannerText, StringComparison.Ordinal);
            Assert.DoesNotContain("Gamepad 1", pad.Vm.GamepadBannerText, StringComparison.Ordinal);
            Assert.Contains("Away SC", pad.Vm.GamepadBannerText, StringComparison.Ordinal);
            Assert.False(pad.Vm.IsMultiPad);

            // Pad 1 still tags while pad 2 is away.
            pad.Rig.OverridePresentedFrame = 130;
            pad.TapCommand(0, "event.06");
            await pad.Vm.FlushPendingWritesAsync();
            Assert.Equal(2, pad.Events().Count);

            // Pad 2 is back with LB+A still held: nothing new until it is released and pressed again.
            pad.Hold(1, GamepadState.Neutral with { Buttons = GamepadButtons.LeftBumper | GamepadButtons.A }, 600);
            Assert.False(pad.Vm.IsGamepadDisconnected);
            pad.Send(1, GamepadState.Neutral);
            await pad.Vm.FlushPendingWritesAsync();
            Assert.Equal(2, pad.Events().Count);
            Assert.True(pad.Vm.IsMultiPad);

            // Both lost: the video pauses and the bar names both.
            pad.Send(0, GamepadState.Disconnected);
            pad.Send(1, GamepadState.Disconnected);
            await Sta.DrainAsync();
            Assert.False(pad.Rig.Player.IsPlaying);
            Assert.Contains("Gamepad 1", pad.Vm.GamepadBannerText, StringComparison.Ordinal);
            Assert.Contains("Gamepad 2", pad.Vm.GamepadBannerText, StringComparison.Ordinal);
            return 0;
        });
    });

    [Fact]
    public Task The_lost_pad_bar_text_is_in_thai_and_english() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        pad.Send(1, GamepadState.Disconnected);
        var original = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var english = pad.Vm.GamepadBannerText;
            Loc.Instance.Language = AppLanguage.Thai;
            var thai = pad.Vm.GamepadBannerText;
            Assert.Matches("[฀-๿]", thai);
            Assert.DoesNotMatch("[฀-๿]", english.Replace("Away SC", string.Empty, StringComparison.Ordinal));
            Assert.Contains("2", thai, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = original;
        }

        await Task.CompletedTask;
    });

    [Fact]
    public Task A_window_that_is_not_active_or_a_hidden_tag_page_keeps_both_pads_quiet() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        pad.WindowActive = false;
        pad.TapCommand(0, "event.06");
        pad.TapCommand(1, "event.06");
        pad.WindowActive = true;
        pad.TagPageCurrent = false;
        pad.TapCommand(0, "event.06");
        pad.TapCommand(1, "event.06");
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());
    });

    // ---------- the settings: remap, conflicts, bad files ----------

    private sealed class TempPadFile : IDisposable
    {
        public TempPadFile()
        {
            Folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sptb-t34-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            FilePath = System.IO.Path.Combine(Folder, "pad.json");
        }

        public string Folder { get; }

        public string FilePath { get; }

        public PadSettingsStore Store() => new(FilePath);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp folder is harmless.
            }
        }
    }

    private static void Configure(TagPageViewModel vm, TempPadFile file)
    {
        var store = file.Store();
        vm.ConfigurePad(store, store.LoadConfig());
    }

    private static void Remap(TwoPadRig pad, TagPageViewModelTests.FakeTagTimer timer, string commandId, PadChord chord)
    {
        var dialog = pad.Vm.PadSettingsDialog!;
        dialog.SelectedCommand = dialog.Commands.Single(c => c.Id == commandId);
        dialog.StartCaptureCommand.Execute(null);
        Assert.True(dialog.IsCapturing);
        Assert.True(timer.IsRunning);
        pad.Tap(0, chord);
    }

    [Fact]
    public Task A_remapped_button_is_saved_used_after_reopening_and_shown_on_the_pad_map() => Sta.RunAsync(async () =>
    {
        using var file = new TempPadFile();
        PadChord oldChord;
        using (var pad = await TwoPadRig.CreateAsync())
        {
            Configure(pad.Vm, file);
            var timer = new TagPageViewModelTests.FakeTagTimer();
            pad.Vm.UsePadCaptureTimer(() => timer);
            oldChord = pad.Vm.Registry.PadOf("event.06")!.Value;
            pad.Vm.OpenPadSettingsCommand.Execute(null);
            Assert.True(pad.Vm.IsPadSettingsOpen);

            // While the dialog waits for a button, the pad does not run commands.
            Remap(pad, timer, "event.06", FreeChord);
            var dialog = pad.Vm.PadSettingsDialog!;
            Assert.False(dialog.IsCapturing);
            Assert.Equal(FreeChord, pad.Vm.Registry.PadOf("event.06"));
            Assert.True(File.Exists(file.FilePath));
            await pad.Vm.FlushPendingWritesAsync();
            Assert.Empty(pad.Events());
            dialog.CloseCommand.Execute(null);
            Assert.False(pad.Vm.IsPadSettingsOpen);

            // The map on screen reads the new layout (and not the old one).
            pad.Vm.IsKeyMapOverlayOpen = true;
            Assert.Contains(pad.Vm.PadMapCells, c => !c.IsHeader && c.ControlText == FreeChord.Label);
            Assert.Contains(FreeChord.Label, pad.Vm.KeyMapRows.Select(r => r.PadText));

            // The new binding tags; the old one no longer does.
            pad.Rig.OverridePresentedFrame = 100;
            pad.Tap(0, oldChord);
            pad.Rig.OverridePresentedFrame = 120;
            pad.Tap(0, FreeChord);
            await pad.Vm.FlushPendingWritesAsync();
            var ev = Assert.Single(pad.Events());
            Assert.Equal(120, ev.Span.Start);
        }

        using (var again = await TwoPadRig.CreateAsync())
        {
            Configure(again.Vm, file);
            Assert.Equal(FreeChord, again.Vm.Registry.PadOf("event.06"));
            again.Rig.OverridePresentedFrame = 140;
            again.Tap(1, FreeChord);
            await again.Vm.FlushPendingWritesAsync();
            Assert.Equal(again.AwayId, Assert.Single(again.Events()).TeamId.Value);
        }
    });

    [Fact]
    public Task A_button_that_another_command_in_the_same_mode_uses_is_refused_and_nothing_is_saved() => Sta.RunAsync(async () =>
    {
        using var file = new TempPadFile();
        using var pad = await TwoPadRig.CreateAsync();
        await InEnglishAsync(async () =>
        {
            Configure(pad.Vm, file);
            var timer = new TagPageViewModelTests.FakeTagTimer();
            pad.Vm.UsePadCaptureTimer(() => timer);
            var before = pad.Vm.Registry.PadOf("event.06");
            var other = pad.Vm.Registry.PadOf("event.07")!.Value;
            pad.Vm.OpenPadSettingsCommand.Execute(null);

            Remap(pad, timer, "event.06", other);
            var dialog = pad.Vm.PadSettingsDialog!;
            Assert.Equal(before, pad.Vm.Registry.PadOf("event.06"));
            Assert.Equal(other, pad.Vm.Registry.PadOf("event.07"));
            Assert.False(File.Exists(file.FilePath));
            Assert.True(dialog.HasFeedback);
            Assert.Contains(other.Label, dialog.FeedbackText, StringComparison.Ordinal);
            return 0;
        });
    });

    [Fact]
    public Task The_wait_for_a_button_ends_on_time_out_or_Esc_and_changes_nothing() => Sta.RunAsync(async () =>
    {
        using var file = new TempPadFile();
        using var pad = await TwoPadRig.CreateAsync();
        Configure(pad.Vm, file);
        var timer = new TagPageViewModelTests.FakeTagTimer();
        pad.Vm.UsePadCaptureTimer(() => timer);
        var before = pad.Vm.Registry.PadOf("event.06");
        pad.Vm.OpenPadSettingsCommand.Execute(null);
        var dialog = pad.Vm.PadSettingsDialog!;
        dialog.SelectedCommand = dialog.Commands.Single(c => c.Id == "event.06");

        dialog.StartCaptureCommand.Execute(null);
        timer.Fire();
        Assert.False(dialog.IsCapturing);

        dialog.StartCaptureCommand.Execute(null);
        pad.Vm.HandlePreviewKeyDown(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None, isTextEntry: false, isIme: false, isRepeat: false);
        Assert.False(dialog.IsCapturing);
        Assert.True(pad.Vm.IsPadSettingsOpen); // Esc stopped the wait only

        Assert.Equal(before, pad.Vm.Registry.PadOf("event.06"));
        Assert.False(File.Exists(file.FilePath));
        await Task.CompletedTask;
    });

    [Fact]
    public Task Reset_to_defaults_brings_back_the_spec_layout_and_the_file_forgets_the_change() => Sta.RunAsync(async () =>
    {
        using var file = new TempPadFile();
        using var pad = await TwoPadRig.CreateAsync();
        Configure(pad.Vm, file);
        var timer = new TagPageViewModelTests.FakeTagTimer();
        pad.Vm.UsePadCaptureTimer(() => timer);
        var before = pad.Vm.Registry.PadOf("event.06");
        pad.Vm.OpenPadSettingsCommand.Execute(null);
        Remap(pad, timer, "event.06", FreeChord);
        Assert.Equal(FreeChord, pad.Vm.Registry.PadOf("event.06"));

        pad.Vm.PadSettingsDialog!.ResetDefaultsCommand.Execute(null);
        Assert.Equal(before, pad.Vm.Registry.PadOf("event.06"));
        var reloaded = file.Store().LoadConfig();
        Assert.Equal(PadFileProblem.None, reloaded.Problem);
        Assert.Empty(reloaded.Config.Bindings);
        await Task.CompletedTask;
    });

    [Theory]
    [InlineData("{ this is not json", PadFileProblem.Unreadable)]
    [InlineData("{\"Version\": 99, \"Deadzone\": 0.3}", PadFileProblem.NewerVersion)]
    [InlineData("{\"Version\": 2, \"Deadzone\": 7.5}", PadFileProblem.Invalid)]
    [InlineData("{\"Version\": 2, \"Bindings\": {\"event.06\": \"LB+Nonsense\"}}", PadFileProblem.Invalid)]
    public Task A_bad_or_unknown_version_file_gives_the_defaults_and_a_message_and_is_backed_up(string content, PadFileProblem expected) => Sta.RunAsync(async () =>
    {
        using var file = new TempPadFile();
        await File.WriteAllTextAsync(file.FilePath, content);
        using var pad = await TwoPadRig.CreateAsync();
        var store = file.Store();
        var load = store.LoadConfig();
        Assert.Equal(expected, load.Problem);

        var before = pad.Vm.Registry.PadOf("event.06");
        pad.Vm.ConfigurePad(store, load);
        Assert.Equal(before, pad.Vm.Registry.PadOf("event.06"));
        Assert.Equal(PadSettings.Default, pad.Vm.PadSettingsInUse);
        Assert.Equal(Loc.Instance[expected == PadFileProblem.NewerVersion ? Sptb.Desktop.Resources.Strings.TagPadFileNewer : Sptb.Desktop.Resources.Strings.TagPadFileBad], pad.Vm.StatusText);

        // The first change replaces the bad file, but only after it was copied to pad.json.bak.
        var timer = new TagPageViewModelTests.FakeTagTimer();
        pad.Vm.UsePadCaptureTimer(() => timer);
        pad.Vm.OpenPadSettingsCommand.Execute(null);
        Remap(pad, timer, "event.06", FreeChord);
        Assert.Equal(content, await File.ReadAllTextAsync(file.FilePath + ".bak"));
        Assert.Equal(PadFileProblem.None, file.Store().LoadConfig().Problem);
    });

    [Fact]
    public Task A_clash_inside_a_hand_edited_file_is_refused_as_a_whole() => Sta.RunAsync(async () =>
    {
        using var file = new TempPadFile();
        await File.WriteAllTextAsync(file.FilePath, "{\"Version\": 2, \"Bindings\": {\"event.06\": \"LB+B\", \"event.07\": \"LB+B\"}}");
        using var pad = await TwoPadRig.CreateAsync();
        var before = pad.Vm.Registry.PadOf("event.06");
        var beforeOther = pad.Vm.Registry.PadOf("event.07");
        Configure(pad.Vm, file);
        Assert.Equal(before, pad.Vm.Registry.PadOf("event.06"));
        Assert.Equal(beforeOther, pad.Vm.Registry.PadOf("event.07"));
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.TagPadFileBad], pad.Vm.StatusText);
    });

    [Fact]
    public Task A_t09_file_without_a_version_still_gives_its_thresholds() => Sta.RunAsync(async () =>
    {
        using var file = new TempPadFile();
        await File.WriteAllTextAsync(file.FilePath, "{\"Deadzone\": 0.31, \"Activation\": 0.62, \"StickHysteresis\": 0.1, \"TriggerPress\": 0.7, \"TriggerRelease\": 0.5}");
        using var pad = await TwoPadRig.CreateAsync();
        var load = file.Store().LoadConfig();
        Assert.Equal(PadFileProblem.None, load.Problem);
        Assert.True(load.Migrated);
        pad.Vm.ConfigurePad(file.Store(), load);
        Assert.Equal(0.31, pad.Vm.PadSettingsInUse.Deadzone, 3);
        Assert.NotEqual(Loc.Instance[Sptb.Desktop.Resources.Strings.TagPadFileBad], pad.Vm.StatusText);
        Assert.NotEqual(Loc.Instance[Sptb.Desktop.Resources.Strings.TagPadFileNewer], pad.Vm.StatusText);
    });

    [Fact]
    public Task The_pad_drives_the_settings_dialog_and_only_the_pad_that_opened_it_closes_it() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        var timer = new TagPageViewModelTests.FakeTagTimer();
        pad.Vm.UsePadCaptureTimer(() => timer);
        pad.Vm.OpenPadSettingsCommand.Execute(null);
        var dialog = pad.Vm.PadSettingsDialog!;
        var first = dialog.SelectedCommand;

        pad.TapCommand(1, "dialog.move.down");
        Assert.NotEqual(first, dialog.SelectedCommand);
        pad.TapCommand(1, "dialog.ok"); // A: change the selected row
        Assert.True(dialog.IsCapturing);
        dialog.CancelCapture(timedOut: false);

        pad.TapCommand(0, "dialog.cancel"); // pad 2 owns the dialog now: pad 1 cannot close it
        Assert.True(pad.Vm.IsPadSettingsOpen);
        pad.TapCommand(1, "dialog.cancel");
        Assert.False(pad.Vm.IsPadSettingsOpen);
        await Task.CompletedTask;
    });

    // ---------- the Present layer ----------

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < 4000) await Task.Delay(15);
        Assert.True(condition(), "Timed out waiting for the condition.");
    }

    [Fact]
    public Task The_present_layer_picks_clips_adds_plays_and_scrubs_and_creates_no_event() => Sta.RunAsync(async () =>
    {
        using var present = await PresentRig.CreateAsync(activate: false);
        var a = present.AddEvent("SHOT", 100);
        var b = present.AddEvent("PASS", 300);
        present.NewPlaylist("List");
        await present.Vm.ActivateAsync();
        using var pad = await TwoPadRig.CreateAsync(present: present.Vm);
        pad.TagPageCurrent = false;
        pad.PresentPageCurrent = true;
        var before = present.Store.ListEvents(present.MatchId).Count;
        PadChord Chord(string id) => pad.Vm.Registry.PadOf(id)!.Value;

        // Nothing picked: add does nothing.
        pad.Tap(0, Chord("present.add"));
        await present.Vm.FlushAsync();
        Assert.Empty(present.Vm.Items);

        pad.Tap(0, Chord("present.select.down"));
        Assert.Equal(a.Id, present.Vm.SelectedClip!.Event.Id);
        pad.Tap(0, Chord("present.select.down"));
        Assert.Equal(b.Id, present.Vm.SelectedClip!.Event.Id);
        pad.Tap(1, Chord("present.select.down")); // the end of the list stays
        Assert.Equal(b.Id, present.Vm.SelectedClip!.Event.Id);
        pad.Tap(1, Chord("present.select.up"));
        Assert.Equal(a.Id, present.Vm.SelectedClip!.Event.Id);

        pad.Tap(0, Chord("present.add"));
        await present.Vm.FlushAsync();
        Assert.Equal([a.Id], present.Vm.Items.Select(i => i.Entry.Item.EventId));
        Assert.Equal(a.Id, present.Vm.SelectedClip!.Event.Id); // the pick survives the reload

        // A picked clip plays with A.
        pad.Tap(0, Chord("present.play.toggle"));
        await WaitUntilAsync(() => present.Video.PresentedFrame >= 90);
        present.Vm.StopPlaybackCommand.Execute(null);
        await WaitUntilAsync(() => !present.Video.IsPlaying);

        // The left stick scrubs the picture.
        var start = present.Video.PresentedFrame;
        var stick = GamepadState.Neutral with { LeftX = 1.0 };
        for (var t = 0; t < 600; t += 8)
        {
            pad.Send(0, stick);
            await Task.Delay(8);
        }

        pad.Send(0, GamepadState.Neutral);
        Assert.True(present.Video.PresentedFrame > start, $"{present.Video.PresentedFrame} should be after {start}");

        // Nothing here ever made an event, and no tag command ran.
        Assert.Equal(before, present.Store.ListEvents(present.MatchId).Count);
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());
    });

    [Fact]
    public Task The_present_layer_works_only_on_the_present_page_and_tag_commands_do_not_work_there() => Sta.RunAsync(async () =>
    {
        using var present = await PresentRig.CreateAsync(activate: false);
        var a = present.AddEvent("SHOT", 100);
        present.NewPlaylist("List");
        await present.Vm.ActivateAsync();
        using var pad = await TwoPadRig.CreateAsync(present: present.Vm);
        PadChord Chord(string id) => pad.Vm.Registry.PadOf(id)!.Value;

        // On the Tag page the Present buttons do nothing to the Present page.
        pad.TagPageCurrent = true;
        pad.PresentPageCurrent = false;
        pad.Tap(0, Chord("present.select.down"));
        Assert.Null(present.Vm.SelectedClip);

        // On the Present page the tag buttons make no event.
        pad.TagPageCurrent = false;
        pad.PresentPageCurrent = true;
        pad.Rig.OverridePresentedFrame = 100;
        pad.Tap(0, Chord("event.06"));
        pad.Tap(1, Chord("event.06"));
        pad.Tap(0, Chord("team.b"));
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());
        Assert.Single(present.Store.ListEvents(present.MatchId));

        pad.Tap(0, Chord("present.select.down"));
        Assert.Equal(a.Id, present.Vm.SelectedClip!.Event.Id);

        // On neither page the pad is quiet.
        pad.PresentPageCurrent = false;
        pad.Tap(0, Chord("present.select.up"));
        Assert.Equal(a.Id, present.Vm.SelectedClip!.Event.Id);
    });

    [Fact]
    public Task Present_pad_clip_buttons_move_between_the_clips_of_a_running_playlist() => Sta.RunAsync(async () =>
    {
        using var present = await PresentRig.CreateAsync(activate: false);
        var a = present.AddEvent("QUICK", 200);
        var b = present.AddEvent("QUICK", 600);
        present.NewPlaylist("Two", a.Id, b.Id);
        await present.Vm.ActivateAsync();
        using var pad = await TwoPadRig.CreateAsync(present: present.Vm);
        pad.TagPageCurrent = false;
        pad.PresentPageCurrent = true;
        PadChord Chord(string id) => pad.Vm.Registry.PadOf(id)!.Value;

        // Not playing: next/previous do nothing.
        pad.Tap(0, Chord("present.clip.next"));
        Assert.False(present.Vm.IsPlaylistPlaying);

        await present.Vm.PlayPlaylistCommand.ExecuteAsync();
        await WaitUntilAsync(() => present.Video.PresentedFrame is >= 190 and < 400);
        pad.Tap(0, Chord("present.clip.next"));
        await WaitUntilAsync(() => present.Video.PresentedFrame >= 590);
        pad.Tap(1, Chord("present.clip.prev"));
        await WaitUntilAsync(() => present.Video.PresentedFrame is >= 190 and < 400);
        present.Vm.StopPlaybackCommand.Execute(null);
    });

    // ---------- R1 review fixes: say why a press is refused, shutdown on every pad, status lines, per-pad scrub ----------

    private sealed class CountingStore : IPadConfigStore
    {
        public int Saves { get; private set; }

        public PadConfigLoad LoadConfig() => new(PadConfig.Default, PadFileProblem.None, false);

        public void SaveConfig(PadConfig config) => Saves++;

        public void KeepBackupOfCurrentFile()
        {
        }
    }

    [Fact]
    public Task A_press_of_the_other_pad_while_a_layer_is_owned_says_who_to_wait_for_in_both_languages() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        var vm = pad.Vm;
        var original = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            pad.Rig.OverridePresentedFrame = 90;
            pad.TapCommand(0, "event.01");
            Assert.True(vm.IsMiniPitchOpen);
            pad.TapCommand(1, "location.move.right"); // (an event button has no meaning in the mini pitch layer, a location button does)
            Assert.True(vm.IsMiniPitchOpen);
            Assert.Contains("Gamepad 2", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("gamepad 1", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("location", vm.StatusText, StringComparison.Ordinal);

            pad.TapCommand(0, "location.confirm");
            Assert.True(vm.IsOutcomePickerOpen);
            pad.TapCommand(1, "event.06");
            Assert.True(vm.IsOutcomePickerOpen);
            Assert.Contains("Gamepad 2", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("gamepad 1", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("outcome", vm.StatusText, StringComparison.Ordinal);

            Loc.Instance.Language = AppLanguage.Thai;
            pad.TapCommand(1, "event.07");
            Assert.Matches("[฀-๿]", vm.StatusText);
            Assert.Contains("2", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("1", vm.StatusText, StringComparison.Ordinal);

            pad.TapCommand(0, "outcome.confirm");
            await vm.FlushPendingWritesAsync();
            var ev = Assert.Single(pad.Events()); // pad 2's presses made nothing
            Assert.Equal("SHOT", ev.Code);
            Assert.Equal(pad.HomeId, ev.TeamId.Value);
        }
        finally
        {
            Loc.Instance.Language = original;
        }
    });

    [Fact]
    public Task After_shutdown_starts_neither_pad_tags_or_opens_anything_on_the_tag_page() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        pad.Vm.MarkShutdownStarted();
        pad.Rig.OverridePresentedFrame = 100;
        foreach (var lane in new[] { 0, 1 })
        {
            pad.TapCommand(lane, "event.06");
            pad.TapCommand(lane, "event.01"); // would open the mini pitch
            pad.TapCommand(lane, "player.next");
            Assert.False(pad.Vm.IsMiniPitchOpen);
            Assert.False(pad.Vm.IsOutcomePickerOpen);
        }

        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());
    });

    [Fact]
    public Task After_shutdown_starts_neither_pad_does_anything_on_the_present_page() => Sta.RunAsync(async () =>
    {
        using var present = await PresentRig.CreateAsync(activate: false);
        var a = present.AddEvent("SHOT", 100);
        present.NewPlaylist("List");
        await present.Vm.ActivateAsync();
        using var pad = await TwoPadRig.CreateAsync(present: present.Vm);
        pad.TagPageCurrent = false;
        pad.PresentPageCurrent = true;
        PadChord Chord(string id) => pad.Vm.Registry.PadOf(id)!.Value;

        pad.Tap(0, Chord("present.select.down"));
        Assert.Equal(a.Id, present.Vm.SelectedClip!.Event.Id);
        pad.Tap(0, Chord("present.select.up")); // up from the first clip stays on it
        var picked = present.Vm.SelectedClip;

        pad.Vm.MarkShutdownStarted();
        foreach (var lane in new[] { 0, 1 })
        {
            pad.Tap(lane, Chord("present.add"));
            pad.Tap(lane, Chord("present.play.toggle"));
            pad.Tap(lane, Chord("present.select.down"));
            pad.Tap(lane, Chord("present.select.up"));
        }

        await present.Vm.FlushAsync();
        Assert.Same(picked, present.Vm.SelectedClip);
        Assert.Empty(present.Vm.Items);
        Assert.False(present.Video.IsPlaying);
        Assert.Single(present.Store.ListEvents(present.MatchId));
    });

    [Fact]
    public Task Every_connect_names_the_pad_and_its_team_and_going_between_one_and_two_pads_says_who_tags_what() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync(connectFirst: false, connectSecond: false);
        await InEnglishAsync(async () =>
        {
            pad.Send(0, GamepadState.Neutral);
            Assert.Contains("Gamepad 1", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("connected", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);

            pad.Send(1, GamepadState.Neutral); // the second pad joins: both pads and their teams are named
            Assert.Contains("Gamepad 1", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Gamepad 2", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Home FC", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Away SC", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);

            pad.Send(1, GamepadState.Disconnected); // back to one pad: it says which pad is left and for which team
            Assert.Contains("Gamepad 1", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Gamepad 2", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);

            pad.Send(1, GamepadState.Neutral); // plugged in again: the same team as before
            Assert.Contains("Gamepad 2", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Away SC", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);

            pad.Send(0, GamepadState.Disconnected);
            pad.Send(0, GamepadState.Neutral); // pad 1 comes back as pad 1
            Assert.Contains("Gamepad 1", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Home FC", pad.Vm.StatusText, StringComparison.OrdinalIgnoreCase);
            await Task.CompletedTask;
            return 0;
        });
    });

    [Fact]
    public Task Swapping_the_pad_teams_saves_once_and_says_when_a_started_duration_was_dropped() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        var store = new CountingStore();
        pad.Vm.ConfigurePad(store, store.LoadConfig());
        var slot = pad.Vm.VisibleButtons.ToList().FindIndex(b => b.IsDuration) + 1;
        Assert.True(slot > 0, "the template has a duration button");
        pad.Rig.OverridePresentedFrame = 100;
        pad.TapCommand(0, $"event.{slot:D2}"); // starts a duration for pad 1
        await pad.Vm.FlushPendingWritesAsync();
        Assert.Empty(pad.Events());

        pad.Vm.OpenPadSettingsCommand.Execute(null);
        var savesBefore = store.Saves;
        pad.Vm.PadSettingsDialog!.SwapTeamsCommand.Execute(null);
        Assert.Equal(savesBefore + 1, store.Saves);
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.TagPadDurationDropped], pad.Vm.StatusText);
    });

    [Fact]
    public Task Two_pads_scrubbing_the_present_page_do_not_cancel_each_other_out() => Sta.RunAsync(async () =>
    {
        using var present = await PresentRig.CreateAsync(activate: false);
        present.AddEvent("SHOT", 100);
        present.NewPlaylist("List");
        await present.Vm.ActivateAsync();
        using var pad = await TwoPadRig.CreateAsync(present: present.Vm);
        pad.TagPageCurrent = false;
        pad.PresentPageCurrent = true;
        var start = present.Video.PresentedFrame;
        var right = GamepadState.Neutral with { LeftX = 1.0 };
        var left = GamepadState.Neutral with { LeftX = -1.0 };
        for (var t = 0; t < 800; t += 8)
        {
            pad.Send(0, right);
            pad.Send(1, left); // pad 2 pulls the other way: only the pad that began scrubbing moves the picture
            await Task.Delay(8);
        }

        pad.Send(1, GamepadState.Neutral); // letting go of pad 2 must not reset pad 1's scrub
        pad.Send(0, GamepadState.Neutral);
        await Sta.DrainAsync();
        Assert.True(present.Video.PresentedFrame > start + 3, $"{present.Video.PresentedFrame} should be well after {start}");
    });

    // ---------- scrub: one pad at a time ----------

    [Fact]
    public Task Only_the_pad_that_started_the_scrub_scrubs() => Sta.RunAsync(async () =>
    {
        using var pad = await TwoPadRig.CreateAsync();
        var start = pad.Rig.Video.PresentedFrame;
        var right = GamepadState.Neutral with { LeftX = 1.0 };
        var left = GamepadState.Neutral with { LeftX = -1.0 };
        for (var t = 0; t < 400; t += 8)
        {
            pad.Send(0, right);
            pad.Send(1, left); // pad 2 pulls the other way: it must not cancel pad 1 out
            await Task.Delay(8);
        }

        pad.Send(0, GamepadState.Neutral);
        pad.Send(1, GamepadState.Neutral);
        await Sta.DrainAsync();
        Assert.True(pad.Rig.Video.PresentedFrame > start, $"{pad.Rig.Video.PresentedFrame} should be after {start}");
    });
}
