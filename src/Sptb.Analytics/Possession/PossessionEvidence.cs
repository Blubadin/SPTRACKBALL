using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>What the ball says in one frame. <see cref="Reason"/> is set only when the ball cannot be used.</summary>
internal readonly record struct BallReading(PitchPoint At, bool IsInterpolated, UnknownReason Reason, PossessionUnknownCause Cause)
{
    internal bool Usable => Reason == default;
}

/// <summary>The evidence of every frame of one segment, taken on its own (no decision about the holder yet).</summary>
internal static class PossessionEvidence
{
    internal const double Tolerance = 1e-9;

    internal static BallReading Read(BallPoint? row, int rows, PossessionOptions options)
    {
        static BallReading No(UnknownReason reason, PossessionUnknownCause cause) => new(default, false, reason, cause);

        if (row is null) return No(UnknownReason.NotObserved, PossessionUnknownCause.BallNoRow);
        if (rows > 1) return No(UnknownReason.Ambiguous, PossessionUnknownCause.BallDuplicate);
        var interpolated = row.Source == Source.Interpolated;
        if (interpolated && !options.UseInterpolatedBall) return No(UnknownReason.NotObserved, PossessionUnknownCause.BallInterpolatedNotUsed);
        if (!row.State.TryGetValue(out var state)) return No(row.State.Reason!.Value, PossessionUnknownCause.BallNotDetected);
        if (state != BallState.Visible) return No(UnknownReason.NotObserved, PossessionUnknownCause.BallNotVisible);
        if (!row.Pitch.TryGetValue(out var at)) return No(row.Pitch.Reason!.Value, PossessionUnknownCause.BallNoPitch);
        if (!double.IsFinite(at.X) || !double.IsFinite(at.Y)) return No(UnknownReason.Ambiguous, PossessionUnknownCause.BallNotFinite);
        return new BallReading(at, interpolated, default, default);
    }

    /// <summary>
    /// Writes each frame of the segment as Unknown, Loose or Contested; a frame that is evidence for a team gets that team in <paramref name="evidence"/>
    /// (and Loose as its state until the decision says otherwise).
    /// </summary>
    internal static void Collect(
        PossessionPart part,
        int from,
        int to,
        PossessionNearest nearest,
        IReadOnlyList<BallReading> ball,
        (UnknownReason Reason, PossessionUnknownCause Cause)? blocked,
        long maxGap,
        long resetAfter,
        PossessionOptions options,
        sbyte[] evidence)
    {
        var lastTeam = -1;
        var lastFrame = 0;
        var broken = false;
        long unknownRun = 0;
        for (var i = from; i <= to; i++)
        {
            var state = One(i, out var team);
            if (state == PossessionState.Unknown)
            {
                unknownRun++;
                if (unknownRun > resetAfter) broken = true;
                continue;
            }

            unknownRun = 0;
            part.State[i] = state == PossessionState.Held ? PossessionState.Loose : state;
            if (state == PossessionState.Loose) broken = true;
            if (state != PossessionState.Held) continue;
            evidence[i] = (sbyte)team;
            lastTeam = team;
            lastFrame = i;
            broken = false;
        }

        PossessionState One(int i, out int team)
        {
            team = -1;
            if (blocked is { } why) return Unknown(i, why.Reason, why.Cause);
            var reading = ball[i];
            if (!reading.Usable) return Unknown(i, reading.Reason, reading.Cause);
            switch (nearest.Problem[i])
            {
                case PossessionNearest.DuplicatePoint: return Unknown(i, UnknownReason.Ambiguous, PossessionUnknownCause.PersonDuplicatePoint);
                case PossessionNearest.PositionUnusable: return Unknown(i, UnknownReason.Ambiguous, PossessionUnknownCause.PersonPositionUnusable);
                case PossessionNearest.InterpolatedNotUsed: return Unknown(i, UnknownReason.Ambiguous, PossessionUnknownCause.PersonInterpolatedNotUsed);
            }

            var home = nearest.Distance[0][i];
            var away = nearest.Distance[1][i];
            var other = nearest.Distance[2][i];
            var d = Math.Min(home, away);
            if (other <= d + Tolerance && other <= options.KeepRadiusMetres + Tolerance)
            {
                return Unknown(i, UnknownReason.Ambiguous, PossessionUnknownCause.UnidentifiedPersonNearBall);
            }

            if (double.IsPositiveInfinity(d)) return Unknown(i, UnknownReason.NotObserved, PossessionUnknownCause.NoPersonPosition);

            var holdsOn = lastTeam >= 0 && !broken && i - lastFrame - 1 <= maxGap;
            var side = home < away ? 0 : 1;
            if (Math.Abs(home - away) <= Tolerance) side = holdsOn ? lastTeam : 0; // equal distances are contested below, whichever is taken
            var radius = holdsOn && side == lastTeam ? options.KeepRadiusMetres : options.AcquireRadiusMetres;
            if (d > radius + Tolerance) return PossessionState.Loose;
            if (other <= d + options.ContestMarginMetres + Tolerance)
            {
                return Unknown(i, UnknownReason.Ambiguous, PossessionUnknownCause.UnidentifiedPersonNearBall);
            }

            if (nearest.Distance[1 - side][i] <= d + options.ContestMarginMetres + Tolerance) return PossessionState.Contested;
            team = side;
            return PossessionState.Held;
        }

        PossessionState Unknown(int i, UnknownReason reason, PossessionUnknownCause cause)
        {
            part.SetUnknown(i, reason, cause);
            return PossessionState.Unknown;
        }
    }
}
