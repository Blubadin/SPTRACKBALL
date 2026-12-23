using Sptb.Analytics.Tracking;
using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>
/// Infers which team holds the ball from ball and player positions on the pitch (T27a). Pure: no I/O, no clock, no random, the input is never changed and the
/// order of its lists does not matter. A frame that cannot be judged is UNKNOWN with its reason; it is never given to a team.
/// </summary>
/// <remarks>
/// <para>Each half is cut into segments by the ball-in-play spans (overlapping or touching spans are joined); every segment is decided on its own. A part of a half
/// without any span is one segment over the whole part: it gets a timeline and seconds but never a percentage.</para>
/// <para>Evidence of a frame: the nearest counted person (player or goalkeeper of the home or away team) within the acquire radius, or the keep radius while the
/// same team is still with the ball. Both teams within the contest margin is contested. A person of unknown team or role near enough to be the answer makes the frame UNKNOWN.</para>
/// <para>A team holds the ball from the first frame of a run with enough evidence. Short gaps after its evidence are carried; a longer gap is loose or contested as a
/// whole. An unknown stretch longer than the reset time forgets the holder.</para>
/// <para>Limits (capsule T27a §6): a ball in the air is projected as if it were on the ground, so its position can be far off; a player who is not tracked at all
/// in a frame is not known to exist; a single touch shorter than the minimum hold does not change the holder. All thresholds are proposals that have not been
/// measured on a real match, and no accuracy is claimed.</para>
/// </remarks>
public static class PossessionCalculator
{
    private sealed record VideoInfo(PossessionVideoClock? Clock, UnknownReason? Problem);

