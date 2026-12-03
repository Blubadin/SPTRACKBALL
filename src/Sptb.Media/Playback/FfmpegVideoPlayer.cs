using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using Sptb.Domain;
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
/// end-of-video or failure change is raised on the playback thread. Members other than the getters throw
/// <see cref="InvalidOperationException"/> before a successful open, and <see cref="ObjectDisposedException"/> after Dispose.
/// <para>
/// VideoId: when <see cref="VideoIdFullyVerified"/> is false the id was reused from the file fingerprint (path, size,
/// NTFS times and file id, first/last MiB). Call <see cref="VerifyVideoIdAsync"/> before binding the id persistently
/// or importing CV results (MASTER §3 invariant 2).
/// </para>
/// </remarks>
public sealed class FfmpegVideoPlayer : IVideoPlayer
{
    private readonly FfmpegPlayerOptions _options;
    private readonly Lock _decodeLock = new();
    private readonly SemaphoreSlim _opGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly FrameCache _cache;

    private Session? _session;
    private int _videoIdVerified;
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
    public VideoInfo? Info => Volatile.Read(ref _session)?.Info;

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

    /// <summary>
    /// True when <see cref="VideoInfo.VideoId"/> of the open file comes from a full SHA-256 of its bytes (at open or by
    /// <see cref="VerifyVideoIdAsync"/>); false when it was reused from the file fingerprint and not checked yet.
    /// </summary>
    public bool VideoIdFullyVerified => Volatile.Read(ref _videoIdVerified) == 1;

    /// <summary>Times and cache use of the last successful open; null before.</summary>
    public OpenReport? LastOpenReport { get; private set; }

    /// <summary>Error that stopped playback (decode error or a throwing FrameShown handler); null when none since the last Play.</summary>
    public Exception? LastPlaybackError => _lastPlaybackError;

    /// <summary>
    /// PTS of every frame in frame order (stream time base), the list hashed into <see cref="VideoInfo.PtsSha256"/>.
    /// Empty before a successful open.
    /// </summary>
    public IReadOnlyList<long> FramePts => Volatile.Read(ref _session)?.Index.CopyFramePts() ?? [];

    /// <summary>Frames that are shown keyframes (decode starts), ascending. For tests and diagnostics.</summary>
    internal IReadOnlyList<int> KeyframeFrames()
    {
        var index = Volatile.Read(ref _session)?.Index;
        if (index is null)
        {
            return [];
        }

        return [.. index.Keyframes.Select(k => index.IndexOfPts(k.Pts)).Where(i => i >= 0)];
    }

    /// <summary>Test hook: returning true for a decoded frame makes the decode fail right after that frame.</summary>
    internal Func<long, bool>? FaultInjection { get; set; }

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

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = cts.Token;
        CancelPendingRequest();
        StopPlayback(raiseEvent: true);
        await WaitForPlaybackToStopAsync(token).ConfigureAwait(false);
        await _opGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var fullPath = Path.GetFullPath(absolutePath);
            var opened = await Task.Run(() => OpenCore(fullPath, indexProgress, _options, token), token).ConfigureAwait(false);
            lock (_decodeLock)
            {
                if (Volatile.Read(ref _disposed) == 1)
                {
                    opened.Session.Decoder.Dispose();
                    throw new ObjectDisposedException(nameof(FfmpegVideoPlayer));
                }

                Volatile.Read(ref _session)?.Decoder.Dispose();
                _cache.Clear();
                Interlocked.Exchange(ref _currentFrame, -1);
                Volatile.Write(ref _videoIdVerified, opened.VideoIdFullyVerified ? 1 : 0);
                LastOpenReport = opened.Report;
                Volatile.Write(ref _session, opened.Session);
            }

