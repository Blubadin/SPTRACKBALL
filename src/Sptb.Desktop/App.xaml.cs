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

    /// <summary>True when <paramref name="player"/> is the test player. The one switch: the UI notes and the marker overlays follow from the player itself.</summary>
    public static bool IsSimulated(IVideoPlayer player) => player is FakeVideoPlayer;

    /// <summary>The overlay source for <paramref name="player"/>: the test player's marker boxes, or none for a real player (T18 brings real tracks).</summary>
    public static Func<VideoInfo, IReadOnlyList<OverlayBox>>? OverlaysFor(IVideoPlayer player) => IsSimulated(player) ? SimulatedOverlays : null;

    /// <summary>Builds the shell: theme, language, player, pages, main window.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var theme = new ApplicationThemeService(Resources, ThemeKind.Dark);
        Loc.Instance.Language = Loc.DefaultFor(CultureInfo.CurrentUICulture);

        // T05m (the real FFmpeg player) is built in parallel. Wiring it = changing this one line; everything that depends on "is this the test player" follows from it.
        var player = CreatePlayer();
        var simulated = IsSimulated(player);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Dispatcher), OverlaysFor(player));
        Exit += (_, _) =>
        {
            video.Dispose();
            player.Dispose();
        };
        var import = new ImportPageViewModel(player, new WpfFilePicker(), video, simulated);
        var shell = new ShellViewModel(video, import, theme, simulated);
        MainWindow = new MainWindow { DataContext = shell };
        MainWindow.Show();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1859", Justification = "Returns the contract on purpose: wiring the real player (T05m) is this one line.")]
    private static IVideoPlayer CreatePlayer() => new FakeVideoPlayer();
}
