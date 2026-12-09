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

/// <summary>T12 red-first behavioral tests: Mini-pitch flow, assumed/custom dimensions, attacking direction invariance, keyboard/mouse, UndoGroupId, Esc skip, retroactive edit, and Inferred override.</summary>
public sealed class MiniPitchFlowTests
{
    private sealed class FakeTagTimer : ITagTimer
    {
        public bool IsRunning { get; private set; }
        public TimeSpan? LastInterval { get; private set; }
        public event EventHandler? Tick;
        public void Start(TimeSpan interval) { LastInterval = interval; IsRunning = true; }
        public void Cancel() => IsRunning = false;
        public void Fire() { if (!IsRunning) return; IsRunning = false; Tick?.Invoke(this, EventArgs.Empty); }
        public void Dispose() => Cancel();
    }

    private sealed class NoRecentProjects : IRecentProjects { public IReadOnlyList<string> Load() => []; public void Add(string path) { } public void Remove(string path) { } }
    private sealed class NoProjectPicker : IProjectFilePicker { public string? PickNewProjectPath(string t, string f, string d, string s) => null; public string? PickOpenProjectPath(string t, string f, string d) => null; }
    private sealed class NoVideoPicker : IFilePicker { public string? PickVideoFile(string t, string f) => null; }
    private sealed class FixedVerifier(VerifiedVideo v) : IVideoVerifier { public Task<VerifiedVideo> VerifyAsync(string p, IProgress<double>? pr, CancellationToken ct) => Task.FromResult(v); }
    private sealed class InMemoryKeyBindingsStore : IKeyBindingsStore { public void LoadInto(CommandRegistry r) { } public void Save(CommandRegistry r) { } }

    private sealed class Rig : IDisposable
    {
        private readonly string _dir;
        public FakeVideoPlayer Player { get; }
        public VideoViewModel Video { get; }
        public ProjectViewModel Project { get; }
        public CommandRegistry Registry { get; }
        public FakeTagTimer OutcomeTimer { get; }
        public TagPageViewModel Vm { get; }
        public Guid MatchId { get; }
        public Guid HomeTeamId { get; }
        public Guid AwayTeamId { get; }
        public VideoId VideoId { get; }

        private Rig(string dir, FakeVideoPlayer player, VideoViewModel video, ProjectViewModel project, CommandRegistry registry, FakeTagTimer outcomeTimer, TagPageViewModel vm,
            Guid matchId, Guid homeTeamId, Guid awayTeamId, VideoId videoId)
        {
            _dir = dir;
            Player = player;
            Video = video;
            Project = project;
            Registry = registry;
            OutcomeTimer = outcomeTimer;
            Vm = vm;
            MatchId = matchId;
            HomeTeamId = homeTeamId;
            AwayTeamId = awayTeamId;
            VideoId = videoId;
        }

        public static async Task<Rig> CreateAsync(double? pitchLength = null, double? pitchWidth = null, PlayDirection? homeDir = null, PlayDirection? awayDir = null)
        {
            var dir = Path.Combine(Path.GetTempPath(), "sptb-t12-vm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var videoPath = Path.Combine(dir, "clip.mp4");
            await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4]).ConfigureAwait(true);

