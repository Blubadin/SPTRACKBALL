using Sptb.Analytics.Tagging;
using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>The team shape at regular instants, from the cleaned positions. Only the frame itself is used: nobody is filled in from a neighbouring frame.</summary>
internal static class TeamShapeCalculator
{
    private readonly record struct Member(double X, double Y, bool Keeper);

    internal static TeamShapeSeries? Compute(StatsContext c, Guid team, IReadOnlyList<SubjectWork> subjects)
    {
        var items = new List<(CleanSeries Series, bool Keeper)>();
        foreach (var s in subjects)
        {
            if (!s.Team.TryGetValue(out var t) || t != team) continue;
            var keeper = s.Role.TryGetValue(out var role) && role == TrackRole.Goalkeeper;
            foreach (var se in s.Series) items.Add((se, keeper));
        }

        if (items.Count == 0) return null;
        var opt = c.Options;
        var samples = new List<TeamShapeSample>();
        var members = new List<Member>();
        var points = new List<(double X, double Y)>();
        var turned = new List<double>();
        foreach (var byVideo in items.GroupBy(i => i.Series.Video).OrderBy(g => g.Key.Hex, StringComparer.Ordinal))
        {
            var video = byVideo.Key;
            var clock = c.Clocks[video];
            var step = Math.Max(1L, (long)Math.Round(opt.ShapeIntervalSeconds * clock.Fps));
            var minFirst = byVideo.Min(i => i.Series.FirstFrame);
            var maxLast = byVideo.Max(i => i.Series.LastFrame);
            var spans = c.PeriodsByVideo.TryGetValue(video, out var sp) ? sp : [];
            var f0 = (minFirst + step - 1) / step * step;
            for (var f = f0; f <= maxLast; f += step)
            {
                var pk = StatsContext.PeriodKeyAt(spans, f);
                if (!c.InScope(video, f, pk)) continue;
                members.Clear();
                foreach (var (se, keeper) in byVideo)
                {
                    if (f < se.FirstFrame || f > se.LastFrame) continue;
                    var off = (int)(f - se.FirstFrame);
                    var x = se.X[off];
                    if (double.IsNaN(x)) continue;
                    if (keeper && !opt.ShapeIncludesGoalkeeper) continue;
                    members.Add(new Member(x, se.Y[off], keeper));
                }

                samples.Add(Measure(c, team, video, f, f * clock.FrameSeconds, pk, members, points, turned));
            }
        }

        return new TeamShapeSeries { TeamId = team, Samples = samples, Summary = Summarize(samples, ExpectedInstants(c, [.. items.Select(i => i.Series.Video).Distinct()])) };
    }

