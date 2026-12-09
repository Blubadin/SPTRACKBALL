using System.Windows;
using System.Windows.Input;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Present;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T33 (F-32): closing the window while clips are being exported asks first; "no" keeps the window and the export, "yes" cancels the export cleanly, then Tag still saves before the window closes.</summary>
public sealed class ExportCloseConfirmTests
{
    private sealed class Setup : IDisposable
    {
        private readonly TagPageViewModelTests.TagRig _rig;

        public Setup(TagPageViewModelTests.TagRig rig, ExportingPlayer player, ShellViewModel shell, MainWindow window, PresentPageViewModel present, string exportDir)
        {
            _rig = rig;
            Player = player;
            Shell = shell;
            Window = window;
            Present = present;
            ExportDir = exportDir;
        }

        public ExportingPlayer Player { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window { get; }

        public PresentPageViewModel Present { get; }

        public string ExportDir { get; }

        public TagPageViewModelTests.TagRig Rig => _rig;

        public void Dispose()
        {
            Window.ConfirmCloseWhileExporting = null;
            Window.ConfirmCloseWhileCvRunning = null;
            if (Window.IsVisible)
            {
                Window.Close();
            }
        }
    }

    private static void Press(TagPageViewModel tag, Key key)
    {
        Assert.True(tag.HandlePreviewKeyDown(key, ModifierKeys.None, false, false, false));
        tag.HandleKeyUp(key);
    }