    /// <summary>Computes possession.</summary>
    /// <param name="input">The data.</param>
    /// <param name="options">The parameters; <see cref="PossessionOptions.Default"/> when null.</param>
    /// <returns>The result.</returns>
    public static PossessionResult Compute(PossessionInput input, PossessionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var opt = options ?? PossessionOptions.Default;
        opt.Validate();
        var diag = new PossessionDiagnostics();
        var parts = BuildParts(input, ref diag, out var missing);
        var byVideo = parts.GroupBy(p => p.Video).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Start).ToArray());
        var videos = byVideo.Keys.OrderBy(v => v.Hex, StringComparer.Ordinal).ToDictionary(v => v, v => Inspect(input.Videos, v, opt));
        var inPlayKnown = MarkSegments(input, parts, byVideo, ref diag, out var segments);
        var ball = ReadBall(input, parts, byVideo, opt, ref diag, out var ballAt);
        var people = PossessionPeople.Build(input, byVideo, ref diag);
        var nearest = PossessionPeople.Measure(people, parts, byVideo, ballAt, opt);

        Guid[] teams = input.Match.HomeTeamId == input.Match.AwayTeamId
            ? [input.Match.HomeTeamId]
            : [input.Match.HomeTeamId, input.Match.AwayTeamId];

        var pitchKnown = input.Match.PitchLength.TryGetValue(out var length) && input.Match.PitchWidth.TryGetValue(out var width)
            && double.IsFinite(length) && double.IsFinite(width) && length > 0 && width > 0;

        var changes = new List<PossessionChange>[parts.Count];
        for (var k = 0; k < parts.Count; k++) changes[k] = [];
        var segmentNumber = 0;
        for (var k = 0; k < parts.Count; k++)
        {
            var part = parts[k];
            var info = videos[part.Video];
            (UnknownReason, PossessionUnknownCause)? blocked = info.Problem is { } why ? (why, PossessionUnknownCause.VideoUnusable)
                : !pitchKnown ? (UnknownReason.NoCalibration, PossessionUnknownCause.PitchSizeUnknown)
                : null;
            if (blocked is not null)
            {
                // no frame of the part can be judged, so none counts as having a usable ball
                for (var i = 0; i < part.Length; i++) part.Flags[i] &= unchecked((byte)~(PossessionPart.BallUsable | PossessionPart.BallInterpolated));
            }

            var thresholds = info.Clock is { } c
                ? new PossessionThresholds(c.MinHoldFrames, c.MaxRunGapFrames, c.MaxLooseCarryFrames, c.ResetAfterUnknownFrames)
                : default;
            var evidence = new sbyte[part.Length];
            Array.Fill(evidence, (sbyte)-1);
            foreach (var (from, to) in segments[k])
            {
                for (var i = from; i <= to; i++) part.Segment[i] = segmentNumber;
                PossessionEvidence.Collect(part, from, to, nearest[k], ball[k], blocked, thresholds.MaxGap, thresholds.ResetAfter, opt, evidence);
                if (blocked is null)
                {
                    changes[k].AddRange(PossessionDecider.Decide(part, from, to, segmentNumber, teams, evidence, nearest[k], ball[k], thresholds));
                }

                segmentNumber++;
            }
        }

        return Report(input, opt, parts, videos, inPlayKnown, changes, teams, diag, missing);
    }

    /// <summary>The usable parts of the halves, by half, then start and video. Parts of one video never overlap.</summary>
    private static List<PossessionPart> BuildParts(PossessionInput input, ref PossessionDiagnostics diag, out List<Period> unusable)
    {
        var ignored = 0;
        var overlapping = 0;
        unusable = [];
        var usable = new List<(VideoId Video, long Start, int Index, long End)>();
        foreach (var p in input.Periods)
        {
            if (p.MatchId != input.Match.Id) continue;
            if (!p.Span.Start.TryGetValue(out var s) || !p.Span.End.TryGetValue(out var e) || s < 0 || e < s)
            {
                ignored++;
                unusable.Add(p);
                continue;
            }

            usable.Add((p.VideoId, s, p.Index, e));
        }

        var parts = new List<PossessionPart>();
        VideoId video = default;
        long covered = -1;
        foreach (var p in usable.OrderBy(p => p.Video.Hex, StringComparer.Ordinal).ThenBy(p => p.Start).ThenBy(p => p.Index).ThenBy(p => p.End))
        {
            if (p.Video != video)
            {
                video = p.Video;
                covered = -1;
            }

            var start = p.Start;
            if (start <= covered)
            {
                overlapping++;
                if (p.End <= covered) continue;

                start = covered + 1;
            }

            parts.Add(new PossessionPart(p.Index, p.Video, start, p.End));
            covered = p.End;
        }

        diag = diag with { PeriodsIgnored = ignored, PeriodsOverlapping = overlapping };
        return [.. parts.OrderBy(p => p.Period).ThenBy(p => p.Start).ThenBy(p => p.Video.Hex, StringComparer.Ordinal)];
    }

    private static VideoInfo Inspect(IReadOnlyList<Video> videos, VideoId id, PossessionOptions opt)
    {
        var rows = videos.Where(v => v.Id == id).Select(v => (v.IsConstantFrameRate, v.FrameRateNum, v.FrameRateDen)).Distinct().ToList();
        if (rows.Count != 1) return new VideoInfo(null, UnknownReason.MissingData);
        var (constant, num, den) = rows[0];
        if (!constant) return new VideoInfo(null, UnknownReason.NotApplicable);
        if (num <= 0 || den <= 0) return new VideoInfo(null, UnknownReason.MissingData);
        return new VideoInfo(
            new PossessionVideoClock
            {
                Video = id,
                FrameRateNum = num,
                FrameRateDen = den,
                MinHoldFrames = FrameMath.FromMilliseconds(opt.MinHoldMs, num, den),
                MaxRunGapFrames = FrameMath.FromMilliseconds(opt.MaxRunGapMs, num, den),
                MaxLooseCarryFrames = FrameMath.FromMilliseconds(opt.MaxLooseCarryMs, num, den),
                ResetAfterUnknownFrames = FrameMath.FromMilliseconds(opt.ResetAfterUnknownMs, num, den),
                BinFrames = FrameMath.FromSeconds(opt.BinSeconds, num, den),
            },
            null);
    }

    /// <summary>Finds the segments of every part (as frame indexes) and whether every part of each half has ball-in-play spans.</summary>
    private static Dictionary<int, bool> MarkSegments(
        PossessionInput input,
        List<PossessionPart> parts,
        Dictionary<VideoId, PossessionPart[]> byVideo,
        ref PossessionDiagnostics diag,
        out List<(int From, int To)>[] segments)
    {
        var used = 0;
        var spans = new Dictionary<VideoId, List<FrameSpan>>();
        foreach (var b in input.BallInPlay)
        {
            if (b.MatchId != input.Match.Id || !byVideo.TryGetValue(b.VideoId, out var videoParts)) continue;
            if (!videoParts.Any(p => b.Span.Start <= p.End && b.Span.End >= p.Start)) continue;
            used++;
            if (!spans.TryGetValue(b.VideoId, out var list)) spans[b.VideoId] = list = [];
            list.Add(b.Span);
        }

        foreach (var (video, list) in spans)
        {
            var merged = new List<FrameSpan>();
            foreach (var s in list.OrderBy(s => s.Start).ThenBy(s => s.End))
            {
                if (merged.Count > 0 && s.Start - 1 <= merged[^1].End) merged[^1] = new FrameSpan(merged[^1].Start, Math.Max(merged[^1].End, s.End));
                else merged.Add(s);
            }

            spans[video] = merged;
        }

        var known = new Dictionary<int, bool>();
        segments = new List<(int, int)>[parts.Count];
        for (var k = 0; k < parts.Count; k++)
        {
            var part = parts[k];
            var list = segments[k] = [];
            if (spans.TryGetValue(part.Video, out var videoSpans))
            {
                foreach (var s in videoSpans)
                {
                    var lo = Math.Max(s.Start, part.Start);
                    var hi = Math.Min(s.End, part.End);
                    if (hi >= lo) list.Add(((int)(lo - part.Start), (int)(hi - part.Start)));
                }
            }

            part.HasSpans = list.Count > 0;
            if (!part.HasSpans) list.Add((0, part.Length - 1));
            known[part.Period] = known.GetValueOrDefault(part.Period, true) && part.HasSpans;
        }

        diag = diag with { BallInPlaySpansIgnored = input.BallInPlay.Count - used };
        return known;
    }

    private static BallReading[][] ReadBall(
        PossessionInput input,
        List<PossessionPart> parts,
        Dictionary<VideoId, PossessionPart[]> byVideo,
        PossessionOptions opt,
        ref PossessionDiagnostics diag,
        out PitchPoint[][] at)
    {
        var rows = new BallPoint?[parts.Count][];
        var counts = new byte[parts.Count][];
        var index = new Dictionary<PossessionPart, int>(parts.Count);
        for (var k = 0; k < parts.Count; k++)
        {
            rows[k] = new BallPoint?[parts[k].Length];
            counts[k] = new byte[parts[k].Length];
            index[parts[k]] = k;
        }

        var ignored = 0;
        foreach (var b in input.BallPoints)
        {
            var part = byVideo.TryGetValue(b.VideoId, out var videoParts) ? PossessionPeople.Find(videoParts, b.Frame) : null;
            if (part is null)
            {
                ignored++;
                continue;
            }

            var k = index[part];
            var f = (int)(b.Frame - part.Start);
            rows[k][f] = b;
            if (counts[k][f] < 2) counts[k][f]++;
        }

        var readings = new BallReading[parts.Count][];
        at = new PitchPoint[parts.Count][];
        for (var k = 0; k < parts.Count; k++)
        {
            var part = parts[k];
            readings[k] = new BallReading[part.Length];
            at[k] = new PitchPoint[part.Length];
            for (var f = 0; f < part.Length; f++)
            {
                var reading = PossessionEvidence.Read(rows[k][f], counts[k][f], opt);
                readings[k][f] = reading;
                at[k][f] = reading.Usable ? reading.At : new PitchPoint(double.NaN, double.NaN);
                if (!reading.Usable) continue;
                part.Flags[f] |= PossessionPart.BallUsable;
                if (reading.IsInterpolated) part.Flags[f] |= PossessionPart.BallInterpolated;
            }
        }

        diag = diag with { BallRowsIgnored = ignored };
        return readings;
    }

    /// <summary>Clips the decided frames to the filter and adds them up.</summary>
    private static PossessionResult Report(
        PossessionInput input,
        PossessionOptions opt,
        List<PossessionPart> parts,
        Dictionary<VideoId, VideoInfo> videos,
        Dictionary<int, bool> inPlayKnown,
        List<PossessionChange>[] changes,
        Guid[] teams,
        PossessionDiagnostics diag,
        List<Period> unusablePeriods)
    {
        var filter = input.Filter ?? PossessionFilter.All;
        var timeline = new List<PossessionInterval>();
        var reportedChanges = new List<PossessionChange>();
        var halves = new SortedDictionary<int, PossessionSums>();
        var leftOut = unusablePeriods.Where(p => filter.Period.Matches(p.Index) && (filter.Window is null || filter.Window.VideoId == p.VideoId))
            .Select(p => p.Index).ToHashSet();
        var total = new PossessionSums { HalfMissing = leftOut.Count > 0 };
        var bins = new List<PossessionBin>();
        for (var k = 0; k < parts.Count; k++)
        {
            var part = parts[k];
            if (!filter.Period.Matches(part.Period)) continue;
            var lo = part.Start;
            var hi = part.End;
            if (filter.Window is { } w)
            {
                if (w.VideoId != part.Video) continue;
                lo = Math.Max(lo, w.Span.Start);
                hi = Math.Min(hi, w.Span.End);
                if (hi < lo) continue;
            }

            var from = (int)(lo - part.Start);
            var to = (int)(hi - part.Start);
            var info = videos[part.Video];
            (int, int)? rate = info.Clock is { } c ? (c.FrameRateNum, c.FrameRateDen) : null;
            var known = inPlayKnown[part.Period];
            AddIntervals(timeline, part, from, to, teams);
            if (!halves.TryGetValue(part.Period, out var half)) halves[part.Period] = half = new PossessionSums { PartMissing = leftOut.Contains(part.Period) };
            half.Add(part, from, to, known, rate, info.Problem);
            total.Add(part, from, to, known, rate, info.Problem);
            var counted = changes[k].Where(x => x.NewTeamFrame >= lo && x.NewTeamFrame <= hi).ToList();
            foreach (var x in counted)
            {
                reportedChanges.Add(x);
                half.AddChange(x);
                total.AddChange(x);
            }

            if (info.Clock is null) continue;
            var width = info.Clock.BinFrames;
            for (var bin = (lo - part.Start) / width; bin <= (hi - part.Start) / width; bin++)
            {
                var binLo = Math.Max(lo, part.Start + (bin * width));
                var binHi = Math.Min(hi, part.Start + (bin * width) + width - 1);
                var sums = new PossessionSums();
                sums.Add(part, (int)(binLo - part.Start), (int)(binHi - part.Start), known, rate, null);
                foreach (var x in counted)
                {
                    if (x.NewTeamFrame >= binLo && x.NewTeamFrame <= binHi) sums.AddChange(x);
                }

                bins.Add(new PossessionBin(part.Period, part.Video, (int)bin, new FrameSpan(binLo, binHi), sums.Build(teams, opt.MinKnownFractionForShare)));
            }
        }

        return new PossessionResult
        {
            Options = opt,
            HomeTeamId = input.Match.HomeTeamId,
            AwayTeamId = input.Match.AwayTeamId,
            Videos = [.. videos.Values.Where(v => v.Clock is not null).Select(v => v.Clock!)],
            UnusableVideos = [.. videos.Where(v => v.Value.Problem is not null).Select(v => new UnusableVideo(v.Key, v.Value.Problem!.Value))],
            Diagnostics = diag,
            Timeline = timeline,
            Changes = reportedChanges,
            Periods = [.. halves.Select(h => new PossessionHalf(h.Key, h.Value.Build(teams, opt.MinKnownFractionForShare)))],
            Total = total.Build(teams, opt.MinKnownFractionForShare),
            Bins = bins,
        };
    }

    private static void AddIntervals(List<PossessionInterval> timeline, PossessionPart part, int from, int to, Guid[] teams)
    {
        var start = from;
        while (start <= to)
        {
            var end = start;
            while (end < to
                && part.State[end + 1] == part.State[start]
                && part.Team[end + 1] == part.Team[start]
                && part.Reason[end + 1] == part.Reason[start]
                && part.Segment[end + 1] == part.Segment[start])
            {
                end++;
            }

            long direct = 0, carried = 0, interpolated = 0;
            var first = Known.Unknown<Guid>(UnknownReason.NotObserved);
            for (var i = start; i <= end; i++)
            {
                var flags = part.Flags[i];
                if ((flags & PossessionPart.Direct) != 0)
                {
                    if (direct == 0) first = Known.Of(part.Track[i]);
                    direct++;
                }

                if ((flags & PossessionPart.Carried) != 0) carried++;
                if ((flags & PossessionPart.Interpolated) != 0) interpolated++;
            }

            var state = part.State[start];
            var frames = end - start + 1;
            timeline.Add(new PossessionInterval
            {
                Video = part.Video,
                Period = part.Period,
                Segment = part.Segment[start],
                Span = new FrameSpan(part.Start + start, part.Start + end),
                State = state,
                Team = state == PossessionState.Held ? Known.Of(teams[part.Team[start]]) : Known.Unknown<Guid>(UnknownReason.NotApplicable),
                Reason = state == PossessionState.Unknown ? Known.Of(part.Reason[start]) : Known.Unknown<UnknownReason>(UnknownReason.NotApplicable),
                DirectFrames = direct,
                CarriedFrames = carried,
                InterpolatedFrames = interpolated,
                FirstEvidenceTrack = first,
                Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
                EvidenceFraction = (double)direct / frames,
            });
            start = end + 1;
        }
    }
}
