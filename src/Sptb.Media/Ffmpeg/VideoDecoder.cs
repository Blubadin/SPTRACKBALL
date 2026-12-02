using System.Globalization;
using FFmpeg.AutoGen;
using Sptb.Media.Indexing;

namespace Sptb.Media.Ffmpeg;

/// <summary>
/// One FFmpeg demux + decode session on the primary video stream of a file (in-process, LGPL DLLs). Scans packets
/// for the frame index, positions the decoder exactly on a keyframe packet, decodes frames in order and checks each
/// one against the index (<see cref="DecodeSequenceChecker"/>). Not thread-safe; callers serialise access.
/// </summary>
/// <remarks>
/// Productionised from spikes/T04/FfmpegAutoGenSpike/FfmpegPlayerBackend.cs. Fixes from the T04 review (report §5):
/// no nearest-PTS fallback (exact lookup only, errors otherwise), edit lists honoured through the demuxer discard flag,
/// and seeking lands on the exact keyframe packet instead of retrying with backoff.
/// </remarks>
internal sealed unsafe class VideoDecoder : IDisposable
{
    private static readonly HashSet<string> RawFormats = new(
        ["h264", "hevc", "vvc", "m4v", "mpegvideo", "rawvideo", "mjpeg", "cavsvideo", "dirac", "vc1", "obu"],
        StringComparer.Ordinal);

    private AVFormatContext* _fmt;
    private AVCodecContext* _codec;
    private AVFrame* _frame;
    private AVPacket* _pkt;
    private SwsContext* _sws;
    private int _swsSrcW;
    private int _swsSrcH;
    private int _swsSrcFormat = -1;
    private int _swsDstW;
    private int _swsDstH;
    private bool _pendingPacket;
    private bool _draining;
    private bool _atEnd;
    private bool _positioned;
    private long _seekKeyPts;
    private FrameIndex? _index;
    private DecodeSequenceChecker? _checker;

    private VideoDecoder(string path)
    {
        FfmpegLibrary.EnsureLoaded();
        AVFormatContext* fmt = null;
        FfmpegLibrary.ThrowIfError(ffmpeg.avformat_open_input(&fmt, path, null, null), "avformat_open_input");
        _fmt = fmt;
        try
        {
            FfmpegLibrary.ThrowIfError(ffmpeg.avformat_find_stream_info(_fmt, null), "avformat_find_stream_info");
            var formatName = _fmt->iformat != null ? (System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)_fmt->iformat->name) ?? string.Empty) : string.Empty;
            if (formatName.Split(',').Any(RawFormats.Contains))
            {
                throw new NotSupportedException(
                    $"'{formatName}' is a raw elementary stream without timestamps; frame times would be guesses. Remux it to MP4 first.");
            }

