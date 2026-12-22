namespace Sptb.Analytics.Tracking;

/// <summary>Maps a place on a bar of a given width to a frame of the range and back (T39).</summary>
public static class TrackCoverageMap
{
    /// <summary>The frame at <paramref name="x"/>, clamped to the range; a width that is not a positive number gives the first frame.</summary>
    /// <param name="rangeStart">First frame of the bar.</param>
    /// <param name="rangeEnd">Last frame of the bar.</param>
    /// <param name="x">Place on the bar.</param>
    /// <param name="width">Width of the bar.</param>
    /// <returns>The frame.</returns>
    public static long FrameAt(long rangeStart, long rangeEnd, double x, double width)
    {
        if (!double.IsFinite(width) || width <= 0 || double.IsNaN(x) || rangeEnd <= rangeStart) return rangeStart;
        var frames = rangeEnd - rangeStart + 1;
        return rangeStart + (long)Math.Clamp(Math.Floor(x / width * frames), 0, frames - 1);
    }

    /// <summary>The place of the middle of <paramref name="frame"/>, clamped to the range; 0 for a width that is not a positive number.</summary>
    /// <param name="rangeStart">First frame of the bar.</param>
    /// <param name="rangeEnd">Last frame of the bar.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="width">Width of the bar.</param>
    /// <returns>The place.</returns>
    public static double XOf(long rangeStart, long rangeEnd, long frame, double width)
    {
        if (!double.IsFinite(width) || width <= 0 || rangeEnd < rangeStart) return 0;
        var frames = rangeEnd - rangeStart + 1;
        return (Math.Clamp(frame, rangeStart, rangeEnd) - rangeStart + 0.5) * width / frames;
    }
}
