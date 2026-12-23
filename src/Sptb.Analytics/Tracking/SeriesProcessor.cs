using System.Runtime.InteropServices;
using Sptb.Analytics.Tagging;
using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>The positions of one subject on one video after cleaning: smoothed X/Y per frame from <see cref="FirstFrame"/>, NaN where nothing is known.</summary>
internal sealed class CleanSeries(VideoId video, long firstFrame, double[] x, double[] y)
{
    internal VideoId Video { get; } = video;

    internal long FirstFrame { get; } = firstFrame;

    internal double[] X { get; } = x;

    internal double[] Y { get; } = y;

    internal long LastFrame => FirstFrame + X.Length - 1;
}

/// <summary>The directly computed speed of one subject on one video per frame from <see cref="FirstFrame"/>: never held or borrowed from a neighbour, NaN where there is none.</summary>
internal sealed class FrameSpeedSeries(VideoId video, long firstFrame, double[] metresPerSecond)
{
    internal VideoId Video { get; } = video;

    internal long FirstFrame { get; } = firstFrame;

    internal double[] MetresPerSecond { get; } = metresPerSecond;
}

/// <summary>One person or one unnamed track while it is being processed.</summary>
internal sealed class SubjectWork
{
    private readonly Dictionary<int, GroupAccumulator> _groups = [];
    private readonly Func<int, GroupAccumulator>? _factory;
    private int _lastKey;
    private GroupAccumulator? _lastGroup;

    internal SubjectWork(Guid? playerId, List<TrackWithPoints> tracks, Known<Guid> team, Known<TrackRole> role, Func<Known<Guid>, int, GroupAccumulator> factory)
    {
        PlayerId = playerId;
        Tracks = tracks;
        Team = team;
        Role = role;
        _factory = pk => factory(team, pk);
    }

    internal Guid? PlayerId { get; }

    internal List<TrackWithPoints> Tracks { get; }

    internal Known<Guid> Team { get; }

    internal Known<TrackRole> Role { get; }

    internal int SortRank { get; init; }

    /// <summary>Passes the player filter: its numbers are reported and added to its team.</summary>
    internal bool Reported { get; init; }

    /// <summary>Its cleaned positions are needed for the team shape.</summary>
    internal bool NeedsShape { get; init; }

    internal List<CleanSeries> Series { get; } = [];

    /// <summary>Filled with the direct speed per frame when not null; null (the default) = not asked for.</summary>
    internal List<FrameSpeedSeries>? FrameSpeeds { get; init; }

    internal long PointsOfOtherTrack { get; set; }

    internal long StepsCrossingPeriods { get; set; }

    internal IReadOnlyDictionary<int, GroupAccumulator> Groups => _groups;

    internal GroupAccumulator Group(int periodKey)
    {
        if (_lastGroup is not null && _lastKey == periodKey) return _lastGroup;
        if (!_groups.TryGetValue(periodKey, out var g)) _groups[periodKey] = g = _factory!(periodKey);
        _lastKey = periodKey;
        _lastGroup = g;
        return g;
    }
}

/// <summary>Cleans the points of one subject on one video and adds what is left to the group sums. See TrackStatsOptions for every parameter.</summary>
internal static class SeriesProcessor
{
    private const long MaxDenseFrames = 50_000_000;


    private readonly record struct Raw(long Frame, double X, double Y);

    internal static void ProcessSubject(StatsContext c, SubjectWork s)
    {
        var scratch = new SavitzkyGolay.Scratch();
        foreach (var byVideo in s.Tracks.GroupBy(t => t.Track.VideoId).OrderBy(g => g.Key.Hex, StringComparer.Ordinal))
        {
            ProcessSeries(c, s, byVideo.Key, [.. byVideo], scratch);
        }
    }

    private static int OddFrames(double seconds, double fps, int minimum)
    {
        var n = (int)Math.Round(seconds * fps);
        if (n < minimum) n = minimum;
        return n % 2 == 0 ? n + 1 : n;
    }

    private static double Median(double[] a, int n)
    {
        for (var i = 1; i < n; i++)
        {
            var v = a[i];
            var j = i - 1;
            while (j >= 0 && a[j] > v)
            {
                a[j + 1] = a[j];
                j--;
            }

            a[j + 1] = v;
        }

        return (n & 1) == 1 ? a[n / 2] : (a[n / 2 - 1] + a[n / 2]) / 2;
    }

