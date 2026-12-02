using System.Globalization;
using System.Numerics;
using FFmpeg.AutoGen;
using Sptb.Media.Ffmpeg;
using Sptb.Media.Indexing;

namespace Sptb.Media.Export;

/// <summary>
/// Frame-exact clip export with one H.264 encoder of the LGPL FFmpeg build, in-process. Decodes from the keyframe
/// before the first frame, keeps exactly the index frames [start, end], and writes MP4.
/// </summary>
/// <remarks>Productionised from spikes/T04/FfmpegAutoGenSpike/FfmpegClipExporter.cs (T04, 125/125 frames exact).</remarks>
internal static unsafe class ClipExporter
{
    public static void Export(
        string inputPath,
        FrameIndex index,
        StreamFacts facts,
        FrameTimingFacts timing,
        int startFrame,
        int endFrame,
        string outputPath,
        string encoderName,
        int decoderThreads,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        using var decoder = VideoDecoder.Open(inputPath);
        if (decoder.Facts != facts)
        {
            throw new FrameIndexMismatchException("The file changed since it was opened; re-open it before exporting.");
        }

        decoder.OpenDecoder(index, decoderThreads);

        var encoder = ffmpeg.avcodec_find_encoder_by_name(encoderName);
        if (encoder == null)
        {
            throw new FfmpegException($"Encoder '{encoderName}' is not in this FFmpeg build.");
        }

        AVFormatContext* outFmt = null;
        AVCodecContext* enc = null;
        AVFrame* encFrame = null;
        AVPacket* outPkt = null;
        SwsContext* sws = null;
        try
        {
            FfmpegLibrary.ThrowIfError(ffmpeg.avformat_alloc_output_context2(&outFmt, null, "mp4", outputPath), "avformat_alloc_output_context2");
            var outStream = ffmpeg.avformat_new_stream(outFmt, null);
            if (outStream == null)
            {
                throw new FfmpegException("avformat_new_stream failed.");
            }

            var constant = timing.IsConstant && timing.MedianStep > 0;
            var timeBase = constant
                ? FrameTimeBase(timing.MedianStep, facts.TimeBaseNum, facts.TimeBaseDen)
                : new AVRational { num = facts.TimeBaseNum, den = facts.TimeBaseDen };

            enc = ffmpeg.avcodec_alloc_context3(encoder);
            enc->width = facts.Width;
            enc->height = facts.Height;
            enc->time_base = timeBase;
            if (timing.RateNumerator > 0)
            {
                enc->framerate = new AVRational { num = timing.RateNumerator, den = timing.RateDenominator };
            }

            enc->gop_size = timing.RateNumerator > 0 ? Math.Max(1, timing.RateNumerator / Math.Max(1, timing.RateDenominator)) : 25;
            enc->max_b_frames = 0;
            enc->bit_rate = Math.Max(4_000_000L, (long)facts.Width * facts.Height * 3);
            enc->pix_fmt = PickPixelFormat(encoder);
            if ((outFmt->oformat->flags & ffmpeg.AVFMT_GLOBALHEADER) != 0)
            {
                enc->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
            }

            if (encoderName == "h264_nvenc")
            {
                ffmpeg.av_opt_set(enc->priv_data, "preset", "p4", 0);
            }

            FfmpegLibrary.ThrowIfError(ffmpeg.avcodec_open2(enc, encoder, null), $"avcodec_open2 ({encoderName})");
            FfmpegLibrary.ThrowIfError(ffmpeg.avcodec_parameters_from_context(outStream->codecpar, enc), "avcodec_parameters_from_context");
            outStream->time_base = enc->time_base;

            FfmpegLibrary.ThrowIfError(ffmpeg.avio_open(&outFmt->pb, outputPath, ffmpeg.AVIO_FLAG_WRITE), "avio_open");
            FfmpegLibrary.ThrowIfError(ffmpeg.avformat_write_header(outFmt, null), "avformat_write_header");

            encFrame = ffmpeg.av_frame_alloc();
            encFrame->format = (int)enc->pix_fmt;
            encFrame->width = enc->width;
            encFrame->height = enc->height;
            FfmpegLibrary.ThrowIfError(ffmpeg.av_frame_get_buffer(encFrame, 0), "av_frame_get_buffer");
            outPkt = ffmpeg.av_packet_alloc();

            decoder.SeekToKeyframe(index.KeyframeFor(startFrame));
            var startPts = index.FramePts[startFrame];
            var total = endFrame - startFrame + 1;
            var written = 0;
            while (written < total)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!decoder.TryDecodeNext(out var frame))
                {
                    throw new FrameIndexMismatchException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The decoder ended before frame {endFrame} while exporting."));
                }

                if (frame < startFrame)
                {
                    continue;
                }

                var src = decoder.Frame;
                if (sws == null)
                {
                    sws = ffmpeg.sws_getContext(
                        src->width, src->height, (AVPixelFormat)src->format,
                        enc->width, enc->height, enc->pix_fmt,
                        (int)SwsFlags.SWS_BILINEAR, null, null, null);
                    if (sws == null)
                    {
                        throw new FfmpegException("sws_getContext failed for the encoder format.");
                    }
                }

                FfmpegLibrary.ThrowIfError(ffmpeg.av_frame_make_writable(encFrame), "av_frame_make_writable");
                ffmpeg.sws_scale(sws, src->data, src->linesize, 0, src->height, encFrame->data, encFrame->linesize);
                if (constant)
                {
                    encFrame->pts = written;
                    encFrame->duration = 1;
                }
                else
                {
                    encFrame->pts = index.FramePts[frame] - startPts;
                    encFrame->duration = frame + 1 < index.FrameCount
                        ? index.FramePts[frame + 1] - index.FramePts[frame]
                        : Math.Max(1, index.LastFrameDuration);
                }

                EncodeAndWrite(enc, outFmt, outStream, encFrame, outPkt);
                written++;
                progress?.Report(written / (double)total);
            }

