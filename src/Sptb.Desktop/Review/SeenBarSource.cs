using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Review;

/// <summary>What the "seen" bars read (T39; abstraction for testing). Points are only ever read one range of frames at a time.</summary>
internal interface ISeenBarSource
{
    /// <summary>Tracks of the video that are not deleted.</summary>
    IReadOnlyList<Track> ListTracks(VideoId videoId);

    /// <summary>First and last frame of every track of the video.</summary>
    IReadOnlyDictionary<Guid, TrackSpanInfo> ListTrackSpans(VideoId videoId);

    /// <summary>Points of every track in the frames <paramref name="startFrame"/>..<paramref name="endFrame"/> (both included), ordered by frame.</summary>
    IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame);
}

internal sealed class ProjectStoreSeenBarSource(ProjectStore store) : ISeenBarSource
{
    public IReadOnlyList<Track> ListTracks(VideoId videoId) => store.ListTracks(videoId);

    public IReadOnlyDictionary<Guid, TrackSpanInfo> ListTrackSpans(VideoId videoId) => store.ListTrackSpans(videoId);

    public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame) => store.ListTrackPointsInRange(videoId, startFrame, endFrame);
}