    private static void ProcessSeries(StatsContext c, SubjectWork s, VideoId video, List<TrackWithPoints> tracks, SavitzkyGolay.Scratch scratch)
    {
        var opt = c.Options;
        var clock = c.Clocks[video];
        var fps = clock.Fps;
        var fs = clock.FrameSeconds;
        var spans = c.PeriodsByVideo.TryGetValue(video, out var sp) ? sp : [];
        var count = s.Reported;

        // 1. collect the points that have a usable position
        var raw = new List<Raw>(tracks.Sum(t => t.Points.Count));
        foreach (var tw in tracks)
        {
            foreach (var p in tw.Points)
            {
                if (p.TrackId != tw.Track.Id)
                {
                    s.PointsOfOtherTrack++;
                    continue;
                }

                var frame = p.Frame;
                var pk = StatsContext.PeriodKeyAt(spans, frame);
                var g = count && c.InScope(video, frame, pk) ? s.Group(pk) : null;
                if (g is not null) g.PointsGiven++;
                if (!c.PitchKnown)
                {
                    if (g is not null)
                    {
                        g.NoPitch++;
                        g.NoPitchNoCalibration++;
                    }

                    continue;
                }

                if (!p.Pitch.TryGetValue(out var pp))
                {
                    if (g is not null)
                    {
                        g.NoPitch++;
                        if (p.Pitch.Reason == UnknownReason.NoCalibration) g.NoPitchNoCalibration++;
                    }

                    continue;
                }

                if (frame < 0 || !double.IsFinite(pp.X) || !double.IsFinite(pp.Y))
                {
                    if (g is not null) g.NonFinite++;
                    continue;
                }

                if (p.Source == Source.Interpolated && !opt.UseInterpolatedPoints)
                {
                    // CV filled this frame in across a gap: it is a guess, not an observation
                    if (g is not null) g.Interpolated++;
                    continue;
                }

                raw.Add(new Raw(frame, pp.X, pp.Y));
            }
        }

        if (raw.Count == 0) return;
        var sorted = true;
        for (var i = 1; i < raw.Count && sorted; i++) sorted = raw[i - 1].Frame <= raw[i].Frame;
        if (!sorted) CollectionsMarshal.AsSpan(raw).Sort((a, b) => a.Frame.CompareTo(b.Frame));

        // a frame with two points (two tracks of one player at once, or a repeated frame) has no right answer: both go
        var kept = new List<Raw>(raw.Count);
        for (var i = 0; i < raw.Count;)
        {
            var j = i + 1;
            while (j < raw.Count && raw[j].Frame == raw[i].Frame) j++;
            if (j - i == 1)
            {
                kept.Add(raw[i]);
            }
            else if (count)
            {
                var pk = StatsContext.PeriodKeyAt(spans, raw[i].Frame);
                if (c.InScope(video, raw[i].Frame, pk)) s.Group(pk).Conflict += j - i;
            }

            i = j;
        }

        if (kept.Count == 0) return;
        var first = kept[0].Frame;
        var lenL = kept[^1].Frame - first + 1;
        if (lenL > MaxDenseFrames) throw new InvalidOperationException("The frames of one track span more than 50 million frames.");
        var len = (int)lenL;
        var xs = new double[len];
        var ys = new double[len];
        Array.Fill(xs, double.NaN);
        Array.Fill(ys, double.NaN);
        foreach (var r in kept)
        {
            xs[(int)(r.Frame - first)] = r.X;
            ys[(int)(r.Frame - first)] = r.Y;
        }

        void Count(int off, Action<GroupAccumulator> add)
        {
            if (!count) return;
            var f = first + off;
            var pk = StatsContext.PeriodKeyAt(spans, f);
            if (c.InScope(video, f, pk)) add(s.Group(pk));
        }

        // 2. spikes: far from the per-axis median of the neighbours
        var win = OddFrames(opt.OutlierWindowSeconds, fps, 3);
        var hw = (win - 1) / 2;
        var bx = new double[win];
        var by = new double[win];
        var thr2 = opt.OutlierThresholdMetres * opt.OutlierThresholdMetres;
        var spike = new List<int>();
        for (var off = 0; off < len; off++)
        {
            var xo = xs[off];
            if (double.IsNaN(xo)) continue;
            var yo = ys[off];
            var lo = Math.Max(0, off - hw);
            var hi = Math.Min(len - 1, off + hw);
            var n = 0;
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            for (var k = lo; k <= hi; k++)
            {
                var xv = xs[k];
                if (double.IsNaN(xv)) continue;
                var yv = ys[k];
                bx[n] = xv;
                by[n] = yv;
                n++;
                if (xv < minX) minX = xv;
                if (xv > maxX) maxX = xv;
                if (yv < minY) minY = yv;
                if (yv > maxY) maxY = yv;
            }

            if (n < 3) continue;

            // the median lies between the smallest and the largest value, so if even the worst case is inside the threshold there is no spike and no sorting is needed
            var worstX = Math.Max(xo - minX, maxX - xo);
            var worstY = Math.Max(yo - minY, maxY - yo);
            if (worstX * worstX + worstY * worstY <= thr2) continue;
            var dx = xo - Median(bx, n);
            var dy = yo - Median(by, n);
            if (dx * dx + dy * dy > thr2) spike.Add(off);
        }

        foreach (var off in spike)
        {
            xs[off] = ys[off] = double.NaN;
            Count(off, g => g.Outlier++);
        }

        // 3. segments: a long gap or a jump starts a new one
        var maxGap = Math.Max(1, (int)Math.Floor(opt.MaxGapSeconds * fps + 1e-9));
        var seg = new int[len];
        var segCount = new List<int>();
        var segStart = new List<int>();
        var segEnd = new List<int>();
        var prev = -1;
        for (var off = 0; off < len; off++)
        {
            if (double.IsNaN(xs[off]))
            {
                seg[off] = -1;
                continue;
            }

            var newSegment = prev < 0;
            if (prev >= 0)
            {
                var gap = off - prev;
                if (gap > maxGap)
                {
                    newSegment = true;
                    Count(off, g => g.GapSplits++);
                }
                else
                {
                    var ddx = xs[off] - xs[prev];
                    var ddy = ys[off] - ys[prev];
                    var d = Math.Sqrt(ddx * ddx + ddy * ddy);
                    if (d > opt.MaxSpeedMetresPerSecond * gap * fs + opt.JumpAllowanceMetres)
                    {
                        newSegment = true;
                        Count(off, g => g.JumpSplits++);
                    }
                }
            }

            if (newSegment)
            {
                segCount.Add(0);
                segStart.Add(off);
                segEnd.Add(off);
            }

            seg[off] = segCount.Count - 1;
            segCount[^1]++;
            segEnd[^1] = off;
            prev = off;
        }

        // 4. segments that are too short are dropped
        for (var off = 0; off < len; off++)
        {
            if (seg[off] < 0 || segCount[seg[off]] >= opt.MinSegmentSamples) continue;
            xs[off] = ys[off] = double.NaN;
            seg[off] = -1;
            Count(off, g => g.ShortSegment++);
        }

        // 5. smoothing: the smoothed position, and the speed of the local polynomial where the window is full and symmetric
        var sx = xs;
        var sy = ys;
        double[]? spd = null;
        double[]? sspd = null;
        bool[]? held = null;
        double sprintWindowSeconds = 0;
        if (opt.Smoothing == SmoothingMode.SavitzkyGolay)
        {
            sx = new double[len];
            sy = new double[len];
            spd = new double[len];
            Array.Fill(sx, double.NaN);
            Array.Fill(sy, double.NaN);
            Array.Fill(spd, double.NaN);
            var h = (OddFrames(opt.SmoothingWindowSeconds, fps, opt.PolynomialOrder + 2) - 1) / 2;
            var hs = (OddFrames(opt.SprintWindowSeconds, fps, opt.PolynomialOrder + 2) - 1) / 2;
            sprintWindowSeconds = (2 * hs + 1) * fs;
            var w = SavitzkyGolay.Weights(h, opt.PolynomialOrder);
            var wd = SavitzkyGolay.DerivativeWeights(h, opt.PolynomialOrder);
            var wds = SavitzkyGolay.DerivativeWeights(hs, opt.PolynomialOrder);
            var left = new int[len];
            var right = new int[len];
            for (var off = 0; off < len; off++)
            {
                if (seg[off] >= 0) left[off] = off > 0 && seg[off - 1] == seg[off] ? left[off - 1] + 1 : 1;
            }

            for (var off = len - 1; off >= 0; off--)
            {
                if (seg[off] >= 0) right[off] = off < len - 1 && seg[off + 1] == seg[off] ? right[off + 1] + 1 : 1;
            }

            var buffer = 2 * Math.Max(h, hs) + 1;
            var rel = new double[buffer];
            var gx = new double[buffer];
            var gy = new double[buffer];
            var need = (h + 1) / 2;
            for (var off = 0; off < len; off++)
            {
                if (seg[off] < 0) continue;
                if (left[off] > h && right[off] > h)
                {
                    // the value weights are symmetric and the slope weights antisymmetric, so each pair of samples is used once
                    double px = w[h] * xs[off], py = w[h] * ys[off], dx = 0, dy = 0;
                    for (var k = 1; k <= h; k++)
                    {
                        double xa = xs[off + k], xb = xs[off - k], ya = ys[off + k], yb = ys[off - k];
                        px += w[h + k] * (xa + xb);
                        py += w[h + k] * (ya + yb);
                        dx += wd[h + k] * (xa - xb);
                        dy += wd[h + k] * (ya - yb);
                    }

                    sx[off] = px;
                    sy[off] = py;
                    spd[off] = Math.Sqrt(dx * dx + dy * dy) * fps;
                    continue;
                }

                var n = 0;
                int nl = 0, nr = 0;
                var lo = Math.Max(0, off - h);
                var hi = Math.Min(len - 1, off + h);
                for (var k = lo; k <= hi; k++)
                {
                    if (seg[k] != seg[off]) continue;
                    rel[n] = (double)(k - off) / h;
                    gx[n] = xs[k];
                    gy[n] = ys[k];
                    n++;
                    if (k < off) nl++;
                    else if (k > off) nr++;
                }

                var fit = SavitzkyGolay.TryFitCentre(rel, gx, gy, n, opt.PolynomialOrder, h, scratch);
                if (fit is { } f)
                {
                    sx[off] = f.X;
                    sy[off] = f.Y;

                    // a speed needs a window that lies inside the segment and has samples on both sides; the first and last half window of a segment do not
                    var inside = off - h >= segStart[seg[off]] && off + h <= segEnd[seg[off]];
                    if (inside && nl >= need && nr >= need) spd[off] = Math.Sqrt(f.Dx * f.Dx + f.Dy * f.Dy) * fps;
                }
                else
                {
                    seg[off] = -1;
                    Count(off, g => g.ShortSegment++);
                }
            }

            // the speed for sprints comes from its own, shorter window; again only where that window is full and symmetric
            sspd = new double[len];
            Array.Fill(sspd, double.NaN);
            var needS = (hs + 1) / 2;
            for (var off = 0; off < len; off++)
            {
                if (seg[off] < 0) continue;
                if (left[off] > hs && right[off] > hs)
                {
                    double dx = 0, dy = 0;
                    for (var k = 1; k <= hs; k++)
                    {
                        dx += wds[hs + k] * (xs[off + k] - xs[off - k]);
                        dy += wds[hs + k] * (ys[off + k] - ys[off - k]);
                    }

                    sspd[off] = Math.Sqrt(dx * dx + dy * dy) * fps;
                    continue;
                }

                if (off - hs < segStart[seg[off]] || off + hs > segEnd[seg[off]]) continue;
                var n = 0;
                int nl = 0, nr = 0;
                for (var k = off - hs; k <= off + hs; k++)
                {
                    if (seg[k] != seg[off]) continue;
                    rel[n] = (double)(k - off) / hs;
                    gx[n] = xs[k];
                    gy[n] = ys[k];
                    n++;
                    if (k < off) nl++;
                    else if (k > off) nr++;
                }

                if (nl < needS || nr < needS) continue;
                var fit = SavitzkyGolay.TryFitCentre(rel, gx, gy, n, opt.PolynomialOrder, hs, scratch);
                if (fit is { } f) sspd[off] = Math.Sqrt(f.Dx * f.Dx + f.Dy * f.Dy) * fps;
            }

            // spd holds only directly computed speeds here; HoldNearest clones it, so this array is not changed afterwards
            s.FrameSpeeds?.Add(new FrameSpeedSeries(video, first, spd));

            held = new bool[len];
            if (opt.HoldEdgeSpeed) spd = HoldNearest(spd, seg, h, held);
        }

        if (s.NeedsShape) s.Series.Add(new CleanSeries(video, first, sx, sy));
        if (count) Accumulate(c, s, video, spans, first, len, sx, sy, spd, held, sspd, sprintWindowSeconds, seg, maxGap, clock);
    }

