using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Acceptance 2 on the real window (shown off-screen): all six pages, instant theme and language switches without recreating the window, Space never presses a focused
/// button. When <c>SPTB_T05_SCREENSHOT_DIR</c> is set, the four screenshots (dark/light × TH/EN) are written there as PNG.
/// </summary>
public sealed class MainWindowTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-t05-{Guid.NewGuid():N}.mp4");

    public MainWindowTests()
    {
        File.WriteAllBytes(_file, [1, 2, 3, 4, 5, 6, 7, 8]);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    private sealed class Picker(string path) : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => path;
    }

    private sealed record Rig(MainWindow Window, ShellViewModel Shell, VideoViewModel Video, FakeVideoPlayer Player, ApplicationThemeService Theme) : IDisposable
    {
        public void Dispose()
        {
            Window.Close();
            Video.Dispose();
            Player.Dispose();
        }
    }

    private Rig Open()
    {
        var theme = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        var player = new FakeVideoPlayer();
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher), App.SimulatedOverlays);
        var import = new ImportPageViewModel(player, new Picker(_file), video, simulatedPlayer: true);
        var shell = new ShellViewModel(video, import, theme, simulatedPlayer: true);
        var window = new MainWindow
        {
            DataContext = shell,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1440,
            Height = 900,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        window.UpdateLayout();
        return new Rig(window, shell, video, player, theme);
    }

    private static T? Find<T>(DependencyObject root, string automationId)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && AutomationProperties.GetAutomationId(child) == automationId)
            {
                return match;
            }

            if (Find<T>(child, automationId) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    [Fact]
    public Task All_six_pages_open_with_ctrl_number_and_show_their_page() => Sta.RunAsync(async () =>
    {
        using var rig = Open();
        foreach (var id in Enum.GetValues<WorkspaceId>().Reverse())
        {
            Assert.True(MainWindow.HandleShortcut(rig.Shell, Key.D1 + ((int)id - 1), ModifierKeys.Control, null));
            await Sta.DrainAsync();
            rig.Window.UpdateLayout();
            Assert.Equal(id, rig.Shell.Current);
            var pageId = id == WorkspaceId.Import ? AutomationIds.PageImport : AutomationIds.Page(id);
            Assert.NotNull(Find<FrameworkElement>(rig.Window, pageId));
            var item = Find<RadioButton>(rig.Window, AutomationIds.NavPage(id));
            Assert.NotNull(item);
            Assert.True(item.IsChecked);
        }

        // Clicking a page-bar item works too.
        var review = Find<RadioButton>(rig.Window, AutomationIds.NavPage(WorkspaceId.Review))!;
        review.IsChecked = true;
        Assert.Equal(WorkspaceId.Review, rig.Shell.Current);
    });

    [Fact]
    public Task Language_switch_changes_the_visible_text_at_once_in_the_same_window() => Sta.RunAsync(async () =>
    {
        var before = Loc.Instance.Language;
        Loc.Instance.Language = AppLanguage.English;
        using var rig = Open();
        try
        {
            await Sta.DrainAsync();
            var title = Find<TextBlock>(rig.Window, AutomationIds.ShellPageTitle)!;
            var gpu = Find<TextBlock>(rig.Window, AutomationIds.StatusGpu)!;
            var choose = Find<Button>(rig.Window, AutomationIds.ImportChooseFile)!;
            var english = (title.Text, gpu.Text, (string)choose.Content, rig.Window.Title);

            Find<Button>(rig.Window, AutomationIds.ShellLanguageToggle)!.Command.Execute(null);
            await Sta.DrainAsync();

            Assert.Equal(AppLanguage.Thai, Loc.Instance.Language);
            Assert.Same(title, Find<TextBlock>(rig.Window, AutomationIds.ShellPageTitle)); // no window or page was recreated
            Assert.NotEqual(english.Item1, title.Text);
            Assert.NotEqual(english.Item2, gpu.Text);
            Assert.NotEqual(english.Item3, (string)choose.Content);
            Assert.Matches("[฀-๿]", title.Text);
            Assert.Equal("th-th", rig.Window.Language.IetfLanguageTag, ignoreCase: true);
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    });

    [Fact]
    public Task Theme_switch_recolours_the_open_window_at_once() => Sta.RunAsync(async () =>
    {
        using var rig = Open();
        var dark = ((SolidColorBrush)rig.Window.Background).Color;
        Find<Button>(rig.Window, AutomationIds.ShellThemeToggle)!.Command.Execute(null);
        await Sta.DrainAsync();
        var light = ((SolidColorBrush)rig.Window.Background).Color;
        Assert.Equal(ThemeKind.Light, rig.Theme.Current);
        Assert.NotEqual(dark, light);
        Assert.True(Wcag.Luminance(light) > Wcag.Luminance(dark));
        rig.Theme.Apply(ThemeKind.Dark);
    });

    [Fact]
    public Task Space_toggles_playback_and_never_presses_the_focused_button() => Sta.RunAsync(async () =>
    {
        using var rig = Open();
        await OpenVideoAsync(rig);
        rig.Shell.Select(WorkspaceId.Tag);
        await Sta.DrainAsync();
        rig.Window.UpdateLayout();
        var step = Find<Button>(rig.Window, AutomationIds.VideoStepForward)!;
        var clicks = 0;
        step.Click += (_, _) => clicks++;
        step.Focus();
        var source = PresentationSource.FromVisual(step)!;

        var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        step.RaiseEvent(down);
        Assert.True(down.Handled, "Space was not taken by the shell");
        Assert.True(rig.Player.IsPlaying);
        if (!down.Handled)
        {
            step.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyDownEvent });
        }

        step.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyUpEvent });
        Assert.Equal(0, clicks);

        var again = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        step.RaiseEvent(again);
        Assert.False(rig.Player.IsPlaying);

        // In the frame-number box Space is typing, not play/pause.
        var input = Find<TextBox>(rig.Window, AutomationIds.VideoFrameInput)!;
        Assert.False(MainWindow.HandleShortcut(rig.Shell, Key.Space, ModifierKeys.None, input));
    });

    [Fact]
    public Task Screenshots_dark_light_thai_english_when_asked() => Sta.RunAsync(async () =>
    {
        var directory = Environment.GetEnvironmentVariable("SPTB_T05_SCREENSHOT_DIR");
        if (string.IsNullOrEmpty(directory))
        {
            return; // normal runs only check the window; the evidence run sets the variable
        }

        Directory.CreateDirectory(directory);
        var before = Loc.Instance.Language;
        using var rig = Open();
        try
        {
            await OpenVideoAsync(rig);
            await rig.Video.GoToFrameAsync(123);
            await Sta.DrainAsync();
            foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
            {
                rig.Theme.Apply(theme);
                foreach (var language in new[] { AppLanguage.Thai, AppLanguage.English })
                {
                    Loc.Instance.Language = language;
                    foreach (var page in new[] { WorkspaceId.Import, WorkspaceId.Tag, WorkspaceId.Calibrate })
                    {
                        rig.Shell.Select(page);
                        await Sta.DrainAsync();
                        rig.Window.UpdateLayout();
                        Save(rig.Window, Path.Combine(directory, $"t05-{theme.ToString().ToLowerInvariant()}-{(language == AppLanguage.Thai ? "th" : "en")}-{page.ToString().ToLowerInvariant()}.png"));
                    }
                }
            }
        }
        finally
        {
            Loc.Instance.Language = before;
            rig.Theme.Apply(ThemeKind.Dark);
        }
    });

    /// <summary>Opens the test file through the Import page (as a user would) and waits for the first frame to be painted.</summary>
    private static async Task OpenVideoAsync(Rig rig)
    {
        rig.Shell.Select(WorkspaceId.Import);
        await ((ImportPageViewModel)rig.Shell.CurrentPage).ChooseFileAsync();
        await Sta.DrainAsync();
        Assert.True(rig.Video.HasVideo);
    }

    private static void Save(Window window, string path)
    {
        var root = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            context.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }

        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