            EncodeAndWrite(enc, outFmt, outStream, null, outPkt);
            FfmpegLibrary.ThrowIfError(ffmpeg.av_write_trailer(outFmt), "av_write_trailer");
        }
        finally
        {
            if (sws != null)
            {
                ffmpeg.sws_freeContext(sws);
            }

            if (outPkt != null)
            {
                ffmpeg.av_packet_free(&outPkt);
            }

            if (encFrame != null)
            {
                ffmpeg.av_frame_free(&encFrame);
            }

            if (enc != null)
            {
                ffmpeg.avcodec_free_context(&enc);
            }

            if (outFmt != null)
            {
                if (outFmt->pb != null)
                {
                    ffmpeg.avio_closep(&outFmt->pb);
                }

                ffmpeg.avformat_free_context(outFmt);
            }
        }
    }

    private static AVRational FrameTimeBase(long medianStep, int tbNum, int tbDen)
    {
        var num = (BigInteger)medianStep * tbNum;
        BigInteger den = tbDen;
        var gcd = BigInteger.GreatestCommonDivisor(num, den);
        num /= gcd;
        den /= gcd;
        return num <= int.MaxValue && den <= int.MaxValue
            ? new AVRational { num = (int)num, den = (int)den }
            : new AVRational { num = tbNum, den = tbDen };
    }

    private static AVPixelFormat PickPixelFormat(AVCodec* encoder)
    {
        void* config = null;
        var count = 0;
        if (ffmpeg.avcodec_get_supported_config(null, encoder, AVCodecConfig.AV_CODEC_CONFIG_PIX_FORMAT, 0, &config, &count) >= 0 && config != null)
        {
            var formats = (AVPixelFormat*)config;
            var limit = count > 0 ? count : 64;
            AVPixelFormat? first = null;
            for (var i = 0; i < limit && formats[i] != AVPixelFormat.AV_PIX_FMT_NONE; i++)
            {
                first ??= formats[i];
                if (formats[i] == AVPixelFormat.AV_PIX_FMT_NV12)
                {
                    return AVPixelFormat.AV_PIX_FMT_NV12;
                }
            }

            for (var i = 0; i < limit && formats[i] != AVPixelFormat.AV_PIX_FMT_NONE; i++)
            {
                if (formats[i] == AVPixelFormat.AV_PIX_FMT_YUV420P)
                {
                    return AVPixelFormat.AV_PIX_FMT_YUV420P;
                }
            }

            if (first is { } any)
            {
                return any;
            }
        }

        return AVPixelFormat.AV_PIX_FMT_NV12;
    }

    private static void EncodeAndWrite(AVCodecContext* enc, AVFormatContext* outFmt, AVStream* outStream, AVFrame* frame, AVPacket* pkt)
    {
        FfmpegLibrary.ThrowIfError(ffmpeg.avcodec_send_frame(enc, frame), "avcodec_send_frame");
        while (true)
        {
            var r = ffmpeg.avcodec_receive_packet(enc, pkt);
            if (r == ffmpeg.AVERROR(ffmpeg.EAGAIN) || r == ffmpeg.AVERROR_EOF)
            {
                return;
            }

            FfmpegLibrary.ThrowIfError(r, "avcodec_receive_packet");
            if (pkt->duration <= 0)
            {
                pkt->duration = frame != null ? frame->duration : 1;
            }

            ffmpeg.av_packet_rescale_ts(pkt, enc->time_base, outStream->time_base);
            pkt->stream_index = outStream->index;
            FfmpegLibrary.ThrowIfError(ffmpeg.av_interleaved_write_frame(outFmt, pkt), "av_interleaved_write_frame");
        }
    }
}
