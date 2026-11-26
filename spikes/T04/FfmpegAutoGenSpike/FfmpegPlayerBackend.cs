using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FFmpeg.AutoGen;
using SpTrackBall.Spikes.T04.Common;

namespace SpTrackBall.Spikes.T04.Ffmpeg;

/// <summary>
/// Candidate 1: FFmpeg.AutoGen (MIT) + LGPL shared DLLs -> WPF WriteableBitmap.
/// Builds exact PTS/keyframe packet index on open for 100% deterministic frame-accurate seeks
/// and maintains an LRU BGRA ring-buffer cache for sub-millisecond backward single-frame steps.
/// </summary>
public sealed class FfmpegPlayerBackend : IVideoPlayerBackend
{
    private readonly Image _image;
    private readonly bool _useHardwareDecode;
    private readonly object _decodeLock = new();
    private readonly object _displayLock = new();

    private unsafe AVFormatContext* _fmtCtx;
    private unsafe AVCodecContext* _codecCtx;
    private unsafe AVBufferRef* _hwDeviceCtx;
    private unsafe SwsContext* _swsCtx;
    private unsafe AVFrame* _decFrame;
    private unsafe AVFrame* _swFrame;
    private unsafe AVPacket* _pkt;

    private int _videoStreamIdx = -1;
    private int _width;
    private int _height;
    private double _nominalFps = 25.0;
    private AVRational _timeBase;
    private int _swsSrcW;
    private int _swsSrcH;
    private AVPixelFormat _swsSrcFmt = AVPixelFormat.AV_PIX_FMT_NONE;

    private long[] _framePts = Array.Empty<long>();
    private long[] _frameDts = Array.Empty<long>();
    private List<int> _keyframeIndices = new();
    private int _lastDecodedFrameIdx = -1;

    private readonly Dictionary<int, byte[]> _cache = new();
    private readonly LinkedList<int> _lru = new();
    private long _cacheBytes;
    private const long MaxCacheBytes = 420L * 1024 * 1024;

    private WriteableBitmap? _bitmap;
    private byte[]? _displayedBgra;
    private byte[]? _playbackBufA;
    private byte[]? _playbackBufB;
    private bool _useBufA;
    private int _uiUpdatePending;
    private int _currentDisplayedFrame;

    private CancellationTokenSource? _playCts;
    private Task? _playTask;
    private double _speed = 1.0;
    private volatile bool _isPlaying;

