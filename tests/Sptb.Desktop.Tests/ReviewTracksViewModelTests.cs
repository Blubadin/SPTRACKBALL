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
using Sptb.Desktop.Project;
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

    private async Task<(ProjectViewModel Project, VideoViewModel Video, FakeVideoPlayer Player, BoundVideoViewModel Bound, VerifiedVideo Verified)> SetupOpenProjectWithVideoAsync(bool cfr = true)
    {
        var videoPath = Path.Combine(_dir, "clip.mp4");
        await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4, 5, 6, 7, 8]);

        var player = new FakeVideoPlayer(1280, 384, 60, 25, 1);
        _disposables.Add(player);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        _disposables.Add(video);
        var verifier = new StubVerifier(cfr, 60);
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

    private sealed class FakeOverlaySource : ITrackOverlaySource
    {
        public IReadOnlyList<Track> Tracks { get; init; } = [];
        public IReadOnlyList<Sptb.Domain.CvRun> CvRuns { get; init; } = [];
        public IReadOnlyList<Domain.Match> Matches { get; init; } = [];
        public Dictionary<Guid, IReadOnlyList<TrackPoint>> PointsByTrack { get; } = [];

        public IReadOnlyList<Track> ListTracks(VideoId videoId) => Tracks;
        public IReadOnlyList<Sptb.Domain.CvRun> ListCvRuns(VideoId videoId) => CvRuns;
        public IReadOnlyList<Domain.Match> ListMatches() => Matches;
        public IReadOnlyList<TrackPoint> ListTrackPoints(Guid trackId) => PointsByTrack.TryGetValue(trackId, out var list) ? list : [];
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
