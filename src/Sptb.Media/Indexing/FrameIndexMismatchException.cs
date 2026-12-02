namespace Sptb.Media.Indexing;

/// <summary>
/// The decoded frames do not match the frame index (a decoded PTS is not in the index, a frame was skipped, or the
/// decoder ended early), or the file cannot be numbered exactly. Frame numbers would be wrong, so the operation stops.
/// </summary>
public sealed class FrameIndexMismatchException : Exception
{
    /// <summary>Creates the exception.</summary>
    public FrameIndexMismatchException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public FrameIndexMismatchException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public FrameIndexMismatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
