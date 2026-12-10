using System.ComponentModel;
using System.Windows.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>The shell: six workspaces in the F-07 order, Ctrl+1..6 by virtual key (Shift+digits are tag buttons 11-20 in the tagging spec), Space for play/pause, status bar, theme and language switches.</summary>
public sealed class ShellTests
{
    private sealed class RecordingTheme : IThemeService
    {
        public ThemeKind Current { get; private set; } = ThemeKind.Dark;

        public List<ThemeKind> Applied { get; } = [];

        public void Apply(ThemeKind theme)
        {
            Current = theme;
            Applied.Add(theme);
        }
    }

    private sealed class NoPicker : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => null;
    }

    private static (ShellViewModel Shell, RecordingTheme Theme, VideoViewModel Video, FakeVideoPlayer Player) Build()
    {
        var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var import = new ImportPageViewModel(player, new NoPicker(), video, simulatedPlayer: true);
        var theme = new RecordingTheme();
        return (new ShellViewModel(video, import, theme, simulatedPlayer: true), theme, video, player);
    }

    [Fact]
    public void The_six_workspaces_follow_the_f07_order_with_ctrl_number_shortcuts() => Sta.Run(() =>
    {
        var (shell, _, video, player) = Build();
        using (player)
        using (video)
        {
            Assert.Equal(
                [WorkspaceId.Import, WorkspaceId.Calibrate, WorkspaceId.Tag, WorkspaceId.Review, WorkspaceId.Analyze, WorkspaceId.Present],
                shell.Workspaces.Select(w => w.Id));
            Assert.Equal(Enumerable.Range(1, 6), shell.Workspaces.Select(w => (int)w.Id));
            Assert.Equal(WorkspaceId.Import, shell.Current);
            Assert.All(shell.Workspaces, w => Assert.Equal(AutomationIds.NavPage(w.Id), w.AutomationId));
            Assert.Single(shell.Workspaces, w => w.IsActive);
        }
    });

    [Fact]
    public void Selecting_a_workspace_switches_the_page_and_the_active_item() => Sta.Run(() =>
    {
        var (shell, _, video, player) = Build();
        using (player)
        using (video)
        {
            var seen = new HashSet<Type>();
            foreach (var id in Enum.GetValues<WorkspaceId>())
            {
                shell.Select(id);
                Assert.Equal(id, shell.Current);
                Assert.Equal(id, Assert.Single(shell.Workspaces, w => w.IsActive).Id);
                Assert.NotNull(shell.CurrentPage);
                seen.Add(shell.CurrentPage.GetType());
                Assert.Equal(shell.Workspaces[(int)id - 1].Title, shell.PageTitle);
            }

            Assert.Contains(typeof(ImportPageViewModel), seen);
            Assert.Contains(typeof(TagPageViewModel), seen);
            Assert.Contains(typeof(ReviewTracksViewModel), seen);
            Assert.Contains(typeof(Sptb.Desktop.Analyze.AnalyzeViewModel), seen);

            // Clicking an item in the page bar (IsChecked -> IsActive) selects it too.
            shell.Workspaces[3].IsActive = true;
            Assert.Equal(WorkspaceId.Review, shell.Current);
        }
    });

    [Theory]
    [InlineData(Key.D1, WorkspaceId.Import)]
    [InlineData(Key.D2, WorkspaceId.Calibrate)]
    [InlineData(Key.D3, WorkspaceId.Tag)]
    [InlineData(Key.D4, WorkspaceId.Review)]
    [InlineData(Key.D5, WorkspaceId.Analyze)]
    [InlineData(Key.D6, WorkspaceId.Present)]
    [InlineData(Key.NumPad1, WorkspaceId.Import)]
    [InlineData(Key.NumPad6, WorkspaceId.Present)]
    public void Ctrl_and_a_number_key_selects_a_workspace_by_virtual_key(Key key, WorkspaceId expected)
    {
        // The key is the virtual key (Key.D1 = VK_1), so the Thai Kedmanee layout, where the 1 key types a Thai character, still selects the page; text input is not looked at.
        var action = ShellShortcuts.Resolve(key, ModifierKeys.Control, textInputFocused: false);
        Assert.Equal(ShortcutKind.Workspace, action.Kind);
        Assert.Equal(expected, action.Workspace);
        Assert.Equal(expected, ShellShortcuts.Resolve(key, ModifierKeys.Control, textInputFocused: true).Workspace);
    }

    [Theory]
    [InlineData(Key.D1, ModifierKeys.None)]
    [InlineData(Key.D1, ModifierKeys.Shift)] // Shift+1..0 = tag buttons 11-20 (tagging spec section 5)
    [InlineData(Key.D6, ModifierKeys.Shift)]
    [InlineData(Key.D1, ModifierKeys.Control | ModifierKeys.Shift)]
    [InlineData(Key.D1, ModifierKeys.Control | ModifierKeys.Alt)]
    [InlineData(Key.D7, ModifierKeys.Control)]
    [InlineData(Key.D0, ModifierKeys.Control)]
    [InlineData(Key.Z, ModifierKeys.Control)] // Ctrl+Z / Ctrl+Y / Ctrl+/ belong to the tagging spec
    [InlineData(Key.Y, ModifierKeys.Control)]
    [InlineData(Key.OemQuestion, ModifierKeys.Control)]
    public void Other_keys_are_not_workspace_shortcuts(Key key, ModifierKeys modifiers)
    {
        Assert.Equal(ShortcutKind.None, ShellShortcuts.Resolve(key, modifiers, textInputFocused: false).Kind);
    }

    [Fact]
    public void Space_is_play_pause_except_while_typing()
    {
        Assert.Equal(ShortcutKind.PlayPause, ShellShortcuts.Resolve(Key.Space, ModifierKeys.None, textInputFocused: false).Kind);
        Assert.Equal(ShortcutKind.None, ShellShortcuts.Resolve(Key.Space, ModifierKeys.None, textInputFocused: true).Kind);
        Assert.Equal(ShortcutKind.None, ShellShortcuts.Resolve(Key.Space, ModifierKeys.Control, textInputFocused: false).Kind);
    }

    [Fact]
    public void Theme_toggle_switches_between_dark_and_light() => Sta.Run(() =>
    {
        var (shell, theme, video, player) = Build();
        using (player)
        using (video)
        {
            shell.ToggleThemeCommand.Execute(null);
            shell.ToggleThemeCommand.Execute(null);
            Assert.Equal([ThemeKind.Light, ThemeKind.Dark], theme.Applied);
        }
    });

    [Fact]
    public void Language_switch_is_instant_and_every_bound_text_is_told_to_refresh() => Sta.Run(() =>
    {
        var before = Loc.Instance.Language;
        var (shell, _, video, player) = Build();
        using (player)
        using (video)
        {
            try
            {
                Loc.Instance.Language = AppLanguage.English;
                var english = (shell.PageTitle, shell.ProjectText, shell.GpuText, shell.FrameText, shell.Workspaces[0].Title, shell.LanguageToggleText);
                var refreshed = new List<string?>();
                ((INotifyPropertyChanged)shell).PropertyChanged += (_, e) => refreshed.Add(e.PropertyName);
                var itemRefreshed = new List<string?>();
                shell.Workspaces[0].PropertyChanged += (_, e) => itemRefreshed.Add(e.PropertyName);

                shell.ToggleLanguageCommand.Execute(null);

                Assert.Equal(AppLanguage.Thai, Loc.Instance.Language);
                Assert.Contains(string.Empty, refreshed);
                Assert.Contains(string.Empty, itemRefreshed);
                var thai = (shell.PageTitle, shell.ProjectText, shell.GpuText, shell.FrameText, shell.Workspaces[0].Title, shell.LanguageToggleText);
                Assert.NotEqual(english.PageTitle, thai.PageTitle);
                Assert.NotEqual(english.ProjectText, thai.ProjectText);
                Assert.NotEqual(english.GpuText, thai.GpuText);
                Assert.NotEqual(english.FrameText, thai.FrameText);
                Assert.NotEqual(english.Item5, thai.Item5);
                Assert.NotEqual(english.LanguageToggleText, thai.LanguageToggleText);
            }
            finally
            {
                Loc.Instance.Language = before;
            }
        }
    });

    [Fact]
    public Task Status_bar_shows_the_presented_frame_and_its_time() => Sta.RunAsync(async () =>
    {
        var before = Loc.Instance.Language;
        Loc.Instance.Language = AppLanguage.English;
        var (shell, _, video, player) = Build();
        using (player)
        using (video)
        {
            try
            {
                var file = Path.Combine(Path.GetTempPath(), $"sptb-t05-{Guid.NewGuid():N}.bin");
                await File.WriteAllBytesAsync(file, [1]);
                try
                {
                    var info = await player.OpenAsync(file, null, CancellationToken.None);
                    await video.OnOpenedAsync(info);
                    await video.GoToFrameAsync(50);
                    await Sta.DrainAsync();
                    Assert.Contains("50", shell.FrameText, StringComparison.Ordinal);
                    Assert.Contains("00:00:02.000", shell.TimecodeText, StringComparison.Ordinal);
                }
                finally
                {
                    File.Delete(file);
                }
            }
            finally
            {
                Loc.Instance.Language = before;
            }
        }
    });
}
