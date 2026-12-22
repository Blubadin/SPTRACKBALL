using System.Reflection;
using Sptb.Analytics.RingOverlay;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.RingOverlay;

/// <summary>T40a: the per-frame speed of the label. 25 fps and the default 1 s smoothing window, so the half window is 12 frames.</summary>
public sealed class FrameSpeedCalculatorTests
{
    private const int H = 12;

    private static readonly Track T1 = MakeTrack(1);

    private static FrameSpeeds Speeds(TrackStatsInput input, TrackStatsOptions? options = null) => FrameSpeedCalculator.Compute(input, options);

    private static void AssertKmh(double expected, Known<double> actual, int digits = 6)
    {
        Assert.True(actual.IsKnown, $"expected {expected} km/h, got {actual}");
        Assert.Equal(expected, actual.Value, digits);
    }

    private static void AssertUnknown(UnknownReason reason, Known<double> actual)
    {
        Assert.False(actual.IsKnown, $"expected UNKNOWN({reason}), got {actual}");
        Assert.Equal(reason, actual.Reason);
    }

    /// <summary>100 frames at 5 m/s along X.</summary>
    private static List<TrackPoint> Straight(Track track) => Run(track, 0, 100, 10, 30, 5);

    [Fact]
    public void Constant_five_metres_per_second_is_18_kmh()
    {
        var speeds = Speeds(One(T1, Straight(T1)));
        for (var f = H; f <= 99 - H; f++) AssertKmh(18, speeds.KmhAt(T1.Id, f));
    }

    [Fact]
    public void Constant_acceleration_gives_a_times_t_exactly()
    {
        var points = Points(T1, 0, 100, i => (5 + 0.5 * 2.0 * (i / Fps) * (i / Fps), 30));
        var speeds = Speeds(One(T1, points));
        for (var f = H; f <= 99 - H; f++) AssertKmh(2.0 * (f / Fps) * 3.6, speeds.KmhAt(T1.Id, f));
    }

