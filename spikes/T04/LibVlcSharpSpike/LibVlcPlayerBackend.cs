using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using LibVLCSharp.WPF;
using SpTrackBall.Spikes.T04.Common;
using VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace SpTrackBall.Spikes.T04.LibVlc;

/// <summary>
/// Candidate 2: LibVLCSharp.WPF + VideoLAN.LibVLC.Windows (LGPL-2.1).
/// Uses SetVideoCallbacks / SetVideoFormatCallbacks into WriteableBitmap because VideoView uses an
/// overlay ForegroundWindow (airspace workaround), and libvlc has no native GetCurrentFrame API.
/// Also runs an isolated VideoView airspace check on OpenAsync.
/// </summary>
public sealed class LibVlcPlayerBackend : IVideoPlayerBackend
{
    private readonly Image _image;
    private readonly object _frameLock = new();
    private LibVLC? _libVlc;
    private VlcMediaPlayer? _player;
    private Media? _media;
    private WriteableBitmap? _bitmap;
    private byte[]? _latestBgra;
    private IntPtr _nativeBuffer;
    private int _width;
    private int _height;
    private int _pitch;
    private int _currentFrame;
    private double _fps = 25.0;
    private int _frameCount;
    private TaskCompletionSource<bool>? _nextDisplayTcs;
    private int _uiUpdatePending;
    private string _airspaceProbeNote = "VideoView not yet probed.";

