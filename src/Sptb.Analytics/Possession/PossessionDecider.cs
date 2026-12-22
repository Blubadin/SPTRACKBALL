using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>Frame thresholds of one video.</summary>
internal readonly record struct PossessionThresholds(long MinHold, long MaxGap, long MaxCarry, long ResetAfter);

/// <summary>Decides who holds the ball in one segment from the evidence of its frames. A segment starts with no holder.</summary>
internal static class PossessionDecider
{
    private struct Holder
    {
        internal int Team;
        internal int LastEvidence;
    }

    /// <summary>Returns the changes of holder; their ChangeFrame is filled from the final states.</summary>
    internal static List<PossessionChange> Decide(
        PossessionPart part,
        int from,
        int to,
        int segment,
        Guid[] teams,
        sbyte[] evidence,
        PossessionNearest nearest,
        IReadOnlyList<BallReading> ball,
        PossessionThresholds t)
    {
        var found = new List<(int From, int To, int Last, int First)>();
        var last = new Holder { Team = -1, LastEvidence = -1 }; // the last holder of the segment, remembered even after it is forgotten
        var forgot = false;
        var blockStart = from;
        var i = from;
        while (i <= to)
        {
            if (part.State[i] != PossessionState.Unknown)
            {
                i++;
                continue;
            }

            var end = i;
            while (end < to && part.State[end + 1] == PossessionState.Unknown) end++;
            if (end - i + 1 > t.ResetAfter)
            {
                if (i > blockStart) Block(blockStart, i - 1);
                forgot = true;
                blockStart = end + 1;
            }

            i = end + 1;
        }

        if (blockStart <= to) Block(blockStart, to);

        var changes = new List<PossessionChange>(found.Count);
        foreach (var (fromTeam, toTeam, lastEvidence, first) in found)
        {
            var frame = part.Start + first;
            changes.Add(new PossessionChange
            {
                Period = part.Period,
                Segment = segment,
                Video = part.Video,
                From = teams[fromTeam],
                To = teams[toTeam],
                LastEvidenceFrame = part.Start + lastEvidence,
                NewTeamFrame = frame,
                ChangeFrame = part.State[first - 1] == PossessionState.Unknown ? Known.Unknown<long>(UnknownReason.NotObserved) : Known.Of(frame),
            });
        }

        return changes;

        void Block(int a, int b)
        {
            var confirmed = ConfirmedStarts(a, b);
            var owner = -1;
            var ownerLast = -1;
            var firstOwned = b + 1;
            for (var f = a; f <= b; f++)
            {
                var team = evidence[f];
                if (team < 0) continue;
                if (team == owner)
                {
                    Carry(ownerLast + 1, f - 1, owner);
                }
                else if (confirmed.Contains(f))
                {
                    if (owner >= 0) Carry(ownerLast + 1, f - 1, owner);
                    else firstOwned = f;
                    if (last.Team >= 0 && last.Team != team) found.Add((last.Team, team, last.LastEvidence, f));
                    owner = team;
                }
                else
                {
                    continue; // a short touch: part of the gap
                }

                Hold(f, owner, PossessionPart.Direct);
                part.Track[f] = nearest.Track[owner][f];
                if (ball[f].IsInterpolated || nearest.IsInterpolated[owner][f]) part.Flags[f] |= PossessionPart.Interpolated;
                ownerLast = f;
                last.Team = owner;
                last.LastEvidence = f;
            }

            if (owner >= 0) Carry(ownerLast + 1, b, owner);
            if (!forgot) return;
            for (var f = a; f < firstOwned; f++)
            {
                if (part.State[f] != PossessionState.Unknown) part.SetUnknown(f, UnknownReason.Ambiguous, PossessionUnknownCause.NoHolderAfterUnknown);
            }
        }

        // the first frame of every run with enough evidence
        HashSet<int> ConfirmedStarts(int a, int b)
        {
            var starts = new HashSet<int>();
            int team = -1, first = 0, previous = 0;
            long count = 0;
            for (var f = a; f <= b; f++)
            {
                if (evidence[f] < 0) continue;
                if (evidence[f] != team || f - previous - 1 > t.MaxGap)
                {
                    team = evidence[f];
                    first = f;
                    count = 0;
                }

                previous = f;
                if (++count == t.MinHold) starts.Add(first);
            }

            return starts;
        }

        void Carry(int a, int b, int owner)
        {
            if (b - a + 1 > t.MaxCarry) return;
            for (var f = a; f <= b; f++)
            {
                if (part.State[f] != PossessionState.Unknown) Hold(f, owner, PossessionPart.Carried);
            }
        }

        void Hold(int f, int team, byte how)
        {
            part.State[f] = PossessionState.Held;
            part.Team[f] = (sbyte)team;
            part.Flags[f] |= how;
        }
    }
}
