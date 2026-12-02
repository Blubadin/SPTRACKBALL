using System.Globalization;
using Sptb.Media.Playback;

namespace Sptb.Desktop.Video;

/// <summary>Time shown to people, computed from the frame index (MASTER §3 invariant 2). Not CFR or not computable = UNKNOWN (null); never guessed.</summary>
public static class Timecode
{
    /// <summary>Start time of <paramref name="frame"/> for a CFR video, or null when unknown.</summary>
    public static TimeSpan? FrameTime(long frame, VideoInfo? info)
    {
        if (info is null || frame < 0 || !info.IsConstantFrameRate || info.FrameRateNumerator <= 0 || info.FrameRateDenominator <= 0)
        {
            return null;
        }

        // ticks = frame × den / num seconds × 10^7, exact in 128-bit integers and truncated (a frame starts at its own time, never the next one's).
        var ticks = (Int128)frame * info.FrameRateDenominator * TimeSpan.TicksPerSecond / info.FrameRateNumerator;
        return ticks > TimeSpan.MaxValue.Ticks ? null : TimeSpan.FromTicks((long)ticks);
    }

    /// <summary>Formats a time as <c>hh:mm:ss.fff</c> (hours may exceed 23; milliseconds are truncated, not rounded).</summary>
    public static string Format(TimeSpan time)
    {
        var hours = (long)Math.Floor(time.TotalHours);
        return string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}");
    }
}
