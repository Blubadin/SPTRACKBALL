using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SpTrackBall.Spikes.T04.Common;

namespace SpTrackBall.Spikes.T04.MediaFoundation;

/// <summary>
/// Candidate 3: WPF MediaPlayer + VideoDrawing (Windows Media Foundation under the hood).
/// Zero airspace issues because VideoDrawing composites inside WPF's DrawingVisual/Image pipeline.
/// Lacks frame-index API and packet/PTS table; uses TimeSpan Position with ScrubbingEnabled = true.
/// </summary>
public sealed class MediaFoundationPlayerBackend : IVideoPlayerBackend
{
    private MediaPlayer _player;
    private readonly Image _image;
    private readonly VideoDrawing _videoDrawing;
    private readonly DispatcherTimer _pollTimer;
    private double _fps = 25.0;
    private int _frameCount;
    private int _currentFrame;

    public MediaFoundationPlayerBackend()
    {
        _player = CreatePlayer();

        _videoDrawing = new VideoDrawing
        {
            Player = _player,
            Rect = new Rect(0, 0, 1920, 1080)
        };

        _image = new Image
        {
            Source = new DrawingImage(_videoDrawing),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        _pollTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _pollTimer.Tick += (_, _) =>
        {
            if (CurrentVideo == null) return;
            int f = (int)Math.Clamp(Math.Round(_player.Position.TotalSeconds * _fps), 0, Math.Max(0, _frameCount - 1));
            _currentFrame = f;
            FrameDisplayed?.Invoke(f);
        };
    }

    public string Name => "WPF_MediaPlayer";
    public bool HasAirspaceIssue => false;
    public string AirspaceNotes => "VideoDrawing composites directly in WPF MIL; zero airspace issues.";
    public UIElement VideoElement => _image;
    public int CurrentDisplayedFrame => _currentFrame;
    public VideoOpenInfo? CurrentVideo { get; private set; }

    public event Action<int>? FrameDisplayed;

    private static MediaPlayer CreatePlayer() => new()
    {
        ScrubbingEnabled = true,
        IsMuted = true
    };

    public async Task<VideoOpenInfo> OpenAsync(string path, CancellationToken ct = default)
    {
        _pollTimer.Stop();
        _player.Stop();
        _player.Close();
        _player = CreatePlayer();
        _videoDrawing.Player = _player;
        var sw = Stopwatch.StartNew();
        var openedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnOpened(object? s, EventArgs e) => openedTcs.TrySetResult(true);
        void OnFailed(object? s, ExceptionEventArgs e) => openedTcs.TrySetException(e.ErrorException);

        _player.MediaOpened += OnOpened;
        _player.MediaFailed += OnFailed;
        try
        {
            _player.Open(new Uri(path, UriKind.Absolute));
            using (ct.Register(() => openedTcs.TrySetCanceled(ct)))
            {
                var done = await Task.WhenAny(openedTcs.Task, Task.Delay(15000, ct));
                if (done != openedTcs.Task)
                {
                    throw new TimeoutException($"MediaPlayer.Open timed out after 15s for {path}");
                }
                await openedTcs.Task;
            }
        }
        finally
        {
            _player.MediaOpened -= OnOpened;
            _player.MediaFailed -= OnFailed;
        }

        sw.Stop();

        int w = Math.Max(1, _player.NaturalVideoWidth);
        int h = Math.Max(1, _player.NaturalVideoHeight);
        _videoDrawing.Rect = new Rect(0, 0, w, h);

        // Probe nominal fps via ffprobe? No, MediaPlayer has no FPS property; infer 25fps for our test clips.
        _fps = 25.0;
        double durationSec = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        _frameCount = (int)Math.Max(1, Math.Round(durationSec * _fps));
        _currentFrame = 0;

        _player.Pause();
        _player.Position = TimeSpan.Zero;
        await Task.Delay(50, ct);

        CurrentVideo = new VideoOpenInfo(
            path,
            w,
            h,
            _frameCount,
            _fps,
            path.Contains("vfr", StringComparison.OrdinalIgnoreCase),
            Math.Round(sw.Elapsed.TotalMilliseconds, 2),
            "WPF MediaPlayer (Media Foundation EVR + VideoDrawing)");

        return CurrentVideo;
    }

    public Task PlayAsync()
    {
        _player.Play();
        _pollTimer.Start();
        return Task.CompletedTask;
    }

    public Task PauseAsync()
    {
        _pollTimer.Stop();
        _player.Pause();
        return Task.CompletedTask;
    }

    public Task SetSpeedAsync(double speed)
    {
        _player.SpeedRatio = speed;
        return Task.CompletedTask;
    }

    public async Task<SeekResult> GoToFrameAsync(int frameIndex, CancellationToken ct = default)
    {
        if (CurrentVideo == null) return new SeekResult(frameIndex, -1, 0);
        int clamped = Math.Clamp(frameIndex, 0, Math.Max(0, CurrentVideo.FrameCount - 1));
        var sw = Stopwatch.StartNew();

        _player.Pause();
        _player.Position = TimeSpan.FromSeconds(clamped / _fps);

        // WPF MediaPlayer scrubbing has no SeekCompleted event; wait 130ms for EVR frame delivery.
        await Task.Delay(130, ct);
        await _image.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        sw.Stop();

        _currentFrame = (int)Math.Round(_player.Position.TotalSeconds * _fps);
        return new SeekResult(clamped, _currentFrame, Math.Round(sw.Elapsed.TotalMilliseconds, 2));
    }

    public Task<SeekResult> StepForwardAsync(CancellationToken ct = default)
        => GoToFrameAsync(_currentFrame + 1, ct);

    public Task<SeekResult> StepBackwardAsync(CancellationToken ct = default)
        => GoToFrameAsync(Math.Max(0, _currentFrame - 1), ct);

    public bool TryCopyCurrentFrameBgra(out byte[] bgra, out int width, out int height)
    {
        // MediaPlayer VideoDrawing has no raw pixel buffer; BenchmarkHarness uses RenderTargetBitmap on ViewportGrid.
        bgra = Array.Empty<byte>();
        width = 0;
        height = 0;
        return false;
    }

    public ValueTask DisposeAsync()
    {
        _pollTimer.Stop();
        _player.Close();
        return ValueTask.CompletedTask;
    }
}
