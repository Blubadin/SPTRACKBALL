namespace Sptb.Media;

/// <summary>
/// Absolute data locations (AGENTS.md rule 9, decision F-21). Worktrees do not contain the ignored
/// data folder, so nothing here is ever relative to the working directory.
/// </summary>
public static class MediaPaths
{
    /// <summary>Data folder used when SPTB_DATA_DIR is not set.</summary>
    public const string DefaultDataDir = @"C:\SPTRACKBALL\data";

    /// <summary>The data folder: %SPTB_DATA_DIR% or <see cref="DefaultDataDir"/>.</summary>
    public static string DataDir => ResolveDataDir(Environment.GetEnvironmentVariable("SPTB_DATA_DIR"));

    /// <summary>Folder of cached frame indexes: %SPTB_DATA_DIR%\cache\index.</summary>
    public static string IndexCacheDir => ResolveIndexCacheDir(Environment.GetEnvironmentVariable("SPTB_DATA_DIR"));

    /// <summary>Folder searched for the LGPL FFmpeg DLLs: %SPTB_FFMPEG_DIR%, else %SPTB_DATA_DIR%\tools\ffmpeg-lgpl.</summary>
    public static string FfmpegSearchRoot => ResolveFfmpegSearchRoot(
        Environment.GetEnvironmentVariable("SPTB_FFMPEG_DIR"),
        Environment.GetEnvironmentVariable("SPTB_DATA_DIR"));

    internal static string ResolveDataDir(string? sptbDataDir)
    {
        return string.IsNullOrWhiteSpace(sptbDataDir) ? DefaultDataDir : RequireAbsolute(sptbDataDir.Trim(), "SPTB_DATA_DIR");
    }

    internal static string ResolveFfmpegSearchRoot(string? sptbFfmpegDir, string? sptbDataDir)
    {
        if (!string.IsNullOrWhiteSpace(sptbFfmpegDir))
        {
            return RequireAbsolute(sptbFfmpegDir.Trim(), "SPTB_FFMPEG_DIR");
        }

        return Path.Combine(ResolveDataDir(sptbDataDir), "tools", "ffmpeg-lgpl");
    }

    internal static string ResolveIndexCacheDir(string? sptbDataDir)
    {
        return Path.Combine(ResolveDataDir(sptbDataDir), "cache", "index");
    }

    private static string RequireAbsolute(string path, string variable)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException($"{variable} must be an absolute path, got '{path}'.", nameof(path));
        }

        return path;
    }
}