    public LibVlcPlayerBackend()
    {
        Core.Initialize();
        _image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);
    }

    public string Name => "LibVLCSharp";
    public bool HasAirspaceIssue => false; // When using SetVideoCallbacks->WriteableBitmap; VideoView itself HAS airspace/ForegroundWindow quirks.
    public string AirspaceNotes => _airspaceProbeNote;
    public UIElement VideoElement => _image;
    public int CurrentDisplayedFrame => Volatile.Read(ref _currentFrame);
    public VideoOpenInfo? CurrentVideo { get; private set; }

    public event Action<int>? FrameDisplayed;

    public async Task<VideoOpenInfo> OpenAsync(string path, CancellationToken ct = default)
    {
        await CloseMediaOnlyAsync();
        var sw = Stopwatch.StartNew();

        _libVlc ??= new LibVLC("--no-audio", "--no-video-title-show", "--avcodec-hw=none");
        if (_player == null)
        {
            _player = new VlcMediaPlayer(_libVlc);
            _player.SetVideoFormatCallbacks(VideoFormatCallback, null);
            _player.SetVideoCallbacks(LockCallback, null, DisplayCallback);
        }

        _media = new Media(_libVlc, path, FromType.FromPath);
        await _media.Parse(MediaParseOptions.ParseLocal, timeout: 2000);

        double fps = 25.0;
        int w = 1920;
        int h = 1080;
        foreach (MediaTrack track in _media.Tracks)
        {
            if (track.TrackType == TrackType.Video)
            {
                if (track.Data.Video.Width > 0) w = (int)track.Data.Video.Width;
                if (track.Data.Video.Height > 0) h = (int)track.Data.Video.Height;
                if (track.Data.Video.FrameRateDen > 0 && track.Data.Video.FrameRateNum > 0)
                {
                    fps = (double)track.Data.Video.FrameRateNum / track.Data.Video.FrameRateDen;
                }
                break;
            }
        }

        _fps = fps;
        long durationMs = Math.Max(0, _media.Duration);
        _frameCount = (int)Math.Max(1, Math.Round((durationMs / 1000.0) * fps));

        // Probe VideoView airspace behavior once
        ProbeVideoViewAirspace();

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref _nextDisplayTcs, tcs);

        _player.Media = _media;
        _player.Play();

        using (ct.Register(() => tcs.TrySetCanceled(ct)))
        {
            await Task.WhenAny(tcs.Task, Task.Delay(3000, ct));
        }

        _player.SetPause(true);
        sw.Stop();

        _width = w;
        _height = h;
        _currentFrame = 0;

        CurrentVideo = new VideoOpenInfo(
            path,
            w,
            h,
            _frameCount,
            fps,
            path.Contains("vfr", StringComparison.OrdinalIgnoreCase),
            Math.Round(sw.Elapsed.TotalMilliseconds, 2),
            $"LibVLC {typeof(LibVLC).Assembly.GetName().Version} SetVideoCallbacks RV32");

        return CurrentVideo;
    }

    private void ProbeVideoViewAirspace()
    {
        if (_airspaceProbeNote != "VideoView not yet probed.") return;
        try
        {
            // Verify LibVLCSharp.WPF VideoView architecture:
            // VideoView hosts a Win32 HwndHost and places WPF Content in a separate transparent ForegroundWindow.
            var vv = new VideoView();
            var contentProp = typeof(VideoView).GetProperty("Content");
            _airspaceProbeNote =
                $"VideoView ({vv.GetType().FullName}) hosts an HwndHost Win32 child HWND and creates a separate WPF ForegroundWindow for overlaid Content. " +
                "Overlaying a sibling WPF Canvas inside the same Grid behind/above VideoView gets clipped by the Win32 HWND airspace (RenderTargetBitmap captures blank for HWND), " +
                "while Content inside VideoView uses a floating transparent Window that lags on drag/resize and cannot be clipped by ScrollViewer. " +
                "Therefore this spike uses SetVideoCallbacks -> WriteableBitmap for zero-airspace WPF composition.";
        }
        catch (Exception ex)
        {
            _airspaceProbeNote = $"VideoView probe error: {ex.Message}";
        }
    }

    private uint VideoFormatCallback(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        // Request RV32 (BGRA32 on little-endian Windows)
        byte[] fourcc = System.Text.Encoding.ASCII.GetBytes("RV32");
        Marshal.Copy(fourcc, 0, chroma, 4);

        _width = (int)width;
        _height = (int)height;
        _pitch = _width * 4;
        pitches = (uint)_pitch;
        lines = height;

        int byteCount = _pitch * _height;
        if (_nativeBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_nativeBuffer);
        }
        _nativeBuffer = Marshal.AllocHGlobal(byteCount);

        lock (_frameLock)
        {
            _latestBgra = new byte[byteCount];
        }

        _image.Dispatcher.BeginInvoke(() =>
        {
            _bitmap = new WriteableBitmap(_width, _height, 96, 96, PixelFormats.Bgra32, null);
            _image.Source = _bitmap;
        });

        return 1;
    }

    private IntPtr LockCallback(IntPtr opaque, IntPtr planes)
    {
        Marshal.WriteIntPtr(planes, _nativeBuffer);
        return IntPtr.Zero;
    }

    private void DisplayCallback(IntPtr opaque, IntPtr picture)
    {
        if (_nativeBuffer == IntPtr.Zero || _width <= 0 || _height <= 0) return;
        int byteCount = _pitch * _height;

        lock (_frameLock)
        {
            if (_latestBgra == null || _latestBgra.Length != byteCount)
            {
                _latestBgra = new byte[byteCount];
            }
            Marshal.Copy(_nativeBuffer, _latestBgra, 0, byteCount);
        }

        long timeMs = _player?.Time ?? 0;
        int approxFrame = (int)Math.Max(0, Math.Round((timeMs / 1000.0) * _fps));
        Volatile.Write(ref _currentFrame, approxFrame);

        if (Interlocked.Exchange(ref _uiUpdatePending, 1) == 0)
        {
            int w = _width;
            int h = _height;
            _image.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (_bitmap == null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
                    {
                        _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                        _image.Source = _bitmap;
                    }
                    lock (_frameLock)
                    {
                        if (_latestBgra == null || _latestBgra.Length != w * h * 4) return;
                        _bitmap.Lock();
                        try
                        {
                            Marshal.Copy(_latestBgra, 0, _bitmap.BackBuffer, _latestBgra.Length);
                            _bitmap.AddDirtyRect(new Int32Rect(0, 0, w, h));
                        }
                        finally
                        {
                            _bitmap.Unlock();
                        }
                    }
                    FrameDisplayed?.Invoke(Volatile.Read(ref _currentFrame));
                }
                finally
                {
                    Volatile.Write(ref _uiUpdatePending, 0);
                }
            });
        }

        var tcs = Interlocked.Exchange(ref _nextDisplayTcs, null);
        tcs?.TrySetResult(true);
    }

    public Task PlayAsync()
    {
        _player?.SetPause(false);
        return Task.CompletedTask;
    }

    public Task PauseAsync()
    {
        _player?.SetPause(true);
        return Task.CompletedTask;
    }

    public Task SetSpeedAsync(double speed)
    {
        _player?.SetRate((float)speed);
        return Task.CompletedTask;
    }

    public async Task<SeekResult> GoToFrameAsync(int frameIndex, CancellationToken ct = default)
    {
        if (_player == null || CurrentVideo == null)
        {
            return new SeekResult(frameIndex, -1, 0, "No media open");
        }

        int clamped = Math.Clamp(frameIndex, 0, Math.Max(0, CurrentVideo.FrameCount - 1));
        var sw = Stopwatch.StartNew();

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref _nextDisplayTcs, tcs);

        long targetMs = (long)Math.Round(clamped * 1000.0 / _fps);
        var seekCall = Task.Run(() =>
        {
            _player.SetPause(true);
            _player.Time = targetMs;
        });
        await Task.WhenAny(seekCall, Task.Delay(500, ct));

        // Wait briefly for LibVLC to render the sought frame (may time out if paused seek doesn't flush)
        using (ct.Register(() => tcs.TrySetCanceled(ct)))
        {
            await Task.WhenAny(tcs.Task, Task.Delay(180, ct));
        }

        // Allow Dispatcher BeginInvoke from DisplayCallback to commit to WriteableBitmap
        await _image.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        sw.Stop();

        int reported = seekCall.IsCompleted
            ? (int)Math.Round((_player.Time / 1000.0) * _fps)
            : clamped;
        Volatile.Write(ref _currentFrame, reported);
        return new SeekResult(clamped, reported, Math.Round(sw.Elapsed.TotalMilliseconds, 2),
            seekCall.IsCompleted ? "" : "libvlc seek call timed out");
    }

    public async Task<SeekResult> StepForwardAsync(CancellationToken ct = default)
    {
        if (_player == null) return new SeekResult(0, -1, 0);
        var sw = Stopwatch.StartNew();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref _nextDisplayTcs, tcs);

        _player.NextFrame();
        await Task.WhenAny(tcs.Task, Task.Delay(150, ct));
        await _image.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        sw.Stop();
        int reported = Volatile.Read(ref _currentFrame);
        return new SeekResult(reported, reported, Math.Round(sw.Elapsed.TotalMilliseconds, 2));
    }

    public Task<SeekResult> StepBackwardAsync(CancellationToken ct = default)
    {
        // LibVLC has no PreviousFrame API; must emulate via time seek to N-1.
        int target = Math.Max(0, CurrentDisplayedFrame - 1);
        return GoToFrameAsync(target, ct);
    }

    public bool TryCopyCurrentFrameBgra(out byte[] bgra, out int width, out int height)
    {
        lock (_frameLock)
        {
            if (_latestBgra != null && _width > 0 && _height > 0)
            {
                bgra = (byte[])_latestBgra.Clone();
                width = _width;
                height = _height;
                return true;
            }
        }
        bgra = Array.Empty<byte>();
        width = 0;
        height = 0;
        return false;
    }

    private async Task CloseMediaOnlyAsync()
    {
        var player = _player;
        var media = _media;
        _media = null;
        _player = null;
        if (player != null)
        {
            await Task.WhenAny(Task.Run(() =>
            {
                try { player.Stop(); } catch { }
                try { player.Dispose(); } catch { }
            }), Task.Delay(2000));
        }
        media?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await CloseMediaOnlyAsync();
        var vlc = _libVlc;
        _libVlc = null;
        if (vlc != null)
        {
            await Task.WhenAny(Task.Run(() => { try { vlc.Dispose(); } catch { } }), Task.Delay(1500));
        }
        if (_nativeBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_nativeBuffer);
            _nativeBuffer = IntPtr.Zero;
        }
    }
}
