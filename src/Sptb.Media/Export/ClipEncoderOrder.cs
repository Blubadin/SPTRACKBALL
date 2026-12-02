using Sptb.Media.Playback;

namespace Sptb.Media.Export;

/// <summary>Encoder fallback order for clip export (capsule T05m item 4).</summary>
internal static class ClipEncoderOrder
{
    private static readonly ClipEncoder[] All = [ClipEncoder.MediaFoundation, ClipEncoder.Nvenc, ClipEncoder.Amf, ClipEncoder.Qsv];

    /// <summary>The preferred encoder first, then every other encoder in <see cref="ClipEncoder"/> order.</summary>
    public static IReadOnlyList<ClipEncoder> For(ClipEncoder preferred)
    {
        _ = FfmpegName(preferred);
        return [preferred, .. All.Where(e => e != preferred)];
    }

    /// <summary>FFmpeg encoder name; all are present in the LGPL build (no libx264).</summary>
    public static string FfmpegName(ClipEncoder encoder) => encoder switch
    {
        ClipEncoder.MediaFoundation => "h264_mf",
        ClipEncoder.Nvenc => "h264_nvenc",
        ClipEncoder.Amf => "h264_amf",
        ClipEncoder.Qsv => "h264_qsv",
        _ => throw new ArgumentOutOfRangeException(nameof(encoder), encoder, "Unknown clip encoder."),
    };
}
