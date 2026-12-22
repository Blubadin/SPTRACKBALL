using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>Turns track points into coverage segments (T39). Frames without a point inside the life are missing or unknown, never seen.</summary>
public static class TrackCoverageBuilder
{
    /// <summary>The coverage of one track.</summary>
    /// <param name="points">Points of that one track, in any order. Points outside the range are ignored.</param>
    /// <param name="rangeStart">First frame of the range.</param>
    /// <param name="rangeEnd">Last frame of the range.</param>
    /// <param name="life">First and last frame of the whole track when known; a point of the range outside it extends it.</param>
    /// <returns>The coverage.</returns>
    public static TrackCoverage Build(IEnumerable<TrackPoint> points, long rangeStart, long rangeEnd, FrameSpan? life) =>
        throw new NotImplementedException();

    /// <summary>The coverage of many tracks in one pass.</summary>
    /// <param name="points">Points of any number of tracks, in frame order.</param>
    /// <param name="rangeStart">First frame of the range.</param>
    /// <param name="rangeEnd">Last frame of the range.</param>
    /// <param name="lives">The life of each track by id.</param>
    /// <returns>One coverage for every track that has a life or a point in the range.</returns>
    public static IReadOnlyDictionary<Guid, TrackCoverage> BuildAll(IEnumerable<TrackPoint> points, long rangeStart, long rangeEnd, IReadOnlyDictionary<Guid, FrameSpan> lives) =>
        throw new NotImplementedException();
}
