namespace Sptb.Media.Playback;

/// <summary>
/// A full SHA-256 of the open file differs from the videoId reported at open (reused from the file fingerprint).
/// The reused id is wrong: do not bind it or import CV results with it; re-open the file.
/// </summary>
public sealed class VideoIdMismatchException : Exception
{
    /// <summary>Creates the exception.</summary>
    public VideoIdMismatchException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public VideoIdMismatchException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public VideoIdMismatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception with both ids.</summary>
    public VideoIdMismatchException(string reportedVideoId, string actualVideoId)
        : base($"The file hashes to {actualVideoId}, not to the reused videoId {reportedVideoId}.")
    {
        ReportedVideoId = reportedVideoId;
        ActualVideoId = actualVideoId;
    }

    /// <summary>The videoId reported by OpenAsync (reused from the fingerprint).</summary>
    public string ReportedVideoId { get; } = string.Empty;

    /// <summary>SHA-256 of the file bytes now.</summary>
    public string ActualVideoId { get; } = string.Empty;
}
