using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>One stretch of one half in one video, with one entry per frame in every array.</summary>
internal sealed class PossessionPart
{
    internal const long MaxFrames = 50_000_000;

    internal const byte Direct = 1;
    internal const byte Carried = 2;
    internal const byte Interpolated = 4;
    internal const byte BallUsable = 8;
    internal const byte BallInterpolated = 16;

    internal PossessionPart(int period, VideoId video, long start, long end)
    {
        if (end - start >= MaxFrames) throw new ArgumentException($"A period of more than {MaxFrames} frames is not accepted.");
        Period = period;
        Video = video;
        Start = start;
        End = end;
        Length = (int)(end - start + 1);
        State = new PossessionState[Length];
        Team = new sbyte[Length];
        Reason = new UnknownReason[Length];
        Cause = new PossessionUnknownCause[Length];
        Flags = new byte[Length];
        Track = new Guid[Length];
        Segment = new int[Length];
        Array.Fill(State, PossessionState.OutOfPlay);
        Array.Fill(Team, (sbyte)-1);
        Array.Fill(Segment, -1);
    }

    internal int Period { get; }

    internal VideoId Video { get; }

    internal long Start { get; }

    internal long End { get; }

    internal int Length { get; }

    internal bool HasSpans { get; set; }

    internal PossessionState[] State { get; }

    /// <summary>0 = home, 1 = away, -1 = none (holder of a Held frame).</summary>
    internal sbyte[] Team { get; }

    internal UnknownReason[] Reason { get; }

    internal PossessionUnknownCause[] Cause { get; }

    internal byte[] Flags { get; }

    /// <summary>Track of the evidence, on Direct frames.</summary>
    internal Guid[] Track { get; }

    internal int[] Segment { get; }

    internal void SetUnknown(int i, UnknownReason reason, PossessionUnknownCause cause)
    {
        State[i] = PossessionState.Unknown;
        Reason[i] = reason;
        Cause[i] = cause;
    }
}
