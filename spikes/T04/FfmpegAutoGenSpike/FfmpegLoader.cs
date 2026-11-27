using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using SpTrackBall.Spikes.T04.Common;

namespace SpTrackBall.Spikes.T04.Ffmpeg;

public static unsafe class FfmpegLoader
{
    private static bool _initialized;
    private static readonly object _initLock = new();

    public static string? ResolvedBinDir { get; private set; }
    public static string? ConfigurationString { get; private set; }

    public static void EnsureInitialized()
    {
        lock (_initLock)
        {
            if (_initialized) return;

            string? explicitDir = Environment.GetEnvironmentVariable("SPTB_FFMPEG_DIR");
            string searchRoot = !string.IsNullOrWhiteSpace(explicitDir)
                ? explicitDir
                : Path.Combine(BenchmarkHarness.GetDataDir(), "tools", "ffmpeg-lgpl");

            if (!Directory.Exists(searchRoot))
            {
                throw new DirectoryNotFoundException(
                    $"LGPL FFmpeg directory not found at '{searchRoot}'. Never fall back to system GPL ffmpeg.exe.");
            }

            string? avutil = Directory.EnumerateFiles(searchRoot, "avutil-*.dll", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (avutil == null)
            {
                throw new FileNotFoundException(
                    $"Could not find avutil-*.dll under '{searchRoot}'.");
            }

            string binDir = Path.GetDirectoryName(avutil)!;
            ffmpeg.RootPath = binDir;
            ResolvedBinDir = binDir;

            string cfg = ffmpeg.avutil_configuration() ?? string.Empty;
            ConfigurationString = cfg;

            if (cfg.Contains("--enable-gpl", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Loaded FFmpeg DLLs from '{binDir}' are GPL-enabled (--enable-gpl), which violates SPTRACKBALL license rules!");
            }

            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_ERROR);
            _initialized = true;
        }
    }

    public static string GetAvError(int err)
    {
        byte* buf = stackalloc byte[256];
        ffmpeg.av_strerror(err, buf, 256);
        return Marshal.PtrToStringUTF8((IntPtr)buf) ?? $"FFmpeg error {err}";
    }
}
