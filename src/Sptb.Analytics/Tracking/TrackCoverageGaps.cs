namespace Sptb.Analytics.Tracking;

/// <summary>Where the next and the previous gap (run of missing frames) begin (T39).</summary>
public static class TrackCoverageGaps
{
    /// <summary>The first frame of the first gap that begins after <paramref name="frame"/>, or null.</summary>
    /// <param name="coverage">The coverage searched.</param>
    /// <param name="frame">The frame to search from.</param>
    /// <returns>The frame, or null.</returns>
    public static long? NextGapStart(TrackCoverage coverage, long frame) => throw new NotImplementedException();

    /// <summary>
    /// The first frame of the last gap that begins before <paramref name="frame"/>, or null. A gap that begins exactly at the start of the range while the track began earlier is not returned: its true start is
    /// not known from this range, and the caller reads the range before it with an overlap of one frame.
    /// </summary>
    /// <param name="coverage">The coverage searched.</param>
    /// <param name="frame">The frame to search from.</param>
    /// <returns>The frame, or null.</returns>
    public static long? PreviousGapStart(TrackCoverage coverage, long frame) => throw new NotImplementedException();
}
