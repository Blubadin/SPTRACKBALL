using System.Windows.Input;
using Sptb.Desktop.Input;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Timeline;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Input;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>Red-first ViewModel tests for T10 Timeline (grouping, playhead, single-edit drag/trim, detail edits, soft delete, shared Undo/Redo, view-only filters).</summary>
public sealed class TimelineViewModelTests
{
    private sealed class FakeTagTimer : ITagTimer
    {
        public event EventHandler? Tick;
        public void Start(TimeSpan interval) { }
        public void Cancel() { }
        public void Dispose() { }
        public void Fire() => Tick?.Invoke(this, EventArgs.Empty);
    }

    private sealed class NoRecentProjects : IRecentProjects
    {
        public IReadOnlyList<string> Load() => [];
        public void Add(string path) { }
        public void Remove(string path) { }
    }

    private sealed class NoProjectPicker : IProjectFilePicker
    {
        public string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName) => null;
        public string? PickOpenProjectPath(string title, string filter, string initialFolder) => null;
    }

    private sealed class NoVideoPicker : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => null;
    }

    private sealed class FixedVerifier(VerifiedVideo verified) : IVideoVerifier
    {
        public Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken) => Task.FromResult(verified);
    }

    private sealed class FakeLocalEnv : Storage.Sqlite.IStorageLocationEnvironment
    {
        public string? GetEnvironmentVariable(string name) => null;
        public DriveType? GetDriveType(string driveRoot) => DriveType.Fixed;
        public string? GetVolumeLabel(string driveRoot) => "Local";
        public bool TryGetAttributes(string path, out FileAttributes attributes) { attributes = FileAttributes.Directory; return true; }
        public bool TryGetReparseTag(string path, out uint reparseTag) { reparseTag = 0; return false; }
    }

    private sealed class Rig : IDisposable
    {
        private readonly string _dir;
        public FakeVideoPlayer Player { get; }
        public VideoViewModel Video { get; }
        public ProjectViewModel Project { get; }
        public TagPageViewModel Vm { get; }
        public Guid HomeId { get; }
        public Guid AwayId { get; }
        public Guid HomePlayerId { get; }
        public Guid AwayPlayerId { get; }

        private Rig(string dir, FakeVideoPlayer player, VideoViewModel video, ProjectViewModel project, TagPageViewModel vm, Guid homeId, Guid awayId, Guid homePlayerId, Guid awayPlayerId)
        {
            _dir = dir;
            Player = player;
            Video = video;
            Project = project;
            Vm = vm;
            HomeId = homeId;
            AwayId = awayId;
            HomePlayerId = homePlayerId;
            AwayPlayerId = awayPlayerId;
        }

        public static async Task<Rig> CreateAsync()
        {
            var dir = Path.Combine(Path.GetTempPath(), "sptb-t10-vm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var videoPath = Path.Combine(dir, "match.mp4");
            await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4]).ConfigureAwait(true);

            var player = new FakeVideoPlayer(640, 360, 1000, 25, 1);
            var info = await player.OpenAsync(videoPath, null, CancellationToken.None).ConfigureAwait(true);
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

            await project.CreateAsync(Path.Combine(dir, "match.sptb")).ConfigureAwait(true);
            await project.AddVideoAsync(videoPath, info.VideoId).ConfigureAwait(true);

            var store = project.Store!;
            var homeId = Guid.NewGuid();
            var awayId = Guid.NewGuid();
            var matchId = Guid.NewGuid();
            var pHome = new Player { Id = Guid.NewGuid(), TeamId = homeId, DisplayName = "Somchai", ShirtNumber = Known.Of(9), Position = Known.Of("FW") };
            var pAway = new Player { Id = Guid.NewGuid(), TeamId = awayId, DisplayName = "Boon", ShirtNumber = Known.Of(7), Position = Known.Of("MF") };

            store.SaveTeam(new Team { Id = homeId, Name = "Home FC", ShortName = "HOM", KitPrimary = Known.Of(new Rgb(255, 100, 30)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
            store.SaveTeam(new Team { Id = awayId, Name = "Away SC", ShortName = "AWY", KitPrimary = Known.Of(new Rgb(40, 140, 255)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
            store.SavePlayer(pHome, "test");
            store.SavePlayer(pAway, "test");
            store.SaveMatch(new Match
            {
                Id = matchId,
                Title = "Home v Away",
                Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
                Competition = Known.Unknown<string>(UnknownReason.NotTagged),
                Venue = Known.Unknown<string>(UnknownReason.NotTagged),
                PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
                PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
                HomeTeamId = homeId,
                AwayTeamId = awayId,
            }, "test");
            store.SavePeriod(new Period { MatchId = matchId, Index = 1, VideoId = VideoId.Parse(info.VideoId), Span = new KnownFrameSpan(Known.Of(0L), Known.Of(499L)) }, "test");
            store.SavePeriod(new Period { MatchId = matchId, Index = 2, VideoId = VideoId.Parse(info.VideoId), Span = new KnownFrameSpan(Known.Of(500L), Known.Of(999L)) }, "test");

            var vm = new TagPageViewModel(video, project, CommandRegistry.CreateDefault(), outcomeTimer: new FakeTagTimer());
            await vm.ActivateAsync().ConfigureAwait(true);
            return new Rig(dir, player, video, project, vm, homeId, awayId, pHome.Id, pAway.Id);
        }

        public void Dispose()
        {
            Vm.Dispose();
            Project.Dispose();
            Video.Dispose();
            Player.Dispose();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public Task Grouping_toggle_playhead_and_click_jump_work_with_instant_and_ranged_events() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        var tl = rig.Vm.Timeline;

        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        Assert.Equal(100, tl.PlayheadFrame);

        // Tag SHOT (instant, missing location & outcome) at 100
        rig.Vm.SelectTeamACommand.Execute(null);
        rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D1);
        rig.Vm.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Escape);
        await rig.Vm.FlushPendingWritesAsync();

        // Cancel outcome to unknown
        rig.Vm.CancelOutcomeCommand.Execute(null);

        // Tag ATTACK duration 200..260
        await rig.Video.GoToFrameAsync(200);
        await Sta.DrainAsync();
        rig.Vm.SelectTeamBCommand.Execute(null);
        rig.Vm.HandlePreviewKeyDown(Key.D8, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D8);
        await rig.Video.GoToFrameAsync(260);
        await Sta.DrainAsync();
        rig.Vm.HandlePreviewKeyDown(Key.D8, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D8);
        await rig.Vm.FlushPendingWritesAsync();
        rig.Vm.ConfirmOutcomeCommand.Execute(null);

        Assert.Equal(2, tl.AllItems.Count);
        var shotItem = tl.AllItems.Single(i => i.Event.Code == "SHOT");
        var attackItem = tl.AllItems.Single(i => i.Event.Code == "ATTACK");
        Assert.True(shotItem.IsInstant);
        Assert.False(attackItem.IsInstant);
        Assert.True(shotItem.IsMissing);

        // Toggle ByCode <-> ByTeam
        Assert.Equal(TimelineGroupMode.ByCode, tl.GroupMode);
        Assert.Contains(tl.Rows, r => r.Key == "SHOT");
        Assert.Contains(tl.Rows, r => r.Key == "ATTACK");

        tl.GroupMode = TimelineGroupMode.ByTeam;
        Assert.Contains(tl.Rows, r => r.Key == rig.HomeId.ToString("D"));
        Assert.Contains(tl.Rows, r => r.Key == rig.AwayId.ToString("D"));

        // Click event -> jumps to start frame
        await tl.SelectAndJumpToEventAsync(shotItem);
        await Sta.DrainAsync();
        Assert.Equal(100, rig.Video.PresentedFrame);
    });

    [Fact]
    public Task Single_drag_and_trim_emit_exactly_one_EditEvent_in_audit_and_share_UndoRedo_with_T08() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        var tl = rig.Vm.Timeline;

        // Tag ATTACK 100..150
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        rig.Vm.HandlePreviewKeyDown(Key.D8, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D8);
        await rig.Video.GoToFrameAsync(150);
        await Sta.DrainAsync();
        rig.Vm.HandlePreviewKeyDown(Key.D8, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D8);
        await rig.Vm.FlushPendingWritesAsync();

        var item = tl.AllItems.Single();
        var eventId = item.Event.Id;

        // Drag body across multiple intermediate preview positions -> must emit ONE EditEvent on commit
        tl.BeginDrag(item.Event.Id, TimelineDragKind.Move);
        tl.UpdateDrag(10);
        tl.UpdateDrag(20);
        tl.UpdateDrag(35);
        tl.CommitDrag();
        await rig.Vm.FlushPendingWritesAsync();

        Assert.Equal(new FrameSpan(135, 185), rig.Project.Store!.GetEvent(eventId)!.Span);
        var editsAfterMove = rig.Project.Store!.ListAudit().Count(a => a.Command == "EditEvent" && a.EntityId == eventId.ToString("D"));
        Assert.Equal(1, editsAfterMove);

        // Trim start +15 -> [150, 185]
        tl.BeginDrag(eventId, TimelineDragKind.TrimStart);
        tl.UpdateDrag(5);
        tl.UpdateDrag(15);
        tl.CommitDrag();
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Equal(new FrameSpan(150, 185), rig.Project.Store!.GetEvent(eventId)!.Span);

        // Trim end past Video FrameCount-1 -> clamped to 999
        tl.BeginDrag(eventId, TimelineDragKind.TrimEnd);
        tl.UpdateDrag(5000);
        tl.CommitDrag();
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Equal(new FrameSpan(150, 999), rig.Project.Store!.GetEvent(eventId)!.Span);

        // Shared Undo/Redo stack: undo trim end -> undo trim start -> undo move -> undo create!
        rig.Vm.UndoCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Equal(new FrameSpan(150, 185), rig.Project.Store!.GetEvent(eventId)!.Span);

        rig.Vm.UndoCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Equal(new FrameSpan(135, 185), rig.Project.Store!.GetEvent(eventId)!.Span);

        rig.Vm.UndoCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Equal(new FrameSpan(100, 150), rig.Project.Store!.GetEvent(eventId)!.Span);

        rig.Vm.UndoCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.True(rig.Project.Store!.GetEvent(eventId)!.IsDeleted);
        Assert.Empty(tl.AllItems);

        rig.Vm.RedoCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.False(rig.Project.Store!.GetEvent(eventId)!.IsDeleted);
        Assert.Single(tl.AllItems);
    });

    [Fact]
    public Task Detail_panel_edits_code_team_player_outcome_and_soft_deletes_with_Undo() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        var tl = rig.Vm.Timeline;

        await rig.Video.GoToFrameAsync(50);
        await Sta.DrainAsync();
        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, false); // BALL_WON
        rig.Vm.HandleKeyUp(Key.D6);
        await rig.Vm.FlushPendingWritesAsync();

        var item = Assert.Single(tl.AllItems);
        var eventId = item.Event.Id;
        tl.SelectEvent(eventId);

        // Switch template to Standard so PASS is available, or change code/team/player/outcome
        rig.Vm.SelectedTemplate = rig.Vm.Templates.Single(t => t.Level == TemplateLevel.Standard);
        tl.SetSelectedEventCode("PASS");
        await rig.Vm.FlushPendingWritesAsync();
        tl.SetSelectedEventTeam(rig.AwayId);
        await rig.Vm.FlushPendingWritesAsync();
        tl.SetSelectedEventPlayer(rig.AwayPlayerId);
        await rig.Vm.FlushPendingWritesAsync();
        tl.SetSelectedEventOutcome("success");
        await rig.Vm.FlushPendingWritesAsync();

        var edited = rig.Project.Store!.GetEvent(eventId)!;
        Assert.Equal("PASS", edited.Code);
        Assert.Equal(rig.AwayId, edited.TeamId.Value);
        Assert.Equal(rig.AwayPlayerId, edited.PlayerId.Value);
        Assert.Equal("success", edited.Outcome.Value);

        // Soft delete and Undo
        tl.DeleteSelectedCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.True(rig.Project.Store!.GetEvent(eventId)!.IsDeleted);
        Assert.Empty(tl.AllItems);

        rig.Vm.UndoCommand.Execute(null);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.False(rig.Project.Store!.GetEvent(eventId)!.IsDeleted);
        Assert.Single(tl.AllItems);
    });

    [Fact]
    public Task View_only_filters_filter_timeline_without_mutating_store() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        var tl = rig.Vm.Timeline;

        // Tag SHOT (Team A, Somchai, frame 100 -> Period 1, Missing location)
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        rig.Vm.SelectTeamACommand.Execute(null);
        rig.Vm.HandlePreviewKeyDown(Key.S, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.S);
        rig.Vm.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D1);
        rig.Vm.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.Escape);
        rig.Vm.HandlePreviewKeyDown(Key.E, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.E);
        rig.Vm.ConfirmOutcomeCommand.Execute(null);

        // Tag BALL_WON (Team B, Boon, frame 600 -> Period 2, Not missing)
        await rig.Video.GoToFrameAsync(600);
        await Sta.DrainAsync();
        rig.Vm.SelectTeamBCommand.Execute(null);
        rig.Vm.HandlePreviewKeyDown(Key.S, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.S);
        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, false);
        rig.Vm.HandleKeyUp(Key.D6);
        await rig.Vm.FlushPendingWritesAsync();

        var auditBefore = rig.Project.Store!.ListAudit().Count;
        Assert.Equal(2, tl.FilteredItems.Count);

        tl.SelectedFilterCode = "SHOT";
        Assert.Single(tl.FilteredItems);
        Assert.Equal("SHOT", tl.FilteredItems[0].Event.Code);

        tl.ClearFiltersCommand.Execute(null);
        Assert.Equal(2, tl.FilteredItems.Count);

        tl.SelectedFilterTeam = tl.FilterTeamOptions.Single(t => t.TeamId == rig.AwayId);
        Assert.Single(tl.FilteredItems);
        Assert.Equal("BALL_WON", tl.FilteredItems[0].Event.Code);

        tl.ClearFiltersCommand.Execute(null);
        tl.SelectedFilterPeriod = tl.FilterPeriodOptions.Single(p => p.PeriodIndex == 1);
        Assert.Single(tl.FilteredItems);
        Assert.Equal("SHOT", tl.FilteredItems[0].Event.Code);

        tl.ClearFiltersCommand.Execute(null);
        tl.FilterMissingOnly = true;
        Assert.Single(tl.FilteredItems);
        Assert.Equal("SHOT", tl.FilteredItems[0].Event.Code);

        // Never mutated store
        Assert.Equal(auditBefore, rig.Project.Store!.ListAudit().Count);
        Assert.Equal(2, rig.Project.Store!.ListEvents(rig.Vm.ActiveMatchId!.Value).Count);
    });

    [Fact]
    public Task Rendered_TimelineTrackCanvas_pointer_drag_moves_event_and_emits_one_EditEvent() => Sta.RunAsync(async () =>
    {
        using var rig = await Rig.CreateAsync();
        await rig.Video.GoToFrameAsync(200);
        await Sta.DrainAsync();

        rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, false); // BALL_WON @ 200
        rig.Vm.HandleKeyUp(Key.D6);
        await rig.Vm.FlushPendingWritesAsync();

        // The control's XAML needs the theme resources; load them here so the test does not depend on which test ran first (T32: the order of test classes varies).
        _ = new Sptb.Desktop.Theming.ApplicationThemeService(System.Windows.Application.Current.Resources, Sptb.Desktop.Theming.ThemeKind.Dark);
        var control = new TimelineControl { DataContext = rig.Vm.Timeline, Width = 920, Height = 260 };
        var host = new System.Windows.Window
        {
            Content = control,
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 940,
            Height = 280,
            ShowActivated = false,
            ShowInTaskbar = false,
        };

        try
        {
            host.Show();
            await Sta.DrainAsync();
            host.UpdateLayout();

            var canvas = control.Canvas;
            var item = Assert.Single(rig.Vm.Timeline.FilteredItems);
            var rect = canvas.GetItemViewportRect(item);
            Assert.False(rect.IsEmpty);

            var startPt = new System.Windows.Point((rect.Left + rect.Right) * 0.5, (rect.Top + rect.Bottom) * 0.5);
            Assert.True(canvas.HandlePointerDown(startPt));
            canvas.HandlePointerMove(new System.Windows.Point(startPt.X + 40, startPt.Y));
            canvas.HandlePointerMove(new System.Windows.Point(startPt.X + 120, startPt.Y));
            Assert.True(canvas.HandlePointerUp());
            await rig.Vm.FlushPendingWritesAsync();

            var updated = rig.Project.Store!.GetEvent(item.Event.Id)!;
            Assert.True(updated.Span.Start > 200);
            Assert.Equal(1, rig.Project.Store!.ListAudit().Count(a => a.Command == "EditEvent" && a.EntityId == item.Event.Id.ToString("D")));
        }
        finally
        {
            host.Close();
        }
    });
}
