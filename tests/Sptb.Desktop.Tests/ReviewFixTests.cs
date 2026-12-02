using System.Reflection;
using System.Windows;
using System.Windows.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>Findings of the independent T05 review (2026-12-02), each pinned by a test written before the fix.</summary>
public sealed class ReviewFixTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-t05-{Guid.NewGuid():N}.mp4");

    public ReviewFixTests()
    {
        File.WriteAllBytes(_file, [3, 1, 4, 1, 5]);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    /// <summary>A player whose operations fail with the given exception (like a real decoder error), after a successful open.</summary>
    private sealed class FailingPlayer(Exception? openError, Exception? seekError) : IVideoPlayer
    {
        public event EventHandler<FrameShownEventArgs>? FrameShown;

#pragma warning disable CS0067 // never raised: this player never plays
        public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;
#pragma warning restore CS0067

        public VideoInfo? Info { get; private set; }

        public long CurrentFrame => -1;

        public bool IsPlaying => false;

        public double Speed { get; set; } = 1;

        public Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken)
        {
            if (openError is not null)
            {
                Info = null;
                return Task.FromException<VideoInfo>(openError);
            }

            Info = new VideoInfo(
                VideoId: "ab",
                Width: 320,
                Height: 180,
                FrameCount: 100,
                TimeBaseNumerator: 1,
                TimeBaseDenominator: 25,
                FrameRateNumerator: 25,
                FrameRateDenominator: 1,
                IsConstantFrameRate: true,
                Duration: TimeSpan.FromSeconds(4),
                PtsSha256: "cd");
            return Task.FromResult(Info);
        }

        public Task SeekAsync(long frame, CancellationToken cancellationToken)
        {
            if (seekError is not null)
            {
                return Task.FromException(seekError);
            }

            var pixels = new byte[320 * 4 * 180];
            FrameShown?.Invoke(this, new FrameShownEventArgs(frame, frame, 320, 180, 320 * 4, pixels));
            return Task.CompletedTask;
        }

        public Task StepAsync(int delta, CancellationToken cancellationToken) => SeekAsync(Math.Max(0, CurrentFrame + delta), cancellationToken);

        public void Play()
        {
        }

        public void Pause()
        {
        }

        public Task<ClipEncoder> ExportClipAsync(long startFrame, long endFrame, string outputPath, ClipEncoder preferredEncoder, IProgress<double>? progress, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Dispose()
        {
        }
    }

    private sealed class Picker(string path) : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => path;
    }

    // ---- 1. speed before open ----

    [Fact]
    public async Task Fake_player_refuses_speed_before_open_like_the_real_one()
    {
        using var player = new FakeVideoPlayer();
        Assert.Throws<InvalidOperationException>(() => player.Speed = 2.0);
        await player.OpenAsync(_file, null, CancellationToken.None);
        player.Speed = 2.0;
        Assert.Equal(2.0, player.Speed);
    }

    [Fact]
    public Task Speed_chosen_before_a_video_is_open_is_applied_when_it_opens() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(320, 180, 100, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        video.SelectedSpeed = video.Speeds[^1]; // 2x, nothing open: must not throw, must not be lost
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        Assert.Equal(2.0, player.Speed);
        Assert.Equal(2.0, video.SelectedSpeed.Value);
    });

    [Fact]
    public void Speed_box_is_disabled_until_a_video_is_open()
    {
        var xaml = File.ReadAllText(Path.Combine(Repo.Desktop, "Video", "VideoSurface.xaml"));
        var speed = xaml[xaml.IndexOf("AutomationProperties.AutomationId=\"Video.Speed\"", StringComparison.Ordinal)..];
        speed = speed[..speed.IndexOf("/>", StringComparison.Ordinal)];
        Assert.Contains("IsEnabled=\"{Binding HasVideo}\"", speed, StringComparison.Ordinal);
    }

    // ---- 2. errors reach the user ----

    [Theory]
    [InlineData("io")]
    [InlineData("invalid-data")]
    [InlineData("other")]
    public Task Any_open_failure_shows_a_translated_message_with_the_detail_and_clears_the_video(string kind) => Sta.RunAsync(async () =>
    {
        var before = Loc.Instance.Language;
        Loc.Instance.Language = AppLanguage.Thai;
        try
        {
            // First a good open, then a failing re-open of another file: the old video must not stay on screen as if it were the new one.
            var good = new FakeVideoPlayer(320, 180, 100, 25, 1);
            using var video = new VideoViewModel(good, new DispatcherUiDispatcher(Sta.Dispatcher));
            await video.OnOpenedAsync(await good.OpenAsync(_file, null, CancellationToken.None));
            Assert.True(video.HasVideo);

            Exception error = kind switch
            {
                "io" => new IOException("disk gone"),
                "invalid-data" => new InvalidDataException("bad header"),
                _ => new FormatException("decoder said no"),
            };
            using var failing = new FailingPlayer(error, null);
            var page = new ImportPageViewModel(failing, new Picker(_file), video, simulatedPlayer: false);
            await page.ChooseFileAsync();

            Assert.True(page.HasError);
            Assert.Matches("[฀-๿]", page.StatusText);
            Assert.Equal(error.Message, page.ErrorDetail);
            Assert.False(page.HasInfo);
            Assert.False(video.HasVideo);
            Assert.Null(video.Info);
            Assert.Equal(-1, video.PresentedFrame);
            good.Dispose();
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    });

    [Fact]
    public Task A_failing_seek_from_a_button_shows_a_message_instead_of_vanishing() => Sta.RunAsync(async () =>
    {
        using var player = new FailingPlayer(null, new IOException("read error at frame 7"));
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        await video.OnOpenedAsync((await player.OpenAsync(_file, null, CancellationToken.None))!);
        Assert.False(string.IsNullOrEmpty(video.ErrorText));
        Assert.Equal("read error at frame 7", video.ErrorDetail);

        video.StepForwardCommand.Execute(null);
        await Sta.DrainAsync();
        Assert.False(string.IsNullOrEmpty(video.ErrorText));
        Assert.Equal("read error at frame 7", video.ErrorDetail);
    });

    [Fact]
    public async Task Async_command_hands_a_failure_to_its_error_callback()
    {
        Exception? seen = null;
        var command = new AsyncRelayCommand(() => Task.FromException(new IOException("x")), e => seen = e);
        command.Execute(null);
        await command.ExecuteAsync();
        Assert.IsType<IOException>(seen);

        seen = null;
        var cancelled = new AsyncRelayCommand(() => Task.FromCanceled(new CancellationToken(true)), e => seen = e);
        await cancelled.ExecuteAsync();
        Assert.Null(seen);
    }

    // ---- 3. no handler leak per page visit ----

    private static int LanguageHandlers()
    {
        var field = typeof(Loc).GetField(nameof(Loc.LanguageChanged), BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (field.GetValue(Loc.Instance) as Delegate)?.GetInvocationList().Length ?? 0;
    }

    [Fact]
    public Task Video_surface_listens_to_the_language_only_while_it_is_on_screen() => Sta.RunAsync(async () =>
    {
        ThemeManager.Apply(Application.Current.Resources, ThemeKind.Dark);
        using var player = new FakeVideoPlayer(320, 180, 100, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var start = LanguageHandlers();

        for (var i = 0; i < 10; i++)
        {
            _ = new VideoSurface { DataContext = video }; // created but never shown: no subscription kept
        }

        Assert.Equal(start, LanguageHandlers());

        var window = new Window { Left = -20000, Top = -20000, Width = 400, Height = 300, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            for (var visit = 0; visit < 5; visit++)
            {
                window.Content = new VideoSurface { DataContext = video };
                if (!window.IsVisible)
                {
                    window.Show();
                }

                await Sta.DrainAsync();
                Assert.Equal(start + 1, LanguageHandlers());
                window.Content = null;
                await Sta.DrainAsync();
                Assert.Equal(start, LanguageHandlers());
            }
        }
        finally
        {
            window.Close();
        }
    });

    // ---- 4. rapid steps ----

    [Fact]
    public Task Two_quick_steps_move_two_frames() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        await video.OnOpenedAsync(await player.OpenAsync(_file, null, CancellationToken.None));
        await video.GoToFrameAsync(10);
        await Sta.DrainAsync();
        Assert.Equal(10, video.PresentedFrame);

        // Two clicks before the first frame arrives (the second must not start again from the decoder's old frame).
        var first = video.StepAsync(1);
        var second = video.StepAsync(1);
        await Task.WhenAll(first, second);
        await Sta.DrainAsync();
        Assert.Equal(12, video.PresentedFrame);

        var a = video.StepAsync(-1);
        var b = video.StepAsync(-1);
        var c = video.StepAsync(-1);
        await Task.WhenAll(a, b, c);
        await Sta.DrainAsync();
        Assert.Equal(9, video.PresentedFrame);
    });

    // ---- 5. one switch for the test player ----

    [Fact]
    public void The_test_player_is_detected_from_the_player_itself()
    {
        using var fake = new FakeVideoPlayer();
        using var other = new FailingPlayer(null, null);
        Assert.True(App.IsSimulated(fake));
        Assert.False(App.IsSimulated(other));
        Assert.NotNull(App.OverlaysFor(fake));
        Assert.Null(App.OverlaysFor(other));
    }

    // ---- nit: key repeat ----

    [Fact]
    public void Held_keys_do_not_toggle_again_but_still_do_not_reach_the_focused_button()
    {
        Assert.Equal(ShortcutKind.PlayPause, ShellShortcuts.Resolve(Key.Space, ModifierKeys.None, textInputFocused: false, isRepeat: false).Kind);
        Assert.Equal(ShortcutKind.Consume, ShellShortcuts.Resolve(Key.Space, ModifierKeys.None, textInputFocused: false, isRepeat: true).Kind);
        Assert.Equal(ShortcutKind.Consume, ShellShortcuts.Resolve(Key.D3, ModifierKeys.Control, textInputFocused: false, isRepeat: true).Kind);
        Assert.Equal(ShortcutKind.None, ShellShortcuts.Resolve(Key.A, ModifierKeys.None, textInputFocused: false, isRepeat: true).Kind);
    }
}
