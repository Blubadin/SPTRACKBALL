using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using Sptb.Media.Export;
using Sptb.Media.Ffmpeg;
using Sptb.Media.Indexing;

namespace Sptb.Media.Playback;

/// <summary>
/// Frame-exact <see cref="IVideoPlayer"/> on FFmpeg.AutoGen (MIT) and the LGPL FFmpeg DLLs, in-process (T05m).
/// Frames are numbered by the PTS frame index (cached per videoId); every decoded frame is checked against it and
/// any disagreement throws <see cref="FrameIndexMismatchException"/> instead of showing a nearby frame.
/// </summary>
/// <remarks>
/// Threads: Seek/Step/Open/Export run their FFmpeg work on the thread pool. Playback uses a decode thread and a
/// presenter thread joined by two BGRA buffers (<see cref="FrameBufferExchange"/>), so the decoder never writes the
/// buffer a <see cref="FrameShown"/> handler is reading. FrameShown is raised on those background threads, never
/// while the decoder lock is held. Play and Pause raise <see cref="PlaybackStateChanged"/> on the caller thread; the
/// end-of-video change is raised on the presenter thread. Members other than the getters throw
/// <see cref="InvalidOperationException"/> before a successful open, and <see cref="ObjectDisposedException"/> after Dispose.
/// </remarks>
public sealed class FfmpegVideoPlayer : IVideoPlayer
{
    private readonly FfmpegPlayerOptions _options;
    private readonly Lock _decodeLock = new();
    private readonly SemaphoreSlim _opGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly FrameCache _cache;

    private VideoDecoder? _decoder;
    private FrameIndex? _index;
    private StreamFacts? _facts;
    private FrameTimingFacts _timing;
    private string? _path;
    private VideoInfo? _info;
    private long _currentFrame = -1;
    private double _speed = 1.0;
    private int _isPlaying;
    private CancellationTokenSource? _playCts;
    private Task _playTask = Task.CompletedTask;
    private CancellationTokenSource? _requestCts;
    private volatile Exception? _lastPlaybackError;
    private int _disposed;

    /// <summary>Creates a player with default options.</summary>
    public FfmpegVideoPlayer()
        : this(new FfmpegPlayerOptions())
    {
    }

    /// <summary>Creates a player.</summary>
    public FfmpegVideoPlayer(FfmpegPlayerOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.IndexCacheDirectory is { } dir && !Path.IsPathFullyQualified(dir))
        {
            throw new ArgumentException("IndexCacheDirectory must be an absolute path.", nameof(options));
        }