            return opened.Session.Info;
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <inheritdoc />
    public Task SeekAsync(long frame, CancellationToken cancellationToken)
    {
        var session = EnsureOpen();
        if (frame < 0 || frame >= session.Info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), frame, $"Frame must be in [0, {session.Info.FrameCount - 1}].");
        }

        return ShowFrameAsync(frame, window: 1, cancellationToken);
    }

    /// <inheritdoc />
    public Task StepAsync(int delta, CancellationToken cancellationToken)
    {
        var session = EnsureOpen();
        var current = CurrentFrame;
        var target = current + delta;
        if (target < 0 || target >= session.Info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, $"Frame {current} + {delta} is outside [0, {session.Info.FrameCount - 1}].");
        }

        // Backward single steps keep the frames before the target, so the next steps are served from the cache.
        var window = delta < 0
            ? BackwardWindow(_options.BackwardCacheFrames, _options.FrameCacheBytes, FrameBytes(session.Facts))
            : 1;
        return ShowFrameAsync(target, window, cancellationToken);
    }

    /// <inheritdoc />
    public void Play()
    {
        var session = EnsureOpen();
        if (Interlocked.CompareExchange(ref _isPlaying, 1, 0) != 0)
        {
            return;
        }

        var start = CurrentFrame + 1;
        if (start >= session.Info.FrameCount)
        {
            Volatile.Write(ref _isPlaying, 0);
            RaiseState(isPlaying: false, reachedEnd: true);
            return;
        }

        // The playback task owns and disposes its source; others only cancel it.
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        Volatile.Write(ref _playCts, cts);
        _lastPlaybackError = null;
        RaiseState(isPlaying: true, reachedEnd: false);
        var previous = _playTask;
        _playTask = Task.Run(() => PlaybackAsync(session, (int)start, previous, cts));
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
        // One immutable snapshot of the open file (review S5): a later Open does not change what is exported.
        var session = EnsureOpen();
        if (startFrame < 0 || startFrame >= session.Info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(startFrame), startFrame, "The first frame is outside the video.");
        }

        if (endFrame < startFrame || endFrame >= session.Info.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(endFrame), endFrame, "The last frame must be at or after the first frame and inside the video.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!Path.IsPathFullyQualified(outputPath))
        {
            throw new ArgumentException("The output path must be absolute.", nameof(outputPath));
        }

        var order = ClipEncoderOrder.For(preferredEncoder);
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
                        ClipExporter.Export(
                            session.Path, session.Index, session.Facts, session.Timing, (int)startFrame, (int)endFrame, temp, names(encoder), threads, progress, cancellationToken);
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
    /// Dispose cancels it within one frame decode.
    /// </summary>
    public async Task<long> VerifyDecodedFrameCountAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var session = EnsureOpen();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = cts.Token;
        CancelPendingRequest();
        StopPlayback(raiseEvent: true);
        await WaitForPlaybackToStopAsync(token).ConfigureAwait(false);
        await _opGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                () =>
                {
                    lock (_decodeLock)
                    {
                        token.ThrowIfCancellationRequested();
                        RequireCurrent(session);
                        var decoder = session.Decoder;
                        try
                        {
                            decoder.SeekToKeyframe(session.Index.KeyframeFor(0));
                            long count = 0;
                            while (true)
                            {
                                token.ThrowIfCancellationRequested();
                                if (!decoder.TryDecodeNext(out _))
                                {
                                    break;
                                }

                                count++;
                                if ((count & 255) == 0)
                                {
                                    progress?.Report(count / (double)session.Info.FrameCount);
                                }
                            }

                            progress?.Report(1.0);
                            return count;
                        }
                        catch
                        {
                            decoder.Invalidate();
                            throw;
                        }
                    }
                },
                token).ConfigureAwait(false);
        }
        finally
        {
            ReleaseGate();
        }
    }

    /// <summary>
    /// Hashes the whole open file (SHA-256) and returns it. When it equals <see cref="VideoInfo.VideoId"/>,
    /// <see cref="VideoIdFullyVerified"/> becomes true. When it differs, the reused fingerprint entry is deleted and
    /// <see cref="VideoIdMismatchException"/> is thrown: the reported id must not be used. T06 must call this before
    /// binding a videoId persistently or importing CV results. <paramref name="progress"/> (optional) gets the hashed share of the file, 0 to 1.
    /// </summary>
    public async Task<string> VerifyVideoIdAsync(CancellationToken cancellationToken, IProgress<double>? progress = null)
    {
        var session = EnsureOpen();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = cts.Token;
        var actual = await Task.Run(() => HashFile(session.Path, p => progress?.Report(p), token), token).ConfigureAwait(false);
        if (!string.Equals(actual, session.Info.VideoId, StringComparison.Ordinal))
        {
            if (session.Fingerprint is { } key)
            {
                FrameIndexCache.DeleteVideoId(session.CacheDir, key);
            }

            throw new VideoIdMismatchException(session.Info.VideoId, actual);
        }

        if (ReferenceEquals(Volatile.Read(ref _session), session))
        {
            Volatile.Write(ref _videoIdVerified, 1);
        }

        return actual;
    }

    /// <summary>
    /// Builds the proof Storage needs to bind this video to a project (T31): hashes the whole open file (<see cref="VerifyVideoIdAsync"/>; a
    /// <see cref="VideoIdMismatchException"/> goes out unchanged), decodes the whole file and compares every frame with the index
    /// (<see cref="VerifyDecodedFrameCountAsync"/>; <see cref="FrameIndexMismatchException"/> on a difference), then returns a <see cref="VerifiedVideo"/> from the
    /// facts of <see cref="Info"/>. Takes as long as hashing plus decoding the whole video. <paramref name="progress"/> is one bar for both steps: 0 to 0.5 while
    /// hashing, 0.5 to 1 while counting frames; it never goes backwards and ends at 1. Throws <see cref="InvalidOperationException"/> when another file is opened meanwhile.
    /// </summary>
    public async Task<VerifiedVideo> CreateVerifiedVideoAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var info = Info ?? throw new InvalidOperationException("No video is open.");
        await VerifyVideoIdAsync(cancellationToken, progress is null ? null : new ScaledProgress(progress, 0.0, 0.5)).ConfigureAwait(false);
        var decoded = await VerifyDecodedFrameCountAsync(progress is null ? null : new ScaledProgress(progress, 0.5, 0.5), cancellationToken).ConfigureAwait(false);
        if (!ReferenceEquals(Info, info))
        {
            throw new InvalidOperationException("Another video was opened while this one was being verified.");
        }

        return new VerifiedVideo(
            VideoId.Parse(info.VideoId),
            info.Width,
            info.Height,
            info.FrameCount,
            info.PtsSha256,
            info.TimeBaseNumerator,
            info.TimeBaseDenominator,
            info.FrameRateNumerator,
            info.FrameRateDenominator,
            info.IsConstantFrameRate,
            info.Duration.Ticks,
            Known.Of(decoded));
    }

    /// <summary>Maps a 0 to 1 report into <c>start .. start + span</c> of an outer bar.</summary>
    private sealed class ScaledProgress(IProgress<double> outer, double start, double span) : IProgress<double>
    {
        public void Report(double value) => outer.Report(start + (Math.Clamp(value, 0.0, 1.0) * span));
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
        TryCancel(Volatile.Read(ref _playCts));
        lock (_decodeLock)
        {
            Volatile.Read(ref _session)?.Decoder.Dispose();
            Volatile.Write(ref _session, null);
            _cache.Clear();
        }

        _lifetime.Dispose();
    }

    /// <summary>Frames kept before a backward step target: the requested count, but never more than the cache holds.</summary>
    internal static int BackwardWindow(int requestedFrames, long cacheBytes, long frameBytes)
    {
        if (requestedFrames < 1 || frameBytes <= 0)
        {
            return 1;
        }

        var fits = cacheBytes / frameBytes;
        return (int)Math.Max(1, Math.Min(requestedFrames, fits));
    }

    private static long FrameBytes(StreamFacts facts) => (long)facts.Width * 4 * facts.Height;

    private static OpenedVideo OpenCore(string path, IProgress<double>? progress, FfmpegPlayerOptions options, CancellationToken ct)
    {
        var total = Stopwatch.StartNew();
        var cacheDir = options.IndexCacheDirectory ?? MediaPaths.IndexCacheDir;
        var identity = FileIdentity.TryRead(path);
        var fingerprint = identity is null ? null : FileFingerprint.Compute(identity);

        var decoder = VideoDecoder.Open(path);
        try
        {
            var facts = decoder.Facts;
            var decoderVersion = FrameIndexCache.CurrentDecoderVersion();
            CachedIndex? cached = null;
            string? videoId = null;
            var fromFingerprint = false;
            double hashMs = 0, scanMs = 0, edgeMs = 0;

            bool Usable(CachedIndex? c, string id) =>
                c is not null && c.VideoId == id && c.Facts == facts && c.DecoderVersion == decoderVersion;

            if (options.ReuseVideoIdForUnchangedFile && fingerprint is not null && FrameIndexCache.TryReadVideoId(cacheDir, fingerprint) is { } knownId)
            {
                var candidate = FrameIndexCache.TryRead(FrameIndexCache.IndexPath(cacheDir, knownId));
                if (Usable(candidate, knownId))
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
                    if (Usable(byId, videoId))
                    {
                        // The index of this exact content is cached (file moved or touched): the scan is not needed.
                        scanCts.Cancel();
                        cached = byId;
                        index = byId!.Index;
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
                    WaitQuietly(scanTask);
                    WaitQuietly(hashTask);
                }
            }

            decoder.OpenDecoder(index, options.EffectiveDecoderThreads);
            if (cached is null)
            {
                var edge = Stopwatch.StartNew();
                CheckEdges(decoder, index, ct);
                edgeMs = edge.Elapsed.TotalMilliseconds;
                FrameIndexCache.Write(FrameIndexCache.IndexPath(cacheDir, videoId!), new CachedIndex(videoId!, decoderVersion, facts, index));
            }

            if (fingerprint is not null && !fromFingerprint)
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
            var session = new Session(decoder, index, facts, timing, path, info, fingerprint, cacheDir);
            return new OpenedVideo(session, report, VideoIdFullyVerified: !fromFingerprint);
        }
        catch
        {
            decoder.Dispose();
            throw;
        }
    }

    private static void WaitQuietly(Task task)
    {
        try
        {
            task.Wait(CancellationToken.None);
        }
        catch (AggregateException)
        {
            // its outcome was observed by the caller, or it was cancelled
        }
    }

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
                var session = EnsureOpen();
                var (bgra, pts) = await Task.Run(
                    () =>
                    {
                        lock (_decodeLock)
                        {
                            RequireCurrent(session);
                            return DecodeTarget(session, (int)target, window, token);
                        }
                    },
                    token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                Interlocked.Exchange(ref _currentFrame, target);
                var facts = session.Facts;
                FrameShown?.Invoke(this, new FrameShownEventArgs(target, pts, facts.Width, facts.Height, facts.Width * 4, bgra));
            }
            finally
            {
                ReleaseGate();
            }
        }
        finally
        {
            Interlocked.CompareExchange(ref _requestCts, null, cts);
        }
    }

    /// <summary>Under the decode lock. Any failure forgets the decode position, so the next request seeks again.</summary>
    private (byte[] Bgra, long Pts) DecodeTarget(Session session, int target, int window, CancellationToken token)
    {
        var decoder = session.Decoder;
        var index = session.Index;
        var facts = session.Facts;
        if (_cache.TryGet(target, out var hit))
        {
            return (hit, index.FramePts[target]);
        }

        try
        {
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

                InjectFault(frame);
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
                    bgra = new byte[FrameBytes(facts)];
                    decoder.ConvertToBgra(bgra, facts.Width, facts.Height);
                    _cache.Put(frame, bgra);
                }

                if (frame == target)
                {
                    return (bgra, decoder.CurrentPts);
                }
            }
        }
        catch
        {
            decoder.Invalidate();
            throw;
        }
    }

    private void InjectFault(long frame)
    {
        if (FaultInjection is { } fault && fault(frame))
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Injected decode fault at frame {frame}."));
        }
    }

    private async Task PlaybackAsync(Session session, int start, Task previous, CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            await previous.ConfigureAwait(false);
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
                await PlayFramesAsync(session, start, token).ConfigureAwait(false);
            }
            finally
            {
                ReleaseGate();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // paused, superseded or disposed
        }