    /// <summary>A window on a project with two tagged events in a playlist; the export of that playlist is started (each clip waits for <paramref name="gate"/>).</summary>
    private static async Task<Setup> StartExportAsync(TagPageViewModelTests.TagRig rig, TaskCompletionSource gate, TaskCompletionSource firstClipStarted)
    {
        var player = new ExportingPlayer(rig.Player);
        var import = new ImportPageViewModel(player, new TagPageViewModelTests.NoVideoPicker(), rig.Video, simulatedPlayer: true, project: rig.Project);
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

        // Two events tagged on the Tag page (the outcome picker is closed again each time).
        shell.Select(WorkspaceId.Tag);
        await Sta.DrainAsync();
        var tag = shell.TagPage;
        await tag.FlushPendingWritesAsync();
        foreach (var frame in new long[] { 100, 300 })
        {
            await rig.Video.GoToFrameAsync(frame);
            await Sta.DrainAsync();
            Press(tag, Key.D1);
            Press(tag, Key.Escape);
            await tag.FlushPendingWritesAsync();
            tag.CancelOutcomeCommand.Execute(null);
            await tag.FlushPendingWritesAsync();
        }

        var store = rig.Project.Store!;
        var match = Assert.Single(store.ListMatches());
        var eventIds = store.ListEvents(match.Id).Select(e => e.Id).ToList();
        Assert.Equal(2, eventIds.Count);
        var playlist = Guid.NewGuid();
        await Task.Run(() =>
        {
            store.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), "test", playlist, "Export me"));
            store.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), "test", playlist, eventIds));
        });

        shell.Select(WorkspaceId.Present);
        var present = (PresentPageViewModel)shell.CurrentPage;
        for (var i = 0; i < 100 && present.Playlists.Count == 0; i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(20);
        }

        present.SelectedPlaylist = present.Playlists.Single();
        for (var i = 0; i < 100 && present.Items.Count < 2; i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(20);
        }

        Assert.Equal(2, present.Items.Count);
        var exportDir = Path.Combine(Path.GetDirectoryName(rig.VideoFilePath)!, "export");
        present.ExportFolder = exportDir;

        player.OnExport = async (start, end, path, preferred, progress, ct) =>
        {
            await File.WriteAllTextAsync(path + ".partial", "half", CancellationToken.None);
            firstClipStarted.TrySetResult();
            try
            {
                await gate.Task.WaitAsync(ct);
                File.Move(path + ".partial", path);
            }
            catch (OperationCanceledException)
            {
                File.Delete(path + ".partial"); // what the real player does when it is cancelled
                throw;
            }

            return preferred;
        };
        _ = present.ExportCommand.ExecuteAsync();
        await firstClipStarted.Task;
        Assert.True(shell.IsExportRunning);

        shell.Select(WorkspaceId.Tag); // the export goes on while another page is shown
        await Sta.DrainAsync();
        return new Setup(rig, player, shell, window, present, exportDir);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(25);
        }

        Assert.True(condition(), what);
    }

    [Fact]
    public Task Answering_no_keeps_the_window_open_and_the_export_runs_on_until_every_clip_is_written() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var s = await StartExportAsync(rig, gate, started);

        var asked = 0;
        s.Window.ConfirmCloseWhileExporting = () =>
        {
            asked++;
            return false;
        };
        s.Window.ConfirmCloseWhileCvRunning = () => throw new InvalidOperationException("no CV is running: the CV question must not be asked");
        s.Window.Close();
        await Sta.DrainAsync();

        Assert.Equal(1, asked);
        Assert.True(s.Window.IsVisible);
        Assert.True(s.Window.IsEnabled);
        Assert.True(s.Shell.IsExportRunning);

        gate.SetResult();
        await WaitUntilAsync(() => !s.Shell.IsExportRunning, "the export must finish");
        var files = Directory.GetFiles(s.ExportDir).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(2, files.Length);
        Assert.StartsWith("001_SHOT_", files[0], StringComparison.Ordinal);
        Assert.StartsWith("002_SHOT_", files[1], StringComparison.Ordinal);
        Assert.All(files, f => Assert.EndsWith(".mp4", f, StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(s.ExportDir, "*.partial"));
        Assert.True(s.Window.IsVisible);
    });

    [Fact]
    public Task Answering_yes_cancels_the_export_leaves_no_partial_file_closes_the_window_and_tag_still_saves_first() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var s = await StartExportAsync(rig, gate, started);

        // A third event whose outcome picker is still open: Tag has something to save.
        await rig.Video.GoToFrameAsync(500);
        await Sta.DrainAsync();
        var tag = s.Shell.TagPage;
        Press(tag, Key.D1);
        Press(tag, Key.Escape);
        Press(tag, Key.E); // highlight "goal" (not confirmed)
        Assert.True(tag.IsOutcomePickerOpen);
        Assert.True(s.Shell.HasPendingTagWork);

        var asked = 0;
        s.Window.ConfirmCloseWhileExporting = () =>
        {
            asked++;
            return true;
        };
        var closed = new TaskCompletionSource();
        s.Window.Closed += (_, _) => closed.TrySetResult();
        s.Window.Close();
        for (var i = 0; i < 200 && !closed.Task.IsCompleted; i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(25);
        }

        Assert.Equal(1, asked);
        Assert.True(closed.Task.IsCompleted, "the window must close after a yes");
        Assert.False(s.Shell.IsExportRunning);
        Assert.Empty(Directory.GetFiles(s.ExportDir));

        // Tag flushed before the project went away: the third event and its chosen outcome are in the file.
        var path = rig.Project.ProjectPath!;
        await rig.Project.CloseAsync();
        await rig.Project.OpenAsync(path);
        var store = rig.Project.Store!;
        var events = store.ListEvents(Assert.Single(store.ListMatches()).Id);
        Assert.Equal(3, events.Count);
        Assert.Equal("goal", events.Single(e => e.Span.Start == 500).Outcome.Value);
    });

    [Fact]
    public Task A_close_with_nothing_running_does_not_ask_at_all() => Sta.RunAsync(async () =>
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
        window.ConfirmCloseWhileExporting = () => throw new InvalidOperationException("nothing is exporting");
        window.ConfirmCloseWhileCvRunning = () => throw new InvalidOperationException("nothing is running");
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.TrySetResult();
        window.Close();
        for (var i = 0; i < 100 && !closed.Task.IsCompleted; i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(20);
        }

        Assert.True(closed.Task.IsCompleted);
    });

    [Fact]
    public Task When_a_cv_run_and_an_export_are_both_active_one_question_is_asked_not_two() => Sta.RunAsync(async () =>
    {
        await Task.CompletedTask;
        var window = new MainWindow();
        var cvAsked = 0;
        var exportAsked = 0;
        window.ConfirmCloseWhileCvRunning = () =>
        {
            cvAsked++;
            return false;
        };
        window.ConfirmCloseWhileExporting = () =>
        {
            exportAsked++;
            return true;
        };

        Assert.False(window.AskBeforeClosing(stopCv: true, stopExport: true));
        Assert.Equal((1, 0), (cvAsked, exportAsked));

        // Without the CV callback the export callback answers the one question; each work alone goes to its own callback.
        window.ConfirmCloseWhileCvRunning = null;
        Assert.True(window.AskBeforeClosing(stopCv: true, stopExport: true));
        Assert.Equal((1, 1), (cvAsked, exportAsked));
        Assert.True(window.AskBeforeClosing(stopCv: false, stopExport: true));
        Assert.Equal((1, 2), (cvAsked, exportAsked));
        window.ConfirmCloseWhileCvRunning = () =>
        {
            cvAsked++;
            return true;
        };
        Assert.True(window.AskBeforeClosing(stopCv: true, stopExport: false));
        Assert.Equal((2, 2), (cvAsked, exportAsked));
    });

    [Fact]
    public Task The_confirmation_text_exists_in_thai_and_english_for_export_alone_and_for_export_with_cv() => Sta.RunAsync(async () =>
    {
        await Task.CompletedTask;
        var before = Localization.Loc.Instance.Language;
        try
        {
            foreach (var language in new[] { Localization.AppLanguage.Thai, Localization.AppLanguage.English })
            {
                Localization.Loc.Instance.Language = language;
                var loc = Localization.Loc.Instance;
                Assert.False(string.IsNullOrWhiteSpace(loc[Resources.Strings.PresentCloseConfirmTitle]));
                Assert.False(string.IsNullOrWhiteSpace(loc[Resources.Strings.PresentCloseConfirmBody]));
                Assert.False(string.IsNullOrWhiteSpace(loc[Resources.Strings.CloseConfirmBothTitle]));
                Assert.False(string.IsNullOrWhiteSpace(loc[Resources.Strings.CloseConfirmBothBody]));
            }

            Localization.Loc.Instance.Language = Localization.AppLanguage.Thai;
            Assert.Contains("ส่งออก", Localization.Loc.Instance[Resources.Strings.PresentCloseConfirmBody], StringComparison.Ordinal);
            Localization.Loc.Instance.Language = Localization.AppLanguage.English;
            Assert.Contains("export", Localization.Loc.Instance[Resources.Strings.PresentCloseConfirmBody], StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Localization.Loc.Instance.Language = before;
        }
    });
}
