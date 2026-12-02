using System.Security.Cryptography;
using Sptb.Media.Playback;

namespace Sptb.Desktop.Video;

/// <summary>
/// Test stand-in for the real player (<see cref="FfmpegVideoPlayer"/>) behind the same <see cref="IVideoPlayer"/> v1.1 contract; the app itself never builds it (T05w),
/// only the tests do. The video ID is the real SHA-256 of the chosen file; the stream facts (size, rate, frame count) are the simulated values given to the constructor,
/// and the UI says so. PTS = frame index in a time base of 1/frame rate, and <see cref="VideoInfo.PtsSha256"/> is the contract hash of those PTS. Every frame carries
/// its own number as a barcode (<see cref="FrameBarcode"/>) and in large digits, so stepping can be checked on screen and by tests. Frames are delivered on a
/// thread-pool thread, like the real player; <see cref="PlaybackStateChanged"/> is raised on the caller thread for Play/Pause and on the playback thread at the end.
/// </summary>
public sealed class FakeVideoPlayer : IVideoPlayer, IPlayerDiagnostics
{
    private readonly int _width;
    private readonly int _height;
    private readonly long _frameCount;
    private readonly int _rateNumerator;
    private readonly int _rateDenominator;
    private readonly byte[] _buffer;
    private readonly Lock _gate = new();
    private long _current = -1;
    private long _request;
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
    public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;

    /// <inheritdoc/>
    public VideoInfo? Info => _info;

    /// <summary>Gets a value indicating whether the video ID is a full hash of the file: always true, the test player hashes the whole file on every open.</summary>
    public bool VideoIdFullyVerified => true;

    /// <summary>Gets the error that stopped playback: always null, the test player's synthetic frames cannot fail.</summary>
    public Exception? LastPlaybackError => null;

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
    public async Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken)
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
        indexProgress?.Report(0.0);
        string videoId;
        var stream = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            videoId = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }

        var duration = TimeSpan.FromTicks((long)((Int128)_frameCount * _rateDenominator * TimeSpan.TicksPerSecond / _rateNumerator));
        var info = new VideoInfo(
            VideoId: videoId,
            Width: _width,
            Height: _height,
            FrameCount: _frameCount,
            TimeBaseNumerator: _rateDenominator,
            TimeBaseDenominator: _rateNumerator,
            FrameRateNumerator: _rateNumerator,
            FrameRateDenominator: _rateDenominator,
            IsConstantFrameRate: true,
            Duration: duration,
            PtsSha256: PtsHash(_frameCount));
        indexProgress?.Report(1.0);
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

        // Contract v1.1: a newer Seek/Step supersedes one still pending, which then ends with OperationCanceledException (the newest request always wins).
        var request = Interlocked.Increment(ref _request);
        return Task.Run(
            () =>
            {
                if (!Show(frame, CancellationToken.None, request))
                {
                    throw new OperationCanceledException("Superseded by a newer seek.");
                }
            },
            cancellationToken);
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
        bool atEnd;
        lock (_gate)
        {
            if (_playing)
            {
                return;
            }

            atEnd = CurrentFrame >= _frameCount - 1;
            if (!atEnd)
            {
                _playback = new CancellationTokenSource();
                _playing = true;
                var token = _playback.Token;
                _ = Task.Run(() => PlayLoopAsync(token), CancellationToken.None);
            }
        }

        // Like the real player: on the last frame nothing plays and the end is reported again.
        RaiseState(isPlaying: !atEnd, reachedEnd: atEnd);
    }

    /// <inheritdoc/>
    public void Pause()
    {
        bool wasPlaying;
        lock (_gate)
        {
            wasPlaying = _playing;
            _playback?.Cancel();
            _playback?.Dispose();
            _playback = null;
            _playing = false;
        }

        if (wasPlaying)
        {
            RaiseState(isPlaying: false, reachedEnd: false);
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
            var reachedEnd = false;
            lock (_gate)
            {
                if (!token.IsCancellationRequested && _playing)
                {
                    _playing = false; // reached the last frame
                    reachedEnd = true;
                }
            }

            if (reachedEnd)
            {
                RaiseState(isPlaying: false, reachedEnd: true);
            }
        }
    }

    /// <summary>Lower-case hex SHA-256 of the PTS 0..frameCount-1, each written as a decimal integer followed by a line feed (cv-io-v1 §3).</summary>
    private static string PtsHash(long frameCount)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> line = stackalloc byte[24];
        for (long pts = 0; pts < frameCount; pts++)
        {
            pts.TryFormat(line, out var written, provider: System.Globalization.CultureInfo.InvariantCulture);
            line[written] = (byte)'\n';
            hash.AppendData(line[..(written + 1)]);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private void RaiseState(bool isPlaying, bool reachedEnd) => PlaybackStateChanged?.Invoke(this, new PlaybackStateChangedEventArgs(isPlaying, reachedEnd));

    private TimeSpan Interval() => TimeSpan.FromSeconds(Math.Max(0.001, _rateDenominator / (_rateNumerator * _speed)));

    private bool Show(long frame, CancellationToken token, long request = 0)
    {
        lock (_gate)
        {
            if (token.IsCancellationRequested || (request != 0 && request != Interlocked.Read(ref _request)))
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
