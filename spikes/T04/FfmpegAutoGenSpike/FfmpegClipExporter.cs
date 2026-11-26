using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using SpTrackBall.Spikes.T04.Common;

namespace SpTrackBall.Spikes.T04.Ffmpeg;

/// <summary>
/// Tests frame-accurate clip export [a, b] using ONLY the in-process LGPL FFmpeg DLLs via FFmpeg.AutoGen.
/// Probes h264_mf, h264_nvenc, h264_amf, and h264_qsv, then verifies each created clip's frame count
/// and first/last frame 16-bit barcodes.
/// </summary>
public static unsafe class FfmpegClipExporter
{
    public static IReadOnlyList<ClipExportResult> RunAllEncoderClipTests(CancellationToken ct = default)
    {
        FfmpegLoader.EnsureInitialized();

        string srcFile = Path.Combine(BenchmarkHarness.GetFixturesDir(), "cfr-bframes.mp4");
        if (!File.Exists(srcFile))
        {
            return Array.Empty<ClipExportResult>();
        }

        const int startFrame = 123; // non-keyframe inside GOP 100..149
        const int endFrame = 247;   // non-keyframe inside GOP 200..249
        string outDir = BenchmarkHarness.GetReportsDir();
        Directory.CreateDirectory(outDir);

        string[] encoders = { "h264_mf", "h264_nvenc", "h264_amf", "h264_qsv" };
        var results = new List<ClipExportResult>(encoders.Length);

        foreach (string encoderName in encoders)
        {
            ct.ThrowIfCancellationRequested();
            string outMp4 = Path.Combine(outDir, $"clip-{encoderName}.mp4");
            results.Add(CutAndVerify(srcFile, outMp4, encoderName, startFrame, endFrame));
        }

        return results;
    }

    public static ClipExportResult CutAndVerify(
        string inputPath,
        string outputPath,
        string encoderName,
        int startFrame,
        int endFrame)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            if (File.Exists(outputPath)) File.Delete(outputPath);

            AVCodec* encoder = ffmpeg.avcodec_find_encoder_by_name(encoderName);
            if (encoder == null)
            {
                return new ClipExportResult(
                    encoderName, false, false, startFrame, endFrame,
                    null, null, null, Math.Round(sw.Elapsed.TotalMilliseconds, 2), outputPath,
                    $"Encoder '{encoderName}' not present in LGPL FFmpeg build.");
            }

            ExportRangeWithEncoder(inputPath, outputPath, encoder, encoderName, startFrame, endFrame);
            (int count, int firstBarcode, int lastBarcode) = VerifyOutputClipBarcodes(outputPath);
            sw.Stop();

            bool exact = count == (endFrame - startFrame + 1) &&
                         firstBarcode == startFrame &&
                         lastBarcode == endFrame;

