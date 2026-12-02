using Xunit;

namespace Sptb.Media.Tests;

internal static class TestPaths
{
    public static readonly string RepoRoot = FindRepoRoot();

    public static string DataDir => MediaPaths.ResolveDataDir(Environment.GetEnvironmentVariable("SPTB_DATA_DIR"));

    public static string Fixture(string name) => Path.Combine(DataDir, "fixtures-video", name);

    public static string LongMatch => Path.Combine(DataDir, "soccertrack-v2", "videos", "117093", "117093_panorama_1st_half.mp4");

    public static string Clip132877 => Path.Combine(DataDir, "soccertrack-v2", "mot", "clips", "132877.mp4");

    /// <summary>Null when the LGPL FFmpeg DLLs can be found, else the reason they cannot.</summary>
    public static string? FfmpegMissingReason()
    {
        string root;
        try
        {
            root = MediaPaths.ResolveFfmpegSearchRoot(
                Environment.GetEnvironmentVariable("SPTB_FFMPEG_DIR"),
                Environment.GetEnvironmentVariable("SPTB_DATA_DIR"));
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }

        return Directory.Exists(root) && Directory.EnumerateFiles(root, "avutil-*.dll", SearchOption.AllDirectories).Any()
            ? null
            : $"LGPL FFmpeg DLLs not found under {root} (see docs/licenses.md, FFmpeg LGPL Shared DLLs)";
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SPTRACKBALL.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate SPTRACKBALL.slnx from the test base directory.");
    }
}

/// <summary>
/// A fact that needs the LGPL FFmpeg DLLs and the named files under %SPTB_DATA_DIR%. When any is missing the
/// test is reported as Skipped with the reason (never as passed).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class MediaFactAttribute : FactAttribute
{
    public MediaFactAttribute(params string[] dataFiles)
    {
        DataFiles = dataFiles;
        Skip = MissingReason(dataFiles);
    }

    public IReadOnlyList<string> DataFiles { get; }

    /// <summary>
    /// Marks a test that takes minutes (whole-file decode, 45-minute open). It runs only when
    /// SPTB_MEDIA_SLOW_TESTS=1, otherwise it is reported as Skipped with that reason.
    /// </summary>
    public bool Slow
    {
        get => _slow;
        set
        {
            _slow = value;
            if (value && Skip is null && Environment.GetEnvironmentVariable("SPTB_MEDIA_SLOW_TESTS") != "1")
            {
                Skip = "Slow test (minutes): set SPTB_MEDIA_SLOW_TESTS=1 to run it.";
            }
        }
    }

    private bool _slow;

    internal static string? MissingReason(IEnumerable<string> dataFiles)
    {
        var ffmpeg = TestPaths.FfmpegMissingReason();
        if (ffmpeg is not null)
        {
            return ffmpeg;
        }

        foreach (var relative in dataFiles)
        {
            var path = Path.Combine(TestPaths.DataDir, relative);
            if (!File.Exists(path))
            {
                return $"Test file missing: {path} (make fixtures with scripts/make-frame-fixtures.ps1)";
            }
        }

        return null;
    }
}

/// <summary>Theory version of <see cref="MediaFactAttribute"/>; every data row needs the same files.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class MediaTheoryAttribute : TheoryAttribute
{
    public MediaTheoryAttribute(params string[] dataFiles)
    {
        DataFiles = dataFiles;
        Skip = MediaFactAttribute.MissingReason(dataFiles);
    }

    public IReadOnlyList<string> DataFiles { get; }
}

/// <summary>
/// Reads the 16-bit frame-number barcode drawn by scripts/make-frame-fixtures.ps1.
/// Copied from spikes/T04/SpikeCommon/BarcodeDecoder.cs (T04, SPTRACKBALL) without the WPF parts.
/// Layout in 1920x1080 space: black strip (0,0,704,80); white anchors centred at (16,40) and (684,40);
/// bit b (LSB left) centred at (48 + 40b, 40). Other sizes are scaled by min(w/1920, h/1080), centred.
/// </summary>
internal static class Barcode
{
    public static int Read(ReadOnlySpan<byte> bgra, int stride, int width, int height)
    {
        return TryRead(bgra, stride, width, height, out var value) ? value : -1;
    }

    public static bool TryRead(ReadOnlySpan<byte> bgra, int stride, int width, int height, out int value)
    {
        value = -1;
        if (width < 320 || height < 180 || bgra.Length < stride * height)
        {
            return false;
        }

        double scale = Math.Min(width / 1920.0, height / 1080.0);
        double offX = (width - (1920 * scale)) / 2.0;
        double offY = (height - (1080 * scale)) / 2.0;

        double left = Luma(bgra, stride, width, height, offX + (16 * scale), offY + (40 * scale));
        double right = Luma(bgra, stride, width, height, offX + (684 * scale), offY + (40 * scale));
        double black = Luma(bgra, stride, width, height, offX + (320 * scale), offY + (6 * scale));
        if (left < 140.0 || right < 140.0 || black > 90.0)
        {
            return false;
        }

        int result = 0;
        for (int b = 0; b < 16; b++)
        {
            if (Luma(bgra, stride, width, height, offX + ((48 + (b * 40)) * scale), offY + (40 * scale)) > 128.0)
            {
                result |= 1 << b;
            }
        }

        value = result;
        return true;
    }

    private static double Luma(ReadOnlySpan<byte> bgra, int stride, int width, int height, double cx, double cy)
    {
        int x0 = Math.Clamp((int)Math.Round(cx) - 1, 0, width - 1);
        int x1 = Math.Clamp((int)Math.Round(cx) + 1, 0, width - 1);
        int y0 = Math.Clamp((int)Math.Round(cy) - 1, 0, height - 1);
        int y1 = Math.Clamp((int)Math.Round(cy) + 1, 0, height - 1);
        double sum = 0;
        int count = 0;
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int off = (y * stride) + (x * 4);
                sum += (0.299 * bgra[off + 2]) + (0.587 * bgra[off + 1]) + (0.114 * bgra[off]);
                count++;
            }
        }

        return sum / count;
    }
}
