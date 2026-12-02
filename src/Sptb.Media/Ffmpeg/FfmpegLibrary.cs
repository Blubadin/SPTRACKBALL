using System.Globalization;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace Sptb.Media.Ffmpeg;

/// <summary>
/// Loads the LGPL FFmpeg shared DLLs in-process through FFmpeg.AutoGen (MIT). The DLL folder comes from
/// %SPTB_FFMPEG_DIR%, else %SPTB_DATA_DIR%\tools\ffmpeg-lgpl (searched recursively for avutil-*.dll). Every library
/// is checked with <see cref="FfmpegLicenseGuard"/> and refused when it is a GPL or nonfree build. No FFmpeg
/// command-line program is ever started (AGENTS.md rule 12).
/// </summary>
/// <remarks>Productionised from spikes/T04/FfmpegAutoGenSpike/FfmpegLoader.cs (T04).</remarks>
public static class FfmpegLibrary
{
    private static readonly Lock Gate = new();
    private static string? _binDirectory;

    /// <summary>Folder the DLLs were loaded from; null before <see cref="EnsureLoaded"/>.</summary>
    public static string? BinDirectory
    {
        get
        {
            lock (Gate)
            {
                return _binDirectory;
            }
        }
    }

    /// <summary>FFmpeg version string of the loaded build.</summary>
    public static string Version
    {
        get
        {
            EnsureLoaded();
            return ffmpeg.av_version_info() ?? "unknown";
        }
    }

    /// <summary>avformat and avcodec versions plus the build string; stored in the index cache header.</summary>
    public static string DecoderVersion
    {
        get
        {
            EnsureLoaded();
            static string V(uint v) => string.Create(CultureInfo.InvariantCulture, $"{v >> 16}.{(v >> 8) & 0xFF}.{v & 0xFF}");
            return $"avformat {V(ffmpeg.avformat_version())} / avcodec {V(ffmpeg.avcodec_version())} / {ffmpeg.av_version_info()}";
        }
    }

    /// <summary>Finds, loads and license-checks the DLLs once per process.</summary>
    /// <exception cref="DirectoryNotFoundException">The DLL folder or avutil-*.dll is missing.</exception>
    /// <exception cref="FfmpegLicenseException">The DLLs are a GPL or nonfree build.</exception>
    public static void EnsureLoaded()
    {
        lock (Gate)
        {
            if (_binDirectory is not null)
            {
                return;
            }

            var root = MediaPaths.FfmpegSearchRoot;
            if (!Directory.Exists(root))
            {
                throw new DirectoryNotFoundException(
                    $"The LGPL FFmpeg DLL folder '{root}' does not exist. Set SPTB_FFMPEG_DIR or place the DLLs under %SPTB_DATA_DIR%\\tools\\ffmpeg-lgpl.");
            }

            var avutil = Directory.EnumerateFiles(root, "avutil-*.dll", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault()
                ?? throw new DirectoryNotFoundException($"No avutil-*.dll was found under '{root}'.");

            var bin = Path.GetDirectoryName(avutil)!;
            ffmpeg.RootPath = bin;

            FfmpegLicenseGuard.EnsureRedistributable("avutil", ffmpeg.avutil_configuration() ?? string.Empty, ffmpeg.avutil_license() ?? string.Empty);
            FfmpegLicenseGuard.EnsureRedistributable("avcodec", ffmpeg.avcodec_configuration() ?? string.Empty, ffmpeg.avcodec_license() ?? string.Empty);
            FfmpegLicenseGuard.EnsureRedistributable("avformat", ffmpeg.avformat_configuration() ?? string.Empty, ffmpeg.avformat_license() ?? string.Empty);
            FfmpegLicenseGuard.EnsureRedistributable("swscale", ffmpeg.swscale_configuration() ?? string.Empty, ffmpeg.swscale_license() ?? string.Empty);

            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_QUIET);
            _binDirectory = bin;
        }
    }

    internal static unsafe string ErrorText(int code)
    {
        const int Size = 256;
        var buffer = stackalloc byte[Size];
        return ffmpeg.av_strerror(code, buffer, Size) == 0
            ? Marshal.PtrToStringUTF8((IntPtr)buffer) ?? code.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"FFmpeg error {code}");
    }

    internal static int ThrowIfError(int code, string operation)
    {
        if (code < 0)
        {
            throw new FfmpegException(string.Create(CultureInfo.InvariantCulture, $"{operation} failed: {ErrorText(code)} ({code})"), code);
        }

        return code;
    }
}

/// <summary>An FFmpeg call failed.</summary>
public sealed class FfmpegException : Exception
{
    /// <summary>Creates the exception.</summary>
    public FfmpegException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public FfmpegException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public FfmpegException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception with the FFmpeg error code.</summary>
    public FfmpegException(string message, int errorCode)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Negative AVERROR code, or 0 when not from a call.</summary>
    public int ErrorCode { get; }
}
