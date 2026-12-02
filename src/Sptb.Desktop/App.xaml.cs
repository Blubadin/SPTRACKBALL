using System.Globalization;
using System.Windows;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Media.Playback;

namespace Sptb.Desktop;

/// <summary>Application entry point for the SPTRACKBALL desktop shell (composition root).</summary>
public partial class App : Application
{
    /// <summary>The test player's two marker boxes, so the overlay mapping can be checked by eye at every window size.</summary>
    public static IReadOnlyList<OverlayBox> SimulatedOverlays(VideoInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var a = FakeFrameRenderer.MarkerPixels(FakeFrameRenderer.MarkerA, info.Width, info.Height);
        var b = FakeFrameRenderer.MarkerPixels(FakeFrameRenderer.MarkerB, info.Width, info.Height);
        return [new OverlayBox(OverlayKind.TeamA, a.X, a.Y, a.Width, a.Height), new OverlayBox(OverlayKind.TeamB, b.X, b.Y, b.Width, b.Height)];
    }

    /// <summary>Builds the shell: theme, language, player, pages, main window.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var theme = new ApplicationThemeService(Resources, ThemeKind.Dark);
        Loc.Instance.Language = Loc.DefaultFor(CultureInfo.CurrentUICulture);

        // T05m (the real FFmpeg player) is built in parallel; until it is merged the shell runs on the test player and says so in the UI.
        var fake = new FakeVideoPlayer();
        var video = new VideoViewModel(fake, new DispatcherUiDispatcher(Dispatcher), SimulatedOverlays);
        Exit += (_, _) =>
        {
            video.Dispose();
            fake.Dispose();
        };
        var import = new ImportPageViewModel(fake, new WpfFilePicker(), video, simulatedPlayer: true);
        var shell = new ShellViewModel(video, import, theme, simulatedPlayer: true);
        MainWindow = new MainWindow { DataContext = shell };
        MainWindow.Show();
    }
}