            var player = new FakeVideoPlayer(640, 360, 1000, 25, 1);
            var info = await player.OpenAsync(videoPath, null, CancellationToken.None).ConfigureAwait(true);
            var ctor = typeof(VerifiedVideo).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                .Single(c => c.GetParameters().Length == 12);
            var videoId = VideoId.Parse(info.VideoId);
            var verified = (VerifiedVideo)ctor.Invoke(
            [
                videoId, info.Width, info.Height, info.FrameCount, info.PtsSha256,
                info.TimeBaseNumerator, info.TimeBaseDenominator, info.FrameRateNumerator, info.FrameRateDenominator,
                info.IsConstantFrameRate, info.Duration.Ticks, Known.Of(info.FrameCount),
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

            await project.CreateAsync(Path.Combine(dir, "match.sptb")).ConfigureAwait(true);
            await project.AddVideoAsync(videoPath, info.VideoId).ConfigureAwait(true);

            var store = project.Store!;
            var homeId = Guid.NewGuid();
            var awayId = Guid.NewGuid();
            var matchId = Guid.NewGuid();
            store.SaveTeam(new Team { Id = homeId, Name = "Home FC", ShortName = "HOM", KitPrimary = Known.Of(new Rgb(255, 0, 0)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
            store.SaveTeam(new Team { Id = awayId, Name = "Away SC", ShortName = "AWY", KitPrimary = Known.Of(new Rgb(0, 0, 255)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
            store.SaveMatch(new Match
            {
                Id = matchId,
                Title = "Home v Away",
                Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
                Competition = Known.Unknown<string>(UnknownReason.NotTagged),
                Venue = Known.Unknown<string>(UnknownReason.NotTagged),
                PitchLength = pitchLength.HasValue ? Known.Of(pitchLength.Value) : Known.Unknown<double>(UnknownReason.NotTagged),
                PitchWidth = pitchWidth.HasValue ? Known.Of(pitchWidth.Value) : Known.Unknown<double>(UnknownReason.NotTagged),
                HomeTeamId = homeId,
                AwayTeamId = awayId,
            }, "test");
            store.SavePeriod(new Period
            {
                MatchId = matchId,
                Index = 1,
                VideoId = videoId,
                Span = new KnownFrameSpan(Known.Of(0L), Known.Of(999L)),
            }, "test");
            if (homeDir.HasValue)
            {
                store.SaveAttackingDirection(new AttackingDirection { MatchId = matchId, PeriodIndex = 1, TeamId = homeId, Direction = Known.Of(homeDir.Value) }, "test");
            }

            if (awayDir.HasValue)
            {
                store.SaveAttackingDirection(new AttackingDirection { MatchId = matchId, PeriodIndex = 1, TeamId = awayId, Direction = Known.Of(awayDir.Value) }, "test");
            }

            var registry = CommandRegistry.CreateDefault();
            var outcomeTimer = new FakeTagTimer();
            var vm = new TagPageViewModel(video, project, registry, new InMemoryKeyBindingsStore(), outcomeTimer: outcomeTimer);
            await vm.ActivateAsync().ConfigureAwait(true);
            return new Rig(dir, player, video, project, registry, outcomeTimer, vm, matchId, homeId, awayId, videoId);
        }

        public void Dispose()
        {
            Vm.Dispose();
            Project.Dispose();
            Video.Dispose();
            Player.Dispose();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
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
    public Task Required_location_button_pauses_video_opens_mini_pitch_blocks_event_hotkeys_and_uses_same_UndoGroupId() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        rig.Video.TogglePlay(); // start playing
        await Sta.DrainAsync();
        Assert.True(rig.Player.IsPlaying);

        // Press 1 -> SHOT (RequiresLocation = true, Outcomes = [goal, on_target, off_target, blocked])
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.D1);
        await Sta.DrainAsync();
        await rig.Vm.FlushPendingWritesAsync();

        // Video paused, MiniPitch open, OutcomePicker NOT open yet, Assumed badge shown
        Assert.False(rig.Player.IsPlaying);
        Assert.True(rig.Vm.IsMiniPitchOpen);
        Assert.False(rig.Vm.IsOutcomePickerOpen);
        Assert.True(rig.Vm.MiniPitch.IsPitchAssumed);
        Assert.Contains("assumed", rig.Vm.MiniPitch.AssumedBadgeText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(105.0, rig.Vm.MiniPitch.PitchLengthM);
        Assert.Equal(68.0, rig.Vm.MiniPitch.PitchWidthM);

        // Event hotkeys (e.g. 6 = BALL_WON, 2 = CORNER) and direct TriggerButton are blocked while MiniPitch is open
        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D6);
        rig.Vm.TriggerButton(rig.Vm.VisibleButtons[5]);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Single(rig.Project.Store!.ListEvents(rig.MatchId));

        // Move cursor from center (52.5, 34): Shift+Right (+5m) and Up (-1m) -> (57.5, 33.0)
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Right, ModifierKeys.Shift, false, false, false));
        rig.Vm.HandleKeyUp(Key.Right);
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Up, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.Up);
        Assert.Equal(57.5, rig.Vm.MiniPitch.CursorLocation.X, 6);
        Assert.Equal(33.0, rig.Vm.MiniPitch.CursorLocation.Y, 6);

        // Enter confirms location -> closes MiniPitch, opens OutcomePicker, persists LocationSource=Human
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Enter, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.Enter);
        await rig.Vm.FlushPendingWritesAsync();

        Assert.False(rig.Vm.IsMiniPitchOpen);
        Assert.True(rig.Vm.IsOutcomePickerOpen);
        var ev = Assert.Single(rig.Project.Store!.ListEvents(rig.MatchId));
        Assert.True(ev.Location.IsKnown);
        Assert.Equal(57.5, ev.Location.Value.X, 6);
        Assert.Equal(33.0, ev.Location.Value.Y, 6);
        Assert.Equal(Known.Of(Source.Human), ev.LocationSource);

        // Confirm outcome ("goal")
        rig.Vm.HandlePreviewKeyDown(Key.E, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.E);
        rig.Vm.HandlePreviewKeyDown(Key.Enter, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Enter);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Empty(rig.Vm.MissingEvents);

        // ONE Undo (Ctrl+Z) removes Event + Location + Outcome together
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Z, ModifierKeys.Control, false, false, false));
        rig.Vm.HandleKeyUp(Key.Z);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Empty(rig.Project.Store!.ListEvents(rig.MatchId));
    });

