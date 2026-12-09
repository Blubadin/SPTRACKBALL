using System.Windows.Input;
using Sptb.Desktop.Input;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Input;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests;

public sealed class TagPageViewModelTests
{
    internal sealed class FakeTagTimer : ITagTimer
    {
        public bool IsRunning { get; private set; }
        public TimeSpan? LastInterval { get; private set; }
        public event EventHandler? Tick;

        public void Start(TimeSpan interval)
        {
            LastInterval = interval;
            IsRunning = true;
        }

        public void Cancel() => IsRunning = false;

        public void Fire()
        {
            if (!IsRunning) return;
            IsRunning = false;
            Tick?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose() => Cancel();
    }

    internal sealed class NoRecentProjects : IRecentProjects
    {
        public IReadOnlyList<string> Load() => [];
        public void Add(string path) { }
        public void Remove(string path) { }
    }

    internal sealed class NoProjectPicker : IProjectFilePicker
    {
        public string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName) => null;
        public string? PickOpenProjectPath(string title, string filter, string initialFolder) => null;
    }

    internal sealed class NoVideoPicker : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => null;
    }

    internal sealed class FixedVerifier(VerifiedVideo verified) : IVideoVerifier
    {
        public Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken) => Task.FromResult(verified);
    }

    internal sealed class InMemoryKeyBindingsStore : IKeyBindingsStore
    {
        private IReadOnlyDictionary<string, IReadOnlyList<KeyChord>>? _saved;
        public int SaveCount { get; private set; }

        public void LoadInto(CommandRegistry registry)
        {
            if (_saved is not null) registry.ApplyKeyOverrides(_saved);
        }

        public void Save(CommandRegistry registry)
        {
            _saved = registry.ExportKeyOverrides();
            SaveCount++;
        }
    }

    internal sealed class TagRig : IDisposable
    {
        private readonly string _dir;
        public FakeVideoPlayer Player { get; }
        public VideoViewModel Video { get; }
        public ProjectViewModel Project { get; }
        public CommandRegistry Registry { get; }
        public InMemoryKeyBindingsStore KeyBindings { get; }
        public FakeTagTimer OutcomeTimer { get; }
        public TagPageViewModel Vm { get; }
        public long OverridePresentedFrame { get; set; } = -1;
        public string VideoFilePath { get; }

        private TagRig(
            string dir,
            string videoFilePath,
            FakeVideoPlayer player,
            VideoViewModel video,
            ProjectViewModel project,
            CommandRegistry registry,
            InMemoryKeyBindingsStore keyBindings,
            FakeTagTimer outcomeTimer,
            TagPageViewModel vm)
        {
            _dir = dir;
            VideoFilePath = videoFilePath;
            Player = player;
            Video = video;
            Project = project;
            Registry = registry;
            KeyBindings = keyBindings;
            OutcomeTimer = outcomeTimer;
            Vm = vm;
        }

        public static async Task<TagRig> CreateAsync(bool seedMatch = true, bool bindVideo = true)
        {
            var dir = Path.Combine(Path.GetTempPath(), "sptb-t08-vm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var videoFilePath = Path.Combine(dir, "clip.mp4");
            await File.WriteAllBytesAsync(videoFilePath, [1, 2, 3, 4]).ConfigureAwait(true);

            var player = new FakeVideoPlayer(640, 360, 1000, 25, 1);
            var info = await player.OpenAsync(videoFilePath, null, CancellationToken.None).ConfigureAwait(true);
            var ctor = typeof(VerifiedVideo).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                .Single(c => c.GetParameters().Length == 12);
            var verified = (VerifiedVideo)ctor.Invoke(
            [
                VideoId.Parse(info.VideoId),
                info.Width,
                info.Height,
                info.FrameCount,
                info.PtsSha256,
                info.TimeBaseNumerator,
                info.TimeBaseDenominator,
                info.FrameRateNumerator,
                info.FrameRateDenominator,
                info.IsConstantFrameRate,
                info.Duration.Ticks,
                Known.Of(info.FrameCount),
            ]);

            var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
            await video.OnOpenedAsync(info).ConfigureAwait(true);

            var project = new ProjectViewModel(
                new ProjectStoreOpener(),
                new NoRecentProjects(),
                new NoProjectPicker(),
                new NoVideoPicker(),
                new ProjectFolderAdvisor(new FakeLocalEnv(), [dir]),
                new FixedVerifier(verified));

            var projPath = Path.Combine(dir, "match.sptb");
            await project.CreateAsync(projPath).ConfigureAwait(true);
            if (bindVideo)
            {
                await project.AddVideoAsync(videoFilePath, info.VideoId).ConfigureAwait(true);
            }

            if (seedMatch)
            {
                var store = project.Store!;
                var homeId = Guid.NewGuid();
                var awayId = Guid.NewGuid();
                store.SaveTeam(new Team { Id = homeId, Name = "Home FC", ShortName = "HOM", KitPrimary = Known.Of(new Rgb(255, 0, 0)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
                store.SaveTeam(new Team { Id = awayId, Name = "Away SC", ShortName = "AWY", KitPrimary = Known.Of(new Rgb(0, 0, 255)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
                store.SavePlayer(new Player { Id = Guid.NewGuid(), TeamId = homeId, DisplayName = "Somchai", ShirtNumber = Known.Of(9), Position = Known.Of("FW") }, "test");
                store.SavePlayer(new Player { Id = Guid.NewGuid(), TeamId = homeId, DisplayName = "Anan", ShirtNumber = Known.Of(10), Position = Known.Of("MF") }, "test");
                store.SavePlayer(new Player { Id = Guid.NewGuid(), TeamId = awayId, DisplayName = "Boon", ShirtNumber = Known.Of(7), Position = Known.Of("FW") }, "test");
                store.SaveMatch(new Match
                {
                    Id = Guid.NewGuid(),
                    Title = "Home v Away",
                    Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
                    Competition = Known.Unknown<string>(UnknownReason.NotTagged),
                    Venue = Known.Unknown<string>(UnknownReason.NotTagged),
                    PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
                    PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
                    HomeTeamId = homeId,
                    AwayTeamId = awayId,
                }, "test");
            }

            var registry = CommandRegistry.CreateDefault();
            var keyBindings = new InMemoryKeyBindingsStore();
            var outcomeTimer = new FakeTagTimer();
            TagRig? rig = null;
            var vm = new TagPageViewModel(
                video,
                project,
                registry,
                keyBindings,
                getPresentedFrame: () => rig is { OverridePresentedFrame: >= 0 } ? rig.OverridePresentedFrame : video.PresentedFrame,
                outcomeTimer: outcomeTimer);
            rig = new TagRig(dir, videoFilePath, player, video, project, registry, keyBindings, outcomeTimer, vm);
            await vm.ActivateAsync().ConfigureAwait(true);
            return rig;
        }

        public void Dispose()
        {
            Vm.Dispose();
            Project.Dispose();
            Video.Dispose();
            Player.Dispose();
            try
            {
                if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
                // The store releases its file a moment after Dispose returns; a leftover temp folder is harmless (same as the other view-model tests).
            }
        }

        private sealed class FakeLocalEnv : Storage.Sqlite.IStorageLocationEnvironment
        {
            public string? GetEnvironmentVariable(string name) => null;
            public DriveType? GetDriveType(string driveRoot) => DriveType.Fixed;
            public string? GetVolumeLabel(string driveRoot) => "Local";
            public bool TryGetAttributes(string path, out FileAttributes attributes) { attributes = FileAttributes.Directory; return true; }
            public bool TryGetReparseTag(string path, out uint reparseTag) { reparseTag = 0; return false; }
        }
    }

    [Fact]
    public Task Templates_load_all_three_built_ins_and_F2_toggles_Research_pages() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync();
        Assert.Equal(3, rig.Vm.Templates.Count);
        Assert.Equal(TemplateLevel.Basic, rig.Vm.SelectedTemplate!.Level);
        Assert.Equal(8, rig.Vm.VisibleButtons.Count);
        Assert.False(rig.Vm.HasMultiplePages);

        rig.Vm.SelectedTemplate = rig.Vm.Templates.Single(t => t.Level == TemplateLevel.Standard);
        Assert.Equal(20, rig.Vm.VisibleButtons.Count);
        Assert.False(rig.Vm.HasMultiplePages);

        rig.Vm.SelectedTemplate = rig.Vm.Templates.Single(t => t.Level == TemplateLevel.Research);
        Assert.True(rig.Vm.HasMultiplePages);
        Assert.Equal(20, rig.Vm.VisibleButtons.Count);
        Assert.Equal("pass", rig.Vm.VisibleButtons[0].Code);

        // Press F2 -> page 2 with dribble and goalkick
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.F2, ModifierKeys.None, isTextEntry: false, isIme: false, isRepeat: false));
        rig.Vm.HandleKeyUp(Key.F2);
        Assert.Equal(2, rig.Vm.VisibleButtons.Count);
        Assert.Equal(["dribble", "goalkick"], rig.Vm.VisibleButtons.Select(b => b.Code));

        // Press F2 again -> back to page 1
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.F2, ModifierKeys.None, isTextEntry: false, isIme: false, isRepeat: false));
        rig.Vm.HandleKeyUp(Key.F2);
        Assert.Equal(20, rig.Vm.VisibleButtons.Count);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Dynamic_shortcut_badges_come_from_registry_and_show_when_Ctrl_held() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync();
        var shot = rig.Vm.VisibleButtons[0];
        Assert.Equal("1", shot.ShortcutText);
        Assert.False(shot.ShowBadge);

        // Holding Ctrl reveals badges on every button
        rig.Vm.HandlePreviewKeyDown(Key.LeftCtrl, ModifierKeys.Control, false, false, false);
        Assert.True(rig.Vm.IsCtrlHeld);
        Assert.All(rig.Vm.VisibleButtons, b => Assert.True(b.ShowBadge));
        rig.Vm.HandleKeyUp(Key.LeftCtrl);
        Assert.False(rig.Vm.IsCtrlHeld);

        // Rebinding event.01 updates the badge dynamically from CommandRegistry
        Assert.Equal(RebindStatus.Applied, rig.Registry.TryRebindKey("event.01", 0, new KeyChord(VirtualKey.F9)).Status);
        rig.Vm.RefreshShortcutBadges();
        Assert.Equal("F9", shot.ShortcutText);
        Assert.Contains("F9", shot.TooltipText, StringComparison.Ordinal);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Rebind_dialog_handles_swap_replace_cancel_and_persists() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync();
        rig.Vm.OpenKeyBindingsCommand.Execute(null);
        Assert.True(rig.Vm.IsModalDialogOpen);
        var dialog = rig.Vm.KeyRebindDialog!;

        var teamA = dialog.Commands.Single(c => c.Id == "team.a");
        dialog.SelectedCommand = teamA;
        // Rebind team.a (Q) -> 1 (held by event.01): triggers Conflict
        dialog.SubmitKey(new KeyChord(VirtualKey.D1));
        Assert.True(dialog.HasConflict);
        Assert.True(dialog.CanSwap);

        // Cancel leaves everything unchanged
        dialog.ResolveCancelCommand.Execute(null);
        Assert.False(dialog.HasConflict);
        Assert.Equal(["Q"], rig.Registry.KeysOf("team.a").Select(k => k.Label));

        // Swap gives event.01 the old key Q
        dialog.SubmitKey(new KeyChord(VirtualKey.D1));
        dialog.ResolveSwapCommand.Execute(null);
        Assert.Equal(["1"], rig.Registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["Q"], rig.Registry.KeysOf("event.01").Select(k => k.Label));
        Assert.Equal("Q", rig.Vm.VisibleButtons[0].ShortcutText);
        Assert.True(rig.KeyBindings.SaveCount >= 1);

        // Replace leaves event.02 unbound
        dialog.SelectedCommand = dialog.Commands.Single(c => c.Id == "team.b");
        dialog.SubmitKey(new KeyChord(VirtualKey.D2));
        Assert.True(dialog.HasConflict);
        dialog.ResolveReplaceCommand.Execute(null);
        Assert.Equal(["2"], rig.Registry.KeysOf("team.b").Select(k => k.Label));
        Assert.Empty(rig.Registry.KeysOf("event.02"));
        Assert.Equal(string.Empty, rig.Vm.VisibleButtons[1].ShortcutText);

        dialog.CloseCommand.Execute(null);
        Assert.False(rig.Vm.IsModalDialogOpen);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Event_uses_PresentedFrame_never_CurrentFrame_and_VideoTagged_and_Missing_list() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        // Simulate decoder ahead of display: CurrentFrame=100, PresentedFrame=88
        rig.OverridePresentedFrame = 88;
        Assert.Equal(100, rig.Player.CurrentFrame);

        // Press 1 -> SHOT (RequiresLocation = true, Outcomes = [goal, on_target, off_target, blocked])
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.D1);
        await rig.Vm.FlushPendingWritesAsync();

        // Mini-pitch opens first; Esc skips location -> Outcome picker opens; event already persisted with Unknown location and Unknown outcome
        Assert.True(rig.Vm.IsMiniPitchOpen);
        Assert.False(rig.Vm.IsOutcomePickerOpen);
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.Escape);
        Assert.False(rig.Vm.IsMiniPitchOpen);
        Assert.True(rig.Vm.IsOutcomePickerOpen);
        var events = rig.Project.Store!.ListEvents(rig.Vm.ActiveMatchId!.Value);
        var ev = Assert.Single(events);
        Assert.Equal("SHOT", ev.Code);
        Assert.Equal(FrameSpan.Instant(88), ev.Span);
        Assert.Equal(Known.Of(TimeQuality.VideoTagged), ev.TimeQuality);
        Assert.Equal(UnknownReason.NotTagged, ev.Location.Reason);
        Assert.Equal(UnknownReason.NotTagged, ev.Outcome.Reason);

        // Listed in Missing / ยังขาด
        Assert.Single(rig.Vm.MissingEvents);

        // Press E -> cycles to first outcome ("goal"), then Enter confirms -> EditEvent in same UndoGroupId
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.E, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.E);
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Enter, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.Enter);
        await rig.Vm.FlushPendingWritesAsync();

        Assert.False(rig.Vm.IsOutcomePickerOpen);
        var updated = rig.Project.Store!.GetEvent(ev.Id)!;
        Assert.Equal("goal", updated.Outcome.Value);
        // Still in MissingEvents because SHOT has RequiresLocation=true and Location is Unknown(NotTagged)!
        Assert.Single(rig.Vm.MissingEvents);

        // Ctrl+Z undoes BOTH CreateEvent and EditEvent in ONE undo step!
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Z, ModifierKeys.Control, false, false, false));
        rig.Vm.HandleKeyUp(Key.Z);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Empty(rig.Project.Store!.ListEvents(rig.Vm.ActiveMatchId!.Value));
        Assert.Empty(rig.Vm.MissingEvents);

        // Ctrl+Y redoes both in ONE step!
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Y, ModifierKeys.Control, false, false, false));
        rig.Vm.HandleKeyUp(Key.Y);
        await rig.Vm.FlushPendingWritesAsync();
        var redone = Assert.Single(rig.Project.Store!.ListEvents(rig.Vm.ActiveMatchId!.Value));
        Assert.Equal("goal", redone.Outcome.Value);
        Assert.Equal(FrameSpan.Instant(88), redone.Span);
    });

    [Fact]
    public Task Outcome_picker_auto_closes_after_3_seconds_and_cycles_on_same_button() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(50);
        await Sta.DrainAsync();

        // Press 1 -> SHOT opens Mini-pitch first; Esc skips location -> Outcome picker opens
        rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D1);
        Assert.True(rig.Vm.IsMiniPitchOpen);
        rig.Vm.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Escape);
        Assert.True(rig.Vm.IsOutcomePickerOpen);
        Assert.Equal(TimeSpan.FromSeconds(3), rig.OutcomeTimer.LastInterval);

        // Press 1 twice -> cycles 0 ("goal") -> 1 ("on_target")
        rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D1);
        rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D1);
        Assert.Equal(1, rig.Vm.HighlightedOutcomeIndex);

        // 3s timer fires -> closes and commits "on_target"
        rig.OutcomeTimer.Fire();
        await rig.Vm.FlushPendingWritesAsync();
        Assert.False(rig.Vm.IsOutcomePickerOpen);
        var ev = Assert.Single(rig.Project.Store!.ListEvents(rig.Vm.ActiveMatchId!.Value));
        Assert.Equal("on_target", ev.Outcome.Value);
    });

    [Fact]
    public Task Draft_team_and_player_are_optional_and_graceful_without_a_match() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync(seedMatch: false);
        Assert.False(rig.Vm.HasMatch);
        Assert.Single(rig.Vm.TeamOptions); // Only Unassigned
        Assert.Single(rig.Vm.PlayerOptions); // Only Optional/None

        // Pressing Q/W/S/A/D when no match exists must not throw
        rig.Vm.HandlePreviewKeyDown(Key.Q, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Q);
        rig.Vm.HandlePreviewKeyDown(Key.S, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.S);

        // Tagging BALL_WON (6) without a match still succeeds with Unknown TeamId and Unknown PlayerId
        await rig.Video.GoToFrameAsync(10);
        await Sta.DrainAsync();
        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D6);
        await rig.Vm.FlushPendingWritesAsync();

        var matchId = rig.Vm.ActiveMatchId!.Value;
        var ev = Assert.Single(rig.Project.Store!.ListEvents(matchId));
        Assert.Equal(UnknownReason.NotTagged, ev.TeamId.Reason);
        Assert.Equal(UnknownReason.NotTagged, ev.PlayerId.Reason);
        // BALL_WON has RequiresLocation=false and no outcomes -> not in MissingEvents
        Assert.Empty(rig.Vm.MissingEvents);
    });

    [Fact]
    public Task Draft_team_and_player_shortcuts_attach_selected_team_and_optional_player() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync(seedMatch: true);
        Assert.True(rig.Vm.HasMatch);
        await rig.Video.GoToFrameAsync(25);
        await Sta.DrainAsync();

        // Select Team A (Q) and next player (S -> Anan or Somchai), then clear (D)
        rig.Vm.HandlePreviewKeyDown(Key.Q, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Q);
        Assert.NotNull(rig.Vm.SelectedTeam?.TeamId);

        rig.Vm.HandlePreviewKeyDown(Key.S, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.S);
        Assert.NotNull(rig.Vm.SelectedPlayer?.PlayerId);

        rig.Vm.HandlePreviewKeyDown(Key.D, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D);
        Assert.Null(rig.Vm.SelectedPlayer?.PlayerId);

        // Select Team B (W) + first player (S) and tag BALL_WON (6)
        rig.Vm.HandlePreviewKeyDown(Key.W, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.W);
        rig.Vm.HandlePreviewKeyDown(Key.S, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.S);
        var expectedTeam = rig.Vm.SelectedTeam!.TeamId!.Value;
        var expectedPlayer = rig.Vm.SelectedPlayer!.PlayerId!.Value;

        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D6);
        await rig.Vm.FlushPendingWritesAsync();

        var ev = Assert.Single(rig.Project.Store!.ListEvents(rig.Vm.ActiveMatchId!.Value));
        Assert.Equal(expectedTeam, ev.TeamId.Value);
        Assert.Equal(expectedPlayer, ev.PlayerId.Value);
    });

    [Fact]
    public Task Auto_repeat_text_entry_and_IME_do_not_create_duplicate_events() => Sta.RunAsync(async () =>
    {
        using var rig = await TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(15);
        await Sta.DrainAsync();

        // Holding 6 with repeat=true only fires once
        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, isRepeat: false);
        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, isRepeat: true);
        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, isRepeat: true);
        rig.Vm.HandleKeyUp(Key.D6);

        // Typing or IME suppressed
        Assert.False(rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, isTextEntry: true, isIme: false, isRepeat: false));
        rig.Vm.HandleKeyUp(Key.D6);
        Assert.False(rig.Vm.HandlePreviewKeyDown(Key.ImeProcessed, ModifierKeys.None, isTextEntry: false, isIme: true, isRepeat: false));
        rig.Vm.HandleKeyUp(Key.ImeProcessed);

        await rig.Vm.FlushPendingWritesAsync();
        Assert.Single(rig.Project.Store!.ListEvents(rig.Vm.ActiveMatchId!.Value));
    });
}
