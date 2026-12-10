using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Sptb.Desktop.Analyze;
using Sptb.Desktop.Export;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Present;
using Sptb.Desktop.Project;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Domain;
using Sptb.Media;
using Sptb.Storage;
using Sptb.Storage.Export;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T23: the export panel of the Analyze page: what it asks the store for, progress, cancel, errors in both languages, and the close question while an export runs (F-32).</summary>
public sealed class DataExportViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t23-" + Guid.NewGuid().ToString("N"));

    public DataExportViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // a temp folder that is still locked is removed by the system later
        }
    }

    private sealed class NoVerifier : IVideoVerifier
    {
        public Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private async Task<ProjectViewModel> OpenProjectAsync(bool withMatch = true)
    {
        var project = new ProjectViewModel(
            new ProjectStoreOpener(),
            new TagPageViewModelTests.NoRecentProjects(),
            new TagPageViewModelTests.NoProjectPicker(),
            new TagPageViewModelTests.NoVideoPicker(),
            ProjectFolderAdvisor.Default,
            new NoVerifier());
        await project.CreateAsync(Path.Combine(_dir, "p.sptb"));
        if (withMatch)
        {
            var store = project.Store!;
            await Task.Run(() => ActiveMatchResolver.EnsureActiveMatch(store, "test"));
        }

        return project;
    }

    private static ExportResult Fake(ExportRequest request) => new(request.DestinationFolder, [new ExportFile("events.csv", "table", "csv", "events", 0, 10, new string('a', 64))], new string('b', 64), 2);

    [Fact]
    public void The_folder_name_has_the_match_and_the_time_and_is_safe_in_a_path()
    {
        var at = new DateTime(2026, 12, 10, 9, 5, 7, DateTimeKind.Local);
        Assert.Equal("sptb-export_match_20261210-090507", DataExportViewModel.FolderNameFor(ActiveMatchResolver.PlaceholderTitle, at));
        Assert.Equal("sptb-export_match_20261210-090507", DataExportViewModel.FolderNameFor("  ", at));
        Assert.Equal("sptb-export_Home_v_Away_20261210-090507", DataExportViewModel.FolderNameFor("Home v Away", at));
        var odd = DataExportViewModel.FolderNameFor("a/b:c*d?\"e<f>g|h\\i", at);
        Assert.DoesNotContain(odd, c => Path.GetInvalidFileNameChars().Contains(c));
        var thai = DataExportViewModel.FolderNameFor("ศึกบอลมหาวิทยาลัย", at);
        Assert.Contains("ศึกบอล", thai, StringComparison.Ordinal);
        Assert.True(DataExportViewModel.FolderNameFor(new string('x', 500), at).Length < 90);
    }

    [Fact]
    public Task A_run_asks_the_store_for_the_active_match_with_the_chosen_options_into_a_new_sub_folder() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var parent = Path.Combine(_dir, "out");
        ExportRequest? seen = null;
        var thread = -1;
        var uiThread = Environment.CurrentManagedThreadId;
        var vm = new DataExportViewModel(project, null, (store, request, progress, token) =>
        {
            seen = request;
            thread = Environment.CurrentManagedThreadId;
            progress.Report(new ExportProgress("tables", "events", 50, 100));
            return Fake(request);
        }, parent, () => new DateTime(2026, 12, 10, 9, 5, 7));
        vm.Parquet = false;
        vm.Sportscode = false;
        vm.IncludeDeletedTracks = true;

        await vm.StartCommand.ExecuteAsync();
        await Sta.DrainAsync();

        Assert.NotNull(seen);
        Assert.NotEqual(uiThread, thread);
        Assert.Equal(Path.Combine(parent, "sptb-export_match_20261210-090507"), seen!.DestinationFolder);
        Assert.Equal(ActiveMatchResolver.Resolve(project.Store!)!.Id, seen.MatchId);
        Assert.True(seen.Csv);
        Assert.False(seen.Parquet);
        Assert.False(seen.Sportscode);
        Assert.True(seen.IncludeDeletedTracks);
        Assert.False(string.IsNullOrWhiteSpace(seen.AppVersion));
        Assert.NotNull(seen.Derivations.AttackNormalize);
        Assert.False(vm.IsRunning);
        Assert.False(vm.HasError);
        Assert.Equal(100, vm.ProgressValue);
        Assert.Contains("sptb-export_match_20261210-090507", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("2", vm.StatusText, StringComparison.Ordinal); // two events without an exact time are named
    });

    [Fact]
    public Task The_export_is_refused_while_the_pitch_positions_are_still_being_calculated() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var calls = 0;
        var pending = true;
        var vm = new DataExportViewModel(project, null, (s, r, p, t) =>
        {
            calls++;
            return Fake(r);
        }, Path.Combine(_dir, "out")) { ProjectionPending = () => pending };

        await vm.StartCommand.ExecuteAsync();
        Assert.Equal(0, calls);
        Assert.True(vm.HasError);
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.ExportProjectionPending], vm.ErrorText);
        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Matches("[\u0E00-\u0E7F]", vm.ErrorText);
        }
        finally
        {
            Loc.Instance.Language = old;
        }

        pending = false;
        await vm.StartCommand.ExecuteAsync();
        Assert.Equal(1, calls);
        Assert.False(vm.HasError);
    });

    [Fact]
    public Task The_request_carries_the_fingerprint_of_the_calibration_inputs_of_every_video() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var video = VideoId.Parse(new string('9', 64));
        await Task.Run(() => project.Store!.BindVideo(ReviewTracksConfigAndCacheTests.MakeVerified(video.Hex, 600, cfr: true, decoded: 600, width: 1280, height: 720), @"C:\video\v.mp4", "test"));
        ExportRequest? seen = null;
        var vm = new DataExportViewModel(project, null, (s, r, p, t) =>
        {
            seen = r;
            return Fake(r);
        }, Path.Combine(_dir, "out"));
        await vm.StartCommand.ExecuteAsync();

        Assert.NotNull(seen?.CurrentProjectionFingerprints);
        var expected = Sptb.Analytics.Projection.TrackPitchProjector.Create([], Known.Unknown<double>(UnknownReason.NotTagged), Known.Unknown<double>(UnknownReason.NotTagged), 1280, 720).Fingerprint;
        Assert.Equal(expected, Assert.Single(seen!.CurrentProjectionFingerprints!)!.Value);
        Assert.Equal(video.Hex, seen.CurrentProjectionFingerprints!.Keys.Single());
    });

    [Fact]
    public Task Two_exports_started_in_the_same_second_do_not_share_a_folder() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var folders = new List<string>();
        var vm = new DataExportViewModel(project, null, (s, r, p, t) =>
        {
            folders.Add(r.DestinationFolder);
            Directory.CreateDirectory(r.DestinationFolder); // what a real export leaves behind
            return Fake(r);
        }, Path.Combine(_dir, "out"), () => new DateTime(2026, 12, 10, 9, 5, 7));
        await vm.StartCommand.ExecuteAsync();
        await vm.StartCommand.ExecuteAsync();
        await vm.StartCommand.ExecuteAsync();
        Assert.Equal(
            [Path.Combine(_dir, "out", "sptb-export_match_20261210-090507"), Path.Combine(_dir, "out", "sptb-export_match_20261210-090507_2"), Path.Combine(_dir, "out", "sptb-export_match_20261210-090507_3")],
            folders);
    });

    [Fact]
    public Task Progress_reaches_the_page_while_the_export_runs_and_cancel_stops_it_without_an_error() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var inside = new ManualResetEventSlim();
        var vm = new DataExportViewModel(project, null, (store, request, progress, token) =>
        {
            progress.Report(new ExportProgress("tables", "events", 25, 100));
            inside.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
            token.ThrowIfCancellationRequested();
            return Fake(request);
        }, Path.Combine(_dir, "out"));

        var run = vm.StartCommand.ExecuteAsync();
        Assert.True(await Task.Run(() => inside.Wait(TimeSpan.FromSeconds(20))));
        for (var i = 0; i < 100 && vm.ProgressValue < 25; i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(10);
        }

        Assert.True(vm.IsRunning);
        Assert.False(vm.CanStart);
        Assert.Equal(25, vm.ProgressValue);
        Assert.Contains("25", vm.ProgressText, StringComparison.Ordinal);
        Assert.True(vm.CancelCommand.CanExecute(null));

        vm.CancelCommand.Execute(null);
        await run;
        await Sta.DrainAsync();

        Assert.False(vm.IsRunning);
        Assert.False(vm.HasError);
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.ExportCancelled], vm.StatusText);
        Assert.Equal(0, vm.ProgressValue);
    });

    [Fact]
    public Task Mistakes_are_shown_as_text_and_nothing_runs() => Sta.RunAsync(async () =>
    {
        var calls = 0;
        DataExportViewModel Make(ProjectViewModel? project, string folder) => new(project, null, (s, r, p, t) =>
        {
            calls++;
            return Fake(r);
        }, folder);

        var none = Make(null, @"C:\x");
        Assert.False(none.CanStart);
        await none.StartCommand.ExecuteAsync();
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.ExportNoProject], none.ErrorText);

        var project = await OpenProjectAsync();
        var relative = Make(project, "relative\\folder");
        await relative.StartCommand.ExecuteAsync();
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.ExportFolderInvalid], relative.ErrorText);

        var noFormat = Make(project, Path.Combine(_dir, "o"));
        noFormat.Csv = false;
        noFormat.Parquet = false;
        Assert.False(noFormat.CanStart);
        await noFormat.StartCommand.ExecuteAsync();
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.ExportNoFormat], noFormat.ErrorText);

        var empty = await OpenProjectAsyncInOtherFolder();
        var noMatch = Make(empty, Path.Combine(_dir, "o"));
        await noMatch.StartCommand.ExecuteAsync();
        Assert.Equal(Loc.Instance[Sptb.Desktop.Resources.Strings.ExportNoMatch], noMatch.ErrorText);
        Assert.True(noMatch.HasError);
        Assert.False(noMatch.IsRunning);
        Assert.Equal(0, calls);
    });

    private async Task<ProjectViewModel> OpenProjectAsyncInOtherFolder()
    {
        var project = new ProjectViewModel(
            new ProjectStoreOpener(),
            new TagPageViewModelTests.NoRecentProjects(),
            new TagPageViewModelTests.NoProjectPicker(),
            new TagPageViewModelTests.NoVideoPicker(),
            ProjectFolderAdvisor.Default,
            new NoVerifier());
        await project.CreateAsync(Path.Combine(_dir, "empty.sptb"));
        return project;
    }

    [Fact]
    public Task A_store_failure_is_shown_with_its_reason_and_the_error_follows_the_language() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var vm = new DataExportViewModel(project, null, (s, r, p, t) => throw new StorageException(ExportErrorCodes.DestinationNotEmpty, "the folder is not empty"), Path.Combine(_dir, "o"));
        await vm.StartCommand.ExecuteAsync();
        Assert.True(vm.HasError);
        Assert.Contains("the folder is not empty", vm.ErrorText, StringComparison.Ordinal);
        Assert.False(vm.IsRunning);

        var other = new DataExportViewModel(project, null, (s, r, p, t) => throw new InvalidOperationException("disk gone"), Path.Combine(_dir, "o"));
        await other.StartCommand.ExecuteAsync();
        Assert.Contains("disk gone", other.ErrorText, StringComparison.Ordinal);

        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var english = other.ErrorText;
            Loc.Instance.Language = AppLanguage.Thai;
            var thai = other.ErrorText;
            Assert.NotEqual(english, thai);
            Assert.Matches("[\u0E00-\u0E7F]", thai);
            Assert.Contains("disk gone", thai, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task Browse_puts_the_chosen_folder_in_the_box_and_a_cancelled_dialog_changes_nothing() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var picked = Path.Combine(_dir, "picked");
        var vm = new DataExportViewModel(project, new FixedFolderPicker(picked), null, Path.Combine(_dir, "first"));
        vm.BrowseCommand.Execute(null);
        Assert.Equal(picked, vm.ExportFolder);
        var cancelled = new DataExportViewModel(project, new FixedFolderPicker(null), null, Path.Combine(_dir, "first"));
        cancelled.BrowseCommand.Execute(null);
        Assert.Equal(Path.Combine(_dir, "first"), cancelled.ExportFolder);
    });

    [Fact]
    public Task The_real_export_of_a_new_project_writes_a_complete_folder_and_leaves_no_temporary_folder() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var parent = Path.Combine(_dir, "real");
        var vm = new DataExportViewModel(project, null, null, parent);
        await vm.StartCommand.ExecuteAsync();
        await Sta.DrainAsync();

        Assert.False(vm.HasError, vm.ErrorText);
        var folders = Directory.GetDirectories(parent);
        var folder = Assert.Single(folders);
        Assert.StartsWith("sptb-export_match_", Path.GetFileName(folder), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(folder, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(folder, "events.csv")));
        Assert.True(File.Exists(Path.Combine(folder, "events.parquet")));
        Assert.True(File.Exists(Path.Combine(folder, "data_dictionary.csv")));
        Assert.Empty(Directory.GetFileSystemEntries(parent, ".sptb-*"));
    });

    [Fact]
    public Task Stopping_for_shutdown_cancels_a_running_export_and_waits_for_it() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        var inside = new ManualResetEventSlim();
        var finished = false;
        var vm = new DataExportViewModel(project, null, (store, request, progress, token) =>
        {
            inside.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
            Thread.Sleep(100); // clean-up time
            finished = true;
            token.ThrowIfCancellationRequested();
            return Fake(request);
        }, Path.Combine(_dir, "out"));
        _ = vm.StartCommand.ExecuteAsync();
        Assert.True(await Task.Run(() => inside.Wait(TimeSpan.FromSeconds(20))));
        Assert.True(vm.IsRunning);

        await vm.StopForShutdownAsync(TimeSpan.FromSeconds(10));
        Assert.True(finished, "shutdown must wait until the worker has cleaned up");
        await Sta.DrainAsync();
        Assert.False(vm.IsRunning);
    });

    [Fact]
    public Task Closing_the_window_during_a_data_export_asks_first_no_keeps_it_going_and_yes_cancels_it_then_closes() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        var import = new ImportPageViewModel(rig.Player, new TagPageViewModelTests.NoVideoPicker(), rig.Video, simulatedPlayer: true, project: rig.Project);
        var shell = new ShellViewModel(rig.Video, import, new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark), simulatedPlayer: true);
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
        var store = rig.Project.Store!;
        await Task.Run(() => ActiveMatchResolver.EnsureActiveMatch(store, "test"));

        var export = shell.AnalyzePage.Export!;
        Assert.NotNull(export.ProjectionPending); // the shell tells the panel when the pitch positions are being recalculated
        var inside = new ManualResetEventSlim();
        var cancelledSeen = false;
        export.ExportRunner = (s, request, progress, token) =>
        {
            inside.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
            cancelledSeen = token.IsCancellationRequested;
            token.ThrowIfCancellationRequested();
            return Fake(request);
        };
        export.ExportFolder = Path.Combine(_dir, "out");
        Assert.False(shell.IsExportRunning);
        _ = export.StartCommand.ExecuteAsync();
        Assert.True(await Task.Run(() => inside.Wait(TimeSpan.FromSeconds(20))));
        Assert.True(shell.IsDataExportRunning);
        Assert.False(shell.IsClipExportRunning);
        Assert.True(shell.IsExportRunning);

        var asked = 0;
        var answer = false;
        window.ConfirmCloseWhileExporting = () =>
        {
            asked++;
            return answer;
        };
        window.ConfirmCloseWhileCvRunning = () => throw new InvalidOperationException("no CV is running");
        window.Close();
        await Sta.DrainAsync();
        Assert.Equal(1, asked);
        Assert.True(window.IsVisible);
        Assert.True(export.IsRunning);
        Assert.False(cancelledSeen);

        answer = true;
        window.Close();
        for (var i = 0; i < 200 && window.IsVisible; i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(25);
        }

        Assert.Equal(2, asked);
        Assert.False(window.IsVisible);
        Assert.True(cancelledSeen);
        Assert.False(export.IsRunning);
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }

    [Fact]
    public Task The_analyze_page_shows_the_export_panel_with_every_control_in_the_automation_tree_in_both_languages() => Sta.RunAsync(async () =>
    {
        var project = await OpenProjectAsync();
        using var analyze = new AnalyzeViewModel(project) { Export = new DataExportViewModel(project, null, null, Path.Combine(_dir, "o")) };
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        analyze.StageScheduler = AnalyzeViewModel.DispatcherScheduler(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var page = new AnalyzePage { DataContext = analyze };
        var window = new Window { Content = page, Width = 1000, Height = 700, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        var old = Loc.Instance.Language;
        try
        {
            window.Show();
            await Sta.DrainAsync();
            var ids = (DependencyObject root) => Descendants(root).OfType<UIElement>().Select(e => (Element: e, Id: AutomationProperties.GetAutomationId(e))).Where(x => x.Id.StartsWith("Analyze.Export.", StringComparison.Ordinal)).ToList();

            var toggle = ids(page).Single(x => x.Id == AutomationIds.AnalyzeExportToggle).Element;
            Assert.Equal(Visibility.Visible, toggle.Visibility);
            Assert.False(analyze.Export!.IsPanelOpen);
            Assert.Equal(Visibility.Collapsed, ids(page).Single(x => x.Id == AutomationIds.AnalyzeExportPanel).Element.Visibility); // closed until the button is pressed
            Assert.False(ids(page).Single(x => x.Id == AutomationIds.AnalyzeExportPanel).Element.IsVisible);
            Assert.True(analyze.Export.ToggleCommand.CanExecute(null));
            analyze.Export.ToggleCommand.Execute(null);
            await Sta.DrainAsync();

            string[] expected =
            [
                AutomationIds.AnalyzeExportPanel, AutomationIds.AnalyzeExportFolder, AutomationIds.AnalyzeExportBrowse, AutomationIds.AnalyzeExportCsv, AutomationIds.AnalyzeExportParquet,
                AutomationIds.AnalyzeExportSportscode, AutomationIds.AnalyzeExportDeletedTracks, AutomationIds.AnalyzeExportStart, AutomationIds.AnalyzeExportCancel, AutomationIds.AnalyzeExportProgress,
                AutomationIds.AnalyzeExportProgressText, AutomationIds.AnalyzeExportStatus,
            ];
            var found = ids(page);
            foreach (var id in expected)
            {
                var element = found.SingleOrDefault(x => x.Id == id).Element;
                Assert.NotNull(element);
                Assert.True(element.IsVisible, id);
                var peer = UIElementAutomationPeer.CreatePeerForElement(element);
                Assert.NotNull(peer);
                Assert.Equal(id, peer.GetAutomationId());
            }

            foreach (var language in new[] { AppLanguage.English, AppLanguage.Thai })
            {
                Loc.Instance.Language = language;
                await Sta.DrainAsync();
                foreach (var id in new[] { AutomationIds.AnalyzeExportToggle, AutomationIds.AnalyzeExportBrowse, AutomationIds.AnalyzeExportStart, AutomationIds.AnalyzeExportCancel, AutomationIds.AnalyzeExportCsv, AutomationIds.AnalyzeExportFolder })
                {
                    var element = ids(page).Single(x => x.Id == id).Element;
                    var name = UIElementAutomationPeer.CreatePeerForElement(element)!.GetName();
                    Assert.False(string.IsNullOrWhiteSpace(name), $"{id} has no name in {language}");
                    if (language == AppLanguage.Thai)
                    {
                        Assert.Matches("[\u0E00-\u0E7F]", name);
                    }
                }
            }

            // the error line appears only with an error
            Assert.Equal(Visibility.Collapsed, ids(page).Single(x => x.Id == AutomationIds.AnalyzeExportError).Element.Visibility);
        }
        finally
        {
            Loc.Instance.Language = old;
            window.Close();
        }
    });

    [Fact]
    public void The_derivations_match_the_functions_of_the_analyze_page()
    {
        var d = ExportDerivationsFactory.Create();
        var unknown = d.AttackNormalize(Known.Unknown<PitchPoint>(UnknownReason.NotObserved), Known.Of(PlayDirection.TowardG2), Known.Of(105.0), Known.Of(68.0));
        Assert.False(unknown.IsKnown);
        Assert.Equal(UnknownReason.NotObserved, unknown.Reason);
        var same = d.AttackNormalize(Known.Of(new PitchPoint(10, 20)), Known.Of(PlayDirection.TowardG2), Known.Of(105.0), Known.Of(68.0));
        Assert.Equal(new PitchPoint(10, 20), same.TryGetValue(out var p) ? p : default);
        var turned = d.AttackNormalize(Known.Of(new PitchPoint(10, 20)), Known.Of(PlayDirection.TowardG1), Known.Of(105.0), Known.Of(68.0));
        Assert.Equal(new PitchPoint(95, 48), turned.TryGetValue(out var q) ? q : default);
        var notTagged = d.SpadlCategory(Known.Unknown<string>(UnknownReason.NotTagged), "X");
        Assert.Equal(UnknownReason.NotTagged, notTagged.Reason);
    }
}
