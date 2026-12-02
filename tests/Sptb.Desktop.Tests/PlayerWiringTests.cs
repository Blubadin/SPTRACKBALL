using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Video;
using Sptb.Media;
using Sptb.Media.Ffmpeg;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T05w: the desktop app on the real <see cref="FfmpegVideoPlayer"/> and the IVideoPlayer v1.1 contract (index progress, PlaybackStateChanged, time base, PTS hash,
/// VideoId check, playback errors, missing or refused FFmpeg DLLs). Each test was written before the code it checks.
/// </summary>
public sealed class PlayerWiringTests : IDisposable
{
    private const string PtsHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-t05w-{Guid.NewGuid():N}.mp4");

    public PlayerWiringTests()
    {
        File.WriteAllBytes(_file, [2, 7, 1, 8]);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    private static VideoInfo Info() => new(
        VideoId: new string('a', 64),
        Width: 64,
        Height: 36,
        FrameCount: 100,
        TimeBaseNumerator: 1,
        TimeBaseDenominator: 12800,
        FrameRateNumerator: 25,
        FrameRateDenominator: 1,
        IsConstantFrameRate: true,
        Duration: TimeSpan.FromSeconds(4),
        PtsSha256: PtsHash);

    /// <summary>A player the test drives by hand; it also reports the extra facts of the real player (<see cref="IPlayerDiagnostics"/>).</summary>
    private sealed class ScriptedPlayer(VideoInfo info) : IVideoPlayer, IPlayerDiagnostics
    {
        public event EventHandler<FrameShownEventArgs>? FrameShown;

        public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;

        public VideoInfo? Info { get; private set; }

        public long CurrentFrame { get; private set; } = -1;

        /// <summary>What the player answers when asked; the view model must follow the event instead.</summary>
        public bool IsPlaying { get; set; }

        public double Speed { get; set; } = 1;

        public bool VideoIdFullyVerified { get; set; } = true;

        public Exception? LastPlaybackError { get; set; }

        public Exception? OpenError { get; set; }

        public TaskCompletionSource? OpenGate { get; set; }

        public IProgress<double>? Progress { get; private set; }

        public int Opens { get; private set; }

        public int Seeks { get; private set; }

        public int Steps { get; private set; }

        public int Plays { get; private set; }

        public async Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken)
        {
            Opens++;
            Progress = indexProgress;
            if (OpenGate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (OpenError is { } error)
            {
                throw error;
            }

            Info = info;
            return info;
        }

        public Task SeekAsync(long frame, CancellationToken cancellationToken)
        {
            Seeks++;
            Show(frame);
            return Task.CompletedTask;
        }

        public Task StepAsync(int delta, CancellationToken cancellationToken)
        {
            Steps++;
            Show(CurrentFrame + delta);
            return Task.CompletedTask;
        }

        public void Play() => Plays++;

        public void Pause()
        {
        }

        public void Raise(bool isPlaying, bool reachedEnd) => PlaybackStateChanged?.Invoke(this, new PlaybackStateChangedEventArgs(isPlaying, reachedEnd));

        public Task<ClipEncoder> ExportClipAsync(long startFrame, long endFrame, string outputPath, ClipEncoder preferredEncoder, IProgress<double>? progress, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Dispose()
        {
        }

        private void Show(long frame)
        {
            CurrentFrame = frame;
            FrameShown?.Invoke(this, new FrameShownEventArgs(frame, frame, 64, 36, 64 * 4, new byte[64 * 4 * 36]));
        }
    }

    /// <summary>Keeps posted work until the test runs it, so "not applied yet" can be seen.</summary>
    private sealed class QueueDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _queue = new();

        public void Post(Action action)
        {
            lock (_queue)
            {
                _queue.Enqueue(action);
            }
        }

        public void RunAll()
        {
            while (true)
            {
                Action next;
                lock (_queue)
                {
                    if (_queue.Count == 0)
                    {
                        return;
                    }

                    next = _queue.Dequeue();
                }

                next();
            }
        }
    }

    private sealed class Picker(string? path) : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => path;
    }

    private sealed class ListProgress : IProgress<double>
    {
        public ConcurrentQueue<double> Values { get; } = new();

        public void Report(double value) => Values.Enqueue(value);
    }

    private static async Task<T> InLanguage<T>(AppLanguage language, Func<Task<T>> work)
    {
        var before = Loc.Instance.Language;
        Loc.Instance.Language = language;
        try
        {
            return await work();
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    }

    // ---- 1. FakeVideoPlayer on contract v1.1 ----

    [Fact]
    public async Task Fake_player_reports_time_base_pts_hash_progress_and_playback_state()
    {
        using var player = new FakeVideoPlayer(64, 36, 12, 200, 1);
        var progress = new ListProgress();
        var info = await player.OpenAsync(_file, progress, CancellationToken.None);

        // PTS = frame index in a 1/rate time base, so the PTS hash is the contract hash of 0..11.
        Assert.Equal((1, 200), (info.TimeBaseNumerator, info.TimeBaseDenominator));
        var pts = string.Concat(Enumerable.Range(0, 12).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n"));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(pts))), info.PtsSha256);
        Assert.NotEmpty(progress.Values);
        Assert.Equal(1.0, progress.Values.Last());
        Assert.True(player.VideoIdFullyVerified);
        Assert.Null(player.LastPlaybackError);

        var states = new ConcurrentQueue<(bool Playing, bool End)>();
        using var ended = new SemaphoreSlim(0);
        player.PlaybackStateChanged += (_, e) =>
        {
            states.Enqueue((e.IsPlaying, e.ReachedEnd));
            if (e.ReachedEnd)
            {
                ended.Release();
            }
        };

        await player.SeekAsync(5, CancellationToken.None);
        player.Pause(); // not playing: no event
        player.Play();
        player.Pause();
        Assert.Equal([(true, false), (false, false)], states.ToArray());

        player.Speed = 2.0;
        player.Play();
        Assert.True(await ended.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(player.IsPlaying);
        Assert.Equal(11, player.CurrentFrame);
        Assert.Equal([(true, false), (false, false), (true, false), (false, true)], states.ToArray());

        // Play on the last frame: nothing plays, the end is reported again (like the real player).
        player.Play();
        Assert.Equal((false, true), states.Last());
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public async Task Fake_seek_while_playing_pauses_with_an_event()
    {
        using var player = new FakeVideoPlayer(64, 36, 10_000, 100, 1);
        await player.OpenAsync(_file, null, CancellationToken.None);
        var states = new ConcurrentQueue<bool>();
        player.PlaybackStateChanged += (_, e) => states.Enqueue(e.IsPlaying);
        player.Play();
        await player.SeekAsync(50, CancellationToken.None);
        Assert.False(player.IsPlaying);
        Assert.Equal([true, false], states.ToArray());
    }

    // ---- 2. VideoViewModel follows PlaybackStateChanged ----

    [Fact]
    public Task Play_state_follows_the_player_event_through_the_ui_queue_only() => Sta.RunAsync(async () =>
    {
        var ui = new QueueDispatcher();
        using var player = new ScriptedPlayer(Info());
        using var video = new VideoViewModel(player, ui);
        var opening = video.OnOpenedAsync(await player.OpenAsync(_file, null, CancellationToken.None));
        ui.RunAll();
        await opening;
        ui.RunAll();
        Assert.Equal(0, video.PresentedFrame);

        // Raised on a background thread: nothing changes until the UI thread runs the queued work (BeginInvoke, never Invoke).
        await Task.Run(() => player.Raise(true, false));
        Assert.False(video.IsPlaying);
        ui.RunAll();
        Assert.True(video.IsPlaying);
        Assert.Equal(VideoViewModel.PauseGlyph, video.PlayPauseGlyph);
        Assert.False(video.ReachedEnd);

        await Task.Run(() => player.Raise(false, true));
        ui.RunAll();
        Assert.False(video.IsPlaying);
        Assert.True(video.ReachedEnd);
        Assert.Equal(VideoViewModel.PlayGlyph, video.PlayPauseGlyph);

        // A new play clears the end flag.
        player.Raise(true, false);
        ui.RunAll();
        Assert.False(video.ReachedEnd);
    });

    [Fact]
    public Task Play_state_is_never_read_back_from_the_player() => Sta.RunAsync(async () =>
    {
        var ui = new QueueDispatcher();
        using var player = new ScriptedPlayer(Info());
        using var video = new VideoViewModel(player, ui);
        var opening = video.OnOpenedAsync(await player.OpenAsync(_file, null, CancellationToken.None));
        ui.RunAll();
        await opening;
        ui.RunAll();

        // The player answers "playing" but never raised the event: neither a paint nor the play button may copy that answer.
        player.IsPlaying = true;
        await video.GoToFrameAsync(5);
        ui.RunAll();
        Assert.Equal(5, video.PresentedFrame);
        Assert.False(video.IsPlaying);

        player.IsPlaying = false;
        video.TogglePlay();
        Assert.Equal(1, player.Plays);
        Assert.False(video.IsPlaying); // until the event arrives
        player.Raise(true, false);
        ui.RunAll();
        Assert.True(video.IsPlaying);
    });

    [Fact]
    public Task A_playback_error_is_shown_in_the_video_error_area() => Sta.RunAsync(async () =>
    {
        var ui = new QueueDispatcher();
        using var player = new ScriptedPlayer(Info());
        using var video = new VideoViewModel(player, ui);
        var opening = video.OnOpenedAsync(await player.OpenAsync(_file, null, CancellationToken.None));
        ui.RunAll();
        await opening;
        ui.RunAll();
        Assert.Null(video.ErrorText);

        player.Raise(true, false);
        player.LastPlaybackError = new FfmpegException("Decode failed at frame 42");
        await Task.Run(() => player.Raise(false, false));
        ui.RunAll();
        Assert.False(video.IsPlaying);
        Assert.False(string.IsNullOrEmpty(video.ErrorText));
        Assert.Equal("Decode failed at frame 42", video.ErrorDetail);
    });

    [Fact]
    public Task Events_after_dispose_or_without_a_video_change_nothing() => Sta.RunAsync(() =>
    {
        var ui = new QueueDispatcher();
        using var player = new ScriptedPlayer(Info());
        var video = new VideoViewModel(player, ui);
        player.Raise(true, false);
        ui.RunAll();
        Assert.False(video.IsPlaying); // nothing open
        video.Dispose();
        player.Raise(true, false);
        ui.RunAll();
        Assert.False(video.IsPlaying);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_single_step_uses_the_players_step_so_backward_steps_hit_its_cache() => Sta.RunAsync(async () =>
    {
        var ui = new QueueDispatcher();
        using var player = new ScriptedPlayer(Info());
        using var video = new VideoViewModel(player, ui);
        var opening = video.OnOpenedAsync(await player.OpenAsync(_file, null, CancellationToken.None));
        ui.RunAll();
        await opening;
        await video.GoToFrameAsync(10);
        ui.RunAll();
        var seeks = player.Seeks;

        await video.StepAsync(-1);
        ui.RunAll();
        Assert.Equal(9, video.PresentedFrame);
        Assert.Equal(1, player.Steps);
        Assert.Equal(seeks, player.Seeks);

        // Two quick clicks before the first frame is painted still add up (the second goes to an exact frame).
        var a = video.StepAsync(-1);
        var b = video.StepAsync(-1);
        await Task.WhenAll(a, b);
        ui.RunAll();
        Assert.Equal(7, video.PresentedFrame);
        Assert.Equal(2, player.Steps);
        Assert.Equal(seeks + 1, player.Seeks);
    });

    // ---- 3. Import page: progress, time base, PTS hash, VideoId check ----

    [Fact]
    public Task Import_shows_the_index_progress_as_a_percentage() => Sta.RunAsync(async () =>
    {
        await InLanguage(AppLanguage.English, async () =>
        {
            using var player = new ScriptedPlayer(Info()) { OpenGate = new TaskCompletionSource() };
            using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
            var page = new ImportPageViewModel(player, new Picker(_file), video, simulatedPlayer: false);
            var opening = page.OpenAsync(_file);
            Assert.True(page.IsBusy);
            Assert.NotNull(player.Progress);
            Assert.True(page.IsProgressUnknown);
            Assert.Equal(string.Empty, page.ProgressText);

            player.Progress!.Report(0.25);
            await Sta.DrainAsync();
            Assert.False(page.IsProgressUnknown);
            Assert.Equal(25, page.ProgressPercent);
            Assert.Contains("25%", page.ProgressText, StringComparison.Ordinal);

            player.Progress.Report(0.999);
            await Sta.DrainAsync();
            Assert.Equal(99, page.ProgressPercent); // never shows 100 before the open has finished

            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Matches("[\u0E00-\u0E7F]", page.ProgressText);
            Loc.Instance.Language = AppLanguage.English;

            player.OpenGate.SetResult();
            await opening;
            await Sta.DrainAsync();
            Assert.False(page.IsBusy);
            Assert.True(page.HasInfo);

            // A late report of a finished open changes nothing.
            player.Progress.Report(0.5);
            await Sta.DrainAsync();
            Assert.Equal(string.Empty, page.ProgressText);
            return 0;
        });
    });

    [Fact]
    public Task Import_shows_time_base_short_pts_hash_and_whether_the_video_id_was_fully_hashed() => Sta.RunAsync(async () =>
    {
        await InLanguage(AppLanguage.English, async () =>
        {
            using var player = new ScriptedPlayer(Info()) { VideoIdFullyVerified = false };
            using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
            var page = new ImportPageViewModel(player, new Picker(_file), video, simulatedPlayer: false);
            await page.ChooseFileAsync();
            await Sta.DrainAsync();

            Assert.True(page.HasInfo);
            Assert.Contains("1/12800", page.TimeBaseText, StringComparison.Ordinal);
            Assert.StartsWith("0123456789abcdef", page.PtsHashText, StringComparison.Ordinal);
            Assert.True(page.PtsHashText.Length < PtsHash.Length);
            Assert.Equal(PtsHash, page.PtsHashFull);
            Assert.False(page.VideoIdFullyVerified);
            var reused = page.VideoIdCheckText;
            Assert.False(string.IsNullOrWhiteSpace(reused));

            player.VideoIdFullyVerified = true;
            await page.OpenAsync(_file);
            await Sta.DrainAsync();
            Assert.True(page.VideoIdFullyVerified);
            var full = page.VideoIdCheckText;
            Assert.NotEqual(reused, full);

            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Matches("[\u0E00-\u0E7F]", page.VideoIdCheckText);
            Assert.NotEqual(full, page.VideoIdCheckText);
            Assert.Contains("1/12800", page.TimeBaseText, StringComparison.Ordinal);
            return 0;
        });
    });

    [Fact]
    public Task A_player_that_cannot_say_how_the_video_id_was_made_shows_unknown() => Sta.RunAsync(async () =>
    {
        await InLanguage(AppLanguage.English, async () =>
        {
            using var player = new FakeVideoPlayer(64, 36, 10, 25, 1);
            using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
            var page = new ImportPageViewModel(player, new Picker(_file), video, simulatedPlayer: true);
            await page.ChooseFileAsync();
            Assert.True(page.VideoIdFullyVerified); // the test player always hashes the whole file

            // A player outside the app's knowledge: UNKNOWN, never a guess.
            Assert.Null(PlayerDiagnostics.For(new NoDiagnosticsPlayer()));
            return 0;
        });
    });

    private sealed class NoDiagnosticsPlayer : IVideoPlayer
    {
#pragma warning disable CS0067 // never raised
        public event EventHandler<FrameShownEventArgs>? FrameShown;

        public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;
#pragma warning restore CS0067

        public VideoInfo? Info => null;

        public long CurrentFrame => -1;

        public bool IsPlaying => false;

        public double Speed { get; set; } = 1;

        public Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SeekAsync(long frame, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task StepAsync(int delta, CancellationToken cancellationToken) => throw new NotSupportedException();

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

    // ---- 4. FFmpeg DLLs missing or refused ----

    [Theory]
    [InlineData("missing")]
    [InlineData("refused")]
    public Task Missing_or_refused_ffmpeg_dlls_show_a_clear_message_and_open_nothing(string kind) => Sta.RunAsync(async () =>
    {
        await InLanguage(AppLanguage.English, async () =>
        {
            Exception? problem = kind == "missing"
                ? new DirectoryNotFoundException(@"The LGPL FFmpeg DLL folder 'C:\nowhere' does not exist.")
                : new FfmpegLicenseException("FFmpeg avutil was built with --enable-gpl; only LGPL builds may be loaded.");
            using var player = new ScriptedPlayer(Info());
            using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
            var page = new ImportPageViewModel(player, new Picker(_file), video, simulatedPlayer: false, libraryCheck: () => problem);

            // Shown as soon as the page exists, before anyone chooses a file.
            Assert.True(page.HasError);
            Assert.Equal(problem.Message, page.ErrorDetail);
            Assert.Contains("FFmpeg", page.StatusText, StringComparison.Ordinal);
            var english = page.StatusText;
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Matches("[\u0E00-\u0E7F]", page.StatusText);
            Assert.NotEqual(english, page.StatusText);
            Loc.Instance.Language = AppLanguage.English;

            await page.ChooseFileAsync();
            Assert.Equal(0, player.Opens);
            Assert.True(page.HasError);
            Assert.Equal(english, page.StatusText);
            Assert.False(video.HasVideo);

            // After the DLLs are put in place the next try opens the file without a restart.
            problem = null;
            await page.ChooseFileAsync();
            Assert.Equal(1, player.Opens);
            Assert.False(page.HasError);
            Assert.True(page.HasInfo);
            return 0;
        });
    });

    [Fact]
    public Task The_missing_and_the_refused_message_differ_and_open_failures_of_that_kind_use_them() => Sta.RunAsync(async () =>
    {
        await InLanguage(AppLanguage.English, async () =>
        {
            using var host = new ScriptedPlayer(Info());
            using var video = new VideoViewModel(host, new DispatcherUiDispatcher(Sta.Dispatcher));
            var missing = new ImportPageViewModel(host, new Picker(_file), video, false, () => new DirectoryNotFoundException("x")).StatusText;
            var refused = new ImportPageViewModel(host, new Picker(_file), video, false, () => new FfmpegLicenseException("y")).StatusText;
            Assert.NotEqual(missing, refused);

            using var dllGone = new ScriptedPlayer(Info()) { OpenError = new DllNotFoundException("avcodec-62.dll") };
            var page = new ImportPageViewModel(dllGone, new Picker(_file), video, simulatedPlayer: false);
            Assert.False(page.HasError);
            await page.ChooseFileAsync();
            Assert.Equal(missing, page.StatusText);
            Assert.Equal("avcodec-62.dll", page.ErrorDetail);

            using var gpl = new ScriptedPlayer(Info()) { OpenError = new FfmpegLicenseException("GPL build") };
            page = new ImportPageViewModel(gpl, new Picker(_file), video, simulatedPlayer: false);
            await page.ChooseFileAsync();
            Assert.Equal(refused, page.StatusText);
            return 0;
        });
    });

    // ---- 5. The app uses the real player ----

    [Fact]
    public void The_app_builds_the_real_player_so_the_simulated_notes_and_overlays_are_off()
    {
        using var player = App.CreatePlayer();
        Assert.IsType<FfmpegVideoPlayer>(player);
        Assert.False(App.IsSimulated(player));
        Assert.Null(App.OverlaysFor(player));
        Assert.NotNull(PlayerDiagnostics.For(player));
    }

    // ---- 6. Real FFmpeg player end to end (needs the LGPL DLLs and the fixture under %SPTB_DATA_DIR%) ----

    [RealVideoFact("fixtures-video", "cfr-bframes.mp4")]
    public Task Real_player_opens_the_fixture_and_presents_frame_123_whose_barcode_is_123() => Sta.RunAsync(async () =>
    {
        var path = RealVideoFactAttribute.PathOf("fixtures-video", "cfr-bframes.mp4");
        using var player = App.CreatePlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher), App.OverlaysFor(player));
        var page = new ImportPageViewModel(player, new Picker(path), video, App.IsSimulated(player), App.ProbeMediaLibrary);
        Assert.False(page.HasError, page.ErrorDetail);
        await page.ChooseFileAsync();
        await Sta.DrainAsync();
        Assert.True(page.HasInfo, page.ErrorDetail);
        Assert.Contains("1920", page.SizeText, StringComparison.Ordinal);
        Assert.Contains("15000", page.FrameCountText, StringComparison.Ordinal);
        Assert.Contains("1/12800", page.TimeBaseText, StringComparison.Ordinal);
        Assert.Equal(player.Info!.PtsSha256, page.PtsHashFull);
        Assert.Empty(video.Overlays);

        await video.GoToFrameAsync(123);
        await Sta.DrainAsync();
        Assert.Equal(123, video.PresentedFrame);
        Assert.Equal(123, FixtureBarcode(video));

        await video.StepAsync(-1);
        await Sta.DrainAsync();
        Assert.Equal(122, video.PresentedFrame);
        Assert.Equal(122, FixtureBarcode(video));

        await video.StepAsync(1);
        await Sta.DrainAsync();
        Assert.Equal(123, video.PresentedFrame);
        Assert.Equal(123, FixtureBarcode(video));
        Assert.Null(video.ErrorText);
    });

    /// <summary>Reads the 16-bit barcode drawn by scripts/make-frame-fixtures.ps1 (1920x1080 source: bit b at x = 48 + 40b, y = 40) from the painted bitmap.</summary>
    private static int FixtureBarcode(VideoViewModel video)
    {
        var bitmap = Assert.IsType<WriteableBitmap>(video.Frame);
        Assert.Equal((1920, 1080), (bitmap.PixelWidth, bitmap.PixelHeight));
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        double Luma(int x, int y)
        {
            var i = (y * stride) + (x * 4);
            return (0.114 * pixels[i]) + (0.587 * pixels[i + 1]) + (0.299 * pixels[i + 2]);
        }

        Assert.True(Luma(16, 40) > 140 && Luma(684, 40) > 140, "barcode anchors not found");
        var value = 0;
        for (var b = 0; b < 16; b++)
        {
            if (Luma(48 + (b * 40), 40) > 128)
            {
                value |= 1 << b;
            }
        }

        return value;
    }
}

/// <summary>A fact that needs the LGPL FFmpeg DLLs and a file under %SPTB_DATA_DIR%; reported as Skipped with the reason when either is missing (never as passed).</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class RealVideoFactAttribute : FactAttribute
{
    public RealVideoFactAttribute(params string[] relativePath)
    {
        Skip = MissingReason(PathOf(relativePath));
    }

    public static string PathOf(params string[] relativePath) => Path.Combine([MediaPaths.DataDir, .. relativePath]);

    private static string? MissingReason(string file)
    {
        var root = MediaPaths.FfmpegSearchRoot;
        if (!Directory.Exists(root) || !Directory.EnumerateFiles(root, "avutil-*.dll", SearchOption.AllDirectories).Any())
        {
            return $"LGPL FFmpeg DLLs not found under {root}";
        }

        return File.Exists(file) ? null : $"Test file missing: {file} (make it with scripts/make-frame-fixtures.ps1)";
    }
}