            var streamIndex = ffmpeg.av_find_best_stream(_fmt, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
            if (streamIndex < 0)
            {
                throw new NotSupportedException("The file has no video stream.");
            }

            StreamIndex = streamIndex;
            for (var i = 0; i < (int)_fmt->nb_streams; i++)
            {
                _fmt->streams[i]->discard = i == streamIndex ? AVDiscard.AVDISCARD_DEFAULT : AVDiscard.AVDISCARD_ALL;
            }

            var stream = _fmt->streams[streamIndex];
            var par = stream->codecpar;
            RotationPolicy.EnsureNotRotated(ReadRotation(par));
            if (par->width <= 0 || par->height <= 0)
            {
                throw new NotSupportedException("The video stream has no picture size.");
            }

            Facts = new StreamFacts(
                streamIndex,
                stream->time_base.num,
                stream->time_base.den,
                par->width,
                par->height,
                (int)par->codec_id,
                stream->nb_frames);
            if (Facts.TimeBaseNum <= 0 || Facts.TimeBaseDen <= 0)
            {
                throw new NotSupportedException("The video stream has no valid time base.");
            }

            _pkt = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int StreamIndex { get; }

    public StreamFacts Facts { get; } = null!;

    /// <summary>Last frame decoded since the last keyframe positioning; -1 when none.</summary>
    public int LastFrame => _checker?.LastFrame ?? -1;

    /// <summary>PTS of the frame returned by the last successful <see cref="TryDecodeNext"/>.</summary>
    public long CurrentPts { get; private set; }

    /// <summary>The decoded frame returned by the last successful <see cref="TryDecodeNext"/>.</summary>
    public AVFrame* Frame => _frame;

    public static VideoDecoder Open(string path) => new(path);

    /// <summary>Reads every packet of the stream (no decoding) and rewinds. Progress is the byte position in the file.</summary>
    public List<PacketEntry> ScanPackets(Action<double>? progress, CancellationToken cancellationToken)
    {
        var capacity = Facts.HeaderFrameCount is > 0 and < int.MaxValue ? (int)Facts.HeaderFrameCount : 4096;
        var packets = new List<PacketEntry>(capacity);
        var size = _fmt->pb != null ? ffmpeg.avio_size(_fmt->pb) : -1;
        var count = 0;
        while (true)
        {
            var r = ffmpeg.av_read_frame(_fmt, _pkt);
            if (r == ffmpeg.AVERROR_EOF)
            {
                break;
            }

            FfmpegLibrary.ThrowIfError(r, "av_read_frame (index scan)");
            try
            {
                if (_pkt->stream_index == StreamIndex && _pkt->size > 0)
                {
                    packets.Add(new PacketEntry(
                        _pkt->pts == ffmpeg.AV_NOPTS_VALUE ? null : _pkt->pts,
                        _pkt->dts == ffmpeg.AV_NOPTS_VALUE ? null : _pkt->dts,
                        (_pkt->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0,
                        (_pkt->flags & ffmpeg.AV_PKT_FLAG_DISCARD) != 0,
                        Math.Max(0, _pkt->duration)));
                }
            }
            finally
            {
                ffmpeg.av_packet_unref(_pkt);
            }

            if ((++count & 511) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (progress is not null && size > 0 && _fmt->pb != null)
                {
                    progress(Math.Clamp(ffmpeg.avio_tell(_fmt->pb) / (double)size, 0, 1));
                }
            }
        }

        progress?.Invoke(1.0);
        _positioned = false;
        return packets;
    }

    /// <summary>Opens the decoder for the stream; frames are checked against <paramref name="index"/>.</summary>
    public void OpenDecoder(FrameIndex index, int threads)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (_codec != null)
        {
            throw new InvalidOperationException("The decoder is already open.");
        }

        var par = _fmt->streams[StreamIndex]->codecpar;
        var decoder = ffmpeg.avcodec_find_decoder(par->codec_id);
        if (decoder == null)
        {
            throw new NotSupportedException(string.Create(CultureInfo.InvariantCulture, $"No decoder in the LGPL FFmpeg build for codec id {(int)par->codec_id}."));
        }

        _codec = ffmpeg.avcodec_alloc_context3(decoder);
        FfmpegLibrary.ThrowIfError(ffmpeg.avcodec_parameters_to_context(_codec, par), "avcodec_parameters_to_context");
        _codec->pkt_timebase = _fmt->streams[StreamIndex]->time_base;
        _codec->thread_count = Math.Max(1, threads);
        _codec->thread_type = ffmpeg.FF_THREAD_FRAME | ffmpeg.FF_THREAD_SLICE;
        FfmpegLibrary.ThrowIfError(ffmpeg.avcodec_open2(_codec, decoder, null), "avcodec_open2 (decoder)");
        _index = index;
        _checker = new DecodeSequenceChecker(index);
        _positioned = false;
    }

    /// <summary>Forgets the decode position so the next request seeks again (after any failure mid-decode).</summary>
    public void Invalidate() => _positioned = false;

    /// <summary>True when decoding on reaches <paramref name="target"/> without passing a closer keyframe.</summary>
    public bool CanContinueTo(int target)
    {
        var index = RequireIndex();
        var last = LastFrame;
        return _positioned && !_atEnd && last >= 0 && target > last
            && index.KeyframeFor(target).Pts <= index.FramePts[last];
    }

    /// <summary>Positions the decoder so the next frames decode from <paramref name="keyframe"/>.</summary>
    public void SeekToKeyframe(KeyframeEntry keyframe)
    {
        var index = RequireIndex();
        ffmpeg.avcodec_flush_buffers(_codec);
        ffmpeg.av_packet_unref(_pkt);
        _pendingPacket = false;
        _draining = false;
        _atEnd = false;
        _positioned = false;

        var position = Math.Max(0, index.KeyframePosition(keyframe));
        long[] attempts =
        [
            keyframe.Dts,
            Math.Min(keyframe.Dts, keyframe.Pts) - 1,
            index.Keyframes[Math.Max(0, position - 1)].Dts,
            index.Keyframes[0].Dts,
        ];
        foreach (var ts in attempts)
        {
            if (ffmpeg.av_seek_frame(_fmt, StreamIndex, ts, ffmpeg.AVSEEK_FLAG_BACKWARD) < 0)
            {
                continue;
            }

            if (ReadUntilKeyframePacket(keyframe))
            {
                _seekKeyPts = keyframe.Pts;
                _checker!.ResetAfterSeek(index.FirstFrameAtOrAfter(keyframe.Pts));
                _positioned = true;
                return;
            }
        }

        throw new FrameIndexMismatchException(string.Create(
            CultureInfo.InvariantCulture,
            $"Could not position the demuxer on the keyframe packet with PTS {keyframe.Pts} / DTS {keyframe.Dts}."));
    }

    /// <summary>
    /// Decodes the next shown frame (kept in <see cref="Frame"/>). False at the end of the stream, which the checker
    /// accepts only right after the last index frame.
    /// </summary>
    public bool TryDecodeNext(out int frameIndex)
    {
        var checker = _checker ?? throw new InvalidOperationException("The decoder is not open.");
        if (!_positioned)
        {
            throw new InvalidOperationException("Position the decoder with SeekToKeyframe first.");
        }

        frameIndex = -1;
        if (_atEnd)
        {
            return false;
        }

        while (true)
        {
            var r = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (r == 0)
            {
                var pts = _frame->pts != ffmpeg.AV_NOPTS_VALUE ? _frame->pts : _frame->best_effort_timestamp;
                if (pts == ffmpeg.AV_NOPTS_VALUE)
                {
                    throw new FrameIndexMismatchException("The decoder produced a frame without a PTS.");
                }

                // Outside the edit list, or an open-GOP leading frame (presented before the keyframe the decode started
                // from, so its references were never decoded): never shown, never cached.
                if ((_frame->flags & ffmpeg.AV_FRAME_FLAG_DISCARD) != 0 || RequireIndex().IsDiscardedPts(pts) || pts < _seekKeyPts)
                {
                    ffmpeg.av_frame_unref(_frame);
                    continue;
                }

                if ((_frame->flags & ffmpeg.AV_FRAME_FLAG_CORRUPT) != 0)
                {
                    throw new InvalidDataException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The decoder marked the frame with PTS {pts} as corrupt; it is not shown."));
                }

                frameIndex = checker.Accept(pts);
                CurrentPts = pts;
                return true;
            }

            if (r == ffmpeg.AVERROR_EOF)
            {
                _atEnd = true;
                checker.AcceptEndOfStream();
                return false;
            }

            if (r != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                FfmpegLibrary.ThrowIfError(r, "avcodec_receive_frame");
            }

            if (_draining)
            {
                throw new FfmpegException("The decoder asked for more input after the end of the stream.");
            }

            FeedOnePacket();
        }
    }

    /// <summary>Converts <see cref="Frame"/> to top-down BGRA32 of the given size.</summary>
    public void ConvertToBgra(Span<byte> destination, int width, int height)
    {
        var stride = width * 4;
        if (destination.Length < stride * height)
        {
            throw new ArgumentException("The destination buffer is too small.", nameof(destination));
        }

        if (_sws == null || _swsSrcW != _frame->width || _swsSrcH != _frame->height || _swsSrcFormat != _frame->format
            || _swsDstW != width || _swsDstH != height)
        {
            if (_sws != null)
            {
                ffmpeg.sws_freeContext(_sws);
                _sws = null;
            }

            _sws = ffmpeg.sws_getContext(
                _frame->width,
                _frame->height,
                (AVPixelFormat)_frame->format,
                width,
                height,
                AVPixelFormat.AV_PIX_FMT_BGRA,
                (int)SwsFlags.SWS_BILINEAR,
                null,
                null,
                null);
            if (_sws == null)
            {
                throw new FfmpegException("sws_getContext failed for BGRA conversion.");
            }

            _swsSrcW = _frame->width;
            _swsSrcH = _frame->height;
            _swsSrcFormat = _frame->format;
            _swsDstW = width;
            _swsDstH = height;
        }

        fixed (byte* dst = destination)
        {
            var dstData = new byte_ptrArray4();
            var dstLines = new int_array4();
            dstData[0] = dst;
            dstLines[0] = stride;
            ffmpeg.sws_scale(_sws, _frame->data, _frame->linesize, 0, _frame->height, dstData, dstLines);
        }
    }

    public void Dispose()
    {
        if (_sws != null)
        {
            ffmpeg.sws_freeContext(_sws);
            _sws = null;
        }

        if (_pkt != null)
        {
            var p = _pkt;
            ffmpeg.av_packet_free(&p);
            _pkt = null;
        }

        if (_frame != null)
        {
            var f = _frame;
            ffmpeg.av_frame_free(&f);
            _frame = null;
        }

        if (_codec != null)
        {
            var c = _codec;
            ffmpeg.avcodec_free_context(&c);
            _codec = null;
        }

        if (_fmt != null)
        {
            var f = _fmt;
            ffmpeg.avformat_close_input(&f);
            _fmt = null;
        }
    }

    private static double? ReadRotation(AVCodecParameters* par)
    {
        var sd = ffmpeg.av_packet_side_data_get(par->coded_side_data, par->nb_coded_side_data, AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX);
        if (sd == null || sd->data == null || sd->size < 9 * sizeof(int))
        {
            return null;
        }

        var matrix = *(int_array9*)sd->data;
        return ffmpeg.av_display_rotation_get(in matrix);
    }

    private FrameIndex RequireIndex() => _index ?? throw new InvalidOperationException("The decoder is not open.");

    private bool ReadUntilKeyframePacket(KeyframeEntry keyframe)
    {
        while (true)
        {
            var r = ffmpeg.av_read_frame(_fmt, _pkt);
            if (r == ffmpeg.AVERROR_EOF)
            {
                return false;
            }

            FfmpegLibrary.ThrowIfError(r, "av_read_frame (seek)");
            if (_pkt->stream_index == StreamIndex && _pkt->size > 0)
            {
                if (_pkt->pts == keyframe.Pts && (_pkt->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0)
                {
                    _pendingPacket = true;
                    return true;
                }

                if (_pkt->dts != ffmpeg.AV_NOPTS_VALUE && _pkt->dts > keyframe.Dts)
                {
                    ffmpeg.av_packet_unref(_pkt);
                    return false;
                }
            }

            ffmpeg.av_packet_unref(_pkt);
        }
    }

    private void FeedOnePacket()
    {
        if (_pendingPacket)
        {
            var s = ffmpeg.avcodec_send_packet(_codec, _pkt);
            if (s == ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                return;
            }

            ffmpeg.av_packet_unref(_pkt);
            _pendingPacket = false;
            FfmpegLibrary.ThrowIfError(s, "avcodec_send_packet");
            return;
        }

        while (true)
        {
            var r = ffmpeg.av_read_frame(_fmt, _pkt);
            if (r == ffmpeg.AVERROR_EOF)
            {
                FfmpegLibrary.ThrowIfError(ffmpeg.avcodec_send_packet(_codec, null), "avcodec_send_packet (drain)");
                _draining = true;
                return;
            }

            FfmpegLibrary.ThrowIfError(r, "av_read_frame");
            if (_pkt->stream_index != StreamIndex || _pkt->size <= 0)
            {
                ffmpeg.av_packet_unref(_pkt);
                continue;
            }

            var s = ffmpeg.avcodec_send_packet(_codec, _pkt);
            if (s == ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                _pendingPacket = true;
                return;
            }

            ffmpeg.av_packet_unref(_pkt);
            FfmpegLibrary.ThrowIfError(s, "avcodec_send_packet");
            return;
        }
    }
}
