using System.Security.Cryptography;
using Sptb.Media.Playback;

namespace Sptb.Desktop.Video;

/// <summary>
/// Test stand-in for the real player (T05m) behind the same <see cref="IVideoPlayer"/> contract. The video ID is the real SHA-256 of the chosen file; the stream facts
/// (size, rate, frame count) are the simulated values given to the constructor, and the UI says so. Every frame carries its own number as a barcode
/// (<see cref="FrameBarcode"/>) and in large digits, so stepping can be checked on screen and by tests. Frames are delivered on a thread-pool thread, like the real player.
/// </summary>
public sealed class FakeVideoPlayer : IVideoPlayer
{
    private readonly int _width;
    private readonly int _height;
    private readonly long _frameCount;
    private readonly int _rateNumerator;
    private readonly int _rateDenominator;
    private readonly byte[] _buffer;
    private readonly Lock _gate = new();
    private long _current = -1;
    private double _speed = 1.0;
    private volatile bool _playing;
    private CancellationTokenSource? _playback;
    private VideoInfo? _info;

    /// <summary>Creates the test player with simulated stream facts.</summary>
    public FakeVideoPlayer(int width = 1280, int height = 720, long frameCount = 1500, int frameRateNumerator = 25, int frameRateDenominator = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 64);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 36);
        ArgumentOutOfRangeException.ThrowIfLessThan(frameCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(frameRateNumerator, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(frameRateDenominator, 1);
        _width = width;
        _height = height;
        _frameCount = frameCount;
        _rateNumerator = frameRateNumerator;
        _rateDenominator = frameRateDenominator;
        _buffer = new byte[width * 4 * height];
    }

    /// <inheritdoc/>
    public event EventHandler<FrameShownEventArgs>? FrameShown;

    /// <inheritdoc/>
    public VideoInfo? Info => _info;

    /// <inheritdoc/>
    public long CurrentFrame => Interlocked.Read(ref _current);

    /// <inheritdoc/>
    public bool IsPlaying => _playing;

    /// <inheritdoc/>
    public double Speed
    {
        get => _speed;
        set
        {
            EnsureOpen(); // like the real player: no speed before a file is open
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0.25);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 2.0);
            _speed = value;
        }
    }

    /// <inheritdoc/>
    public async Task<VideoInfo> OpenAsync(string absolutePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);
        if (!Path.IsPathFullyQualified(absolutePath))
        {
            throw new ArgumentException("The path must be absolute.", nameof(absolutePath));
        }

        if (!File.Exists(absolutePath))
        {
            throw new FileNotFoundException("Video file not found.", absolutePath);
        }

        Pause();
        string videoId;
        var stream = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            videoId = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }

        var duration = TimeSpan.FromTicks((long)((Int128)_frameCount * _rateDenominator * TimeSpan.TicksPerSecond / _rateNumerator));
        var info = new VideoInfo(videoId, _width, _height, _frameCount, _rateNumerator, _rateDenominator, true, duration);
        lock (_gate)
        {
            _info = info;
            Interlocked.Exchange(ref _current, -1);
        }

        return info;
    }

    /// <inheritdoc/>
    public Task SeekAsync(long frame, CancellationToken cancellationToken)
    {
        EnsureOpen();
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frame, _frameCount);
        Pause();
        return Task.Run(() => Show(frame, CancellationToken.None), cancellationToken);
    }

    /// <inheritdoc/>
    public Task StepAsync(int delta, CancellationToken cancellationToken)
    {
        EnsureOpen();
        return SeekAsync(CurrentFrame + delta, cancellationToken);
    }

    /// <inheritdoc/>
    public void Play()
    {
        EnsureOpen();
        lock (_gate)
        {
            if (_playing || CurrentFrame >= _frameCount - 1)
            {
                return;
            }

            _playback = new CancellationTokenSource();
            _playing = true;
            var token = _playback.Token;
            _ = Task.Run(() => PlayLoopAsync(token), CancellationToken.None);
        }
    }

    /// <inheritdoc/>
    public void Pause()
    {
        lock (_gate)
        {
            _playback?.Cancel();
            _playback?.Dispose();
            _playback = null;
            _playing = false;
        }
    }

    /// <inheritdoc/>
    public Task<ClipEncoder> ExportClipAsync(long startFrame, long endFrame, string outputPath, ClipEncoder preferredEncoder, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.FromException<ClipEncoder>(new NotSupportedException("The test player cannot export clips (T05m/T11)."));

    /// <inheritdoc/>
    public void Dispose() => Pause();

    private void EnsureOpen()
    {
        if (_info is null)
        {
            throw new InvalidOperationException("No video is open.");
        }
    }

    private async Task PlayLoopAsync(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval());
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var next = CurrentFrame + 1;
                if (next >= _frameCount || !Show(next, token))
                {
                    break;
                }

                timer.Period = Interval();
            }
        }
        catch (OperationCanceledException)
        {
            // paused
        }
        finally
        {
            lock (_gate)
            {
                if (!token.IsCancellationRequested)
                {
                    _playing = false; // reached the last frame
                }
            }
        }
    }

    private TimeSpan Interval() => TimeSpan.FromSeconds(Math.Max(0.001, _rateDenominator / (_rateNumerator * _speed)));

    private bool Show(long frame, CancellationToken token)
    {
        lock (_gate)
        {
            if (token.IsCancellationRequested)
            {
                return false;
            }

            var stride = _width * 4;
            FakeFrameRenderer.Render(_buffer, _width, _height, stride, frame);
            Interlocked.Exchange(ref _current, frame);
            FrameShown?.Invoke(this, new FrameShownEventArgs(frame, frame, _width, _height, stride, _buffer));
            return true;
        }
    }
}
