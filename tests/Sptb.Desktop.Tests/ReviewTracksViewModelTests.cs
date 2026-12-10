using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Sptb.CvHost;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Project;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Review;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Desktop.Tests;

public sealed class ReviewTracksViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t15ui-vm-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public ReviewTracksViewModelTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        foreach (var d in _disposables)
        {
            d.Dispose();
        }

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string FakeCvDir => Path.Combine(Repo.Root, "tests", "Sptb.CvHost.Tests", "FakeCv");

    private static string? FindPython()
    {
        string?[] candidates =
        [
            Environment.GetEnvironmentVariable(CvPythonLocator.EnvironmentVariable),
            CvPythonLocator.DevVenvPython,
            @"C:\SPTRACKBALL_WT\t03\cv\.venv\Scripts\python.exe",
        ];
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim(), "python.exe"))
            .FirstOrDefault(File.Exists);
    }

    private sealed class StubPickers : IProjectFilePicker, IFilePicker
    {
        public string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName) => null;
        public string? PickOpenProjectPath(string title, string filter, string initialFolder) => null;
        public string? PickVideoFile(string title, string filter) => null;
    }

    private sealed class StubVerifier(bool cfr = true, long frames = 60) : IVideoVerifier
    {
        public async Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            await using var stream = File.OpenRead(path);
            var hex = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            return ReviewTracksConfigAndCacheTests.MakeVerified(hex, frames, cfr, frames, width: 1280, height: 384);
        }
    }

    private sealed class RecordingTheme : IThemeService
    {
        public ThemeKind Current { get; private set; } = ThemeKind.Dark;
        public void Apply(ThemeKind theme) => Current = theme;
    }

    private async Task<(ProjectViewModel Project, VideoViewModel Video, FakeVideoPlayer Player, BoundVideoViewModel Bound, VerifiedVideo Verified)> SetupOpenProjectWithVideoAsync(bool cfr = true, long frames = 60)
    {
        var videoPath = Path.Combine(_dir, "clip.mp4");
        await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4, 5, 6, 7, 8]);

        var player = new FakeVideoPlayer(1280, 384, frames, 25, 1);
        _disposables.Add(player);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        _disposables.Add(video);
        var verifier = new StubVerifier(cfr, frames);
        var project = new ProjectViewModel(
            new ProjectStoreOpener(),
            new RecentProjectsStore(Path.Combine(_dir, "recent.json")),
            new StubPickers(),
            new StubPickers(),
            new ProjectFolderAdvisor(SystemStorageLocationEnvironment.Instance, [_dir]),
            verifier);
        _disposables.Add(project);

        await project.CreateAsync(Path.Combine(_dir, "test.sptb"));
        await project.AddVideoAsync(videoPath, null);
        var bound = Assert.Single(project.Videos);
        var verified = project.TryGetVerifiedVideo(bound.VideoId)!;
        Assert.NotNull(verified);
        return (project, video, player, bound, verified);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, double timeoutSeconds = 15)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < timeoutSeconds)
        {
            await Sta.DrainAsync();
            if (condition())
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Condition was not met within {timeoutSeconds} s.");
    }

    [Fact]
    public Task Fake_cv_start_progress_cancel_partial_import_resume_and_completed() => Sta.RunAsync(async () =>
    {
        var python = FindPython();
        if (python is null)
        {
            return;
        }

        var (project, video, _, _, verified) = await SetupOpenProjectWithVideoAsync();
        var env = new Dictionary<string, string>
        {
            ["PYTHONPATH"] = FakeCvDir,
            ["SPTB_FAKE_SCENARIO"] = "cancel_resume",
            ["SPTB_FAKE_VIDEO_ID"] = verified.Id.Hex,
            ["SPTB_FAKE_PTS"] = verified.PtsSha256,
        };
        var service = new CvHostRunService(new CvHostOptions { PythonPath = python }, env);
        var cvRoot = Path.Combine(_dir, "cv-runs");
        string? openedLog = null;
        using var vm = new ReviewTracksViewModel(video, project, service, cvRoot, p => openedLog = p);

        // Select CPU device
        vm.SelectedDevice = vm.Devices.Single(d => d.Device == CvDevice.Cpu);
        Assert.True(vm.CanRun);
        Assert.False(vm.CanResume);

        // Start run and wait for detect progress
        var runTask = vm.RunCommand.ExecuteAsync();
        await WaitUntilAsync(() => vm.IsCvRunActive && vm.StageText.Length > 0 && !vm.CanRun);
        Assert.False(vm.CanRun); // max 1 run at a time
        Assert.True(vm.CanCancel);

        // Cancel -> partial import (Cancelled) -> resumable
        vm.CancelCommand.Execute(null);
        await runTask;
        await Sta.DrainAsync();

        Assert.False(vm.IsCvRunActive);
        Assert.True(vm.CanResume);
        var runsAfterCancel = await Task.Run(() => project.Store!.ListCvRuns(verified.Id));
        Assert.Single(runsAfterCancel);
        Assert.Equal(CvRunStatus.Cancelled, runsAfterCancel[0].Status);
        Assert.Equal(new FrameSpan(0, 6), runsAfterCancel[0].FramesDone);

        // Resume -> Completed -> imported
        await vm.ResumeCommand.ExecuteAsync();
        await Sta.DrainAsync();

        Assert.False(vm.IsCvRunActive);
        Assert.False(vm.CanResume);
        var runsAfterResume = await Task.Run(() => project.Store!.ListCvRuns(verified.Id));
        Assert.Equal(2, runsAfterResume.Count);
        Assert.Equal(CvRunStatus.Completed, runsAfterResume[1].Status);
        Assert.Equal(new FrameSpan(0, 59), runsAfterResume[1].FramesDone);
        Assert.False(vm.HasError);
        Assert.Null(openedLog);
    });

    [Fact]
    public Task Fake_cv_stalled_and_failed_show_th_en_error_and_open_log() => Sta.RunAsync(async () =>
    {
        var python = FindPython();
        if (python is null)
        {
            return;
        }

        var (project, video, _, _, verified) = await SetupOpenProjectWithVideoAsync();
        var cvRoot = Path.Combine(_dir, "cv-runs");
        string? openedLog = null;

        // 1. Failed scenario (decode_error)
        var failService = new CvHostRunService(
            new CvHostOptions { PythonPath = python },
            new Dictionary<string, string> { ["PYTHONPATH"] = FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "failed" });
        using var vmFail = new ReviewTracksViewModel(video, project, failService, cvRoot, p => openedLog = p);
        vmFail.SelectedDevice = vmFail.Devices.Single(d => d.Device == CvDevice.Cpu);

        await vmFail.RunCommand.ExecuteAsync();
        await Sta.DrainAsync();

        Assert.True(vmFail.HasError);
        Assert.True(vmFail.HasLogFile);
        Assert.Contains("decode_error", vmFail.ErrorDetail, StringComparison.Ordinal);
        vmFail.OpenLogCommand.Execute(null);
        Assert.Equal(vmFail.LastLogPath, openedLog);
        Assert.True(File.Exists(openedLog));

        // 2. Stalled scenario (short stall timeout)
        var stallService = new CvHostRunService(
            new CvHostOptions { PythonPath = python, StallTimeout = TimeSpan.FromSeconds(2) },
            new Dictionary<string, string> { ["PYTHONPATH"] = FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "stall" });
        using var vmStall = new ReviewTracksViewModel(video, project, stallService, cvRoot, p => openedLog = p);
        vmStall.SelectedDevice = vmStall.Devices.Single(d => d.Device == CvDevice.Cpu);

        var beforeLang = Loc.Instance.Language;
        try
        {
            await vmStall.RunCommand.ExecuteAsync();
            await Sta.DrainAsync();

            Assert.True(vmStall.HasError);
            Assert.True(vmStall.HasLogFile);
            Loc.Instance.Language = AppLanguage.English;
            var en = vmStall.ErrorText;
            Loc.Instance.Language = AppLanguage.Thai;
            var th = vmStall.ErrorText;
            Assert.NotEqual(en, th);
            Assert.Matches("[\u0E00-\u0E7F]", th);
        }
        finally
        {
            Loc.Instance.Language = beforeLang;
        }
    });

    [Fact]
    public Task Vfr_video_disables_run_with_th_en_explanation() => Sta.RunAsync(async () =>
    {
        var (project, video, _, _, _) = await SetupOpenProjectWithVideoAsync(cfr: false);
        using var vm = new ReviewTracksViewModel(video, project);

        Assert.True(vm.HasVfrWarning);
        Assert.False(vm.CanRun);
        Assert.False(vm.RunCommand.CanExecute(null));

        var beforeLang = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var en = vm.VfrWarningText;
            Loc.Instance.Language = AppLanguage.Thai;
            var th = vm.VfrWarningText;
            Assert.Contains("VFR", en, StringComparison.OrdinalIgnoreCase);
            Assert.Matches("[\u0E00-\u0E7F]", th);
        }
        finally
        {
            Loc.Instance.Language = beforeLang;
        }
    });

    [Fact]
    public Task The_team_summary_says_the_cv_groups_the_teams_itself_unless_both_main_colours_were_picked() => Sta.RunAsync(async () =>
    {
        var (project, video, _, _, _) = await SetupOpenProjectWithVideoAsync();
        var store = project.Store!;
        var homeId = Guid.NewGuid();
        var awayId = Guid.NewGuid();
        Team NewTeam(Guid id, string name, string shortName, Known<Rgb> primary) => new() { Id = id, Name = name, ShortName = shortName, KitPrimary = primary, KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false };
        await Task.Run(() =>
        {
            store.SaveTeam(NewTeam(homeId, "Red", "RED", Known.Of(new Rgb(200, 10, 10))), "test");
            store.SaveTeam(NewTeam(awayId, "Blue", "BLU", Known.Unknown<Rgb>(UnknownReason.NotTagged)), "test");
            store.SaveMatch(new Domain.Match { Id = Guid.NewGuid(), Title = "Test Match", Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged), Competition = Known.Unknown<string>(UnknownReason.NotTagged), Venue = Known.Unknown<string>(UnknownReason.NotTagged), PitchLength = Known.Of(105.0), PitchWidth = Known.Of(68.0), HomeTeamId = homeId, AwayTeamId = awayId }, "test");
        });

        var beforeLang = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.Thai;
            using var vm = new ReviewTracksViewModel(video, project);
            await WaitUntilAsync(() => vm.TeamMappingSummaryText.Contains("CV จะแยกทีมจากสีเสื้อเอง", StringComparison.Ordinal));
            Assert.DoesNotContain("RED", vm.TeamMappingSummaryText, StringComparison.Ordinal);

            Loc.Instance.Language = AppLanguage.English;
            await WaitUntilAsync(() => vm.TeamMappingSummaryText.Contains("separate the teams by shirt colour itself", StringComparison.Ordinal));

            // Both main colours picked: the old summary naming the two teams comes back.
            await Task.Run(() => store.SaveTeam(NewTeam(awayId, "Blue", "BLU", Known.Of(new Rgb(10, 10, 220))), "test"));
            Loc.Instance.Language = AppLanguage.Thai;
            Loc.Instance.Language = AppLanguage.English;
            await WaitUntilAsync(() => vm.TeamMappingSummaryText.Contains("RED", StringComparison.Ordinal) && vm.TeamMappingSummaryText.Contains("BLU", StringComparison.Ordinal));
        }
        finally
        {
            Loc.Instance.Language = beforeLang;
        }
    });

    [Fact]
    public Task Unknown_eta_shows_unknown_in_th_and_en() => Sta.RunAsync(async () =>
    {
        var python = FindPython();
        if (python is null)
        {
            return;
        }

        var (project, video, _, _, _) = await SetupOpenProjectWithVideoAsync();
        var service = new CvHostRunService(
            new CvHostOptions { PythonPath = python },
            new Dictionary<string, string> { ["PYTHONPATH"] = FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "ok" });
        using var vm = new ReviewTracksViewModel(video, project, service, Path.Combine(_dir, "cv-runs"));
        var beforeLang = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            Assert.Contains("Unknown", vm.EtaText, StringComparison.Ordinal);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("ไม่ทราบ", vm.EtaText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = beforeLang;
        }
    });

    [Fact]
    public Task User_can_switch_to_tag_page_while_cv_is_running_and_closing_disposes_python() => Sta.RunAsync(async () =>
    {
        var python = FindPython();
        if (python is null)
        {
            return;
        }

        var (project, video, player, _, _) = await SetupOpenProjectWithVideoAsync();
        var theme = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        var service = new CvHostRunService(
            new CvHostOptions { PythonPath = python },
            new Dictionary<string, string> { ["PYTHONPATH"] = FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "hang_child" });
        var import = new ImportPageViewModel(player, new StubPickers(), video, simulatedPlayer: true, project: project);
        _disposables.Add(import);
        var shell = new ShellViewModel(video, import, theme, simulatedPlayer: true, cvService: service, cvRunsRoot: Path.Combine(_dir, "cv-runs"));
        _disposables.Add(shell);

        shell.Select(WorkspaceId.Review);
        var review = Assert.IsType<ReviewTracksViewModel>(shell.CurrentPage);
        review.SelectedDevice = review.Devices.Single(d => d.Device == CvDevice.Cpu);

        var runTask = review.RunCommand.ExecuteAsync();
        await WaitUntilAsync(() => review.IsCvRunActive && review.ActiveProcessId is not null);
        var pid = review.ActiveProcessId!.Value;

        // UI remains non-blocking: user switches to Tag page while CV runs
        shell.Select(WorkspaceId.Tag);
        Assert.Equal(WorkspaceId.Tag, shell.Current);
        Assert.True(review.IsCvRunActive);

        // Clean shutdown stops CV process tree so no python process remains
        await shell.StopCvForShutdownAsync();
        await runTask;
        Assert.False(review.IsCvRunActive);
        Assert.False(IsProcessAlive(pid));
    });

    [Fact]
    public Task Protocol_errors_and_st_import_rejection_show_th_en_text_and_log_button() => Sta.RunAsync(async () =>
    {
        var python = FindPython();
        if (python is null)
        {
            return;
        }

        // bad_lines + ok_manifest -> protocol error warning + ST-CV-VIDEO-MISMATCH (no env video id)
        var (project, video, _, _, _) = await SetupOpenProjectWithVideoAsync();
        var service = new CvHostRunService(
            new CvHostOptions { PythonPath = python },
            new Dictionary<string, string> { ["PYTHONPATH"] = FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "bad_lines" });
        using var vm = new ReviewTracksViewModel(video, project, service, Path.Combine(_dir, "cv-runs"));
        vm.SelectedDevice = vm.Devices.Single(d => d.Device == CvDevice.Cpu);

        await vm.RunCommand.ExecuteAsync();
        await Sta.DrainAsync();

        // bad_lines completes without manifest -> ST-CV-MANIFEST
        Assert.True(vm.HasWarning);
        Assert.True(vm.HasError);
        Assert.True(vm.HasLogFile);
        Assert.Contains("ST-CV-MANIFEST", vm.ErrorText, StringComparison.Ordinal);

        var beforeLang = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Matches("[\u0E00-\u0E7F]", vm.WarningText);
            Assert.Matches("[\u0E00-\u0E7F]", vm.ErrorText);
            Assert.Contains("ST-CV-MANIFEST", vm.ErrorText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = beforeLang;
        }
    });

    [Fact]
    public Task Video_overlay_uses_presented_frame_never_current_frame_and_colours_by_team() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var store = project.Store!;
        var videoPath = bound.PathText;
        var info = await player.OpenAsync(videoPath, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();
        Assert.Equal(0, video.PresentedFrame);

        ThemeManager.Apply(Application.Current.Resources, ThemeKind.Dark);
        var surface = new VideoSurface { DataContext = video };
        surface.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        try
        {
            surface.Measure(new Size(640, 360));
            surface.Arrange(new Rect(0, 0, 640, 360));
            surface.UpdateLayout();

            using var vm = new ReviewTracksViewModel(video, project);
            var teamA = Guid.NewGuid();
            var teamB = Guid.NewGuid();
            var runId = Guid.NewGuid();
            var trackA = Guid.NewGuid();
            var trackB = Guid.NewGuid();
            var trackUnk = Guid.NewGuid();

            var source = new FakeOverlaySource
            {
                CvRuns =
                [
                    new Sptb.Domain.CvRun
                    {
                        Id = runId,
                        VideoId = bound.VideoId,
                        ManifestJson = "{}",
                        ContractVersion = "cv-io-v1",
                        ImportedAt = DateTimeOffset.UtcNow,
                        Status = CvRunStatus.Completed,
                        FramesDone = new FrameSpan(0, 59),
                        TeamA = Known.Of(teamA),
                        TeamB = Known.Of(teamB),
                    },
                ],
                Tracks =
                [
                    MakeTrack(trackA, bound.VideoId, runId, 1, Known.Of(teamA)),
                    MakeTrack(trackB, bound.VideoId, runId, 2, Known.Of(teamB)),
                    MakeTrack(trackUnk, bound.VideoId, runId, 3, Known.Unknown<Guid>(UnknownReason.NotApplicable)),
                ],
            };
            source.PointsByTrack[trackA] = [MakePoint(trackA, 0, 100), MakePoint(trackA, 30, 200)];
            source.PointsByTrack[trackB] = [MakePoint(trackB, 30, 400)];
            source.PointsByTrack[trackUnk] = [MakePoint(trackUnk, 30, 600)];

            // Warm cache at frame 0 and frame 30
            _ = await vm.OverlayCache.GetOverlaysAsync(source, bound.VideoId, 0);
            _ = await vm.OverlayCache.GetOverlaysAsync(source, bound.VideoId, 30);

            // Apply frame 0 overlays onto VideoViewModel
            Assert.True(vm.OverlayCache.TryGetCached(bound.VideoId, surface.PresentedFrame, out var frame0Boxes));
            video.SetTrackOverlays(frame0Boxes);
            Assert.Single(surface.OverlayRectangles);

            // Seek player to frame 30 WITHOUT draining UI paint: player.CurrentFrame is 30, surface.PresentedFrame is STILL 0!
            await player.SeekAsync(30, CancellationToken.None);
            Assert.Equal(30, player.CurrentFrame);
            Assert.Equal(0, surface.PresentedFrame);
            Assert.Single(surface.OverlayRectangles); // must NOT jump to frame 30's 3 boxes before paint!

            // Drain UI paint -> surface.PresentedFrame becomes 30 -> load cached boxes for PresentedFrame
            await Sta.DrainAsync();
            Assert.Equal(30, surface.PresentedFrame);
            Assert.True(vm.OverlayCache.TryGetCached(bound.VideoId, surface.PresentedFrame, out var frame30Boxes));
            video.SetTrackOverlays(frame30Boxes);
            Assert.Equal(3, surface.OverlayRectangles.Count);

            var teamAColor = ((SolidColorBrush)Application.Current.Resources["Overlay.TeamA"]).Color;
            var teamBColor = ((SolidColorBrush)Application.Current.Resources["Overlay.TeamB"]).Color;
            var unkColor = ((SolidColorBrush)Application.Current.Resources["Overlay.Unknown"]).Color;
            var strokes = surface.OverlayRectangles.Select(r => ((SolidColorBrush)r.Stroke).Color).ToList();
            Assert.Contains(teamAColor, strokes);
            Assert.Contains(teamBColor, strokes);
            Assert.Contains(unkColor, strokes);

            // Toggle overlay off -> clears rectangles; toggle back on -> restores
            vm.IsOverlayVisible = false;
            Assert.Empty(surface.OverlayRectangles);
            vm.IsOverlayVisible = true;
        }
        finally
        {
            surface.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        }
    });

    [Fact]
    public Task Closing_window_while_cv_runs_prompts_confirmation_and_stops_python() => Sta.RunAsync(async () =>
    {
        var python = FindPython();
        if (python is null)
        {
            return;
        }

        var (project, video, player, _, _) = await SetupOpenProjectWithVideoAsync();
        var theme = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        var service = new CvHostRunService(
            new CvHostOptions { PythonPath = python },
            new Dictionary<string, string> { ["PYTHONPATH"] = FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "hang_child" });
        var import = new ImportPageViewModel(player, new StubPickers(), video, simulatedPlayer: true, project: project);
        _disposables.Add(import);
        var shell = new ShellViewModel(video, import, theme, simulatedPlayer: true, cvService: service, cvRunsRoot: Path.Combine(_dir, "cv-runs"));
        _disposables.Add(shell);

        var window = new MainWindow
        {
            DataContext = shell,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1024,
            Height = 640,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            shell.Select(WorkspaceId.Review);
            var review = shell.ReviewPage;
            review.SelectedDevice = review.Devices.Single(d => d.Device == CvDevice.Cpu);

            var runTask = review.RunCommand.ExecuteAsync();
            await WaitUntilAsync(() => review.IsCvRunActive && review.ActiveProcessId is not null);
            var pid = review.ActiveProcessId!.Value;

            // 1. User declines confirmation -> close is cancelled, CV keeps running
            var promptCalls = 0;
            window.ConfirmCloseWhileCvRunning = () =>
            {
                promptCalls++;
                return false;
            };
            window.Close();
            await Sta.DrainAsync();
            Assert.Equal(1, promptCalls);
            Assert.True(window.IsVisible);
            Assert.True(review.IsCvRunActive);
            Assert.True(IsProcessAlive(pid));

            // 2. User confirms -> close cancels/disposes CV cleanly and closes window with zero python remaining
            window.ConfirmCloseWhileCvRunning = () =>
            {
                promptCalls++;
                return true;
            };
            window.Close();
            await WaitUntilAsync(() => !window.IsVisible && !review.IsCvRunActive);
            await runTask;
            Assert.Equal(2, promptCalls);
            Assert.False(IsProcessAlive(pid));
        }
        finally
        {
            window.ConfirmCloseWhileCvRunning = null;
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    });

    [Fact]
    public Task Match_kits_flow_into_cv_config_and_a_frame_range_cannot_be_chosen() => Sta.RunAsync(async () =>
    {
        var python = FindPython();
        if (python is null)
        {
            return;
        }

        var (project, video, _, bound, verified) = await SetupOpenProjectWithVideoAsync();
        var store = project.Store!;
        var homeId = Guid.NewGuid();
        var awayId = Guid.NewGuid();
        await Task.Run(() =>
        {
            store.SaveTeam(new Team { Id = homeId, Name = "Red", ShortName = "RED", KitPrimary = Known.Of(new Rgb(200, 10, 10)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
            store.SaveTeam(new Team { Id = awayId, Name = "Blue", ShortName = "BLU", KitPrimary = Known.Of(new Rgb(10, 10, 220)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }, "test");
            store.SaveMatch(new Domain.Match { Id = Guid.NewGuid(), Title = "Test Match", Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged), Competition = Known.Unknown<string>(UnknownReason.NotTagged), Venue = Known.Unknown<string>(UnknownReason.NotTagged), PitchLength = Known.Of(105.0), PitchWidth = Known.Of(68.0), HomeTeamId = homeId, AwayTeamId = awayId }, "test");
        });

        var cvRoot = Path.Combine(_dir, "cv-runs");
        var service = new CvHostRunService(
            new CvHostOptions { PythonPath = python },
            new Dictionary<string, string>
            {
                ["PYTHONPATH"] = FakeCvDir,
                ["SPTB_FAKE_SCENARIO"] = "ok_manifest",
                ["SPTB_FAKE_VIDEO_ID"] = verified.Id.Hex,
                ["SPTB_FAKE_PTS"] = verified.PtsSha256,
            });

        using var vm = new ReviewTracksViewModel(video, project, service, cvRoot);
        await WaitUntilAsync(() => vm.TeamMappingSummaryText.Contains("RED", StringComparison.Ordinal));
        vm.SelectedDevice = vm.Devices.Single(d => d.Device == CvDevice.Cpu);

        // T32 (S2-1): a frame range cannot be chosen; asking for one leaves the run on the whole video.
        vm.IsCustomRange = true;
        Assert.True(vm.IsFullRange);
        Assert.False(vm.IsCustomRange);
        await vm.RunCommand.ExecuteAsync();

        var configFile = Directory.EnumerateFiles(cvRoot, "config.json", SearchOption.AllDirectories).Single();
        var configText = await File.ReadAllTextAsync(configFile);
        using var doc = JsonDocument.Parse(configText);
        Assert.Equal(0, doc.RootElement.GetProperty("frames").GetProperty("start").GetInt32());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("frames").GetProperty("end").ValueKind);
        var refs = doc.RootElement.GetProperty("team").GetProperty("references");
        Assert.Equal([200, 10, 10], refs.GetProperty("a").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal([10, 10, 220], refs.GetProperty("b").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()));
    });

    private static async Task WaitUntilAsync(Func<bool> condition, string what, int timeoutMs = 10_000)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(timer.ElapsedMilliseconds < timeoutMs, "Timed out waiting for: " + what);
            await Task.Delay(10);
        }
    }

    // ---------------------------------------------------------------- T18a (S2-2): the boxes on screen always belong to the presented frame

    [Fact]
    public Task A_cache_miss_clears_the_boxes_of_the_previous_frame_at_once_and_a_read_that_finishes_after_the_user_moved_on_never_draws() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();
        Assert.Equal(0, video.PresentedFrame);

        using var vm = new ReviewTracksViewModel(video, project);
        var runId = Guid.NewGuid();
        var trackId = Guid.NewGuid();
        var source = new GatedOverlaySource
        {
            Tracks = [MakeTrack(trackId, bound.VideoId, runId, 1, Known.Unknown<Guid>(UnknownReason.NotApplicable))],
        };
        source.PointsByTrack[trackId] = [MakePoint(trackId, 0, 100), MakePoint(trackId, 30, 200), MakePoint(trackId, 55, 300)];
        vm.OverlaySourceOverride = source;

        // Frame A (0): the read is open, its box is drawn.
        vm.SetActive(false); // the page starts active; leaving and entering it again is what starts the first read
        vm.SetActive(true);
        await WaitUntilAsync(() => video.Overlays.Count == 1 && video.Overlays[0].X == 100, "the box of frame A");

        // Frame B (30): a cache miss whose read is held back. While it waits, the box of frame A must not stay on the screen.
        var everDrawn = new List<double>();
        video.Overlays.CollectionChanged += (_, _) => everDrawn.AddRange(video.Overlays.Select(o => o.X));
        source.Hold();
        vm.OverlayCache.Invalidate();
        await player.SeekAsync(30, CancellationToken.None);
        await Sta.DrainAsync();
        Assert.Equal(30, video.PresentedFrame);
        await WaitUntilAsync(() => source.HeldReads >= 1, "the read of frame B to start");
        Assert.Empty(video.Overlays);
        Assert.Equal(Loc.Instance.Format(Strings.ReviewOverlayStatusLoading, "30"), vm.OverlayStatusText);

        // Frame C (55): the user moved on before B's read finished. B's read finishes after C's request started: B must not be drawn.
        await player.SeekAsync(55, CancellationToken.None);
        await Sta.DrainAsync();
        Assert.Equal(55, video.PresentedFrame);
        await WaitUntilAsync(() => vm.OverlayStatusText == Loc.Instance.Format(Strings.ReviewOverlayStatusLoading, "55"), "frame C to wait for its boxes");
        Assert.Equal(1, source.HeldReads); // B and C are in the same window: C joins the read that is already running instead of starting a second one
        Assert.Empty(video.Overlays);
        source.Release();

        await WaitUntilAsync(() => video.Overlays.Count == 1, "the box of frame C");
        await Sta.DrainAsync();
        Assert.Equal(300, Assert.Single(video.Overlays).X);
        Assert.DoesNotContain(200.0, everDrawn); // the box of B was never drawn
        Assert.DoesNotContain(100.0, everDrawn); // nor was the box of A drawn again
    });

    // ---------------------------------------------------------------- T16m: the pitch map is fed from the same frame windows as the boxes

    private sealed class MapSource(Guid trackId, Guid homeTeamId) : ITrackOverlaySource
    {
        private int _range;
        private int _tracks;

        public Known<PitchPoint> Frame0Position { get; set; } = Known.Of(new PitchPoint(10, 20));

        public bool SizeConfirmed { get; set; } = true;

        public Action? OnRangeRead { get; set; }

        public Track? Listed { get; init; }

        public int RangeCalls => Volatile.Read(ref _range);

        public int TrackCalls => Volatile.Read(ref _tracks);

        public IReadOnlyList<Track> ListTracks(VideoId videoId)
        {
            Interlocked.Increment(ref _tracks);
            return Listed is null ? [] : [Listed];
        }

        public IReadOnlyList<Sptb.Domain.CvRun> ListCvRuns(VideoId videoId) => [];

        public IReadOnlyList<Domain.Match> ListMatches() =>
        [
            new Domain.Match
            {
                Id = Guid.NewGuid(), Title = "M", Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged), Competition = Known.Unknown<string>(UnknownReason.NotTagged),
                Venue = Known.Unknown<string>(UnknownReason.NotTagged), PitchLength = SizeConfirmed ? Known.Of(105.0) : Known.Unknown<double>(UnknownReason.NotTagged), PitchWidth = SizeConfirmed ? Known.Of(68.0) : Known.Unknown<double>(UnknownReason.NotTagged), HomeTeamId = homeTeamId, AwayTeamId = Guid.NewGuid(),
            },
        ];

        public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame)
        {
            Interlocked.Increment(ref _range);
            OnRangeRead?.Invoke();
            var points = new List<TrackPoint>();
            for (var frame = startFrame; frame <= Math.Min(endFrame, 59); frame++)
            {
                var position = frame == 0 ? Frame0Position : Known.Unknown<PitchPoint>(UnknownReason.NoCalibration);
                points.Add(MakePoint(trackId, frame, 100 + frame) with { Pitch = position, InPitch = position.IsKnown ? Known.Of(true) : Known.Unknown<bool>(UnknownReason.NoCalibration) });
            }

            return points;
        }
    }

    [Fact]
    public Task The_pitch_map_shows_the_dots_of_the_presented_frame_from_the_window_the_boxes_use_and_scrubbing_reads_nothing_more() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var trackId = Guid.NewGuid();
        var source = new MapSource(trackId, Guid.NewGuid()) { Listed = MakeTrack(trackId, bound.VideoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable)) };
        vm.OverlaySourceOverride = source;
        Assert.Equal(MiniMapState.NoVideo, vm.MiniMap.State);

        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => vm.MiniMap.State == MiniMapState.Ready, "the map of frame 0");
        Assert.Equal(new PitchPoint(10, 20), Assert.Single(vm.MiniMap.Marks).Position);
        Assert.Equal(0, vm.MiniMap.UnknownCount);
        Assert.Single(video.Overlays);

        await player.SeekAsync(30, CancellationToken.None);
        await Sta.DrainAsync();
        await WaitUntilAsync(() => video.PresentedFrame == 30 && vm.MiniMap.Marks.Count == 0 && vm.MiniMap.State == MiniMapState.Ready, "the map of frame 30");
        Assert.Equal(1, vm.MiniMap.UnknownCount); // the track is on the frame but has no known position: counted, not drawn
        Assert.Equal(1, source.RangeCalls); // one read of the window served boxes and dots of both frames
        Assert.Equal(1, source.TrackCalls);

        vm.IsOverlayVisible = false;
        Assert.Equal(MiniMapState.Hidden, vm.MiniMap.State);
        Assert.Empty(vm.MiniMap.Marks);
        vm.IsOverlayVisible = true;
        await WaitUntilAsync(() => vm.MiniMap.State == MiniMapState.Ready, "the map after showing the tracks again");
    });

    [Fact]
    public Task When_the_positions_of_the_shown_frame_are_rewritten_the_map_changes_without_clearing_the_boxes_or_showing_loading() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var trackId = Guid.NewGuid();
        var source = new MapSource(trackId, Guid.NewGuid()) { Listed = MakeTrack(trackId, bound.VideoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable)) };
        vm.OverlaySourceOverride = source;
        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => vm.MiniMap.State == MiniMapState.Ready, "the map of frame 0");
        var states = new List<MiniMapState>();
        var statuses = new List<string>();
        vm.MiniMap.PropertyChanged += (_, _) => states.Add(vm.MiniMap.State);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReviewTracksViewModel.OverlayStatusText))
            {
                statuses.Add(vm.OverlayStatusText);
            }
        };

        source.Frame0Position = Known.Of(new PitchPoint(50, 30)); // the background calculation rewrote the positions of frames 0..1999
        vm.OnPitchFramesWritten(this, new PitchFramesWrittenEventArgs(bound.VideoId, 0, 1999));

        await WaitUntilAsync(() => vm.MiniMap.Marks.Count == 1 && vm.MiniMap.Marks[0].Position == new PitchPoint(50, 30), "the new position on the map");
        Assert.DoesNotContain(MiniMapState.Loading, states);
        Assert.DoesNotContain(statuses, t => t == Loc.Instance.Format(Strings.ReviewOverlayStatusLoading, "0"));
        Assert.Single(video.Overlays);
        Assert.Equal(2, source.RangeCalls); // the window was read again, once
    });

    [Fact]
    public Task After_the_pitch_size_is_confirmed_elsewhere_the_map_is_ready_as_soon_as_the_page_is_shown_again() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var trackId = Guid.NewGuid();
        var source = new MapSource(trackId, Guid.NewGuid()) { Listed = MakeTrack(trackId, bound.VideoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable)), SizeConfirmed = false };
        vm.OverlaySourceOverride = source;
        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => vm.MiniMap.State == MiniMapState.NoPitchSize, "the map without a confirmed size");

        source.SizeConfirmed = true; // the person confirmed 105 x 68 on the Calibrate page and comes back
        vm.SetActive(false);
        vm.SetActive(true);

        await WaitUntilAsync(() => vm.MiniMap.State == MiniMapState.Ready, "the map with the confirmed size");
        Assert.Single(vm.MiniMap.Marks);
    });

    [Fact]
    public Task A_read_that_lost_the_race_with_an_invalidation_again_and_again_is_tried_again_quietly_and_never_shown_as_failed() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var trackId = Guid.NewGuid();
        var source = new MapSource(trackId, Guid.NewGuid()) { Listed = MakeTrack(trackId, bound.VideoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable)) };
        var lost = 0;
        source.OnRangeRead = () =>
        {
            if (Interlocked.Increment(ref lost) <= 3)
            {
                vm.OverlayCache.Invalidate(); // the project changed under the read, three times in a row: the cache gives up after its three attempts
            }
        };
        vm.OverlaySourceOverride = source;
        var states = new List<MiniMapState>();
        vm.MiniMap.PropertyChanged += (_, _) => states.Add(vm.MiniMap.State);
        vm.SetActive(false);
        vm.SetActive(true);

        await WaitUntilAsync(() => vm.MiniMap.State == MiniMapState.Ready, "the map after the quiet retry");

        Assert.DoesNotContain(MiniMapState.Failed, states);
        Assert.Single(vm.MiniMap.Marks);
        Assert.Single(video.Overlays);
    });

    [Fact]
    public Task A_write_that_does_not_touch_the_shown_frame_does_not_read_anything_again() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync(frames: 600);
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var trackId = Guid.NewGuid();
        var source = new MapSource(trackId, Guid.NewGuid()) { Listed = MakeTrack(trackId, bound.VideoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable)) };
        vm.OverlaySourceOverride = source;
        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => vm.MiniMap.State == MiniMapState.Ready, "the map of frame 0");

        vm.OnPitchFramesWritten(this, new PitchFramesWrittenEventArgs(bound.VideoId, 2000, 3999));
        await Sta.DrainAsync();
        await Task.Delay(150);

        Assert.Equal(1, source.RangeCalls);
        Assert.True(vm.OverlayCache.TryGetCached(bound.VideoId, 0, out _)); // the window of the shown frame is still cached
    });

    // ---------------------------------------------------------------- T18a: read-ahead while playing

    private static GatedOverlaySource TwoWindowSource(Guid trackId, VideoId videoId)
    {
        var source = new GatedOverlaySource
        {
            Tracks = [MakeTrack(trackId, videoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable))],
        };
        source.PointsByTrack[trackId] = [.. Enumerable.Range(0, 520).Select(f => MakePoint(trackId, f, 100 + f))];
        return source;
    }

    [Fact]
    public Task Playing_near_the_end_of_a_window_reads_the_next_window_in_the_background_and_pausing_does_not() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync(frames: 600);
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var source = TwoWindowSource(Guid.NewGuid(), bound.VideoId);
        vm.OverlaySourceOverride = source;
        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => vm.OverlayCache.StoreReadCount == 1, "window 0");

        // Paused near the end of window 0 (frame 200 of 0..249): no read-ahead.
        await player.SeekAsync(200, CancellationToken.None);
        await Sta.DrainAsync();
        await WaitUntilAsync(() => video.PresentedFrame == 200 && video.Overlays.Count == 1, "the box of frame 200");
        await Task.Delay(300);
        Assert.Equal(1, vm.OverlayCache.StoreReadCount);
        Assert.False(vm.OverlayCache.TryGetCached(bound.VideoId, 300, out _));

        // Playing from there: window 1 (250..499) is read ahead of the user reaching it.
        player.Play();
        try
        {
            await WaitUntilAsync(() => vm.OverlayCache.TryGetCached(bound.VideoId, 300, out _), "window 1 read ahead");
        }
        finally
        {
            player.Pause();
        }

        Assert.Equal(2, vm.OverlayCache.StoreReadCount);
        Assert.True(video.PresentedFrame < 250, "the read-ahead must have happened before the playhead reached window 1");
    });

    [Fact]
    public Task Leaving_the_page_or_closing_while_the_read_ahead_is_running_ends_it_quietly_and_stores_and_draws_nothing() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync(frames: 600);
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        var vm = new ReviewTracksViewModel(video, project);
        var source = TwoWindowSource(Guid.NewGuid(), bound.VideoId);
        vm.OverlaySourceOverride = source;
        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => vm.OverlayCache.StoreReadCount == 1, "window 0");
        await player.SeekAsync(200, CancellationToken.None);
        await Sta.DrainAsync();
        await WaitUntilAsync(() => video.PresentedFrame == 200 && video.Overlays.Count == 1, "the box of frame 200");

        source.Hold(); // the read-ahead of window 1 starts and waits inside Storage
        player.Play();
        try
        {
            await WaitUntilAsync(() => source.HeldReads >= 1, "the read-ahead to start");
        }
        finally
        {
            player.Pause();
        }

        vm.SetActive(false); // the page is left while the read is still running
        source.Release();
        await Task.Delay(300);
        Assert.False(vm.OverlayCache.TryGetCached(bound.VideoId, 300, out _)); // the read was cancelled: its window is not stored
        Assert.Empty(video.Overlays);

        // Closing the program: stops cleanly, does not throw, and does not wait for anything that cannot finish.
        var shutdown = vm.StopForShutdownAsync();
        Assert.True(await Task.WhenAny(shutdown, Task.Delay(5000)) == shutdown, "StopForShutdownAsync must finish");
        await shutdown;
        vm.Dispose();
        vm.Dispose(); // twice is fine
    });

    [Fact]
    public Task Closing_waits_for_a_read_ahead_that_is_still_inside_Storage_even_when_later_frames_asked_for_it_again_and_still_ends_within_the_cap() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync(frames: 600);
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var source = TwoWindowSource(Guid.NewGuid(), bound.VideoId);
        vm.OverlaySourceOverride = source;
        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => vm.OverlayCache.StoreReadCount == 1, "window 0");
        await player.SeekAsync(200, CancellationToken.None);
        await Sta.DrainAsync();
        await WaitUntilAsync(() => video.PresentedFrame == 200 && video.Overlays.Count == 1, "the box of frame 200");

        source.Hold(); // the read-ahead of window 1 starts and waits inside Storage
        player.Play();
        long startedAt;
        try
        {
            await WaitUntilAsync(() => source.HeldReads >= 1, "the read-ahead to start");
            startedAt = video.PresentedFrame;
            // The playhead moves on: every presented frame near the window end asks for the same read-ahead again (it is still running, so nothing new starts).
            await WaitUntilAsync(() => video.PresentedFrame >= startedAt + 3, "a few more frames");
        }
        finally
        {
            player.Pause();
        }

        Assert.Equal(1, source.HeldReads);
        var shutdown = vm.StopForShutdownAsync();
        await Task.Delay(500);
        Assert.False(shutdown.IsCompleted, "StopForShutdownAsync must wait for the read that is still inside Storage");

        // The wait has a cap: with the read still held it ends (about 2 s), without throwing.
        Assert.True(await Task.WhenAny(shutdown, Task.Delay(6000)) == shutdown, "StopForShutdownAsync must end within its cap");
        await shutdown;
        source.Release();
    });

    [Fact]
    public Task A_read_that_cannot_finish_because_the_cache_keeps_being_invalidated_ends_as_failed_not_as_loading_forever() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var trackId = Guid.NewGuid();
        var source = new GatedOverlaySource
        {
            Tracks = [MakeTrack(trackId, bound.VideoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable))],
        };
        source.PointsByTrack[trackId] = [MakePoint(trackId, 0, 100)];
        vm.OverlaySourceOverride = source;
        vm.OverlayCache.StorageCallObserver = _ => vm.OverlayCache.Invalidate(); // a CV import "finishes" during every read: three lost races in a row

        vm.SetActive(false);
        vm.SetActive(true);

        var failed = Loc.Instance.Format(Strings.ReviewOverlayStatusFailed, "0");
        await WaitUntilAsync(() => vm.OverlayStatusText == failed, "the Failed status");
        Assert.Empty(video.Overlays);
        Assert.NotEqual(Loc.Instance.Format(Strings.ReviewOverlayStatusLoading, "0"), vm.OverlayStatusText);

        // Hiding and showing the boxes again starts clean: the failed state is gone and the frame's box is drawn.
        vm.IsOverlayVisible = false;
        Assert.Equal(Loc.Instance[Strings.ReviewOverlayStatusHidden], vm.OverlayStatusText);
        vm.OverlayCache.StorageCallObserver = null;
        vm.IsOverlayVisible = true;
        await WaitUntilAsync(() => video.Overlays.Count == 1, "the box of frame 0");
        Assert.Equal(Loc.Instance.Format(Strings.ReviewOverlayStatusCount, "0", "1"), vm.OverlayStatusText);
    });

    [Fact]
    public Task Hiding_the_boxes_while_a_frame_is_loading_stops_that_read_from_drawing_and_resets_the_loading_state() => Sta.RunAsync(async () =>
    {
        var (project, video, player, bound, _) = await SetupOpenProjectWithVideoAsync();
        var info = await player.OpenAsync(bound.PathText, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        using var vm = new ReviewTracksViewModel(video, project);
        var trackId = Guid.NewGuid();
        var source = new GatedOverlaySource
        {
            Tracks = [MakeTrack(trackId, bound.VideoId, Guid.NewGuid(), 1, Known.Unknown<Guid>(UnknownReason.NotApplicable))],
        };
        source.PointsByTrack[trackId] = [MakePoint(trackId, 0, 100)];
        vm.OverlaySourceOverride = source;
        source.Hold();
        vm.SetActive(false);
        vm.SetActive(true);
        await WaitUntilAsync(() => source.HeldReads >= 1, "the read of frame 0 to start");
        Assert.Equal(Loc.Instance.Format(Strings.ReviewOverlayStatusLoading, "0"), vm.OverlayStatusText);

        vm.IsOverlayVisible = false;
        source.Release();
        await Task.Delay(300);
        Assert.Empty(video.Overlays); // the read finished while hidden: nothing is drawn

        // Shown again: not "loading" any more, the frame is read (from the cache or again) and drawn.
        vm.IsOverlayVisible = true;
        await WaitUntilAsync(() => video.Overlays.Count == 1, "the box of frame 0");
        Assert.Equal(Loc.Instance.Format(Strings.ReviewOverlayStatusCount, "0", "1"), vm.OverlayStatusText);
    });

    private sealed class GatedOverlaySource : ITrackOverlaySource
    {
        private TaskCompletionSource? _gate;
        private int _held;

        public IReadOnlyList<Track> Tracks { get; init; } = [];
        public Dictionary<Guid, IReadOnlyList<TrackPoint>> PointsByTrack { get; } = [];

        /// <summary>Number of reads that arrived while the gate was closed.</summary>
        public int HeldReads => Volatile.Read(ref _held);

        public void Hold() => Volatile.Write(ref _gate, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        public void Release() => Interlocked.Exchange(ref _gate, null)?.SetResult();

        public IReadOnlyList<Track> ListTracks(VideoId videoId) => Tracks;
        public IReadOnlyList<Sptb.Domain.CvRun> ListCvRuns(VideoId videoId) => [];
        public IReadOnlyList<Domain.Match> ListMatches() => [];

        public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame)
        {
            if (Volatile.Read(ref _gate) is { } gate)
            {
                Interlocked.Increment(ref _held);
                gate.Task.Wait(TimeSpan.FromSeconds(20));
            }

            return [.. PointsByTrack.Values.SelectMany(p => p).Where(p => p.Frame >= startFrame && p.Frame <= endFrame).OrderBy(p => p.Frame).ThenBy(p => p.TrackId)];
        }
    }

    private sealed class FakeOverlaySource : ITrackOverlaySource
    {
        public IReadOnlyList<Track> Tracks { get; init; } = [];
        public IReadOnlyList<Sptb.Domain.CvRun> CvRuns { get; init; } = [];
        public IReadOnlyList<Domain.Match> Matches { get; init; } = [];
        public Dictionary<Guid, IReadOnlyList<TrackPoint>> PointsByTrack { get; } = [];

        public IReadOnlyList<Track> ListTracks(VideoId videoId) => Tracks;
        public IReadOnlyList<Sptb.Domain.CvRun> ListCvRuns(VideoId videoId) => CvRuns;
        public IReadOnlyList<Domain.Match> ListMatches() => Matches;
        public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame) =>
            [.. PointsByTrack.Values.SelectMany(p => p).Where(p => p.Frame >= startFrame && p.Frame <= endFrame).OrderBy(p => p.Frame).ThenBy(p => p.TrackId)];
    }

    private static Track MakeTrack(Guid id, VideoId videoId, Guid runId, long cvTrackId, Known<Guid> teamId) => new()
    {
        Id = id,
        VideoId = videoId,
        CvRunId = runId,
        CvTrackId = cvTrackId,
        IsPinned = false,
        NeedsReview = false,
        Role = Known.Of(TrackRole.Player),
        TeamId = teamId,
        TeamConfidence = Known.Of(0.9),
        KitColourLab = Known.Unknown<LabColour>(UnknownReason.NotTagged),
        PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
        IdentitySource = Source.Cv,
        Source = Source.Cv,
        Confidence = Known.Of(0.9),
    };

    private static TrackPoint MakePoint(Guid trackId, long frame, double x1) => new()
    {
        TrackId = trackId,
        Frame = frame,
        BBox = new ImageBox(x1, 30, x1 + 40, 120),
        Foot = new ImagePoint(x1 + 20, 120),
        Pitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration),
        InPitch = Known.Unknown<bool>(UnknownReason.MissingData),
        Source = Source.Cv,
        Confidence = Known.Of(0.8),
    };

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