#pragma warning disable CA1031 // Review S3: any playback failure must stop playback cleanly, never leave a faulted task behind.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _lastPlaybackError = ex;
            if (Interlocked.Exchange(ref _isPlaying, 0) == 1)
            {
                RaiseState(isPlaying: false, reachedEnd: false);
            }
        }
        finally
        {
            Interlocked.CompareExchange(ref _playCts, null, cts);
            cts.Dispose();
        }
    }

    private async Task PlayFramesAsync(Session session, int start, CancellationToken token)
    {
        var facts = session.Facts;
        using var exchange = new FrameBufferExchange((int)FrameBytes(facts), 2);
        using var stopDecode = CancellationTokenSource.CreateLinkedTokenSource(token);
        var decodeTask = Task.Factory.StartNew(
            () => DecodeLoop(session, start, exchange, stopDecode.Token),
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
            // stopped by pause, seek, dispose or the presenter
        }

        if (!token.IsCancellationRequested && Interlocked.Exchange(ref _isPlaying, 0) == 1)
        {
            RaiseState(isPlaying: false, reachedEnd: lastShown == session.Index.FrameCount - 1 && _lastPlaybackError is null);
        }
    }

    private void DecodeLoop(Session session, int start, FrameBufferExchange exchange, CancellationToken token)
    {
        var facts = session.Facts;
        try
        {
            lock (_decodeLock)
            {
                RequireCurrent(session);
                if (!session.Decoder.CanContinueTo(start))
                {
                    session.Decoder.SeekToKeyframe(session.Index.KeyframeFor(start));
                }
            }

            while (true)
            {
                var buffer = exchange.RentForWrite(token);
                var published = false;
                lock (_decodeLock)
                {
                    RequireCurrent(session);
                    var decoder = session.Decoder;
                    while (decoder.TryDecodeNext(out var frame))
                    {
                        InjectFault(frame);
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
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // stopped
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) == 1)
        {
            // the player was disposed
        }
#pragma warning disable CA1031 // Review S3: record the failure, forget the decode position, end playback cleanly.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _lastPlaybackError = ex;
            lock (_decodeLock)
            {
                if (ReferenceEquals(Volatile.Read(ref _session), session))
                {
                    session.Decoder.Invalidate();
                }
            }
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

    private void ReleaseGate()
    {
        try
        {
            _opGate.Release();
        }
        catch (ObjectDisposedException)
        {
            // disposed meanwhile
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

    private Session EnsureOpen()
    {
        ThrowIfDisposed();
        return Volatile.Read(ref _session) ?? throw new InvalidOperationException("Open a video with OpenAsync first.");
    }

    /// <summary>Under the decode lock: the session is still the open one and not disposed.</summary>
    private void RequireCurrent(Session session)
    {
        ThrowIfDisposed();
        if (!ReferenceEquals(Volatile.Read(ref _session), session))
        {
            throw new OperationCanceledException("Another file was opened.");
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

    /// <summary>Everything about the open file, swapped as one reference on Open (review S5).</summary>
    private sealed record Session(
        VideoDecoder Decoder,
        FrameIndex Index,
        StreamFacts Facts,
        FrameTimingFacts Timing,
        string Path,
        VideoInfo Info,
        string? Fingerprint,
        string CacheDir);

    private sealed record OpenedVideo(Session Session, OpenReport Report, bool VideoIdFullyVerified);
}
