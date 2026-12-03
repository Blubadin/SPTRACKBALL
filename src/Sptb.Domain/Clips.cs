using System.Globalization;
using System.Text;

namespace Sptb.Domain;

/// <summary>
/// What clip maths needs to know about a video: the frame count of the frame index and the frame rate as a fraction (<c>Num/Den</c> frames per second,
/// for example 30000/1001). The rate is kept rational on purpose: 29.97 as a double would round clip edges the wrong way (spec tagging-and-gamepad §6).
/// </summary>
public readonly record struct ClipVideoTiming
{
    /// <summary>Creates the timing; the frame count and both parts of the rate must be positive.</summary>
    public ClipVideoTiming(long frameCount, int frameRateNum, int frameRateDen)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRateNum);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRateDen);
        FrameCount = frameCount;
        FrameRateNum = frameRateNum;
        FrameRateDen = frameRateDen;
    }

    /// <summary>Frames in the frame index; the last valid <see cref="FrameIndex"/> is <c>FrameCount - 1</c>. Zero only for a default value, which the planner refuses.</summary>
    public long FrameCount { get; }

    /// <summary>Frame rate numerator.</summary>
    public int FrameRateNum { get; }

    /// <summary>Frame rate denominator.</summary>
    public int FrameRateDen { get; }

    /// <summary>The timing of a bound video.</summary>
    public static ClipVideoTiming From(Video video)
    {
        ArgumentNullException.ThrowIfNull(video);
        return new ClipVideoTiming(video.FrameCount, video.FrameRateNum, video.FrameRateDen);
    }
}

/// <summary>The frames a clip covers, with how it got there.</summary>
/// <param name="Span">First and last frame of the clip, inside <c>[0, FrameCount - 1]</c>.</param>
/// <param name="LeadFrames">Frames the lead added before the event (before cutting at the video start).</param>
/// <param name="LagFrames">Frames the lag added after the event (before cutting at the video end).</param>
/// <param name="StartClamped">True when the clip would have started before frame 0 and was cut there.</param>
/// <param name="EndClamped">True when the clip would have ended after the last frame and was cut there.</param>
public sealed record ClipRange(FrameSpan Span, long LeadFrames, long LagFrames, bool StartClamped, bool EndClamped);

/// <summary>
/// Clip maths (T11a, spec tagging-and-gamepad §6): an Event's <see cref="FrameSpan"/> widened by lead/lag milliseconds, rounded OUT to whole frames
/// with exact integer arithmetic, cut to the video. The stored <c>Span</c> of an Event is never changed; the clip range is computed when it is used.
/// Pure C#, no UI.
/// </summary>
public static class ClipPlanner
{
    /// <summary>The longest part of a button code that goes into a clip file name.</summary>
    public const int MaxCodeLengthInFileName = 40;