    /// <summary>A sample without a usable speed takes the speed of the nearest sample of the same segment that has one, if that is at most <paramref name="reach"/> frames away; such a sample is marked held.</summary>
    private static double[] HoldNearest(double[] spd, int[] seg, int reach, bool[] held)
    {
        var len = spd.Length;
        var before = new int[len];
        var last = -1;
        for (var i = 0; i < len; i++)
        {
            if (seg[i] < 0)
            {
                before[i] = -1;
                continue;
            }

            if (last >= 0 && seg[last] != seg[i]) last = -1;
            if (!double.IsNaN(spd[i])) last = i;
            before[i] = last;
        }

        var used = (double[])spd.Clone();
        var next = -1;
        for (var i = len - 1; i >= 0; i--)
        {
            if (seg[i] < 0) continue;
            if (next >= 0 && seg[next] != seg[i]) next = -1;
            if (!double.IsNaN(spd[i]))
            {
                next = i;
                continue;
            }

            var a = before[i];
            var b = next;
            var da = a >= 0 && i - a <= reach ? i - a : int.MaxValue;
            var db = b >= 0 && b - i <= reach ? b - i : int.MaxValue;
            if (da == int.MaxValue && db == int.MaxValue) continue;
            used[i] = spd[da <= db ? a : b];
            held[i] = true;
        }

        return used;
    }

