using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>
/// Compares a possession result with labelled spans. It reports agreement, not accuracy: a label can be wrong, and a label made by an AI is not a human label
/// (F-41), which is why the authors of the labels are listed. Pure, and independent of the order of its lists.
/// </summary>
public static class PossessionComparer
{
    private sealed record Change(int Segment, Guid From, Guid To, long Frame, VideoId Video);

    private sealed class Run(VideoId video, int period, long start, long end)
    {
        internal VideoId Video { get; } = video;

        internal int Period { get; } = period;

        internal long Start { get; } = start;

        internal long End { get; set; } = end;

        internal List<PossessionInterval> Intervals { get; } = [];

        internal byte[] Mask { get; set; } = [];
    }

    /// <summary>Turns tagged events into references. Only events of the named button codes, made by a person, of a known team and not deleted.</summary>
    /// <param name="events">Events.</param>
    /// <param name="matchId">Match.</param>
    /// <param name="codes">Button codes that mean "this team has the ball"; the caller must name them.</param>
    /// <returns>References and what was skipped.</returns>
    public static PossessionReferenceSet ReferencesFromEvents(IReadOnlyList<Event> events, Guid matchId, IReadOnlyCollection<string> codes)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (codes is null || codes.Count == 0) throw new ArgumentException("At least one button code is needed.", nameof(codes));
        var wanted = new HashSet<string>(codes, StringComparer.Ordinal);
        int code = 0, match = 0, deleted = 0, notHuman = 0, noTeam = 0;
        var references = new List<PossessionReference>();
        foreach (var e in events)
        {
            if (!wanted.Contains(e.Code)) code++;
            else if (e.MatchId != matchId) match++;
            else if (e.IsDeleted) deleted++;
            else if (e.Source != Source.Human) notHuman++;
            else if (!e.TeamId.TryGetValue(out var team)) noTeam++;
            else references.Add(new PossessionReference(e.VideoId, e.Span, team, e.CreatedBy));
        }