    private static TeamShapeSample Measure(StatsContext c, Guid team, VideoId video, long frame, double seconds, int pk, List<Member> members, List<(double X, double Y)> points, List<double> turned)
    {
        var opt = c.Options;
        var period = pk == StatsContext.UnknownPeriodKey ? Known.Unknown<int>(UnknownReason.NotTagged) : Known.Of(pk);
        var n = members.Count;
        if (n < opt.MinPlayersForShape)
        {
            var none = UnknownReason.NotObserved;
            return new TeamShapeSample
            {
                VideoId = video,
                Frame = frame,
                Seconds = seconds,
                Period = period,
                PlayersUsed = n,
                Width = Known.Unknown<double>(none),
                Length = Known.Unknown<double>(none),
                HullAreaSquareMetres = Known.Unknown<double>(none),
                DefensiveLineHeight = Known.Unknown<double>(none),
                LineMeansX = Known.Unknown<IReadOnlyList<double>>(none),
                LineSpacings = Known.Unknown<IReadOnlyList<double>>(none),
            };
        }

        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        points.Clear();
        foreach (var m in members)
        {
            minX = Math.Min(minX, m.X);
            maxX = Math.Max(maxX, m.X);
            minY = Math.Min(minY, m.Y);
            maxY = Math.Max(maxY, m.Y);
            points.Add((m.X, m.Y));
        }

        var area = Geometry2D.PolygonArea(Geometry2D.ConvexHull(points));

        // the own goal line is where the team's attack starts: after turning to attack left to right it is X = 0
        var direction = c.DirectionOf(Known.Of(team), pk);
        Known<double> defHeight;
        Known<IReadOnlyList<double>> lineMeans, lineSpacings;
        if (!direction.IsKnown)
        {
            defHeight = Known.Unknown<double>(UnknownReason.NotTagged);
            lineMeans = Known.Unknown<IReadOnlyList<double>>(UnknownReason.NotTagged);
            lineSpacings = Known.Unknown<IReadOnlyList<double>>(UnknownReason.NotTagged);
        }
        else
        {
            turned.Clear();
            var rearmost = double.MaxValue;
            foreach (var m in members)
            {
                var t = AttackNormalizer.Normalize(Known.Of(new PitchPoint(m.X, m.Y)), direction, c.Length, c.Width);
                var tx = t.Value.X;
                turned.Add(tx);
                if (!m.Keeper && tx < rearmost) rearmost = tx;
            }

            defHeight = rearmost == double.MaxValue ? Known.Unknown<double>(UnknownReason.NotObserved) : Known.Of(rearmost);
            if (n >= opt.LineCount)
            {
                turned.Sort();
                var means = LineClustering.LineMeans(turned, opt.LineCount);
                var gaps = new double[means.Length - 1];
                for (var i = 0; i < gaps.Length; i++) gaps[i] = means[i + 1] - means[i];
                lineMeans = Known.Of<IReadOnlyList<double>>(means);
                lineSpacings = Known.Of<IReadOnlyList<double>>(gaps);
            }
            else
            {
                lineMeans = Known.Unknown<IReadOnlyList<double>>(UnknownReason.NotObserved);
                lineSpacings = Known.Unknown<IReadOnlyList<double>>(UnknownReason.NotObserved);
            }
        }

        return new TeamShapeSample
        {
            VideoId = video,
            Frame = frame,
            Seconds = seconds,
            Period = period,
            PlayersUsed = n,
            Width = Known.Of(maxY - minY),
            Length = Known.Of(maxX - minX),
            HullAreaSquareMetres = Known.Of(area),
            DefensiveLineHeight = defHeight,
            LineMeansX = lineMeans,
            LineSpacings = lineSpacings,
        };
    }

    /// <summary>Instants on the grid inside the known halves that pass the filter, on the given videos: what a complete record would have.</summary>
    private static Known<int> ExpectedInstants(StatsContext c, List<VideoId> videos)
    {
        long total = 0;
        var anyHalf = false;
        foreach (var video in videos)
        {
            if (!c.PeriodsByVideo.TryGetValue(video, out var spans)) continue;
            var step = Math.Max(1L, (long)Math.Round(c.Options.ShapeIntervalSeconds * c.Clocks[video].Fps));
            foreach (var sp in spans)
            {
                anyHalf = true;
                if (!c.Filter.Period.Matches(sp.Index)) continue;
                var lo = sp.Start;
                var hi = sp.End;
                if (c.Filter.Window is { } w)
                {
                    if (w.VideoId != video) continue;
                    lo = Math.Max(lo, w.Span.Start);
                    hi = Math.Min(hi, w.Span.End);
                }

                if (hi < lo) continue;
                var first = (lo + step - 1) / step;
                var last = hi / step;
                if (last >= first) total += last - first + 1;
            }
        }

        return anyHalf ? Known.Of((int)Math.Min(total, int.MaxValue)) : Known.Unknown<int>(UnknownReason.NotApplicable);
    }

    private static TeamShapeSummary Summarize(List<TeamShapeSample> samples, Known<int> expected)
    {
        var inHalves = samples.Count(s => s.Period.IsKnown && s.Width.IsKnown);
        var known = samples.Where(s => s.Width.IsKnown).ToList();
        var defs = samples.Where(s => s.DefensiveLineHeight.IsKnown).ToList();
        static Known<double> Mean(List<TeamShapeSample> list, Func<TeamShapeSample, double> pick) =>
            list.Count == 0 ? Known.Unknown<double>(UnknownReason.NotObserved) : Known.Of(list.Sum(pick) / list.Count);
        return new TeamShapeSummary
        {
            Instants = samples.Count,
            InstantsExpected = expected,
            InstantsKnownInHalves = inHalves,
            InstantsKnownFraction = expected.TryGetValue(out var e) && e > 0 ? Known.Of((double)inHalves / e) : Known.Unknown<double>(UnknownReason.NotApplicable),
            InstantsKnown = known.Count,
            MeanWidth = Mean(known, s => s.Width.Value),
            MeanLength = Mean(known, s => s.Length.Value),
            MeanHullAreaSquareMetres = Mean(known, s => s.HullAreaSquareMetres.Value),
            MeanDefensiveLineHeight = Mean(defs, s => s.DefensiveLineHeight.Value),
        };
    }
}