    [Fact]
    public Task Esc_skips_location_leaving_Unknown_NotTagged_in_Missing_and_still_opens_OutcomePicker() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        await rig.Video.GoToFrameAsync(40);
        await Sta.DrainAsync();

        rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D1);
        Assert.True(rig.Vm.IsMiniPitchOpen);

        // Esc skips location
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.Escape);
        await rig.Vm.FlushPendingWritesAsync();

        Assert.False(rig.Vm.IsMiniPitchOpen);
        Assert.True(rig.Vm.IsOutcomePickerOpen);

        var ev = Assert.Single(rig.Project.Store!.ListEvents(rig.MatchId));
        Assert.False(ev.Location.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, ev.Location.Reason);
        Assert.Equal(UnknownReason.NotTagged, ev.LocationSource.Reason);
        Assert.Single(rig.Vm.MissingEvents);

        // Pick outcome -> still stays in MissingEvents because location is Unknown(NotTagged)
        rig.Vm.SelectAndConfirmOutcome(0);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Single(rig.Vm.MissingEvents);
    });

    [Fact]
    public Task Custom_pitch_dimensions_and_attacking_direction_arrow_never_flip_saved_G1_to_G2_coordinates() => Sta.RunAsync(async () =>
    {
        // Home team attacks TowardG1 (left), custom pitch 100x64
        using var rig = await Rig.CreateAsync(pitchLength: 100.0, pitchWidth: 64.0, homeDir: PlayDirection.TowardG1, awayDir: PlayDirection.TowardG2);
        await rig.Video.GoToFrameAsync(20);
        await Sta.DrainAsync();

        // Select Home team (Q) and press CORNER (2, RequiresLocation=true, no outcomes)
        rig.Vm.HandlePreviewKeyDown(Key.Q, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Q);
        rig.Vm.HandlePreviewKeyDown(Key.D2, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D2);
        Assert.True(rig.Vm.IsMiniPitchOpen);

        Assert.False(rig.Vm.MiniPitch.IsPitchAssumed);
        Assert.Equal(100.0, rig.Vm.MiniPitch.PitchLengthM);
        Assert.Equal(64.0, rig.Vm.MiniPitch.PitchWidthM);
        Assert.Equal(Known.Of(PlayDirection.TowardG1), rig.Vm.MiniPitch.TeamAttackDirection);

        // Click canonical G2 penalty spot (100 - 11 = 89, 32) -> must NOT flip to 11 even though Home attacks TowardG1!
        rig.Vm.MiniPitch.ConfirmClick(new PitchPoint(89.0, 32.0));
        await rig.Vm.FlushPendingWritesAsync();

        Assert.False(rig.Vm.IsMiniPitchOpen);
        Assert.False(rig.Vm.IsOutcomePickerOpen);
        var ev = Assert.Single(rig.Project.Store!.ListEvents(rig.MatchId));
        Assert.Equal(89.0, ev.Location.Value.X, 4);
        Assert.Equal(32.0, ev.Location.Value.Y, 4);
        Assert.Equal(Known.Of(Source.Human), ev.LocationSource);
    });

    [Fact]
    public Task Retroactive_location_edit_from_Missing_or_Recent_overrides_Inferred_location_with_Human() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Project.Store!;
        var inferredId = Guid.NewGuid();
        var cmdId = Guid.NewGuid();
        var trackId = Guid.NewGuid();
        store.CreateEvent(new CreateEventCommand(cmdId, Guid.NewGuid(), "test", new Event
        {
            Id = inferredId,
            CommandId = cmdId,
            MatchId = rig.MatchId,
            VideoId = rig.VideoId,
            TemplateId = rig.Vm.SelectedTemplate!.Id,
            TemplateVersion = rig.Vm.SelectedTemplate.Version,
            Code = "PASS",
            Span = FrameSpan.Instant(30),
            TeamId = Known.Of(rig.HomeTeamId),
            PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
            Location = Known.Of(new PitchPoint(40.0, 20.0)),
            EndLocation = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
            Outcome = Known.Of("success"),
            Descriptors = new Dictionary<string, string>(),
            TimeQuality = Known.Of(TimeQuality.VideoTagged),
            LocationSource = Known.Of(Source.Inferred),
            LocationTrackId = Known.Of(trackId),
            LocationFrame = Known.Of(30L),
            LocationConfidence = Known.Of(0.85),
            Source = Source.Human,
            Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
            CreatedBy = "test",
            CreatedAt = DateTimeOffset.UtcNow,
        }));
        await rig.Vm.ActivateAsync();

        var recentRow = Assert.Single(rig.Vm.RecentEvents);
        recentRow.EditLocationCommand.Execute(null);
        Assert.True(rig.Vm.IsMiniPitchOpen);
        Assert.Equal(40.0, rig.Vm.MiniPitch.CursorLocation.X, 6);
        Assert.Equal(20.0, rig.Vm.MiniPitch.CursorLocation.Y, 6);

        rig.Vm.MiniPitch.ConfirmClick(new PitchPoint(72.5, 45.0));
        await rig.Vm.FlushPendingWritesAsync();

        var updated = store.GetEvent(inferredId)!;
        Assert.Equal(72.5, updated.Location.Value.X, 6);
        Assert.Equal(45.0, updated.Location.Value.Y, 6);
        Assert.Equal(Known.Of(Source.Human), updated.LocationSource);
        Assert.False(updated.LocationTrackId.IsKnown);
        Assert.False(updated.LocationFrame.IsKnown);
        Assert.False(updated.LocationConfidence.IsKnown);
    });

    [Fact]
    public Task Retroactive_location_edit_from_Missing_list_clears_missing_and_has_its_own_undo_step() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        await rig.Video.GoToFrameAsync(75);
        await Sta.DrainAsync();

        // Press 2 -> CORNER (RequiresLocation=true, no outcomes), then Esc to skip
        rig.Vm.HandlePreviewKeyDown(Key.D2, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D2);
        rig.Vm.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Escape);
        await rig.Vm.FlushPendingWritesAsync();

        var missingRow = Assert.Single(rig.Vm.MissingEvents);
        missingRow.EditLocationCommand.Execute(null);
        Assert.True(rig.Vm.IsMiniPitchOpen);

        rig.Vm.MiniPitch.ConfirmClick(new PitchPoint(104.5, 0.5));
        await rig.Vm.FlushPendingWritesAsync();

        Assert.Empty(rig.Vm.MissingEvents);
        var ev = Assert.Single(rig.Project.Store!.ListEvents(rig.MatchId));
        Assert.Equal(104.5, ev.Location.Value.X, 4);
        Assert.Equal(0.5, ev.Location.Value.Y, 4);
        Assert.Equal(Known.Of(Source.Human), ev.LocationSource);

        // Undo reverses ONLY the retroactive EditEvent, keeping the CORNER event back in MissingEvents
        rig.Vm.UndoCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        var reverted = Assert.Single(rig.Project.Store!.ListEvents(rig.MatchId));
        Assert.False(reverted.Location.IsKnown);
        Assert.Single(rig.Vm.MissingEvents);
    });

    [Fact]
    public Task Rendered_MiniPitchControl_maps_G2_penalty_spot_click_within_half_metre() => Sta.RunAsync(async () =>
    {
        Sptb.Desktop.Theming.ThemeManager.Apply(System.Windows.Application.Current.Resources, Sptb.Desktop.Theming.ThemeKind.Dark); // the control's styles need the theme, whichever test ran first
        PitchPoint? confirmed = null;
        var vm = new MiniPitchViewModel(p => confirmed = p, () => { });
        vm.Open("Shot", 105.0, 68.0, isPitchAssumed: true, Known.Of(PlayDirection.TowardG2), "HOM", isHomeTeam: true, isAwayTeam: false);

        var control = new MiniPitchControl { DataContext = vm, Width = 440 };
        var host = new System.Windows.Window
        {
            Content = control,
            Width = 480,
            Height = 460,
            Left = -20000,
            Top = -20000,
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            ShowActivated = false,
            ShowInTaskbar = false,
        };

        try
        {
            host.Show();
            await Sta.DrainAsync();
            host.UpdateLayout();

            var canvas = (PitchFieldCanvas)control.FindName("PitchField");
            var turf = (System.Windows.FrameworkElement)control.FindName("TurfHost");
            Assert.NotNull(canvas);
            Assert.True(canvas.ActualWidth > 100);
            Assert.True(canvas.ActualHeight > 60);

            // Simulate click at G2 penalty spot fraction ((105 - 11)/105, 0.5) inside PitchField
            var mapper = new PitchCoordinateMapper(105.0, 68.0, canvas.ActualWidth, canvas.ActualHeight);
            var (px, py) = mapper.PitchToControl(new PitchPoint(94.0, 34.0));
            var ptOnTurf = canvas.TranslatePoint(new System.Windows.Point(px, py), turf);
            var clicked = mapper.ControlToPitch(
                turf.TranslatePoint(ptOnTurf, canvas).X,
                turf.TranslatePoint(ptOnTurf, canvas).Y);
            Assert.NotNull(clicked);
            vm.ConfirmClick(clicked.Value);

            Assert.NotNull(confirmed);
            var dist = double.Hypot(confirmed.Value.X - 94.0, confirmed.Value.Y - 34.0);
            Assert.True(dist <= 0.5, $"Click error {dist:F4}m > 0.5m");
        }
        finally
        {
            host.Close();
        }
    });
}