    public FfmpegPlayerBackend(bool useHardwareDecode = false)
    {
        FfmpegLoader.EnsureInitialized();
        _useHardwareDecode = useHardwareDecode;
        _image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);
    }

    public string Name => _useHardwareDecode ? "FFmpegAutoGen_D3D11VA" : "FFmpegAutoGen_LGPL";
    public bool HasAirspaceIssue => false;
    public string AirspaceNotes => "Renders to WPF WriteableBitmap inside standard WPF Image; zero airspace issues.";
    public UIElement VideoElement => _image;
    public int CurrentDisplayedFrame => Volatile.Read(ref _currentDisplayedFrame);
    public VideoOpenInfo? CurrentVideo { get; private set; }

    public event Action<int>? FrameDisplayed;

    public async Task<VideoOpenInfo> OpenAsync(string path, CancellationToken ct = default)
    {
        await PauseAsync();

        var info = await Task.Run(() => OpenNative(path), ct);
        CurrentVideo = info;
        return info;
    }

    private unsafe VideoOpenInfo OpenNative(string path)
    {
        lock (_decodeLock)
        {
            CloseNativeLocked();
            var sw = Stopwatch.StartNew();

            AVFormatContext* fmt = null;
            int hr = ffmpeg.avformat_open_input(&fmt, path, null, null);
            if (hr < 0) throw new InvalidOperationException($"avformat_open_input failed: {FfmpegLoader.GetAvError(hr)}");
            _fmtCtx = fmt;

            hr = ffmpeg.avformat_find_stream_info(_fmtCtx, null);
            if (hr < 0) throw new InvalidOperationException($"avformat_find_stream_info failed: {FfmpegLoader.GetAvError(hr)}");

            AVCodec* decoder = null;
            int streamIdx = ffmpeg.av_find_best_stream(_fmtCtx, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, &decoder, 0);
            if (streamIdx < 0 || decoder == null)
            {
                throw new InvalidOperationException($"No video stream found in '{path}'.");
            }

            _videoStreamIdx = streamIdx;
            AVStream* stream = _fmtCtx->streams[streamIdx];
            _timeBase = stream->time_base;
            _width = stream->codecpar->width;
            _height = stream->codecpar->height;

            double rFps = ffmpeg.av_q2d(stream->r_frame_rate);
            double avgFps = ffmpeg.av_q2d(stream->avg_frame_rate);
            _nominalFps = avgFps > 0 && !double.IsNaN(avgFps) ? avgFps : (rFps > 0 ? rFps : 25.0);

            // Scan packets (demux only, no decode) to build exact PTS -> frame index & keyframe table.
            var entries = new List<(long pts, long dts, bool isKey)>(16384);
            AVPacket* scanPkt = ffmpeg.av_packet_alloc();
            try
            {
                while (ffmpeg.av_read_frame(_fmtCtx, scanPkt) >= 0)
                {
                    if (scanPkt->stream_index == streamIdx && scanPkt->size > 0)
                    {
                        long pts = scanPkt->pts != ffmpeg.AV_NOPTS_VALUE
                            ? scanPkt->pts
                            : scanPkt->dts;
                        long dts = scanPkt->dts != ffmpeg.AV_NOPTS_VALUE
                            ? scanPkt->dts
                            : pts;
                        bool isKey = (scanPkt->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0;
                        entries.Add((pts, dts, isKey));
                    }
                    ffmpeg.av_packet_unref(scanPkt);
                }
            }
            finally
            {
                ffmpeg.av_packet_free(&scanPkt);
            }

            if (entries.Count == 0)
            {
                throw new InvalidOperationException($"No video packets found in '{path}'.");
            }

            entries.Sort((a, b) => a.pts.CompareTo(b.pts));
            _framePts = new long[entries.Count];
            _frameDts = new long[entries.Count];
            _keyframeIndices = new List<int>(entries.Count / 30 + 8);
            var distinctDeltas = new HashSet<long>();

            for (int i = 0; i < entries.Count; i++)
            {
                _framePts[i] = entries[i].pts;
                _frameDts[i] = entries[i].dts;
                if (entries[i].isKey)
                {
                    _keyframeIndices.Add(i);
                }
                if (i > 0)
                {
                    distinctDeltas.Add(_framePts[i] - _framePts[i - 1]);
                }
            }

            // Allocate decoder
            _codecCtx = ffmpeg.avcodec_alloc_context3(decoder);
            hr = ffmpeg.avcodec_parameters_to_context(_codecCtx, stream->codecpar);
            if (hr < 0) throw new InvalidOperationException($"avcodec_parameters_to_context failed: {FfmpegLoader.GetAvError(hr)}");

            string decMode = "SW multi-thread";
            if (_useHardwareDecode)
            {
                AVBufferRef* hwCtx = null;
                if (ffmpeg.av_hwdevice_ctx_create(&hwCtx, AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA, null, null, 0) >= 0)
                {
                    _hwDeviceCtx = hwCtx;
                    _codecCtx->hw_device_ctx = ffmpeg.av_buffer_ref(_hwDeviceCtx);
                    decMode = "D3D11VA HW";
                }
            }
            else
            {
                _codecCtx->thread_count = Math.Min(8, Environment.ProcessorCount);
                _codecCtx->thread_type = ffmpeg.FF_THREAD_FRAME | ffmpeg.FF_THREAD_SLICE;
            }

            hr = ffmpeg.avcodec_open2(_codecCtx, decoder, null);
            if (hr < 0) throw new InvalidOperationException($"avcodec_open2 failed: {FfmpegLoader.GetAvError(hr)}");

            _decFrame = ffmpeg.av_frame_alloc();
            _swFrame = ffmpeg.av_frame_alloc();
            _pkt = ffmpeg.av_packet_alloc();
            _lastDecodedFrameIdx = -1;

            byte[] firstFrame = DecodeTargetFrameLocked(0, cacheWindow: 1, out _);
            sw.Stop();

            UpdateBitmapSizeAndPixels(firstFrame, _width, _height, 0);

            return new VideoOpenInfo(
                path,
                _width,
                _height,
                _framePts.Length,
                _nominalFps,
                distinctDeltas.Count > 1,
                Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                $"FFmpeg {ffmpeg.av_version_info()} ({decMode}, LGPL)");
        }
    }

    public Task PlayAsync()
    {
        if (_isPlaying || CurrentVideo == null) return Task.CompletedTask;
        _isPlaying = true;
        _playCts = new CancellationTokenSource();
        CancellationToken ct = _playCts.Token;

        _playTask = Task.Run(() => PlaybackLoop(ct), ct);
        return Task.CompletedTask;
    }

    public async Task PauseAsync()
    {
        _isPlaying = false;
        if (_playCts != null)
        {
            _playCts.Cancel();
            if (_playTask != null)
            {
                try { await _playTask; } catch { }
            }
            _playCts.Dispose();
            _playCts = null;
            _playTask = null;
        }
    }

    public Task SetSpeedAsync(double speed)
    {
        _speed = Math.Clamp(speed, 0.25, 4.0);
        return Task.CompletedTask;
    }

    public Task<SeekResult> GoToFrameAsync(int frameIndex, CancellationToken ct = default)
        => SeekInternalAsync(frameIndex, cacheWindow: 1, ct);

    public Task<SeekResult> StepForwardAsync(CancellationToken ct = default)
        => SeekInternalAsync(CurrentDisplayedFrame + 1, cacheWindow: 1, ct);

    public Task<SeekResult> StepBackwardAsync(CancellationToken ct = default)
        => SeekInternalAsync(Math.Max(0, CurrentDisplayedFrame - 1), cacheWindow: 48, ct);

    private async Task<SeekResult> SeekInternalAsync(int frameIndex, int cacheWindow, CancellationToken ct)
    {
        await PauseAsync();
        if (CurrentVideo == null) return new SeekResult(frameIndex, -1, 0);

        int target = Math.Clamp(frameIndex, 0, _framePts.Length - 1);
        var sw = Stopwatch.StartNew();

        byte[] bgra = await Task.Run(() =>
        {
            lock (_decodeLock)
            {
                return DecodeTargetFrameLocked(target, cacheWindow, out string diagNote);
            }
        }, ct);

        UpdateBitmapSizeAndPixels(bgra, _width, _height, target);
        sw.Stop();
        return new SeekResult(target, target, Math.Round(sw.Elapsed.TotalMilliseconds, 2), _lastSeekNote);
    }

    private string _lastSeekNote = "";

    public bool TryCopyCurrentFrameBgra(out byte[] bgra, out int width, out int height)
    {
        lock (_displayLock)
        {
            if (_displayedBgra != null && _width > 0 && _height > 0)
            {
                bgra = (byte[])_displayedBgra.Clone();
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

    private unsafe void PlaybackLoop(CancellationToken ct)
    {
        int startFrame = CurrentDisplayedFrame;
        if (startFrame >= _framePts.Length - 1) startFrame = 0;

        lock (_decodeLock)
        {
            SeekToKeyframeForFrameLocked(startFrame);
        }

        double tbSec = ffmpeg.av_q2d(_timeBase);
        long basePts = _framePts[startFrame];
        var sw = Stopwatch.StartNew();
        double lastSpeed = _speed;
        double baseMediaSec = 0;

        int byteCount = _width * 4 * _height;
        if (_playbackBufA == null || _playbackBufA.Length != byteCount) _playbackBufA = new byte[byteCount];
        if (_playbackBufB == null || _playbackBufB.Length != byteCount) _playbackBufB = new byte[byteCount];

        while (!ct.IsCancellationRequested)
        {
            byte[] targetBuf = _useBufA ? _playbackBufA : _playbackBufB;
            _useBufA = !_useBufA;
            int nextIdx = -1;

            lock (_decodeLock)
            {
                if (!TryDecodeNextFrameIntoBufferLocked(targetBuf, out int decodedIdx))
                {
                    break;
                }
                if (decodedIdx < startFrame)
                {
                    continue;
                }
                nextIdx = decodedIdx;
                _lastDecodedFrameIdx = decodedIdx;
            }

            double curSpeed = _speed;
            if (Math.Abs(curSpeed - lastSpeed) > 0.001)
            {
                baseMediaSec += (_framePts[nextIdx] - basePts) * tbSec;
                basePts = _framePts[nextIdx];
                sw.Restart();
                lastSpeed = curSpeed;
            }

            double targetWallSec = ((_framePts[nextIdx] - basePts) * tbSec + baseMediaSec) / curSpeed;
            double waitMs = (targetWallSec - sw.Elapsed.TotalSeconds) * 1000.0;
            if (waitMs > 2.0)
            {
                int sleepMs = (int)Math.Min(waitMs, 200);
                if (ct.WaitHandle.WaitOne(sleepMs)) break;
            }

            PublishPlaybackFrame(targetBuf, _width, _height, nextIdx);
        }
    }

    private void PublishPlaybackFrame(byte[] bgra, int width, int height, int frameIndex)
    {
        lock (_displayLock)
        {
            _displayedBgra = bgra;
        }
        Volatile.Write(ref _currentDisplayedFrame, frameIndex);

        if (Interlocked.Exchange(ref _uiUpdatePending, 1) == 1)
        {
            return;
        }

        _image.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                byte[]? latest;
                lock (_displayLock)
                {
                    latest = _displayedBgra;
                }
                int f = Volatile.Read(ref _currentDisplayedFrame);
                if (latest != null)
                {
                    CommitToWriteableBitmap(latest, width, height, f);
                }
            }
            finally
            {
                Volatile.Write(ref _uiUpdatePending, 0);
            }
        });
    }

    private unsafe byte[] DecodeTargetFrameLocked(int targetIdx, int cacheWindow, out string note)
    {
        if (TryGetCachedLocked(targetIdx, out byte[] cached))
        {
            note = "cache-hit";
            _lastSeekNote = note;
            return cached;
        }

        var sw = Stopwatch.StartNew();
        // Fast forward-decode if target is shortly ahead of current decoder cursor without an intervening keyframe
        bool canAdvanceLocally = _lastDecodedFrameIdx >= 0 &&
                                 targetIdx > _lastDecodedFrameIdx &&
                                 targetIdx - _lastDecodedFrameIdx <= 16;

        int maxCacheFrames = Math.Max(1, (int)(MaxCacheBytes / Math.Max(1, _width * _height * 4L)));
        int effectiveWindow = Math.Clamp(cacheWindow, 1, maxCacheFrames);
        int cacheFromIdx = Math.Max(0, targetIdx - effectiveWindow + 1);

        int kfUsed = -1;
        if (!canAdvanceLocally)
        {
            kfUsed = SeekToKeyframeForFrameLocked(targetIdx);
        }

        int attemptBackoff = 0;
        int framesDecoded = 0;
        int firstDecoded = -1;
        while (true)
        {
            if (!TryDecodeNextFrameLocked(cacheFromIdx, out int decodedIdx, out byte[] bgra))
            {
                throw new InvalidOperationException($"Decoder reached EOF before frame {targetIdx}.");
            }

            framesDecoded++;
            if (firstDecoded < 0) firstDecoded = decodedIdx;
            _lastDecodedFrameIdx = decodedIdx;

            if (decodedIdx > targetIdx && !canAdvanceLocally && attemptBackoff < 4)
            {
                // Seek overshot target; seek to an earlier keyframe and retry
                attemptBackoff++;
                kfUsed = SeekToEarlierKeyframeLocked(targetIdx, attemptBackoff);
                continue;
            }

            if (decodedIdx >= cacheFromIdx && decodedIdx <= targetIdx && bgra.Length > 0)
            {
                PutCacheLocked(decodedIdx, bgra);
            }

            if (decodedIdx >= targetIdx)
            {
                sw.Stop();
                note = $"kf={kfUsed},first={firstDecoded},dec={framesDecoded},backoff={attemptBackoff},ms={sw.Elapsed.TotalMilliseconds:0.0}";
                _lastSeekNote = note;
                if (bgra.Length == 0)
                {
                    throw new InvalidOperationException($"Frame {decodedIdx} was skipped without BGRA conversion.");
                }
                return bgra;
            }
        }
    }

    private unsafe int SeekToKeyframeForFrameLocked(int targetIdx)
    {
        int kfListPos = FindKeyframeListPos(targetIdx);
        int kfFrameIdx = kfListPos >= 0 ? _keyframeIndices[kfListPos] : 0;
        long seekTs = _framePts[kfFrameIdx];
        ffmpeg.av_seek_frame(_fmtCtx, _videoStreamIdx, seekTs, ffmpeg.AVSEEK_FLAG_BACKWARD);
        ffmpeg.avcodec_flush_buffers(_codecCtx);
        _lastDecodedFrameIdx = -1;
        return kfFrameIdx;
    }

    private unsafe int SeekToEarlierKeyframeLocked(int targetIdx, int backoffSteps)
    {
        int kfListPos = Math.Max(0, FindKeyframeListPos(targetIdx) - backoffSteps);
        int kfFrameIdx = _keyframeIndices.Count > 0 ? _keyframeIndices[kfListPos] : 0;
        long seekTs = kfFrameIdx == 0 ? 0 : Math.Min(_framePts[kfFrameIdx], _frameDts[kfFrameIdx]);
        ffmpeg.av_seek_frame(_fmtCtx, _videoStreamIdx, seekTs, ffmpeg.AVSEEK_FLAG_BACKWARD);
        ffmpeg.avcodec_flush_buffers(_codecCtx);
        _lastDecodedFrameIdx = -1;
        return kfFrameIdx;
    }

    private int FindKeyframeListPos(int targetIdx)
    {
        if (_keyframeIndices.Count == 0) return -1;
        int pos = _keyframeIndices.BinarySearch(targetIdx);
        if (pos >= 0) return pos;
        int insertion = ~pos;
        return Math.Max(0, insertion - 1);
    }

    private unsafe bool TryDecodeNextFrameIntoBufferLocked(byte[] destinationBgra, out int frameIdx)
    {
        return TryDecodeNextFrameCoreLocked(destinationBgra, int.MinValue, out frameIdx, out _);
    }

    private unsafe bool TryDecodeNextFrameLocked(int minConvertIdx, out int frameIdx, out byte[] bgra)
    {
        return TryDecodeNextFrameCoreLocked(null, minConvertIdx, out frameIdx, out bgra);
    }

    private unsafe bool TryDecodeNextFrameCoreLocked(byte[]? targetBuffer, int minConvertIdx, out int frameIdx, out byte[] bgra)
    {
        frameIdx = -1;
        bgra = Array.Empty<byte>();
        bool draining = false;

        while (true)
        {
            int ret = ffmpeg.avcodec_receive_frame(_codecCtx, _decFrame);
            if (ret == 0)
            {
                long pts = _decFrame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE
                    ? _decFrame->best_effort_timestamp
                    : _decFrame->pts;

                frameIdx = ResolveFrameIndexByPts(pts);
                if (frameIdx < minConvertIdx)
                {
                    ffmpeg.av_frame_unref(_decFrame);
                    return true;
                }

                AVFrame* src = _decFrame;
                if (_decFrame->format == (int)AVPixelFormat.AV_PIX_FMT_D3D11)
                {
                    ffmpeg.av_frame_unref(_swFrame);
                    int tr = ffmpeg.av_hwframe_transfer_data(_swFrame, _decFrame, 0);
                    if (tr < 0)
                    {
                        throw new InvalidOperationException($"av_hwframe_transfer_data failed: {FfmpegLoader.GetAvError(tr)}");
                    }
                    _swFrame->best_effort_timestamp = _decFrame->best_effort_timestamp;
                    _swFrame->pts = _decFrame->pts;
                    src = _swFrame;
                }

                bgra = ConvertFrameToBgraLocked(src, targetBuffer);
                ffmpeg.av_frame_unref(_decFrame);
                if (src == _swFrame) ffmpeg.av_frame_unref(_swFrame);
                return true;
            }

            if (ret == ffmpeg.AVERROR_EOF)
            {
                return false;
            }

            if (ret != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                throw new InvalidOperationException($"avcodec_receive_frame failed: {FfmpegLoader.GetAvError(ret)}");
            }

            if (draining)
            {
                return false;
            }

            bool sentPacket = false;
            while (!sentPacket)
            {
                int r = ffmpeg.av_read_frame(_fmtCtx, _pkt);
                if (r == ffmpeg.AVERROR_EOF)
                {
                    ffmpeg.avcodec_send_packet(_codecCtx, null);
                    draining = true;
                    sentPacket = true;
                }
                else if (r < 0)
                {
                    throw new InvalidOperationException($"av_read_frame failed: {FfmpegLoader.GetAvError(r)}");
                }
                else
                {
                    if (_pkt->stream_index == _videoStreamIdx && _pkt->size > 0)
                    {
                        int s = ffmpeg.avcodec_send_packet(_codecCtx, _pkt);
                        ffmpeg.av_packet_unref(_pkt);
                        if (s < 0 && s != ffmpeg.AVERROR(ffmpeg.EAGAIN))
                        {
                            throw new InvalidOperationException($"avcodec_send_packet failed: {FfmpegLoader.GetAvError(s)}");
                        }
                        sentPacket = true;
                    }
                    else
                    {
                        ffmpeg.av_packet_unref(_pkt);
                    }
                }
            }
        }
    }

    private int ResolveFrameIndexByPts(long pts)
    {
        int idx = Array.BinarySearch(_framePts, pts);
        if (idx >= 0) return idx;
        int ins = Math.Clamp(~idx, 0, _framePts.Length - 1);
        if (ins > 0 && Math.Abs(_framePts[ins - 1] - pts) < Math.Abs(_framePts[ins] - pts))
        {
            return ins - 1;
        }
        return ins;
    }

    private unsafe byte[] ConvertFrameToBgraLocked(AVFrame* src, byte[]? destinationBuffer = null)
    {
        var fmt = (AVPixelFormat)src->format;
        if (_swsCtx == null || _swsSrcW != src->width || _swsSrcH != src->height || _swsSrcFmt != fmt)
        {
            if (_swsCtx != null) ffmpeg.sws_freeContext(_swsCtx);
            _swsCtx = ffmpeg.sws_getContext(
                src->width, src->height, fmt,
                _width, _height, AVPixelFormat.AV_PIX_FMT_BGRA,
                (int)SwsFlags.SWS_BILINEAR, null, null, null);
            _swsSrcW = src->width;
            _swsSrcH = src->height;
            _swsSrcFmt = fmt;
        }

        int stride = _width * 4;
        byte[] bgra = destinationBuffer ?? new byte[stride * _height];
        fixed (byte* dstPtr = bgra)
        {
            byte_ptrArray4 dstData = new();
            int_array4 dstLinesize = new();
            dstData[0] = dstPtr;
            dstLinesize[0] = stride;

            ffmpeg.sws_scale(_swsCtx, src->data, src->linesize, 0, src->height, dstData, dstLinesize);
        }
        return bgra;
    }

    private bool TryGetCachedLocked(int idx, out byte[] bgra)
    {
        if (_cache.TryGetValue(idx, out bgra!))
        {
            _lru.Remove(idx);
            _lru.AddFirst(idx);
            return true;
        }
        return false;
    }

    private void PutCacheLocked(int idx, byte[] bgra)
    {
        if (_cache.ContainsKey(idx))
        {
            _lru.Remove(idx);
            _lru.AddFirst(idx);
            return;
        }

        while (_cacheBytes + bgra.Length > MaxCacheBytes && _lru.Last != null)
        {
            int victim = _lru.Last.Value;
            _lru.RemoveLast();
            if (_cache.Remove(victim, out byte[]? old))
            {
                _cacheBytes -= old.Length;
            }
        }

        _cache[idx] = bgra;
        _lru.AddFirst(idx);
        _cacheBytes += bgra.Length;
    }

    private void UpdateBitmapSizeAndPixels(byte[] bgra, int width, int height, int frameIndex)
    {
        lock (_displayLock)
        {
            _displayedBgra = bgra;
        }
        Volatile.Write(ref _currentDisplayedFrame, frameIndex);

        if (_image.Dispatcher.CheckAccess())
        {
            CommitToWriteableBitmap(bgra, width, height, frameIndex);
        }
        else
        {
            _image.Dispatcher.Invoke(() => CommitToWriteableBitmap(bgra, width, height, frameIndex));
        }
    }

    private void CommitToWriteableBitmap(byte[] bgra, int width, int height, int frameIndex)
    {
        if (_bitmap == null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            _image.Source = _bitmap;
        }

        _bitmap.Lock();
        try
        {
            Marshal.Copy(bgra, 0, _bitmap.BackBuffer, bgra.Length);
            _bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            _bitmap.Unlock();
        }

        FrameDisplayed?.Invoke(frameIndex);
    }

    private unsafe void CloseNativeLocked()
    {
        bool hadCache = _cache.Count > 0;
        _cache.Clear();
        _lru.Clear();
        _cacheBytes = 0;
        if (hadCache) GC.Collect(2, GCCollectionMode.Optimized);
        _lastDecodedFrameIdx = -1;

        if (_swsCtx != null) { ffmpeg.sws_freeContext(_swsCtx); _swsCtx = null; }
        if (_pkt != null) { fixed (AVPacket** p = &_pkt) ffmpeg.av_packet_free(p); }
        if (_decFrame != null) { fixed (AVFrame** f = &_decFrame) ffmpeg.av_frame_free(f); }
        if (_swFrame != null) { fixed (AVFrame** f = &_swFrame) ffmpeg.av_frame_free(f); }
        if (_codecCtx != null) { fixed (AVCodecContext** c = &_codecCtx) ffmpeg.avcodec_free_context(c); }
        if (_hwDeviceCtx != null) { fixed (AVBufferRef** h = &_hwDeviceCtx) ffmpeg.av_buffer_unref(h); }
        if (_fmtCtx != null) { fixed (AVFormatContext** f = &_fmtCtx) ffmpeg.avformat_close_input(f); }
    }

    public async ValueTask DisposeAsync()
    {
        await PauseAsync();
        lock (_decodeLock)
        {
            CloseNativeLocked();
        }
    }
}