    [Fact]
    public void The_first_and_last_half_window_are_unknown_although_the_statistics_hold_a_speed_there()
    {
        var input = One(T1, Straight(T1));
        Assert.True(TotalOf(Compute(input)).Physical.HeldEdgeSeconds > 0);
        var speeds = Speeds(input);
        for (var f = 0; f < H; f++)
        {
            AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(T1.Id, f));
            AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(T1.Id, 99 - f));
        }

        AssertKmh(18, speeds.KmhAt(T1.Id, H));
        AssertKmh(18, speeds.KmhAt(T1.Id, 99 - H));
    }

    [Fact]
    public void Holding_edge_speed_or_not_gives_the_same_labels()
    {
        var input = One(T1, Straight(T1));
        var held = Speeds(input, TrackStatsOptions.Default with { HoldEdgeSpeed = true });
        var notHeld = Speeds(input, TrackStatsOptions.Default with { HoldEdgeSpeed = false });
        for (var f = 0; f < 100; f++) Assert.Equal(held.KmhAt(T1.Id, f), notHeld.KmhAt(T1.Id, f));
        AssertUnknown(UnknownReason.LowConfidence, held.KmhAt(T1.Id, 0));
        AssertKmh(18, held.KmhAt(T1.Id, 50));
    }

    [Theory]
    [InlineData(Source.Interpolated)]
    [InlineData(Source.Inferred)]
    [InlineData(Source.Imported)]
    public void Positions_that_were_not_seen_are_never_labelled_and_never_change_a_label(Source source)
    {
        List<TrackPoint> With(double offset) =>
            [.. Straight(T1).Select(p => p.Frame is >= 48 and <= 52
                ? p with { Source = source, Pitch = P(p.Pitch.Value.X, p.Pitch.Value.Y + offset) }
                : p)];
        var opt = TrackStatsOptions.Default with { UseInterpolatedPoints = true };
        var a = Speeds(One(T1, With(0)), opt);
        var b = Speeds(One(T1, With(1.0)), opt);
        for (var f = 48; f <= 52; f++) AssertUnknown(UnknownReason.NotObserved, a.KmhAt(T1.Id, f));
        for (var f = 0; f < 100; f++) Assert.Equal(a.KmhAt(T1.Id, f), b.KmhAt(T1.Id, f));
        AssertKmh(18, a.KmhAt(T1.Id, 47));
        AssertKmh(18, a.KmhAt(T1.Id, 53));
    }

    [Theory]
    [InlineData(Source.Interpolated)]
    [InlineData(Source.Inferred)]
    [InlineData(Source.Imported)]
    public void A_point_that_is_not_known_to_be_seen_is_unknown(Source source)
    {
        var points = Straight(T1);
        points[50] = points[50] with { Source = source };
        var speeds = Speeds(One(T1, points));
        AssertUnknown(UnknownReason.NotObserved, speeds.KmhAt(T1.Id, 50));
        AssertKmh(18, speeds.KmhAt(T1.Id, 49));
    }

    [Fact]
    public void One_seen_point_among_imported_ones_has_no_speed()
    {
        var points = Straight(T1).Select(p => p.Frame == 50 ? p : p with { Source = Source.Imported }).ToList();
        AssertUnknown(UnknownReason.LowConfidence, Speeds(One(T1, points)).KmhAt(T1.Id, 50));
    }

    [Fact]
    public void A_point_a_person_entered_is_labelled()
    {
        var points = Straight(T1);
        points[50] = points[50] with { Source = Source.Human };
        AssertKmh(18, Speeds(One(T1, points)).KmhAt(T1.Id, 50));
    }

    [Fact]
    public void A_frame_without_a_point_is_not_observed()
    {
        var points = Straight(T1);
        points.RemoveAt(50);
        var speeds = Speeds(One(T1, points));
        AssertUnknown(UnknownReason.NotObserved, speeds.KmhAt(T1.Id, 50));
        AssertUnknown(UnknownReason.NotObserved, speeds.KmhAt(T1.Id, 5000));
        AssertKmh(18, speeds.KmhAt(T1.Id, 49));
        AssertKmh(18, speeds.KmhAt(T1.Id, 51));
    }

    [Fact]
    public void A_spike_has_no_speed()
    {
        var points = Straight(T1);
        points[50] = points[50] with { Pitch = P(points[50].Pitch.Value.X, 35) };
        var speeds = Speeds(One(T1, points));
        AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(T1.Id, 50));
        AssertKmh(18, speeds.KmhAt(T1.Id, 49));
        AssertKmh(18, speeds.KmhAt(T1.Id, 51));
    }

    [Fact]
    public void A_short_segment_and_the_edges_of_a_long_gap_have_no_speed()
    {
        var points = Run(T1, 0, 50, 10, 30, 5);
        points.AddRange(Run(T1, 100, 50, 40, 30, 5));
        points.AddRange(Run(T1, 200, 3, 60, 30, 5));
        var speeds = Speeds(One(T1, points));
        AssertKmh(18, speeds.KmhAt(T1.Id, 49 - H));
        AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(T1.Id, 49 - H + 1));
        AssertUnknown(UnknownReason.NotObserved, speeds.KmhAt(T1.Id, 75));
        AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(T1.Id, 100 + H - 1));
        AssertKmh(18, speeds.KmhAt(T1.Id, 100 + H));
        for (var f = 200; f < 203; f++) AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(T1.Id, f));
    }

    [Fact]
    public void A_speed_above_the_limit_is_unknown()
    {
        var input = One(T1, Run(T1, 0, 100, 10, 30, 13));
        AssertUnknown(UnknownReason.LowConfidence, Speeds(input).KmhAt(T1.Id, 50));
        AssertKmh(46.8, Speeds(input, TrackStatsOptions.Default with { MaxSpeedMetresPerSecond = 14 }).KmhAt(T1.Id, 50));
    }

    [Fact]
    public void Two_tracks_of_one_player_at_the_same_frame_give_no_speed_there()
    {
        var a = MakeTrack(1, player: K(H1));
        var b = MakeTrack(2, player: K(H1));
        var speeds = Speeds(Input([With(a, Run(a, 0, 100, 10, 30, 5)), With(b, Run(b, 40, 6, 18, 31, 5))]));
        for (var f = 40; f <= 45; f++)
        {
            AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(a.Id, f));
            AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(b.Id, f));
        }

        AssertKmh(18, speeds.KmhAt(a.Id, 30));
        AssertUnknown(UnknownReason.NotObserved, speeds.KmhAt(b.Id, 30));
    }

    [Fact]
    public void The_tracks_of_one_player_are_one_series_and_each_frame_belongs_to_its_own_track()
    {
        var a = MakeTrack(1, player: K(H1));
        var b = MakeTrack(2, player: K(H1));
        var speeds = Speeds(Input([With(a, Run(a, 0, 50, 10, 30, 5)), With(b, Run(b, 50, 50, 20, 30, 5))]));
        AssertKmh(18, speeds.KmhAt(a.Id, 49));
        AssertKmh(18, speeds.KmhAt(b.Id, 50));
        AssertUnknown(UnknownReason.NotObserved, speeds.KmhAt(a.Id, 50));
    }

    [Fact]
    public void Each_video_of_one_player_has_its_own_speeds()
    {
        var a = MakeTrack(1, player: K(H1));
        var b = MakeTrack(2, player: K(H1), video: V2);
        var speeds = Speeds(Input([With(a, Run(a, 0, 100, 10, 30, 5)), With(b, Run(b, 0, 100, 10, 30, 3))]));
        AssertKmh(18, speeds.KmhAt(a.Id, 50));
        AssertKmh(10.8, speeds.KmhAt(b.Id, 50));
    }

    [Fact]
    public void Frames_outside_what_is_left_of_a_player_after_conflicts_are_unknown()
    {
        var c = MakeTrack(1, player: K(H1));
        var d = MakeTrack(2, player: K(H1));
        var other = Run(d, 0, 3, 10, 31, 5);
        other.AddRange(Run(d, 97, 3, 29.4, 31, 5));
        var speeds = Speeds(Input([With(c, Run(c, 0, 100, 10, 30, 5)), With(d, other)]));
        AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(c.Id, 0));
        AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(c.Id, 99));
        AssertKmh(18, speeds.KmhAt(c.Id, 50));
    }

    [Fact]
    public void Two_tracks_of_one_player_that_share_every_frame_have_no_speed()
    {
        var a = MakeTrack(1, player: K(H1));
        var b = MakeTrack(2, player: K(H1));
        var speeds = Speeds(Input([With(a, Run(a, 0, 100, 10, 30, 5)), With(b, Run(b, 0, 100, 10, 31, 5))]));
        AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(a.Id, 50));
        AssertUnknown(UnknownReason.LowConfidence, speeds.KmhAt(b.Id, 50));
    }

    [Fact]
    public void A_track_listed_twice_is_ambiguous_where_both_lists_have_a_frame()
    {
        var speeds = Speeds(Input([With(T1, Straight(T1)), With(T1, Run(T1, 40, 20, 18, 30, 5))]));
        AssertUnknown(UnknownReason.Ambiguous, speeds.KmhAt(T1.Id, 50));
        AssertKmh(18, speeds.KmhAt(T1.Id, 20));
    }

    [Fact]
    public void Two_points_of_one_track_at_one_frame_are_ambiguous()
    {
        var points = Straight(T1);
        points.Add(points[50] with { Pitch = P(1, 1) });
        var speeds = Speeds(One(T1, points));
        AssertUnknown(UnknownReason.Ambiguous, speeds.KmhAt(T1.Id, 50));
        AssertKmh(18, speeds.KmhAt(T1.Id, 49));
    }

    [Fact]
    public void A_point_of_another_track_is_ignored()
    {
        var points = Straight(T1);
        points[50] = points[50] with { TrackId = TrackGuid(9) };
        var speeds = Speeds(One(T1, points));
        AssertUnknown(UnknownReason.NotObserved, speeds.KmhAt(T1.Id, 50));
        AssertUnknown(UnknownReason.MissingData, speeds.KmhAt(TrackGuid(9), 50));
    }

    [Fact]
    public void A_deleted_or_unknown_track_is_missing_data()
    {
        var gone = MakeTrack(2, deleted: true);
        var speeds = Speeds(Input([With(T1, Straight(T1)), With(gone, Straight(gone))]));
        AssertUnknown(UnknownReason.MissingData, speeds.KmhAt(gone.Id, 50));
        AssertUnknown(UnknownReason.MissingData, speeds.KmhAt(TrackGuid(77), 50));
        AssertKmh(18, speeds.KmhAt(T1.Id, 50));
    }

    [Fact]
    public void A_referee_gets_a_speed_whatever_the_filter_says()
    {
        var referee = MakeTrack(3, team: U<Guid>(), role: K(TrackRole.Referee));
        var input = Input([With(referee, Straight(referee))], new TrackStatsFilter { Roles = [TrackRole.Player], Window = new TrackTimeWindow(V1, new FrameSpan(0, 5)) });
        AssertKmh(18, Speeds(input).KmhAt(referee.Id, 50));
    }

    [Fact]
    public void Variable_frame_rate_is_not_applicable_and_a_missing_frame_rate_is_missing_data()
    {
        var tracks = new[] { With(T1, Straight(T1)) };
        var variable = Speeds(Input(tracks, videos: [MakeVideo(V1) with { IsConstantFrameRate = false }]));
        AssertUnknown(UnknownReason.NotApplicable, variable.KmhAt(T1.Id, 50));
        AssertUnknown(UnknownReason.MissingData, Speeds(Input(tracks, videos: [MakeVideo(V1, num: 0)])).KmhAt(T1.Id, 50));
        AssertUnknown(UnknownReason.MissingData, Speeds(Input(tracks, videos: [MakeVideo(V2)])).KmhAt(T1.Id, 50));
    }

    [Fact]
    public void An_unknown_pitch_size_is_no_calibration()
    {
        var speeds = Speeds(Input([With(T1, Straight(T1))], length: U<double>()));
        AssertUnknown(UnknownReason.NoCalibration, speeds.KmhAt(T1.Id, 50));
    }

    [Theory]
    [InlineData(UnknownReason.NoCalibration)]
    [InlineData(UnknownReason.Ambiguous)]
    public void An_unknown_position_keeps_its_own_reason(UnknownReason reason)
    {
        var points = Straight(T1);
        points[50] = points[50] with { Pitch = U<PitchPoint>(reason) };
        AssertUnknown(reason, Speeds(One(T1, points)).KmhAt(T1.Id, 50));
    }

    [Fact]
    public void A_position_that_is_not_a_number_is_ambiguous()
    {
        var points = Straight(T1);
        points[50] = points[50] with { Pitch = P(double.NaN, 30) };
        points[60] = points[60] with { Pitch = P(22, double.NaN) };
        var speeds = Speeds(One(T1, points));
        AssertUnknown(UnknownReason.Ambiguous, speeds.KmhAt(T1.Id, 50));
        AssertUnknown(UnknownReason.Ambiguous, speeds.KmhAt(T1.Id, 60));
    }

    [Fact]
    public void Without_smoothing_there_is_no_direct_speed()
    {
        var speeds = Speeds(One(T1, Straight(T1)), TrackStatsOptions.Default with { Smoothing = SmoothingMode.None });
        AssertUnknown(UnknownReason.NotApplicable, speeds.KmhAt(T1.Id, 50));
    }

    [Fact]
    public void Standing_still_is_a_known_zero_not_unknown()
    {
        var speeds = Speeds(One(T1, Stand(T1, 0, 100, 40, 30)));
        AssertKmh(0, speeds.KmhAt(T1.Id, 50));
    }

    [Fact]
    public void Bad_options_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Speeds(One(T1, Straight(T1)), TrackStatsOptions.Default with { MaxSpeedMetresPerSecond = 0 }));
    }

    private static (Track Track, List<TrackPoint> Points) Noisy(int n, Known<Guid>? player = null)
    {
        var track = MakeTrack(n, player: player);
        var noise = new Gauss(40 + n);
        var points = Points(track, 0, 200, i => (10 + 5.0 * i / Fps + noise.Next(0.05), 20 + n + noise.Next(0.05)));
        return (track, points);
    }

    [Fact]
    public void The_order_of_tracks_and_points_does_not_matter()
    {
        var (a, pa) = Noisy(1, K(H1));
        var (b, pb) = Noisy(2, K(H1));
        var (c, pc) = Noisy(3);
        pb = [.. pb.Select(p => p with { Frame = p.Frame + 150 })];
        var first = Speeds(Input([With(a, pa), With(b, pb), With(c, pc)]));
        var rng = new Random(5);
        List<TrackPoint> Shuffle(List<TrackPoint> list) => [.. list.OrderBy(_ => rng.Next())];
        var second = Speeds(Input([With(c, Shuffle(pc)), With(b, Shuffle(pb)), With(a, Shuffle(pa))]));
        var known = 0;
        foreach (var track in new[] { a, b, c })
        {
            for (var f = 0; f < 350; f++)
            {
                Assert.Equal(first.KmhAt(track.Id, f), second.KmhAt(track.Id, f));
                if (first.KmhAt(track.Id, f).IsKnown) known++;
            }
        }

        Assert.True(known > 200);
    }

    [Fact]
    public void Max_speed_and_distance_of_the_statistics_follow_from_the_frame_speeds()
    {
        var (track, points) = Noisy(1);
        var input = One(track, points);
        var options = TrackStatsOptions.Default with { HoldEdgeSpeed = false, StationaryBelowKmh = 0 };
        var speeds = Speeds(input, options);
        var means = new List<double>();
        for (var f = 0; f < 199; f++)
        {
            if (speeds.KmhAt(track.Id, f).TryGetValue(out var v0) && speeds.KmhAt(track.Id, f + 1).TryGetValue(out var v1)) means.Add((v0 + v1) / 2);
        }

        Assert.Equal(199 - 2 * H, means.Count);
        var physical = TotalOf(Compute(input, options)).Physical;
        Assert.Equal(means.Max(), physical.MaxSpeedKmh.Value, 9);
        Assert.Equal(means.Sum() / 3.6 / Fps, physical.TotalMetres.Value, 9);
        Assert.Equal(means.Max(), TotalOf(Compute(input)).Physical.MaxSpeedKmh.Value, 9);
    }

    [Fact]
    public void Asking_for_frame_speeds_changes_no_statistic_and_not_the_input()
    {
        var (track, points) = Noisy(1);
        points = [.. points.OrderByDescending(p => p.Frame)];
        var before = points.ToArray();
        var input = One(track, points);
        var context = new StatsContext(input, TrackStatsOptions.Default);

        SubjectWork Work(List<FrameSpeedSeries>? speeds)
        {
            var work = new SubjectWork(null, [input.Tracks[0]], track.TeamId, track.Role, (team, key) => new GroupAccumulator(context.Options.SpeedZones.Count, context.DirectionOf(team, key)))
            {
                Reported = true,
                NeedsShape = true,
                FrameSpeeds = speeds,
            };
            SeriesProcessor.ProcessSubject(context, work);
            return work;
        }

        var asked = new List<FrameSpeedSeries>();
        var with = Work(asked);
        var without = Work(null);

        var series = Assert.Single(asked);
        Assert.Equal(0, series.FirstFrame);
        Assert.Equal(200, series.MetresPerSecond.Length);
        Assert.Equal(200 - 2 * H, series.MetresPerSecond.Count(v => !double.IsNaN(v)));
        Assert.True(double.IsNaN(series.MetresPerSecond[0]));
        Assert.Equal(Dump(without), Dump(with));
        Assert.Equal(before, points);

        Speeds(input);
        Assert.Equal(before, points);
    }

    /// <summary>Every field of every group sum and every cleaned position.</summary>
    private static string Dump(SubjectWork work)
    {
        Assert.True(work.Groups.Values.Sum(g => g.Observed) > 0);
        var groups = work.Groups.OrderBy(g => g.Key).Select(g => g.Key + ":" + string.Join(';', typeof(GroupAccumulator)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => f.Name + "=" + Text(f.GetValue(g.Value)))));
        var series = work.Series.Select(s => Text(s.X) + Text(s.Y));
        return string.Join('\n', groups.Concat(series));

        static string Text(object? o) => o switch
        {
            double[] d => string.Join(',', d),
            long[] l => string.Join(',', l),
            _ => o?.ToString() ?? "null",
        };
    }
}