        return new PossessionReferenceSet
        {
            References =
            [
                .. references.OrderBy(r => r.VideoId.Hex, StringComparer.Ordinal).ThenBy(r => r.Span.Start).ThenBy(r => r.Span.End)
                    .ThenBy(r => r.TeamId).ThenBy(r => r.CreatedBy, StringComparer.Ordinal),
            ],
            SkippedOtherCode = code,
            SkippedOtherMatch = match,
            SkippedDeleted = deleted,
            SkippedNotHuman = notHuman,
            SkippedUnknownTeam = noTeam,
        };
    }

    /// <summary>Compares.</summary>
    /// <param name="result">The machine result.</param>
    /// <param name="references">Labelled spans.</param>
    /// <param name="options">Options.</param>
    /// <returns>The comparison.</returns>
    public static PossessionComparison Compare(PossessionResult result, IReadOnlyList<PossessionReference> references, PossessionCompareOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(references);
        var opt = options ?? new PossessionCompareOptions();
        if (opt.MatchWindowMs < 0) throw new ArgumentException("MatchWindowMs must not be negative.", nameof(options));
        Guid[] teams = result.HomeTeamId == result.AwayTeamId ? [result.HomeTeamId] : [result.HomeTeamId, result.AwayTeamId];
        var valid = references.Where(r => Array.IndexOf(teams, r.TeamId) >= 0).ToList();

        var runs = BuildRuns(result);
        foreach (var run in runs)
        {
            run.Mask = new byte[run.End - run.Start + 1];
            foreach (var r in valid)
            {
                if (r.VideoId != run.Video) continue;
                var bit = (byte)(1 << Array.IndexOf(teams, r.TeamId));
                var hi = Math.Min(run.End, r.Span.End);
                for (var f = Math.Max(run.Start, r.Span.Start); f <= hi; f++) run.Mask[f - run.Start] |= bit;
            }
        }

        var halfKnown = result.Periods.ToDictionary(p => p.Period, p => p.Summary.BallInPlayKnown);
        var table = new long[teams.Length, 6];
        long used = 0, inPlay = 0, agree = 0, answered = 0, conflicting = 0, covered = 0;
        var tagged = true;
        var labelled = new List<Change>();
        var uncertain = new List<Change>(); // placed at the first used frame of the new stretch
        foreach (var run in runs)
        {
            var segment = -1;
            var lastTeam = -1;
            foreach (var interval in run.Intervals)
            {
                for (var f = interval.Span.Start; f <= interval.Span.End; f++)
                {
                    if (interval.Segment != segment)
                    {
                        segment = interval.Segment;
                        lastTeam = -1;
                    }

                    var mask = run.Mask[f - run.Start];
                    if (mask == 0) continue;
                    covered++;
                    if (mask == 3)
                    {
                        conflicting++;
                        continue;
                    }

                    var team = mask == 1 ? 0 : 1;
                    used++;
                    tagged &= halfKnown[run.Period];
                    var cell = Cell(interval, teams[0]);
                    table[team, cell]++;
                    if (interval.State == PossessionState.OutOfPlay) continue;
                    inPlay++;
                    if (interval.State == PossessionState.Held)
                    {
                        answered++;
                        if (interval.Team.Value == teams[team]) agree++;
                    }

                    if (lastTeam >= 0 && lastTeam != team)
                    {
                        var change = new Change(segment, teams[lastTeam], teams[team], f, run.Video);
                        if (f > run.Start && run.Mask[f - 1 - run.Start] == 3) uncertain.Add(change);
                        else labelled.Add(change);
                    }

                    lastTeam = team;
                }
            }
        }

        Known<double> Ratio(long part, long whole) => whole == 0 ? Known.Unknown<double>(UnknownReason.NotObserved) : Known.Of((double)part / whole);
        var notTagged = Known.Unknown<double>(UnknownReason.NotTagged);
        var rows = new List<PossessionComparisonRow>(teams.Length);
        for (var t = 0; t < teams.Length; t++)
        {
            rows.Add(new PossessionComparisonRow
            {
                ReferenceTeam = teams[t],
                HeldHome = table[t, 0],
                HeldAway = table[t, 1],
                Loose = table[t, 2],
                Contested = table[t, 3],
                Unknown = table[t, 4],
                OutOfPlay = table[t, 5],
            });
        }

        return new PossessionComparison
        {
            AgreementOverReference = tagged ? Ratio(agree, inPlay) : notTagged,
            AgreementWhereKnown = Ratio(agree, answered),
            AnsweredFraction = tagged ? Ratio(answered, inPlay) : notTagged,
            Table = rows,
            Changes = CompareChanges(result, runs, labelled, uncertain, opt),
            UsedReferenceFrames = used,
            InPlayReferenceFrames = inPlay,
            ConflictingFrames = conflicting,
            FramesOutsideTimeline = UnionLength(valid) - covered,
            ReferencesOfOtherTeam = references.Count - valid.Count,
            CreatedBy = [.. references.Select(r => r.CreatedBy).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        };
    }

    private static int Cell(PossessionInterval interval, Guid home) => interval.State switch
    {
        PossessionState.Held => interval.Team.Value == home ? 0 : 1,
        PossessionState.Loose => 2,
        PossessionState.Contested => 3,
        PossessionState.Unknown => 4,
        _ => 5,
    };

    /// <summary>Stretches of the timeline without a jump in frames, per half and video.</summary>
    private static List<Run> BuildRuns(PossessionResult result)
    {
        var runs = new List<Run>();
        foreach (var i in result.Timeline)
        {
            var last = runs.Count > 0 ? runs[^1] : null;
            if (last is null || last.Video != i.Video || last.Period != i.Period || last.End + 1 != i.Span.Start)
            {
                runs.Add(last = new Run(i.Video, i.Period, i.Span.Start, i.Span.End));
            }

            last.End = i.Span.End;
            last.Intervals.Add(i);
        }

        return runs;
    }

    private static long UnionLength(List<PossessionReference> references)
    {
        long total = 0;
        foreach (var video in references.GroupBy(r => r.VideoId))
        {
            long end = -1;
            foreach (var r in video.OrderBy(r => r.Span.Start))
            {
                if (r.Span.End <= end) continue;
                total += r.Span.End - Math.Max(r.Span.Start, end + 1) + 1;
                end = r.Span.End;
            }
        }

        return total;
    }

    private static PossessionChangeComparison CompareChanges(
        PossessionResult result, List<Run> runs, List<Change> labelled, List<Change> uncertain, PossessionCompareOptions opt)
    {
        var clocks = result.Videos.ToDictionary(v => v.Video);
        var machine = result.Changes.Where(c => c.ChangeFrame.IsKnown)
            .Select(c => new Change(c.Segment, c.From, c.To, c.ChangeFrame.Value, c.Video)).ToList();
        var errors = new List<(long Frames, double Seconds)>();
        var matched = new HashSet<Change>();
        var labelledGroups = labelled.ToLookup(c => (c.Segment, c.From, c.To));
        long Window(VideoId video) => FrameMath.FromMilliseconds(opt.MatchWindowMs, clocks[video].FrameRateNum, clocks[video].FrameRateDen);

        foreach (var group in machine.GroupBy(c => (c.Segment, c.From, c.To)))
        {
            var reference = labelledGroups[group.Key].OrderBy(c => c.Frame).ToList();
            if (reference.Count == 0) continue;
            var found = group.OrderBy(c => c.Frame).ToList();
            var clock = clocks[found[0].Video];
            foreach (var (r, m) in Pair(reference, found, Window(found[0].Video)))
            {
                var error = found[m].Frame - reference[r].Frame;
                errors.Add((error, (double)error * clock.FrameRateDen / clock.FrameRateNum));
                matched.Add(found[m]);
            }
        }

        bool Labelled(VideoId video, long frame)
        {
            foreach (var run in runs)
            {
                if (run.Video == video && frame >= run.Start && frame <= run.End) return run.Mask[frame - run.Start] is 1 or 2;
            }

            return false;
        }

        var extra = 0;
        var outside = 0;
        foreach (var c in machine)
        {
            if (matched.Contains(c)) continue;
            var besideUncertain = uncertain.Any(u => u.Segment == c.Segment && u.From == c.From && u.To == c.To && Math.Abs(c.Frame - u.Frame) <= Window(c.Video));
            if (!besideUncertain && Labelled(c.Video, c.Frame) && Labelled(c.Video, c.Frame - 1)) extra++;
            else outside++;
        }

        static Known<double> Median(IEnumerable<double> values)
        {
            var sorted = values.Order().ToList();
            if (sorted.Count == 0) return Known.Unknown<double>(UnknownReason.NotObserved);
            var mid = sorted.Count / 2;
            return Known.Of(sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2);
        }

        return new PossessionChangeComparison
        {
            ReferenceChanges = labelled.Count,
            UncertainReferenceChanges = uncertain.Count,
            MachineChanges = result.Changes.Count,
            MachineChangesUnknownTime = result.Changes.Count - machine.Count,
            Matched = errors.Count,
            Missed = labelled.Count - errors.Count,
            Extra = extra,
            UnmatchedOutsideReference = outside,
            MedianSignedFrames = Median(errors.Select(e => (double)e.Frames)),
            MedianAbsoluteFrames = Median(errors.Select(e => (double)Math.Abs(e.Frames))),
            MedianSignedSeconds = Median(errors.Select(e => e.Seconds)),
            MedianAbsoluteSeconds = Median(errors.Select(e => Math.Abs(e.Seconds))),
        };
    }

    /// <summary>One-to-one pairs in time order: as many as possible within the window, then the smallest total error.</summary>
    private static List<(int Reference, int Machine)> Pair(List<Change> reference, List<Change> machine, long window)
    {
        var n = reference.Count;
        var m = machine.Count;
        var best = new (int Count, long Cost, byte Step)[n + 1, m + 1];
        for (var i = 1; i <= n; i++) best[i, 0].Step = 1;
        for (var j = 1; j <= m; j++) best[0, j].Step = 2;
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var pick = (best[i - 1, j].Count, best[i - 1, j].Cost, Step: (byte)1);
                var skip = best[i, j - 1];
                if (skip.Count > pick.Count || (skip.Count == pick.Count && skip.Cost < pick.Cost)) pick = (skip.Count, skip.Cost, 2);
                var error = Math.Abs(machine[j - 1].Frame - reference[i - 1].Frame);
                if (error <= window)
                {
                    var count = best[i - 1, j - 1].Count + 1;
                    var cost = best[i - 1, j - 1].Cost + error;
                    if (count > pick.Count || (count == pick.Count && cost < pick.Cost)) pick = (count, cost, 3);
                }

                best[i, j] = pick;
            }
        }

        var pairs = new List<(int, int)>();
        for (int i = n, j = m; i > 0 || j > 0;)
        {
            var step = best[i, j].Step;
            if (step == 3) pairs.Add((i - 1, j - 1));
            if (step != 2) i--;
            if (step != 1) j--;
        }

        return pairs;
    }
}
