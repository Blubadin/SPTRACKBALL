using System.Globalization;
using System.Windows;
using Sptb.Desktop.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Media.Ffmpeg;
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

        // Everything that depends on "is this the test player" (notes, marker overlays) follows from the player itself.
        var player = CreatePlayer();
        var simulated = IsSimulated(player);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Dispatcher), OverlaysFor(player));
        var videoPicker = new WpfFilePicker();
        var project = CreateProject(videoPicker, player is FfmpegVideoPlayer);
        var import = new ImportPageViewModel(player, videoPicker, video, simulated, player is FfmpegVideoPlayer ? ProbeMediaLibrary : null, project);
        var shell = new ShellViewModel(video, import, theme, simulated, new KeyBindingsStore(KeyBindingsStore.DefaultPath));
        GamepadInputService? gamepad = null;
        Exit += (_, _) =>
        {
            gamepad?.Dispose(); // the polling thread stops before the pages it feeds go away
            // T32 (S2-6): the pages (shell, Import) are closed first, then the project (its lock is released), then the video and the player (they stop playback and free the
            // decoder and its frame cache). The window has already saved what Tag still held (MainWindow.OnClosing) before it let the app get here.
            shell.Dispose();
            import.Dispose();
            project.Dispose();
            video.Dispose();
            player.Dispose();
        };
        var window = new MainWindow { DataContext = shell };
        MainWindow = window;
        window.Show();

        // T09 / T34: up to two Xbox / XInput pads. pad.json gives the thresholds, the pad bindings the person changed and which pad tags which team (defaults, with a message, when the
        // file is missing, bad or from a newer version). A machine without a pad or without XInput just has no pad.
        var padStore = new PadSettingsStore(PadSettingsStore.DefaultPath);
        var padConfig = padStore.LoadConfig();
        shell.TagPage.ConfigurePad(padStore, padConfig);
        gamepad = new GamepadInputService(
            shell.TagPage,
            () => ReferenceEquals(shell.CurrentPage, shell.TagPage),
            () => GamepadInputService.WindowAllowsInput(window),
            () => WpfKeyMapper.IsTextEntryElement(System.Windows.Input.Keyboard.FocusedElement),
            shell.TagPage.PadSettingsInUse,
            shell.PresentPage,
            () => ReferenceEquals(shell.CurrentPage, shell.PresentPage));
        var (first, second) = Sptb.Input.XInputGamepadSource.CreatePair();
        gamepad.StartPolling(first, second, Dispatcher);
    }

    /// <summary>
    /// The project of the Import page (T31): the real store, the recent list in %LOCALAPPDATA%\SPTRACKBALL\recent.json, the WPF dialogs and, with the real player, the
    /// whole-file video check (it has its own player, so checking never disturbs the video on screen). The test player has no such check: videos cannot be added then.
    /// </summary>
    public static ProjectViewModel CreateProject(IFilePicker videoPicker, bool realPlayer) => new(
        new ProjectStoreOpener(),
        new RecentProjectsStore(RecentProjectsStore.DefaultPath),
        new WpfProjectFilePicker(),
        videoPicker,
        ProjectFolderAdvisor.Default,
        realPlayer ? new FfmpegVideoVerifier() : null);

    /// <summary>
    /// The app's player: the frame-exact FFmpeg player (T05m) with default options: frame indexes cached under %SPTB_DATA_DIR%\cache\index, 512 MiB of decoded
    /// frames kept for stepping back, and the VideoId of an unchanged file reused from its fingerprint (the Import page says whether it was fully hashed).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1859", Justification = "Returns the contract on purpose: the pages only know IVideoPlayer.")]
    public static IVideoPlayer CreatePlayer() => new FfmpegVideoPlayer(new FfmpegPlayerOptions());

    /// <summary>
    /// Loads and licence-checks the LGPL FFmpeg DLLs (<see cref="FfmpegLibrary.EnsureLoaded"/>); returns the problem instead of throwing, so a missing or refused
    /// library is shown on the Import page and never crashes the app. Null when the DLLs are usable.
    /// </summary>
    public static Exception? ProbeMediaLibrary()
    {
        try
        {
            FfmpegLibrary.EnsureLoaded();
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // UI boundary: DirectoryNotFoundException, DllNotFoundException, FfmpegLicenseException or a binding failure are all shown on the Import page.
            return error;
        }
    }
}
