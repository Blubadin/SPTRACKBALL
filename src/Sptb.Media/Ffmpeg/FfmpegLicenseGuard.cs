namespace Sptb.Media.Ffmpeg;

/// <summary>
/// Refuses FFmpeg builds that SPTRACKBALL may not ship (AGENTS.md rule 8, F-06): anything configured with
/// --enable-gpl or --enable-nonfree, or whose license string is not LGPL.
/// </summary>
internal static class FfmpegLicenseGuard
{
    internal static void EnsureRedistributable(string library, string configuration, string license)
    {
        ArgumentNullException.ThrowIfNull(library);
        configuration ??= string.Empty;
        license ??= string.Empty;

        if (configuration.Contains("--enable-gpl", StringComparison.OrdinalIgnoreCase))
        {
            throw new FfmpegLicenseException($"FFmpeg {library} was built with --enable-gpl; only LGPL builds may be loaded.");
        }

        if (configuration.Contains("--enable-nonfree", StringComparison.OrdinalIgnoreCase))
        {
            throw new FfmpegLicenseException($"FFmpeg {library} was built with --enable-nonfree and cannot be redistributed.");
        }

        if (!license.TrimStart().StartsWith("LGPL", StringComparison.Ordinal))
        {
            throw new FfmpegLicenseException($"FFmpeg {library} reports license '{license}'; only LGPL builds may be loaded.");
        }
    }
}

/// <summary>The FFmpeg DLLs found are not an LGPL build (GPL or nonfree) and were refused.</summary>
public sealed class FfmpegLicenseException : Exception
{
    /// <summary>Creates the exception.</summary>
    public FfmpegLicenseException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public FfmpegLicenseException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public FfmpegLicenseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