            return new ClipExportResult(
                encoderName,
                true,
                exact,
                startFrame,
                endFrame,
                count,
                firstBarcode,
                lastBarcode,
                Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                outputPath,
                exact ? string.Empty : $"Expected {endFrame - startFrame + 1} frames [{startFrame}..{endFrame}], got {count} [{firstBarcode}..{lastBarcode}]");
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ClipExportResult(
                encoderName, false, false, startFrame, endFrame,
                null, null, null, Math.Round(sw.Elapsed.TotalMilliseconds, 2), outputPath,
                ex.Message);
        }
    }

    private static void ExportRangeWithEncoder(
        string inputPath,
        string outputPath,
        AVCodec* encoder,
        string encoderName,
        int startFrame,
        int endFrame)
    {
        AVFormatContext* inFmt = null;
        AVCodecContext* decCtx = null;
        AVFormatContext* outFmt = null;
        AVCodecContext* encCtx = null;
        SwsContext* sws = null;
        AVPacket* inPkt = null;
        AVPacket* outPkt = null;
        AVFrame* decFrame = null;
        AVFrame* encFrame = null;

        try
        {
            ThrowIfErr(ffmpeg.avformat_open_input(&inFmt, inputPath, null, null), "avformat_open_input");
            ThrowIfErr(ffmpeg.avformat_find_stream_info(inFmt, null), "avformat_find_stream_info");

            AVCodec* decoder = null;
            int streamIdx = ffmpeg.av_find_best_stream(inFmt, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, &decoder, 0);
            if (streamIdx < 0 || decoder == null) throw new InvalidOperationException("No video stream.");

            AVStream* inStream = inFmt->streams[streamIdx];
            var ptsList = new List<(long pts, long dts, bool key)>(4096);
            inPkt = ffmpeg.av_packet_alloc();
            while (ffmpeg.av_read_frame(inFmt, inPkt) >= 0)
            {
                if (inPkt->stream_index == streamIdx && inPkt->size > 0)
                {
                    long pts = inPkt->pts != ffmpeg.AV_NOPTS_VALUE ? inPkt->pts : inPkt->dts;
                    long dts = inPkt->dts != ffmpeg.AV_NOPTS_VALUE ? inPkt->dts : pts;
                    ptsList.Add((pts, dts, (inPkt->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0));
                }
                ffmpeg.av_packet_unref(inPkt);
            }
            ptsList.Sort((x, y) => x.pts.CompareTo(y.pts));

            int kfIdx = 0;
            for (int i = 0; i <= startFrame && i < ptsList.Count; i++)
            {
                if (ptsList[i].key) kfIdx = i;
            }
            long startPts = ptsList[startFrame].pts;
            long endPts = ptsList[endFrame].pts;

            decCtx = ffmpeg.avcodec_alloc_context3(decoder);
            ThrowIfErr(ffmpeg.avcodec_parameters_to_context(decCtx, inStream->codecpar), "avcodec_parameters_to_context");
            decCtx->thread_count = 4;
            ThrowIfErr(ffmpeg.avcodec_open2(decCtx, decoder, null), "avcodec_open2(decoder)");

            long seekTs = Math.Min(ptsList[kfIdx].pts, ptsList[kfIdx].dts);
            ffmpeg.av_seek_frame(inFmt, streamIdx, seekTs, ffmpeg.AVSEEK_FLAG_BACKWARD);
            ffmpeg.avcodec_flush_buffers(decCtx);

            // Configure output MP4 + chosen H.264 encoder
            ThrowIfErr(ffmpeg.avformat_alloc_output_context2(&outFmt, null, null, outputPath), "avformat_alloc_output_context2");
            AVStream* outStream = ffmpeg.avformat_new_stream(outFmt, null);
            if (outStream == null) throw new InvalidOperationException("avformat_new_stream failed.");

            encCtx = ffmpeg.avcodec_alloc_context3(encoder);
            encCtx->width = decCtx->width;
            encCtx->height = decCtx->height;
            encCtx->time_base = new AVRational { num = 1, den = 25 };
            encCtx->framerate = new AVRational { num = 25, den = 1 };
            encCtx->gop_size = 25;
            encCtx->max_b_frames = 0;
            encCtx->bit_rate = 6_000_000;
            encCtx->pix_fmt = PickEncoderPixelFormat(encoder);

            if ((outFmt->oformat->flags & ffmpeg.AVFMT_GLOBALHEADER) != 0)
            {
                encCtx->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
            }

            if (encoderName == "h264_nvenc")
            {
                ffmpeg.av_opt_set(encCtx->priv_data, "preset", "p4", 0);
            }

            ThrowIfErr(ffmpeg.avcodec_open2(encCtx, encoder, null), $"avcodec_open2({encoderName})");
            ThrowIfErr(ffmpeg.avcodec_parameters_from_context(outStream->codecpar, encCtx), "avcodec_parameters_from_context");
            outStream->time_base = encCtx->time_base;

            if ((outFmt->oformat->flags & ffmpeg.AVFMT_NOFILE) == 0)
            {
                ThrowIfErr(ffmpeg.avio_open(&outFmt->pb, outputPath, ffmpeg.AVIO_FLAG_WRITE), "avio_open");
            }
            ThrowIfErr(ffmpeg.avformat_write_header(outFmt, null), "avformat_write_header");

            decFrame = ffmpeg.av_frame_alloc();
            encFrame = ffmpeg.av_frame_alloc();
            encFrame->format = (int)encCtx->pix_fmt;
            encFrame->width = encCtx->width;
            encFrame->height = encCtx->height;
            ThrowIfErr(ffmpeg.av_frame_get_buffer(encFrame, 32), "av_frame_get_buffer");

            outPkt = ffmpeg.av_packet_alloc();
            long outIdx = 0;
            bool done = false;
            bool draining = false;

            while (!done)
            {
                int r = ffmpeg.avcodec_receive_frame(decCtx, decFrame);
                if (r == 0)
                {
                    long fPts = decFrame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE
                        ? decFrame->best_effort_timestamp
                        : decFrame->pts;

                    if (fPts >= startPts && fPts <= endPts)
                    {
                        if (sws == null)
                        {
                            sws = ffmpeg.sws_getContext(
                                decFrame->width, decFrame->height, (AVPixelFormat)decFrame->format,
                                encCtx->width, encCtx->height, encCtx->pix_fmt,
                                (int)SwsFlags.SWS_BILINEAR, null, null, null);
                        }
                        ThrowIfErr(ffmpeg.av_frame_make_writable(encFrame), "av_frame_make_writable");
                        ffmpeg.sws_scale(sws, decFrame->data, decFrame->linesize, 0, decFrame->height, encFrame->data, encFrame->linesize);
                        encFrame->pts = outIdx++;
                        encFrame->duration = 1;
                        EncodeAndWriteFrame(encCtx, outFmt, outStream, encFrame, outPkt);
                    }

                    ffmpeg.av_frame_unref(decFrame);
                    if (fPts >= endPts)
                    {
                        done = true;
                    }
                    continue;
                }

                if (r == ffmpeg.AVERROR_EOF) break;
                if (r != ffmpeg.AVERROR(ffmpeg.EAGAIN)) ThrowIfErr(r, "avcodec_receive_frame");
                if (draining) break;

                while (true)
                {
                    int rr = ffmpeg.av_read_frame(inFmt, inPkt);
                    if (rr == ffmpeg.AVERROR_EOF)
                    {
                        ffmpeg.avcodec_send_packet(decCtx, null);
                        draining = true;
                        break;
                    }
                    ThrowIfErr(rr, "av_read_frame");
                    if (inPkt->stream_index == streamIdx && inPkt->size > 0)
                    {
                        int sr = ffmpeg.avcodec_send_packet(decCtx, inPkt);
                        ffmpeg.av_packet_unref(inPkt);
                        if (sr < 0 && sr != ffmpeg.AVERROR(ffmpeg.EAGAIN)) ThrowIfErr(sr, "avcodec_send_packet");
                        break;
                    }
                    ffmpeg.av_packet_unref(inPkt);
                }
            }

            // Flush encoder
            EncodeAndWriteFrame(encCtx, outFmt, outStream, null, outPkt);
            ThrowIfErr(ffmpeg.av_write_trailer(outFmt), "av_write_trailer");
        }
        finally
        {
            if (sws != null) ffmpeg.sws_freeContext(sws);
            if (inPkt != null) ffmpeg.av_packet_free(&inPkt);
            if (outPkt != null) ffmpeg.av_packet_free(&outPkt);
            if (decFrame != null) ffmpeg.av_frame_free(&decFrame);
            if (encFrame != null) ffmpeg.av_frame_free(&encFrame);
            if (decCtx != null) ffmpeg.avcodec_free_context(&decCtx);
            if (encCtx != null) ffmpeg.avcodec_free_context(&encCtx);
            if (outFmt != null)
            {
                if ((outFmt->oformat->flags & ffmpeg.AVFMT_NOFILE) == 0 && outFmt->pb != null)
                {
                    ffmpeg.avio_closep(&outFmt->pb);
                }
                ffmpeg.avformat_free_context(outFmt);
            }
            if (inFmt != null) ffmpeg.avformat_close_input(&inFmt);
        }
    }

    private static AVPixelFormat PickEncoderPixelFormat(AVCodec* encoder)
    {
        void* cfgPtr = null;
        int count = 0;
        int ret = ffmpeg.avcodec_get_supported_config(
            null,
            encoder,
            AVCodecConfig.AV_CODEC_CONFIG_PIX_FORMAT,
            0,
            &cfgPtr,
            &count);
        if (ret >= 0 && cfgPtr != null)
        {
            AVPixelFormat* fmts = (AVPixelFormat*)cfgPtr;
            int limit = count > 0 ? count : 64;
            for (int i = 0; i < limit && fmts[i] != AVPixelFormat.AV_PIX_FMT_NONE; i++)
            {
                if (fmts[i] == AVPixelFormat.AV_PIX_FMT_NV12)
                {
                    return AVPixelFormat.AV_PIX_FMT_NV12;
                }
            }
            for (int i = 0; i < limit && fmts[i] != AVPixelFormat.AV_PIX_FMT_NONE; i++)
            {
                if (fmts[i] == AVPixelFormat.AV_PIX_FMT_YUV420P)
                {
                    return AVPixelFormat.AV_PIX_FMT_YUV420P;
                }
            }
            if (fmts[0] != AVPixelFormat.AV_PIX_FMT_NONE)
            {
                return fmts[0];
            }
        }
        return AVPixelFormat.AV_PIX_FMT_NV12;
    }

    private static void EncodeAndWriteFrame(
        AVCodecContext* encCtx,
        AVFormatContext* outFmt,
        AVStream* outStream,
        AVFrame* frame,
        AVPacket* pkt)
    {
        ThrowIfErr(ffmpeg.avcodec_send_frame(encCtx, frame), "avcodec_send_frame");
        while (true)
        {
            int ret = ffmpeg.avcodec_receive_packet(encCtx, pkt);
            if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN) || ret == ffmpeg.AVERROR_EOF)
            {
                break;
            }
            ThrowIfErr(ret, "avcodec_receive_packet");
            if (pkt->duration <= 0)
            {
                pkt->duration = 1;
            }
            ffmpeg.av_packet_rescale_ts(pkt, encCtx->time_base, outStream->time_base);
            pkt->stream_index = outStream->index;
            ThrowIfErr(ffmpeg.av_interleaved_write_frame(outFmt, pkt), "av_interleaved_write_frame");
            ffmpeg.av_packet_unref(pkt);
        }
    }

    private static (int count, int firstBarcode, int lastBarcode) VerifyOutputClipBarcodes(string path)
    {
        AVFormatContext* fmt = null;
        AVCodecContext* ctx = null;
        SwsContext* sws = null;
        AVPacket* pkt = null;
        AVFrame* frame = null;

        try
        {
            ThrowIfErr(ffmpeg.avformat_open_input(&fmt, path, null, null), "verify avformat_open_input");
            ThrowIfErr(ffmpeg.avformat_find_stream_info(fmt, null), "verify avformat_find_stream_info");

            AVCodec* dec = null;
            int streamIdx = ffmpeg.av_find_best_stream(fmt, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, &dec, 0);
            ctx = ffmpeg.avcodec_alloc_context3(dec);
            ThrowIfErr(ffmpeg.avcodec_parameters_to_context(ctx, fmt->streams[streamIdx]->codecpar), "verify params");
            ThrowIfErr(ffmpeg.avcodec_open2(ctx, dec, null), "verify open2");

            pkt = ffmpeg.av_packet_alloc();
            frame = ffmpeg.av_frame_alloc();
            int w = ctx->width;
            int h = ctx->height;
            byte[] bgra = new byte[w * 4 * h];

            int count = 0;
            int firstBarcode = -1;
            int lastBarcode = -1;
            bool draining = false;

            while (true)
            {
                int r = ffmpeg.avcodec_receive_frame(ctx, frame);
                if (r == 0)
                {
                    if (sws == null)
                    {
                        sws = ffmpeg.sws_getContext(
                            frame->width, frame->height, (AVPixelFormat)frame->format,
                            w, h, AVPixelFormat.AV_PIX_FMT_BGRA,
                            (int)SwsFlags.SWS_BILINEAR, null, null, null);
                    }
                    fixed (byte* dst = bgra)
                    {
                        byte_ptrArray4 dstData = new();
                        int_array4 dstLinesize = new();
                        dstData[0] = dst;
                        dstLinesize[0] = w * 4;
                        ffmpeg.sws_scale(sws, frame->data, frame->linesize, 0, frame->height, dstData, dstLinesize);
                    }

                    if (BarcodeDecoder.TryDecodeFromBgra(bgra, w * 4, w, h, out int bc))
                    {
                        if (count == 0) firstBarcode = bc;
                        lastBarcode = bc;
                    }
                    count++;
                    ffmpeg.av_frame_unref(frame);
                    continue;
                }
                if (r == ffmpeg.AVERROR_EOF) break;
                if (r != ffmpeg.AVERROR(ffmpeg.EAGAIN)) ThrowIfErr(r, "verify receive_frame");
                if (draining) break;

                while (true)
                {
                    int rr = ffmpeg.av_read_frame(fmt, pkt);
                    if (rr == ffmpeg.AVERROR_EOF)
                    {
                        ffmpeg.avcodec_send_packet(ctx, null);
                        draining = true;
                        break;
                    }
                    ThrowIfErr(rr, "verify av_read_frame");
                    if (pkt->stream_index == streamIdx && pkt->size > 0)
                    {
                        ffmpeg.avcodec_send_packet(ctx, pkt);
                        ffmpeg.av_packet_unref(pkt);
                        break;
                    }
                    ffmpeg.av_packet_unref(pkt);
                }
            }

            return (count, firstBarcode, lastBarcode);
        }
        finally
        {
            if (sws != null) ffmpeg.sws_freeContext(sws);
            if (pkt != null) ffmpeg.av_packet_free(&pkt);
            if (frame != null) ffmpeg.av_frame_free(&frame);
            if (ctx != null) ffmpeg.avcodec_free_context(&ctx);
            if (fmt != null) ffmpeg.avformat_close_input(&fmt);
        }
    }

    private static void ThrowIfErr(int code, string op)
    {
        if (code < 0)
        {
            throw new InvalidOperationException($"{op} failed: {FfmpegLoader.GetAvError(code)}");
        }
    }
}
