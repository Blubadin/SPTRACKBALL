using System.Diagnostics;
using System.Globalization;
using Sptb.Analytics.Possession;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Seeded random matches: the calculator against invariants and against a naive frame-by-frame oracle.</summary>
public sealed class PossessionRandomTests(ITestOutputHelper output)
{
    private static readonly double[] Distances = [0.5, 1.0, 1.5, 2.0, 2.4, 2.5, 3.0, 3.01, 8, 20];

    private static (PossessionInput Input, PossessionOptions Options) Random(int seed)
    {
        var rng = new Random(seed);
        var frames = rng.Next(60, 260);
        var split = rng.Next(20, frames - 20);
        var options = new PossessionOptions
        {
            MinHoldMs = rng.Next(1, 400),
            MaxRunGapMs = rng.Next(0, 240),
            MaxLooseCarryMs = rng.Next(0, 1200),
            ResetAfterUnknownMs = rng.Next(0, 600),
            UseInterpolatedBall = rng.Next(4) > 0,
            UseInterpolatedPlayers = rng.Next(4) > 0,
            BinSeconds = rng.Next(1, 4),
        };

        // two home, one away, one of unknown team, one referee; a distance is kept for a while, so that runs appear
        Track[] tracks =
        [
            MakeTrack(1, team: K(Home)),
            MakeTrack(2, team: K(Home)),
            MakeTrack(3, team: K(Away)),
            MakeTrack(4, team: U<Guid>()),
            MakeTrack(5, team: U<Guid>(), role: K(TrackRole.Referee)),
        ];
        var points = new List<TrackWithPoints>();
        for (var n = 0; n < tracks.Length; n++)
        {
            var list = new List<TrackPoint>();
            var distance = 20.0;
            var until = 0;
            for (var f = 0; f < frames; f++)
            {
                if (f >= until)
                {
                    until = f + rng.Next(1, 30);
                    distance = rng.Next(3) == 0 && n < (rng.Next(4) == 0 ? 5 : 3) ? Distances[rng.Next(Distances.Length)] : 20;
                }

                if (rng.Next(60) == 0) continue;
                var pitch = rng.Next(150) == 0 ? U<PitchPoint>() : P(Scene.BallX + (n == 2 ? distance : -distance), Scene.BallY);
                var point = Pt(tracks[n], f, pitch) with { Source = rng.Next(20) == 0 ? Source.Interpolated : Source.Cv };
                list.Add(point);
                if (rng.Next(300) == 0) list.Add(point);
            }

            points.Add(With(tracks[n], list));
        }

        var ball = new List<BallPoint>();
        var gapUntil = 0;
        for (var f = 0; f < frames; f++)
        {
            if (rng.Next(50) == 0) gapUntil = f + rng.Next(1, 25);
            if (f < gapUntil) continue;
            var row = Ball(f, source: rng.Next(20) == 0 ? Source.Interpolated : Source.Cv);
            if (rng.Next(100) == 0) row = row with { State = K(BallState.NotVisible) };
            if (rng.Next(100) == 0) row = row with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) };
            ball.Add(row);
            if (rng.Next(200) == 0) ball.Add(row);
        }

        var inPlay = new List<BallInPlay>();
        if (rng.Next(8) > 0)
        {
            for (var f = rng.Next(5); f < frames;)
            {
                var end = Math.Min(frames - 1, f + rng.Next(10, 150));
                inPlay.Add(Play(inPlay.Count, f, end));
                f = end + rng.Next(1, 25);
            }
        }

        var input = MakeInput(points, ball, inPlay, [MakePeriod(1, V1, K(0L), K((long)split - 1)), MakePeriod(2, V1, K((long)split), K((long)frames - 1))]);
        return (input, options);
    }

    private sealed class Frame
    {
        public PossessionState State;
        public Guid? Team;
        public UnknownReason? Reason;
        public PossessionUnknownCause? Cause;
        public Guid? Evidence;
        public bool Direct;
        public bool Carried;
        public bool Interpolated;

        public string Text => $"{State} {Team} {Reason}";
    }

    /// <summary>The rules written out frame by frame, without any of the calculator's code.</summary>
    private static (List<Frame[]> Parts, Dictionary<PossessionUnknownCause, long> Causes, List<string> Changes) Oracle(PossessionInput input, PossessionOptions o)
    {
        const double eps = 1e-9;
        static long Frames(int ms) => (long)Math.Ceiling(ms * 25 / 1000.0 - 1e-12);
        long n = Frames(o.MinHoldMs), maxGap = Frames(o.MaxRunGapMs), carry = Frames(o.MaxLooseCarryMs), reset = Frames(o.ResetAfterUnknownMs);
        var parts = new List<Frame[]>();
        var changes = new List<string>();
        foreach (var period in input.Periods)
        {
            var start = period.Span.Start.Value;
            var end = period.Span.End.Value;
            var frames = new Frame[end - start + 1];
            var spans = input.BallInPlay.Where(s => s.Span.Start <= end && s.Span.End >= start).ToList();
            var segments = new List<List<long>>();
            for (var f = start; f <= end; f++)
            {
                frames[f - start] = new Frame { State = PossessionState.OutOfPlay };
                if (spans.Count > 0 && !spans.Any(s => s.Span.Contains(f))) continue;
                if (segments.Count == 0 || segments[^1][^1] != f - 1) segments.Add([]);
                segments[^1].Add(f);
            }

            foreach (var segment in segments)
            {
                Frame At(long f) => frames[f - start];
                var evidence = new Dictionary<long, Guid>();
                var raw = new Dictionary<long, PossessionState>();
                foreach (var f in segment)
                {
                    var x = At(f);
                    void Unknown(UnknownReason r, PossessionUnknownCause c)
                    {
                        x.State = PossessionState.Unknown;
                        x.Reason = r;
                        x.Cause = c;
                        raw[f] = PossessionState.Unknown;
                    }

                    var rows = input.BallPoints.Where(b => b.Frame == f).ToList();
                    if (rows.Count == 0) { Unknown(UnknownReason.NotObserved, PossessionUnknownCause.BallNoRow); continue; }
                    if (rows.Count > 1) { Unknown(UnknownReason.Ambiguous, PossessionUnknownCause.BallDuplicate); continue; }
                    var ball = rows[0];
                    if (ball.Source == Source.Interpolated && !o.UseInterpolatedBall) { Unknown(UnknownReason.NotObserved, PossessionUnknownCause.BallInterpolatedNotUsed); continue; }
                    if (ball.State.Value == BallState.NotVisible) { Unknown(UnknownReason.NotObserved, PossessionUnknownCause.BallNotVisible); continue; }
                    if (!ball.Pitch.IsKnown) { Unknown(ball.Pitch.Reason!.Value, PossessionUnknownCause.BallNoPitch); continue; }

                    var people = input.Tracks.Where(t => !(t.Track.Role.IsKnown && t.Track.Role.Value == TrackRole.Referee))
                        .Select(t => (t.Track, Points: t.Points.Where(p => p.Frame == f).ToList())).Where(t => t.Points.Count > 0).ToList();
                    if (people.Any(p => p.Points.Count > 1)) { Unknown(UnknownReason.Ambiguous, PossessionUnknownCause.PersonDuplicatePoint); continue; }
                    if (people.Any(p => !p.Points[0].Pitch.IsKnown)) { Unknown(UnknownReason.Ambiguous, PossessionUnknownCause.PersonPositionUnusable); continue; }
                    if (!o.UseInterpolatedPlayers && people.Any(p => p.Points[0].Source == Source.Interpolated)) { Unknown(UnknownReason.Ambiguous, PossessionUnknownCause.PersonInterpolatedNotUsed); continue; }

                    double Distance(TrackPoint p) => Math.Abs(p.Pitch.Value.X - ball.Pitch.Value.X);
                    var counted = people.Where(p => p.Track.TeamId.IsKnown)
                        .Select(p => (Team: p.Track.TeamId.Value, p.Track.Id, D: Distance(p.Points[0]), P: p.Points[0]))
                        .OrderBy(p => p.D).ThenBy(p => p.Id).ToList();
                    var unknown = people.Where(p => !p.Track.TeamId.IsKnown).Select(p => Distance(p.Points[0])).DefaultIfEmpty(double.PositiveInfinity).Min();
                    var d = counted.Count > 0 ? counted[0].D : double.PositiveInfinity;
                    if (unknown <= d + eps && unknown <= o.KeepRadiusMetres + eps) { Unknown(UnknownReason.Ambiguous, PossessionUnknownCause.UnidentifiedPersonNearBall); continue; }
                    if (counted.Count == 0) { Unknown(UnknownReason.NotObserved, PossessionUnknownCause.NoPersonPosition); continue; }

                    // is the team of the latest evidence still with the ball?
                    Guid? holding = null;
                    var earlier = evidence.Keys.Where(k => k < f).DefaultIfEmpty(-1).Max();
                    if (earlier >= 0 && f - earlier - 1 <= maxGap)
                    {
                        var broken = false;
                        long run = 0;
                        for (var g = earlier + 1; g < f; g++)
                        {
                            run = raw[g] == PossessionState.Unknown ? run + 1 : 0;
                            broken |= raw[g] == PossessionState.Loose || run > reset;
                        }

                        if (!broken) holding = evidence[earlier];
                    }

                    var nearest = counted.FirstOrDefault(c => c.Team == holding && c.D <= d + eps);
                    if (nearest.P is null) nearest = counted[0];
                    var radius = nearest.Team == holding ? o.KeepRadiusMetres : o.AcquireRadiusMetres;
                    if (d > radius + eps) { x.State = raw[f] = PossessionState.Loose; continue; }
                    if (unknown <= d + o.ContestMarginMetres + eps) { Unknown(UnknownReason.Ambiguous, PossessionUnknownCause.UnidentifiedPersonNearBall); continue; }
                    if (counted.Any(c => c.Team != nearest.Team && c.D <= d + o.ContestMarginMetres + eps)) { x.State = raw[f] = PossessionState.Contested; continue; }
                    x.State = PossessionState.Loose;
                    raw[f] = PossessionState.Held;
                    evidence[f] = nearest.Team;
                    x.Evidence = nearest.Id;
                    x.Interpolated = ball.Source == Source.Interpolated || nearest.P.Source == Source.Interpolated;
                }

                // blocks between long unknown stretches
                var blocks = new List<List<long>>();
                var long_ = new List<bool>();
                var forgot = false;
                var current = new List<long>();
                for (var i = 0; i < segment.Count;)
                {
                    var j = i;
                    var isUnknown = raw[segment[i]] == PossessionState.Unknown;
                    while (j + 1 < segment.Count && (raw[segment[j + 1]] == PossessionState.Unknown) == isUnknown) j++;
                    if (isUnknown && j - i + 1 > reset)
                    {
                        if (current.Count > 0) { blocks.Add(current); long_.Add(forgot); current = []; }
                        forgot = true;
                    }
                    else
                    {
                        current.AddRange(segment.GetRange(i, j - i + 1));
                    }

                    i = j + 1;
                }

                if (current.Count > 0) { blocks.Add(current); long_.Add(forgot); }

                (Guid Team, long Frame)? lastHolder = null;
                for (var b = 0; b < blocks.Count; b++)
                {
                    var block = blocks[b];
                    var list = block.Where(evidence.ContainsKey).ToList();
                    var starts = new List<long>();
                    for (var i = 0; i < list.Count;)
                    {
                        var j = i;
                        while (j + 1 < list.Count && evidence[list[j + 1]] == evidence[list[i]] && list[j + 1] - list[j] - 1 <= maxGap) j++;
                        if (j - i + 1 >= n) starts.Add(list[i]);
                        i = j + 1;
                    }

                    Guid? Owner(long f) => starts.Where(s => s <= f).Select(s => (Guid?)evidence[s]).LastOrDefault();
                    foreach (var f in block)
                    {
                        var x = At(f);
                        var owner = Owner(f);
                        if (owner is null)
                        {
                            if (long_[b] && raw[f] != PossessionState.Unknown)
                            {
                                x.State = PossessionState.Unknown;
                                x.Reason = UnknownReason.Ambiguous;
                                x.Cause = PossessionUnknownCause.NoHolderAfterUnknown;
                            }

                            continue;
                        }

                        if (starts.Contains(f))
                        {
                            var before = Owner(f - 1) is { } o1 ? o1 : lastHolder?.Team;
                            if (before is { } from && from != owner)
                            {
                                var unknownBefore = At(f - 1).State == PossessionState.Unknown;
                                changes.Add($"{period.Index} {from} {owner} {lastHolder!.Value.Frame} {f} {(unknownBefore ? "?" : f.ToString(CultureInfo.InvariantCulture))}");
                            }
                        }

                        if (evidence.TryGetValue(f, out var team) && team == owner)
                        {
                            x.State = PossessionState.Held;
                            x.Team = owner;
                            x.Direct = true;
                            lastHolder = (owner.Value, f);
                            continue;
                        }

                        if (raw[f] == PossessionState.Unknown) continue;
                        var previous = list.Last(e => e < f && evidence[e] == owner);
                        var close = block.Where(g => g > f && ((Owner(g) == owner && evidence.TryGetValue(g, out var t) && t == owner) || (starts.Contains(g) && evidence[g] != owner)))
                            .DefaultIfEmpty(block[^1] + 1).First();
                        if (close - previous - 1 <= carry)
                        {
                            x.State = PossessionState.Held;
                            x.Team = owner;
                            x.Carried = true;
                        }
                    }
                }
            }

            parts.Add(frames);
        }

        var causes = parts.SelectMany(p => p).Where(f => f.State == PossessionState.Unknown).GroupBy(f => f.Cause!.Value).ToDictionary(g => g.Key, g => (long)g.Count());
        return (parts, causes, changes);
    }

    [Fact]
    public void Random_matches_keep_the_invariants_and_agree_with_the_naive_oracle()
    {
        var seen = new HashSet<PossessionState>();
        var causesSeen = new HashSet<PossessionUnknownCause>();
        long changesSeen = 0;
        long carriedSeen = 0;
        for (var seed = 0; seed < 600; seed++)
        {
            var (input, options) = Random(seed);
            var r = Run(input, options);
            var (parts, causes, changes) = Oracle(input, options);
            var note = "seed " + seed;

            var expected = parts.SelectMany(p => p).ToList();
            var at = 0;
            foreach (var i in r.Timeline)
            {
                var frames = expected.GetRange(at, (int)(i.Span.End - i.Span.Start + 1));
                var text = $"{i.State} {(i.Team.IsKnown ? i.Team.Value : null)} {(i.Reason.IsKnown ? i.Reason.Value : null)}";
                foreach (var f in frames) Assert.True(f.Text == text, $"{note} frame {at + input.Periods[0].Span.Start.Value} {i.Span}: oracle {f.Text}, got {text}");
                Assert.Equal((note, frames.LongCount(f => f.Direct), frames.LongCount(f => f.Carried), frames.LongCount(f => f.Direct && f.Interpolated)), (note, i.DirectFrames, i.CarriedFrames, i.InterpolatedFrames));
                if (i.DirectFrames > 0) Assert.Equal(frames.First(f => f.Direct).Evidence, i.FirstEvidenceTrack.Value);
                at += frames.Count;
            }

            Assert.Equal(expected.Count, at);
            Assert.Equal(
                changes.Order(),
                r.Changes.Select(c => $"{c.Period} {c.From} {c.To} {c.LastEvidenceFrame} {c.NewTeamFrame} {(c.ChangeFrame.IsKnown ? c.ChangeFrame.Value.ToString(CultureInfo.InvariantCulture) : "?")}").Order());
            Assert.Equal(causes.OrderBy(c => c.Key).Select(c => (c.Key, c.Value)), r.Total.Coverage.UnknownByCause.Select(c => (c.Cause, c.Frames)));

            // no hole and no overlap inside a part
            foreach (var period in input.Periods)
            {
                var next = period.Span.Start.Value;
                foreach (var i in r.Timeline.Where(i => i.Period == period.Index))
                {
                    Assert.Equal(next, i.Span.Start);
                    next = i.Span.End + 1;
                }

                Assert.Equal(period.Span.End.Value + 1, next);
            }

            foreach (var (summary, intervals) in r.Periods.Select(p => (p.Summary, r.Timeline.Where(i => i.Period == p.Period).ToList())).Append((r.Total, r.Timeline.ToList())))
            {
                long Count(Func<PossessionInterval, bool> which) => intervals.Where(which).Sum(i => i.Span.End - i.Span.Start + 1);
                Assert.Equal(Count(_ => true), summary.TotalFrames);
                Assert.Equal(summary.TotalFrames, summary.OutOfPlayFrames + summary.LooseFrames + summary.ContestedFrames + summary.UnknownFrames + summary.Teams.Sum(t => t.HeldFrames));
                Assert.Equal(summary.TotalFrames - summary.OutOfPlayFrames, summary.InPlayFrames);
                Assert.Equal(Count(i => i.State == PossessionState.Unknown), summary.UnknownFrames);
                Assert.Equal(Count(i => i.State == PossessionState.Loose), summary.LooseFrames);
                Assert.Equal(Count(i => i.State == PossessionState.Contested), summary.ContestedFrames);
                Assert.Equal(summary.UnknownFrames, summary.Coverage.UnknownByReason.Sum(c => c.Frames));
                Assert.Equal(summary.UnknownFrames, summary.Coverage.UnknownByCause.Sum(c => c.Frames));
                foreach (var team in summary.Teams)
                {
                    Assert.Equal(Count(i => i.Team.IsKnown && i.Team.Value == team.TeamId), team.HeldFrames);
                    Assert.Equal(team.HeldFrames, team.DirectFrames + team.CarriedFrames);
                }
            }

            Assert.Equal(r.Total.TotalFrames, r.Bins.Sum(b => b.Summary.TotalFrames));
            seen.UnionWith(r.Timeline.Select(i => i.State));
            causesSeen.UnionWith(causes.Keys);
            changesSeen += r.Changes.Count;
            carriedSeen += r.Total.Teams.Sum(t => t.CarriedFrames);
        }

        output.WriteLine($"600 seeds: {changesSeen} changes, {carriedSeen} carried frames, causes {string.Join(",", causesSeen.Order())}");
        Assert.Equal(5, seen.Count);
        Assert.True(changesSeen > 100 && carriedSeen > 1000, "the random data must exercise the rules");
        Assert.True(causesSeen.Count >= 10, "causes seen: " + string.Join(",", causesSeen));
    }

    [Fact]
    public void The_order_of_every_input_list_does_not_matter()
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var (input, options) = Random(seed);
            var rng = new Random(seed + 1000);
            List<T> Mix<T>(IReadOnlyList<T> list) => [.. list.OrderBy(_ => rng.Next())];
            var mixed = input with
            {
                Teams = Mix(input.Teams),
                Players = Mix(input.Players),
                Periods = Mix(input.Periods),
                Videos = Mix(input.Videos),
                Tracks = [.. Mix(input.Tracks).Select(t => t with { Points = Mix(t.Points) })],
                BallPoints = Mix(input.BallPoints),
                BallInPlay = Mix(input.BallInPlay),
            };
            var a = Run(input, options);
            var b = Run(mixed, options);
            Assert.Equal(Dump(a), Dump(b));

            var references = Enumerable.Range(0, 12)
                .Select(i => new PossessionReference(V1, new FrameSpan(i * 15, (i * 15) + rng.Next(5, 30)), rng.Next(2) == 0 ? Home : Away, "p" + rng.Next(3)))
                .ToList();
            Assert.Equal(Dump(PossessionComparer.Compare(a, references)), Dump(PossessionComparer.Compare(b, Mix(references))));
        }
    }

    [Fact]
    public void The_input_is_not_changed()
    {
        var (input, options) = Random(3);
        var before = Dump(input.BallPoints) + Dump(input.BallInPlay) + Dump(input.Periods) + Dump(input.Tracks[0].Points);
        _ = Run(input, options);

        Assert.Equal(before, Dump(input.BallPoints) + Dump(input.BallInPlay) + Dump(input.Periods) + Dump(input.Tracks[0].Points));
    }

    [Fact]
    public void A_full_match_of_22_tracks_and_81000_frames_is_computed_in_at_most_5_seconds()
    {
        var tracks = new List<TrackWithPoints>();
        var rng = new Random(1);
        for (var n = 0; n < 22; n++)
        {
            var t = MakeTrack(n + 1, team: K(n < 11 ? Home : Away));
            tracks.Add(With(t, Points(t, 0, 81000, _ => (Scene.BallX - 10 + (rng.NextDouble() * 20), Scene.BallY - 10 + (rng.NextDouble() * 20)))));
        }

        var input = MakeInput(
            tracks,
            [.. Enumerable.Range(0, 81000).Select(f => Ball(f))],
            [Play(1, 0, 40499), Play(2, 40500, 80999)],
            [MakePeriod(1, V1, K(0L), K(40499L)), MakePeriod(2, V1, K(40500L), K(80999L))]);
        _ = Run(input); // warm-up (JIT)
        var times = new List<double>();
        PossessionResult? last = null;
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            last = Run(input);
            watch.Stop();
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        var text = string.Join(", ", times.Select(t => t.ToString("F0", CultureInfo.InvariantCulture)));
        output.WriteLine($"22 tracks x 81000 points + 81000 ball rows, 3 runs after a warm-up: {text} ms; logical cores {Environment.ProcessorCount}");
        Assert.Equal(81000, last!.Total.TotalFrames);
        Assert.True(times.Min() <= 5000, "times (ms): " + text);
    }
}