    private static bool HalfBetween(PeriodSpan[] spans, long after, long before)
    {
        foreach (var sp in spans)
        {
            if (sp.Start > after && sp.Start < before) return true;
        }

        return false;
    }

    private static void Accumulate(StatsContext c, SubjectWork s, VideoId video, PeriodSpan[] spans, long first, int len, double[] sx, double[] sy, double[]? spd, bool[]? held, double[]? sspd, double sprintWindowSeconds, int[] seg, int maxGap, VideoClock clock)
    {
        var opt = c.Options;
        var fs = clock.FrameSeconds;
        var zones = opt.SpeedZones;
        var oriented = opt.HeatmapOrientation == HeatmapOrientation.AttackLeftToRight;
        var cell = opt.HeatmapCellMetres;
        var sprintMs = opt.SprintThresholdKmh / 3.6;
        var maxSpeed = opt.MaxSpeedMetresPerSecond;
        var stationaryMs = opt.StationaryBelowKmh / 3.6;
        var prev = -1;
        var prevKey = 0;
        var prevScope = false;

        // a sprint is a run of samples whose speed (short window) is at or above the threshold
        GroupAccumulator? runGroup = null;
        var runFirst = 0;
        var runLast = 0;
        var runSeg = -1;
        var runPeak = 0.0;
        var runSum = 0.0;
        var runN = 0;

        void FinishRun()
        {
            if (runGroup is not null)
            {
                var count = runLast - runFirst + 1;
                var duration = count * fs;

                // the blur compensation only for a run that is clearly above the threshold for a while: a steady run just below it crosses the threshold by noise alone
                if (opt.SprintBlurCompensation && sprintWindowSeconds > 0 && duration >= opt.SprintCompensationMinRunSeconds - 1e-9 && runSum / runN * 3.6 >= opt.SprintThresholdKmh + opt.SprintCompensationMarginKmh)
                {
                    duration += sprintWindowSeconds * Math.Clamp(2 * sprintMs / runPeak - 1, 0, 1);
                }

                if (duration >= opt.MinSprintSeconds - 1e-9) runGroup.Sprints++;
            }

            runGroup = null;
        }

        // the coverage span is closed per video (and where a known half lies between two stretches outside the halves)
        GroupAccumulator? spanGroup = null;
        long spanFirst = 0, spanLast = 0;

        void CloseSpan()
        {
            if (spanGroup is not null) spanGroup.Spanned += spanLast - spanFirst + 1;
            spanGroup = null;
        }

        for (var off = 0; off < len; off++)
        {
            var x = sx[off];
            if (double.IsNaN(x) || seg[off] < 0) continue;
            var y = sy[off];
            var frame = first + off;
            var pk = StatsContext.PeriodKeyAt(spans, frame);
            var scope = c.InScope(video, frame, pk);
            GroupAccumulator? g = null;
            if (scope)
            {
                g = s.Group(pk);
                g.Observed++;
                g.ObservedSeconds += fs;
                if (spanGroup is null)
                {
                    spanGroup = g;
                    spanFirst = frame;
                }
                else if (!ReferenceEquals(spanGroup, g) || (pk == StatsContext.UnknownPeriodKey && HalfBetween(spans, spanLast, frame)))
                {
                    CloseSpan();
                    spanGroup = g;
                    spanFirst = frame;
                }

                spanLast = frame;
                if (spd is not null && double.IsNaN(spd[off])) g.NoSpeedSeconds += fs;
                g.SumX += x;
                g.SumY += y;
                var turned = AttackNormalizer.Normalize(Known.Of(new PitchPoint(x, y)), g.Direction, c.Length, c.Width);
                var normalizable = turned.TryGetValue(out var np);
                if (normalizable)
                {
                    g.NormSumX += np.X;
                    g.NormSumY += np.Y;
                    g.NormCount++;
                }
                else
                {
                    g.NotNormCount++;
                }

                if (oriented && !normalizable)
                {
                    g.NotNormSeconds += fs;
                }
                else
                {
                    var hx = oriented ? np.X : x;
                    var hy = oriented ? np.Y : y;
                    const double tol = StatsContext.EdgeToleranceMetres;
                    if (hx >= -tol && hx <= c.L + tol && hy >= -tol && hy <= c.W + tol)
                    {
                        g.Grid ??= new double[c.Columns * c.Rows];
                        var col = Math.Clamp((int)Math.Floor(hx / cell), 0, c.Columns - 1);
                        var row = Math.Clamp((int)Math.Floor(hy / cell), 0, c.Rows - 1);
                        g.Grid[row * c.Columns + col] += fs;
                    }
                    else
                    {
                        g.OutsideSeconds += fs;
                    }
                }
            }

            // the speed of the sample for the sprint test: the short-window speed, or (without smoothing) the speed of the step that ends here
            var sprintSpeed = sspd is null ? double.NaN : sspd[off];
            var gap = prev >= 0 ? off - prev : 0;
            if (prev >= 0 && seg[off] == seg[prev] && gap <= maxGap && scope && prevScope)
            {
                if (pk != prevKey)
                {
                    s.StepsCrossingPeriods++;
                }
                else
                {
                    var dt = gap * fs;
                    double d = 0, v = 0;
                    var measured = true;
                    var pure = true;
                    if (spd is null || held is null)
                    {
                        // no smoothing: the straight chord between the two samples
                        var cx = x - sx[prev];
                        var cy = y - sy[prev];
                        d = Math.Sqrt(cx * cx + cy * cy);
                        v = d / dt;
                        sprintSpeed = v;
                    }
                    else if (double.IsNaN(spd[prev]) || double.IsNaN(spd[off]))
                    {
                        measured = false;
                    }
                    else
                    {
                        // smoothed: the speed of the fitted curve averaged over the step (trapezoid), so the distance follows the curve and not the noise
                        v = 0.5 * (spd[prev] + spd[off]);
                        d = v * dt;
                        pure = !held[prev] && !held[off];
                    }

                    if (measured)
                    {
                        if (v > maxSpeed)
                        {
                            g!.ImpossibleSteps++;
                        }
                        else
                        {
                            g!.StepSeconds += dt;
                            g.Steps++;
                            if (!pure) g.HeldSeconds += dt;
                            if (gap > 1) g.Bridged += gap - 1;
                            if (pure && v > g.MaxSpeed) g.MaxSpeed = v;
                            if (v < stationaryMs)
                            {
                                g.DeadbandMetres += d;
                            }
                            else
                            {
                                g.Distance += d;
                                var kmh = v * 3.6;
                                var z = zones.Count - 1;
                                while (z > 0 && kmh < zones[z].LowerKmh) z--;
                                g.ZoneMetres[z] += d;
                            }
                        }
                    }
                }
            }

            if (g is not null && !double.IsNaN(sprintSpeed))
            {
                g.SprintSamples++;
                if (sprintSpeed >= sprintMs && sprintSpeed <= maxSpeed)
                {
                    if (runGroup is not null && ReferenceEquals(runGroup, g) && seg[off] == runSeg && off - runLast <= maxGap)
                    {
                        runLast = off;
                        runSum += sprintSpeed;
                        runN++;
                        if (sprintSpeed > runPeak) runPeak = sprintSpeed;
                    }
                    else
                    {
                        FinishRun();
                        runGroup = g;
                        runFirst = off;
                        runLast = off;
                        runSeg = seg[off];
                        runPeak = sprintSpeed;
                        runSum = sprintSpeed;
                        runN = 1;
                    }
                }
                else
                {
                    FinishRun();
                }
            }
            else
            {
                FinishRun();
            }

            prev = off;
            prevKey = pk;
            prevScope = scope;
        }

        FinishRun();
        CloseSpan();
    }
}