    private static readonly char[] ForbiddenInFileName = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>
    /// Whole frames that cover <paramref name="milliseconds"/> at <c>num/den</c> frames per second, rounded UP: <c>ceil(ms * num / (den * 1000))</c> in
    /// exact integer arithmetic (an exact multiple stays exact: 100 ms at 60 fps is 6 frames, never 7).
    /// </summary>
    public static long MillisecondsToFramesRoundedUp(long milliseconds, int frameRateNum, int frameRateDen)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(milliseconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRateNum);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRateDen);
        Int128 numerator = (Int128)milliseconds * frameRateNum;
        Int128 denominator = (Int128)frameRateDen * 1000;
        var frames = (numerator + denominator - 1) / denominator;
        return frames > long.MaxValue ? long.MaxValue : (long)frames;
    }

    /// <summary>
    /// The clip of an event: <paramref name="eventSpan"/> widened by <paramref name="leadMs"/> before and <paramref name="lagMs"/> after (each rounded
    /// up to whole frames) and cut to <c>[0, FrameCount - 1]</c>. Throws <see cref="ArgumentOutOfRangeException"/> for a negative lead/lag, a default
    /// <paramref name="timing"/>, or an event that starts after the last frame (it is not inside this video, so it has no clip).
    /// </summary>
    public static ClipRange Plan(FrameSpan eventSpan, int leadMs, int lagMs, ClipVideoTiming timing)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(leadMs);
        ArgumentOutOfRangeException.ThrowIfNegative(lagMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timing.FrameCount, nameof(timing));
        var last = timing.FrameCount - 1;
        if (eventSpan.Start > last) throw new ArgumentOutOfRangeException(nameof(eventSpan), "The event starts after the last frame of the video, so it has no clip.");

        var lead = MillisecondsToFramesRoundedUp(leadMs, timing.FrameRateNum, timing.FrameRateDen);
        var lag = MillisecondsToFramesRoundedUp(lagMs, timing.FrameRateNum, timing.FrameRateDen);
        var wantedStart = eventSpan.Start - lead; // lead is capped at long.MaxValue and Start >= 0, so this cannot overflow
        var wantedEnd = lag > long.MaxValue - eventSpan.End ? long.MaxValue : eventSpan.End + lag;
        var start = Math.Max(0, wantedStart);
        var end = Math.Min(last, wantedEnd);
        return new ClipRange(new FrameSpan(start, end), lead, lag, wantedStart < 0, wantedEnd > last);
    }

    /// <summary>Like <see cref="Plan"/> but returns false instead of throwing when the event is not inside the video.</summary>
    public static bool TryPlan(FrameSpan eventSpan, int leadMs, int lagMs, ClipVideoTiming timing, out ClipRange? range)
    {
        range = null;
        if (eventSpan.Start >= timing.FrameCount) return false;
        range = Plan(eventSpan, leadMs, lagMs, timing);
        return true;
    }

    /// <summary>Whole seconds from the start of the video to <paramref name="frame"/> (rounded down), from the exact rational rate.</summary>
    public static long WholeSecondsAt(long frame, ClipVideoTiming timing)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timing.FrameCount, nameof(timing));
        return (long)((Int128)frame * timing.FrameRateDen / timing.FrameRateNum);
    }

    /// <summary>
    /// File name of a clip: <c>&lt;sequence&gt;_&lt;code&gt;_&lt;minutes&gt;-&lt;seconds&gt;.mp4</c>, where the time is that of the event's
    /// <paramref name="eventFrame"/> in the video. <paramref name="sequence"/> counts from 1 (at least 3 digits, so names sort in order up to 999
    /// clips); minutes have at least 2 digits and may pass 99. Characters Windows forbids in file names are replaced with an underscore, and a long code is shortened.
    /// </summary>
    public static string FileName(int sequence, string code, long eventFrame, ClipVideoTiming timing)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        ArgumentNullException.ThrowIfNull(code);
        var seconds = WholeSecondsAt(eventFrame, timing);
        return string.Create(CultureInfo.InvariantCulture, $"{sequence:D3}_{SafeCode(code)}_{seconds / 60:D2}-{seconds % 60:D2}.mp4");
    }

    private static string SafeCode(string code)
    {
        var builder = new StringBuilder(Math.Min(code.Length, MaxCodeLengthInFileName));
        var trimmed = code.Trim();
        for (var i = 0; i < trimmed.Length && builder.Length < MaxCodeLengthInFileName; i++)
        {
            var ch = trimmed[i];
            if (char.IsHighSurrogate(ch) && i + 1 < trimmed.Length && char.IsLowSurrogate(trimmed[i + 1]))
            {
                // A surrogate pair is one character: keep both halves or neither (never cut it in the middle).
                if (builder.Length + 2 > MaxCodeLengthInFileName) break;
                builder.Append(ch).Append(trimmed[i + 1]);
                i++;
                continue;
            }

            // Control and format characters (for example U+202E, right-to-left override) and lone surrogates are replaced like the characters Windows forbids.
            var bad = char.IsControl(ch) || char.IsSurrogate(ch) || char.GetUnicodeCategory(ch) == UnicodeCategory.Format || Array.IndexOf(ForbiddenInFileName, ch) >= 0;
            builder.Append(bad ? '_' : ch);
        }

        // Nothing usable (empty, or only dots/spaces) would make a confusing name.
        var text = builder.ToString().TrimEnd('.', ' ');
        return text.Length == 0 ? "event" : text;
    }
}