        _cache = new FrameCache(Math.Max(0, options.FrameCacheBytes));
    }

    /// <inheritdoc />
    public event EventHandler<FrameShownEventArgs>? FrameShown;

    /// <inheritdoc />
    public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;

    /// <inheritdoc />
    public VideoInfo? Info => Volatile.Read(ref _info);

    /// <inheritdoc />
    public long CurrentFrame => Interlocked.Read(ref _currentFrame);

    /// <inheritdoc />
    public bool IsPlaying => Volatile.Read(ref _isPlaying) == 1;

    /// <inheritdoc />
    public double Speed
    {
        get => Volatile.Read(ref _speed);
        set
        {
            EnsureOpen();
            if (double.IsNaN(value) || value < 0.25 || value > 2.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Speed must be between 0.25 and 2.0.");
            }

            Volatile.Write(ref _speed, value);
        }
    }

    /// <summary>Times and cache use of the last successful open; null before.</summary>
    public OpenReport? LastOpenReport { get; private set; }

    /// <summary>Error that stopped playback (decode error or a throwing FrameShown handler); null when none.</summary>
    public Exception? LastPlaybackError => _lastPlaybackError;

    /// <summary>
    /// PTS of every frame in frame order (stream time base), the list hashed into <see cref="VideoInfo.PtsSha256"/>.
    /// Empty before a successful open.
    /// </summary>
    public IReadOnlyList<long> FramePts => _index?.CopyFramePts() ?? [];

    /// <summary>Frames that are shown keyframes (decode starts), ascending. For tests and diagnostics.</summary>
    internal IReadOnlyList<int> KeyframeFrames()
    {
        var index = _index;
        if (index is null)
        {
            return [];
        }

        return [.. index.Keyframes.Select(k => index.IndexOfPts(k.Pts)).Where(i => i >= 0)];
    }

    /// <inheritdoc />
    public async Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);
        if (!Path.IsPathFullyQualified(absolutePath))
        {
            throw new ArgumentException("The video path must be absolute.", nameof(absolutePath));
        }

        if (!File.Exists(absolutePath))
        {
            throw new FileNotFoundException("The video file does not exist.", absolutePath);
        }

        CancelPendingRequest();
        StopPlayback(raiseEvent: true);
        await WaitForPlaybackToStopAsync(cancellationToken).ConfigureAwait(false);
        await _opGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var opened = await Task.Run(() => OpenCore(Path.GetFullPath(absolutePath), indexProgress, cancellationToken), cancellationToken).ConfigureAwait(false);
            lock (_decodeLock)
            {
                if (Volatile.Read(ref _disposed) == 1)
                {
                    opened.Decoder.Dispose();
                    throw new ObjectDisposedException(nameof(FfmpegVideoPlayer));
                }

                _decoder?.Dispose();
                _decoder = opened.Decoder;
                _index = opened.Index;
                _facts = opened.Facts;
                _timing = opened.Timing;
                _path = Path.GetFullPath(absolutePath);
                _cache.Clear();
                Interlocked.Exchange(ref _currentFrame, -1);
                LastOpenReport = opened.Report;
                Volatile.Write(ref _info, opened.Info);
            }

            return opened.Info;
        }
        finally
        {
            _opGate.Release();
        }
    }

    /// <inheritdoc />
    public Task SeekAsync(long frame, CancellationToken cancellationToken)
    {
        var info = EnsureOpen();
        if (frame < 0 || frame >= info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), frame, $"Frame must be in [0, {info.FrameCount - 1}].");
        }

        return ShowFrameAsync(frame, window: 1, cancellationToken);
    }

    /// <inheritdoc />
    public Task StepAsync(int delta, CancellationToken cancellationToken)
    {
        var info = EnsureOpen();
        var current = CurrentFrame;
        var target = current + delta;
        if (target < 0 || target >= info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, $"Frame {current} + {delta} is outside [0, {info.FrameCount - 1}].");
        }

        // Backward single steps keep the frames before the target, so the next steps are served from the cache.
        var window = delta < 0 ? Math.Max(1, _options.BackwardCacheFrames) : 1;
        return ShowFrameAsync(target, window, cancellationToken);
    }

    /// <inheritdoc />
    public void Play()
    {
        var info = EnsureOpen();
        if (Interlocked.CompareExchange(ref _isPlaying, 1, 0) != 0)
        {
            return;
        }

        var start = CurrentFrame + 1;
        if (start >= info.FrameCount)
        {
            Volatile.Write(ref _isPlaying, 0);
            RaiseState(isPlaying: false, reachedEnd: true);
            return;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        // The previous source is only cancelled, never disposed: its playback task may still be using its token.
        Interlocked.Exchange(ref _playCts, cts);
        _lastPlaybackError = null;
        RaiseState(isPlaying: true, reachedEnd: false);
        var previous = _playTask;
        _playTask = Task.Run(() => PlaybackAsync((int)start, previous, cts.Token));
    }

    /// <inheritdoc />
    public void Pause()
    {
        EnsureOpen();
        StopPlayback(raiseEvent: true);
    }

    /// <inheritdoc />
    public async Task<ClipEncoder> ExportClipAsync(
        long startFrame,
        long endFrame,
        string outputPath,
        ClipEncoder preferredEncoder,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var info = EnsureOpen();
        if (startFrame < 0 || startFrame >= info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(startFrame), startFrame, "The first frame is outside the video.");
        }

        if (endFrame < startFrame || endFrame >= info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(endFrame), endFrame, "The last frame must be at or after the first frame and inside the video.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!Path.IsPathFullyQualified(outputPath))
        {
            throw new ArgumentException("The output path must be absolute.", nameof(outputPath));
        }

        var order = ClipEncoderOrder.For(preferredEncoder);
        var index = _index!;
        var facts = _facts!;
        var timing = _timing;
        var path = _path!;
        var names = _options.EncoderNameOverride ?? ClipEncoderOrder.FfmpegName;
        var threads = _options.EffectiveDecoderThreads;
        return await Task.Run(
            () =>
            {
                var attempts = new List<(ClipEncoder Encoder, string Error)>();
                var temp = outputPath + ".partial";
                foreach (var encoder in order)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        ClipExporter.Export(path, index, facts, timing, (int)startFrame, (int)endFrame, temp, names(encoder), threads, progress, cancellationToken);
                        File.Move(temp, outputPath, overwrite: true);
                        return encoder;
                    }
                    catch (FfmpegException ex)
                    {
                        attempts.Add((encoder, ex.Message));
                    }
                    finally
                    {
                        if (File.Exists(temp))
                        {
                            File.Delete(temp);
                        }
                    }
                }

                var summary = string.Join("; ", attempts.Select(a => $"{a.Encoder}: {a.Error}"));
                throw new ClipExportException($"No encoder could export the clip. {summary}", attempts);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Decodes the whole file from the first frame and checks every frame against the index; returns the number of
    /// decoded frames, which equals <see cref="VideoInfo.FrameCount"/> or the call throws
    /// <see cref="FrameIndexMismatchException"/>. Takes as long as decoding the whole video. Pauses playback.
    /// </summary>
    public async Task<long> VerifyDecodedFrameCountAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var info = EnsureOpen();
        CancelPendingRequest();
        StopPlayback(raiseEvent: true);
        await WaitForPlaybackToStopAsync(cancellationToken).ConfigureAwait(false);
        await _opGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                () =>
                {
                    lock (_decodeLock)
                    {
                        var decoder = _decoder ?? throw new ObjectDisposedException(nameof(FfmpegVideoPlayer));
                        decoder.SeekToKeyframe(_index!.KeyframeFor(0));
                        long count = 0;
                        while (decoder.TryDecodeNext(out _))
                        {
                            count++;
                            if ((count & 255) == 0)
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                progress?.Report(count / (double)info.FrameCount);
                            }
                        }

                        progress?.Report(1.0);
                        return count;
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _opGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        Volatile.Write(ref _isPlaying, 0);
        _lifetime.Cancel();
        lock (_decodeLock)
        {
            _decoder?.Dispose();
            _decoder = null;
            _cache.Clear();
        }

        _lifetime.Dispose();
    }

    private static OpenedVideo OpenCore(string path, IProgress<double>? progress, FfmpegPlayerOptions options, CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        var file = new FileInfo(path);
        var length = file.Length;
        var ticks = file.LastWriteTimeUtc.Ticks;
        var cacheDir = options.IndexCacheDirectory ?? MediaPaths.IndexCacheDir;
        var fingerprint = FileFingerprint.Compute(path, length, ticks);

        var decoder = VideoDecoder.Open(path);
        try
        {
            var facts = decoder.Facts;
            CachedIndex? cached = null;
            string? videoId = null;
            var fromFingerprint = false;
            double hashMs = 0, scanMs = 0, edgeMs = 0;

            if (options.ReuseVideoIdForUnchangedFile && FrameIndexCache.TryReadVideoId(cacheDir, fingerprint) is { } knownId)
            {
                var candidate = FrameIndexCache.TryRead(FrameIndexCache.IndexPath(cacheDir, knownId));
                if (candidate is not null && candidate.VideoId == knownId && candidate.Facts == facts
                    && candidate.FileLength == length && candidate.LastWriteUtcTicks == ticks)
                {
                    cached = candidate;
                    videoId = knownId;
                    fromFingerprint = true;
                }
            }

            FrameIndex index;
            if (cached is not null)
            {
                index = cached.Index;
            }
            else
            {
                var hashProgress = 0.0;
                var scanProgress = 0.0;
                void Report() => progress?.Report(Math.Min(0.99, (Volatile.Read(ref hashProgress) + Volatile.Read(ref scanProgress)) / 2));

                using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var hashWatch = Stopwatch.StartNew();
                var hashTask = Task.Run(
                    () =>
                    {
                        var id = HashFile(path, p => { Volatile.Write(ref hashProgress, p); Report(); }, ct);
                        hashWatch.Stop();
                        return id;
                    },
                    ct);
                var scanWatch = Stopwatch.StartNew();
                var scanTask = Task.Run(
                    () =>
                    {
                        var packets = decoder.ScanPackets(p => { Volatile.Write(ref scanProgress, p); Report(); }, scanCts.Token);
                        scanWatch.Stop();
                        return packets;
                    },
                    scanCts.Token);

                try
                {
                    videoId = hashTask.GetAwaiter().GetResult();
                    hashMs = hashWatch.Elapsed.TotalMilliseconds;
                    var byId = FrameIndexCache.TryRead(FrameIndexCache.IndexPath(cacheDir, videoId));
                    if (byId is not null && byId.VideoId == videoId && byId.Facts == facts)
                    {
                        // The index of this exact content is cached (file moved or touched): the scan is not needed.
                        scanCts.Cancel();
                        cached = byId;
                        index = byId.Index;
                    }
                    else
                    {
                        var packets = scanTask.GetAwaiter().GetResult();
                        scanMs = scanWatch.Elapsed.TotalMilliseconds;
                        index = FrameIndex.FromPackets(packets);
                    }
                }
                finally
                {
                    // Never leave with the scan still using the decoder (it is disposed on failure).
                    scanCts.Cancel();
                    try
                    {
                        scanTask.Wait(CancellationToken.None);
                    }
                    catch (AggregateException)
                    {
                        // its outcome was already observed above, or it was cancelled
                    }

                    try
                    {
                        hashTask.Wait(CancellationToken.None);
                    }
                    catch (AggregateException)
                    {
                        // observed above
                    }
                }
            }

            decoder.OpenDecoder(index, options.EffectiveDecoderThreads);
            if (cached is null)
            {
                var edge = Stopwatch.StartNew();
                CheckEdges(decoder, index, ct);
                edgeMs = edge.Elapsed.TotalMilliseconds;
                FrameIndexCache.Write(FrameIndexCache.IndexPath(cacheDir, videoId!), new CachedIndex(videoId!, length, ticks, facts, index));
            }

            if (cached is null || !fromFingerprint)
            {
                FrameIndexCache.WriteVideoId(cacheDir, fingerprint, videoId!);
            }

            var timing = FrameTiming.Classify(index.FramePts, facts.TimeBaseNum, facts.TimeBaseDen);
            var info = new VideoInfo(
                videoId!,
                facts.Width,
                facts.Height,
                index.FrameCount,
                facts.TimeBaseNum,
                facts.TimeBaseDen,
                timing.RateNumerator,
                timing.RateDenominator,
                timing.IsConstant,
                Duration(index, facts),
                index.PtsSha256());
            progress?.Report(1.0);
            var report = new OpenReport(cached is not null, fromFingerprint, total.Elapsed.TotalMilliseconds, hashMs, scanMs, edgeMs);
            return new OpenedVideo(decoder, index, facts, timing, info, report);
        }
        catch
        {
            decoder.Dispose();
            throw;
        }
    }

    private OpenedVideo OpenCore(string path, IProgress<double>? progress, CancellationToken ct) => OpenCore(path, progress, _options, ct);

    /// <summary>Decodes frame 0 and the last GOP to the end: the head and tail of the index must match the decoder.</summary>
    private static void CheckEdges(VideoDecoder decoder, FrameIndex index, CancellationToken ct)
    {
        decoder.SeekToKeyframe(index.KeyframeFor(0));
        if (!decoder.TryDecodeNext(out var first) || first != 0)
        {
            throw new FrameIndexMismatchException("The first decoded frame is not frame 0 of the index.");
        }

        var last = index.FrameCount - 1;
        decoder.SeekToKeyframe(index.KeyframeFor(last));
        while (decoder.TryDecodeNext(out _))
        {
            ct.ThrowIfCancellationRequested();
        }
    }

    private static TimeSpan Duration(FrameIndex index, StreamFacts facts)
    {
        var span = (BigInteger)index.FramePts[^1] - index.FramePts[0] + index.LastFrameDuration;
        var ticks = span * facts.TimeBaseNum * TimeSpan.TicksPerSecond / facts.TimeBaseDen;
        return TimeSpan.FromTicks((long)BigInteger.Min(ticks, long.MaxValue));
    }

    private static string HashFile(string path, Action<double> progress, CancellationToken ct)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        var length = Math.Max(1, stream.Length);
        var buffer = ArrayPool<byte>.Shared.Rent(4 << 20);
        try
        {
            long done = 0;
            var lastReport = 0L;
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                sha.AppendData(buffer, 0, read);
                done += read;
                if (done - lastReport >= 64L << 20)
                {
                    ct.ThrowIfCancellationRequested();
                    progress(done / (double)length);
                    lastReport = done;
                }
            }

            progress(1.0);
            return Convert.ToHexStringLower(sha.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task ShowFrameAsync(long target, int window, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var previous = Interlocked.Exchange(ref _requestCts, cts);
        TryCancel(previous);
        var token = cts.Token;
        try
        {
            StopPlayback(raiseEvent: true);
            await WaitForPlaybackToStopAsync(token).ConfigureAwait(false);
            await _opGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var (bgra, pts, width, height) = await Task.Run(
                    () =>
                    {
                        lock (_decodeLock)
                        {
                            return DecodeTarget((int)target, window, token);
                        }
                    },
                    token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                Interlocked.Exchange(ref _currentFrame, target);
                FrameShown?.Invoke(this, new FrameShownEventArgs(target, pts, width, height, width * 4, bgra));
            }
            finally
            {
                _opGate.Release();
            }
        }
        finally
        {
            Interlocked.CompareExchange(ref _requestCts, null, cts);
        }
    }

    private (byte[] Bgra, long Pts, int Width, int Height) DecodeTarget(int target, int window, CancellationToken token)
    {
        var decoder = _decoder ?? throw new ObjectDisposedException(nameof(FfmpegVideoPlayer));
        var index = _index!;
        var facts = _facts!;
        var size = facts.Width * 4 * facts.Height;
        if (_cache.TryGet(target, out var hit))
        {
            return (hit, index.FramePts[target], facts.Width, facts.Height);
        }

        if (!decoder.CanContinueTo(target))
        {
            decoder.SeekToKeyframe(index.KeyframeFor(target));
        }

        var keepFrom = Math.Max(0, target - window + 1);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!decoder.TryDecodeNext(out var frame))
            {
                throw new FrameIndexMismatchException(string.Create(CultureInfo.InvariantCulture, $"The decoder ended before frame {target}."));
            }

            if (frame > target)
            {
                throw new FrameIndexMismatchException(string.Create(CultureInfo.InvariantCulture, $"The decoder passed frame {target} (got {frame})."));
            }

            if (frame < keepFrom)
            {
                continue;
            }

            if (!_cache.TryGet(frame, out var bgra))
            {
                bgra = new byte[size];
                decoder.ConvertToBgra(bgra, facts.Width, facts.Height);
                _cache.Put(frame, bgra);
            }

            if (frame == target)
            {
                return (bgra, decoder.CurrentPts, facts.Width, facts.Height);
            }
        }
    }

    private async Task PlaybackAsync(int start, Task previous, CancellationToken token)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // the earlier playback was cancelled
        }

        try
        {
            await _opGate.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            var facts = _facts!;
            using var exchange = new FrameBufferExchange(facts.Width * 4 * facts.Height, 2);
            using var stopDecode = CancellationTokenSource.CreateLinkedTokenSource(token);
            var decodeTask = Task.Factory.StartNew(
                () => DecodeLoop(start, exchange, stopDecode.Token),
                stopDecode.Token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            var lastShown = PresentLoop(exchange, facts, token);
            await stopDecode.CancelAsync().ConfigureAwait(false);
            try
            {
                await decodeTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // stopped by pause, seek or dispose
            }

            if (!token.IsCancellationRequested && Interlocked.Exchange(ref _isPlaying, 0) == 1)
            {
                RaiseState(isPlaying: false, reachedEnd: lastShown == _index!.FrameCount - 1 && _lastPlaybackError is null);
            }
        }
        finally
        {
            _opGate.Release();
        }
    }

    private void DecodeLoop(int start, FrameBufferExchange exchange, CancellationToken token)
    {
        var facts = _facts!;
        try
        {
            lock (_decodeLock)
            {
                var decoder = _decoder ?? throw new OperationCanceledException(token);
                if (!decoder.CanContinueTo(start))
                {
                    decoder.SeekToKeyframe(_index!.KeyframeFor(start));
                }
            }

            while (true)
            {
                var buffer = exchange.RentForWrite(token);
                var published = false;
                lock (_decodeLock)
                {
                    var decoder = _decoder ?? throw new OperationCanceledException(token);
                    while (decoder.TryDecodeNext(out var frame))
                    {
                        if (frame < start)
                        {
                            continue;
                        }

                        decoder.ConvertToBgra(buffer, facts.Width, facts.Height);
                        exchange.PublishWritten(buffer, frame, decoder.CurrentPts);
                        published = true;
                        break;
                    }
                }

                if (!published)
                {
                    exchange.ReturnUnwritten(buffer);
                    return;
                }

                token.ThrowIfCancellationRequested();
            }
        }
        catch (Exception ex) when (ex is FrameIndexMismatchException or FfmpegException)
        {
            _lastPlaybackError = ex;
        }
        finally
        {
            exchange.CompleteWriting();
        }
    }

    private long PresentLoop(FrameBufferExchange exchange, StreamFacts facts, CancellationToken token)
    {
        var tickSeconds = facts.TimeBaseNum / (double)facts.TimeBaseDen;
        var clock = Stopwatch.StartNew();
        long basePts = 0;
        var baseSeconds = 0.0;
        var speed = Speed;
        var started = false;
        long lastShown = -1;
        long lastPts = 0;
        while (true)
        {
            ReadyFrame frame;
            try
            {
                if (!exchange.TryTakeForRead(token, out frame))
                {
                    return lastShown;
                }
            }
            catch (OperationCanceledException)
            {
                return lastShown;
            }

            try
            {
                if (!started)
                {
                    started = true;
                    basePts = frame.Pts;
                    clock.Restart();
                }

                var currentSpeed = Speed;
                if (currentSpeed != speed)
                {
                    baseSeconds = clock.Elapsed.TotalSeconds;
                    basePts = lastPts;
                    speed = currentSpeed;
                }

                var due = baseSeconds + ((frame.Pts - basePts) * tickSeconds / speed);
                var wait = due - clock.Elapsed.TotalSeconds;
                if (wait > 0.001 && token.WaitHandle.WaitOne(TimeSpan.FromSeconds(wait)))
                {
                    return lastShown;
                }

                if (token.IsCancellationRequested)
                {
                    return lastShown;
                }

                Interlocked.Exchange(ref _currentFrame, frame.FrameIndex);
                try
                {
                    FrameShown?.Invoke(this, new FrameShownEventArgs(frame.FrameIndex, frame.Pts, facts.Width, facts.Height, facts.Width * 4, frame.Buffer));
                }
#pragma warning disable CA1031 // A throwing handler must stop playback, not crash the presenter thread; the error is kept in LastPlaybackError.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    _lastPlaybackError = ex;
                    return lastShown;
                }

                lastShown = frame.FrameIndex;
                lastPts = frame.Pts;
            }
            finally
            {
                exchange.ReturnAfterRead(frame.Buffer);
            }
        }
    }

    private void StopPlayback(bool raiseEvent)
    {
        if (Interlocked.Exchange(ref _isPlaying, 0) == 1)
        {
            TryCancel(Volatile.Read(ref _playCts));
            if (raiseEvent)
            {
                RaiseState(isPlaying: false, reachedEnd: false);
            }
        }
    }

    private async Task WaitForPlaybackToStopAsync(CancellationToken token)
    {
        try
        {
            await _playTask.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            // playback ended by cancellation
        }
    }

    private void CancelPendingRequest() => TryCancel(Interlocked.Exchange(ref _requestCts, null));

    private static void TryCancel(CancellationTokenSource? cts)
    {
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // already finished
        }
    }

    private void RaiseState(bool isPlaying, bool reachedEnd) =>
        PlaybackStateChanged?.Invoke(this, new PlaybackStateChangedEventArgs(isPlaying, reachedEnd));

    private VideoInfo EnsureOpen()
    {
        ThrowIfDisposed();
        return Info ?? throw new InvalidOperationException("Open a video with OpenAsync first.");
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

    private sealed record OpenedVideo(VideoDecoder Decoder, FrameIndex Index, StreamFacts Facts, FrameTimingFacts Timing, VideoInfo Info, OpenReport Report);
}
