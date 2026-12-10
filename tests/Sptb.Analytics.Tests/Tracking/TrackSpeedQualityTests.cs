using System.Globalization;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>
/// R1 review of T21a: the maximum speed, the zones and the sprints must not come from noisy segment edges (M1); a standing player must not walk (S1); short efforts must be
/// counted (S3); CV-interpolated points are not observations (S4); the coverage span is per video (M2).
/// </summary>
public sealed class TrackSpeedQualityTests(ITestOutputHelper output)
{
    private const double Sigma = 0.3;
    private const int Frames = 3000; // 120 s

    private static string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

    private static List<TrackPoint> Pieces(Track track, int total, int piece, int gap, Func<int, (double X, double Y)> pos)
    {
        var list = new List<TrackPoint>();
        var i = 0;
        while (i < total)
        {
            for (var k = 0; k < piece && i + k < total; k++)
            {
                var (x, y) = pos(i + k);
                list.Add(Pt(track, i + k, P(x, y)));
            }

            i += piece + gap;
        }

        return list;
    }

    private static Func<int, (double X, double Y)> Noisy(int seed, double sigma, Func<int, (double X, double Y)> truth)
    {
        var g = new Gauss(seed);
        return i =>
        {
            var (x, y) = truth(i);
            return (x + g.Next(sigma), y + g.Next(sigma));
        };
    }

    private static GroupStats Total(Track track, IReadOnlyList<TrackPoint> pts, TrackStatsOptions? options = null) => TotalOf(Compute(One(track, pts), options));

    /// <summary>Stands at 20 m, then runs 8 m/s for <paramref name="burstFrames"/> frames, then stands; 3 s on each side.</summary>
    private static List<TrackPoint> Burst(Track track, int burstFrames, int seed = 0, double sigma = 0)
    {
        var noise = new Gauss(seed);
        return Points(track, 0, 75 + burstFrames + 75, i =>
        {
            var run = Math.Clamp(i - 75, 0, burstFrames);
            return (20 + 8.0 * run / Fps + (sigma > 0 ? noise.Next(sigma) : 0), 34 + (sigma > 0 ? noise.Next(sigma) : 0));
        });
    }

    // ---- M1 and S1: edges and standing still ----

    [Theory]
    [InlineData(3000, 0, 1)]
    [InlineData(3000, 0, 2)]
    [InlineData(3000, 0, 3)]
    [InlineData(50, 15, 1)]
    [InlineData(50, 15, 2)]
    [InlineData(50, 15, 3)]
    [InlineData(50, 15, 4)]
    [InlineData(50, 15, 5)]
    public void A_standing_player_with_noise_has_a_small_maximum_speed_no_zone_distance_and_almost_no_distance(int piece, int gap, int seed)
    {
        var track = MakeTrack(1);
        var pts = Pieces(track, Frames, piece, gap, Noisy(seed, Sigma, _ => (50, 34)));
        var p = Total(track, pts).Physical;
        output.WriteLine($"standing, pieces of {piece} frames, seed {seed}: distance {F(p.TotalMetres.Value)} m, below the stationary speed {F(p.DistanceBelowStationaryMetres)} m, max {F(p.MaxSpeedKmh.Value)} km/h");
        Assert.True(p.MaxSpeedKmh.Value <= 5.0, $"max speed {p.MaxSpeedKmh.Value} km/h");
        Assert.InRange(p.TotalMetres.Value, 0, 6.0); // before: 32 m (one piece) and 52 m (2 s pieces)
        for (var z = 1; z < p.Zones.Count; z++) Assert.InRange(p.Zones[z].Metres.Value, 0, 0.5);
    }

    [Theory]
    [InlineData(3000, 0, 1)]
    [InlineData(3000, 0, 2)]
    [InlineData(3000, 0, 3)]
    [InlineData(3000, 0, 4)]
    [InlineData(3000, 0, 5)]
    [InlineData(50, 15, 1)]
    [InlineData(50, 15, 2)]
    [InlineData(50, 15, 3)]
    [InlineData(50, 15, 4)]
    [InlineData(50, 15, 5)]
    public void A_noisy_walk_of_5_km_per_h_keeps_its_maximum_speed_distance_and_zones_even_when_the_track_is_cut_into_2_second_pieces(int piece, int gap, int seed)
    {
        const double v = 5 / 3.6;
        var track = MakeTrack(1);
        var pts = Pieces(track, Frames, piece, gap, Noisy(seed, Sigma, i => (10 + v * i / Fps, 34)));
        var p = Total(track, pts).Physical;
        // the distance that the pieces really cover: frame to frame inside each piece
        var truth = 0.0;
        var start = 0;
        for (var k = 1; k <= pts.Count; k++)
        {
            if (k == pts.Count || pts[k].Frame != pts[k - 1].Frame + 1)
            {
                truth += v * (pts[k - 1].Frame - pts[start].Frame) / Fps;
                start = k;
            }
        }

        var error = (p.TotalMetres.Value - truth) / truth * 100;
        var fast = p.Zones.Skip(1).Sum(z => z.Metres.Value);
        output.WriteLine($"walk 5 km/h, pieces of {piece} frames, seed {seed}: distance error {F(error)} %, max {F(p.MaxSpeedKmh.Value)} km/h, metres above the walk zone {F(fast)}, held edge seconds {F(p.HeldEdgeSeconds)}");
        Assert.InRange(Math.Abs(error), 0, 5.0); // before: +10 to +13 % in 2 s pieces
        Assert.InRange(p.MaxSpeedKmh.Value, 4.0, 9.5); // before: up to 29 km/h
        Assert.InRange(fast, 0, 0.03 * truth); // before: 24-27 m in 2 s pieces
    }

    [Fact]
    public void The_maximum_speed_and_the_sprints_never_come_from_the_edges_of_a_segment()
    {
        // 2 s pieces of a standing player with noise: every piece has noisy edges, the interior is quiet. The edge speeds are held for the distance but not for the maximum.
        var track = MakeTrack(1);
        var pts = Pieces(track, Frames, 50, 15, Noisy(11, 0.5, _ => (50, 34)));
        var p = Total(track, pts).Physical;
        Assert.True(p.HeldEdgeSeconds > 0);
        Assert.True(p.MaxSpeedKmh.Value < 8.0, $"max {p.MaxSpeedKmh.Value}");
        Assert.Equal(0, p.Sprints.Value);
    }

    [Fact]
    public void Pieces_shorter_than_the_smoothing_window_have_no_speed_and_say_so_instead_of_inventing_a_distance()
    {
        const double v = 5 / 3.6;
        var track = MakeTrack(1);
        var pts = Pieces(track, 600, 12, 15, Noisy(1, Sigma, i => (10 + v * i / Fps, 34)));
        var total = Total(track, pts);
        Assert.False(total.Physical.TotalMetres.IsKnown);
        Assert.Equal(0, total.Physical.Steps);
        Assert.Equal(total.Coverage.ObservedSeconds, total.Physical.NoSpeedSeconds, 9);
        Assert.False(total.Physical.MaxSpeedKmh.IsKnown);
        Assert.True(total.Coverage.ObservedFrames > 0); // the positions are still observed (heatmap, mean position)
    }

    [Fact]
    public void Without_holding_the_edge_speed_the_edge_steps_have_no_speed()
    {
        const double v = 5 / 3.6;
        var track = MakeTrack(1);
        var pts = Pieces(track, Frames, 50, 15, Noisy(2, Sigma, i => (10 + v * i / Fps, 34)));
        var held = Total(track, pts).Physical;
        var strict = Total(track, pts, new TrackStatsOptions { HoldEdgeSpeed = false }).Physical;
        Assert.Equal(0, strict.HeldEdgeSeconds);
        Assert.True(strict.NoSpeedSeconds > 0);
        Assert.True(strict.TotalMetres.Value < held.TotalMetres.Value * 0.7); // only the quiet middle of every piece
        Assert.True(held.HeldEdgeSeconds > 0);
    }

    [Fact]
    public void The_stationary_speed_is_a_parameter_and_zero_turns_it_off()
    {
        var track = MakeTrack(1);
        var pts = Pieces(track, Frames, Frames, 0, Noisy(1, Sigma, _ => (50, 34)));
        var off = Total(track, pts, new TrackStatsOptions { StationaryBelowKmh = 0 }).Physical;
        var on = Total(track, pts).Physical;
        Assert.InRange(off.TotalMetres.Value, 25.0, 40.0);
        Assert.Equal(0, off.DistanceBelowStationaryMetres, 9);
        Assert.True(on.DistanceBelowStationaryMetres > 20);
        Assert.Equal(off.TotalMetres.Value, on.TotalMetres.Value + on.DistanceBelowStationaryMetres, 6);
    }

    [Fact]
    public void A_clean_slow_walk_below_the_stationary_speed_is_not_counted_and_the_distance_is_reported_apart()
    {
        var track = MakeTrack(1);
        var pts = Points(track, 0, 500, i => (10 + 0.5 * i / Fps, 34)); // 0.5 m/s = 1.8 km/h
        var p = Total(track, pts).Physical;
        Assert.Equal(0, p.TotalMetres.Value, 9);
        Assert.Equal(0.5 * 499 / Fps, p.DistanceBelowStationaryMetres, 1);
    }

    // ---- S3: sprints on the default path ----

    [Theory]
    [InlineData(1.0, 1)]
    [InlineData(1.25, 1)]
    [InlineData(1.5, 1)]
    [InlineData(2.0, 1)]
    [InlineData(3.0, 1)]
    [InlineData(0.6, 0)]
    [InlineData(0.4, 0)]
    public void A_clean_burst_at_8_m_per_s_is_one_sprint_when_it_lasts_at_least_a_second_and_none_when_it_is_short(double seconds, int expected)
    {
        var track = MakeTrack(1);
        var total = Total(track, Burst(track, (int)Math.Round(seconds * Fps)));
        Assert.Equal(expected, total.Physical.Sprints.Value);
    }

    [Fact]
    public void A_burst_of_exactly_1_second_is_a_sprint()
    {
        var track = MakeTrack(1);
        var total = Total(track, Burst(track, 25));
        Assert.Equal(1, total.Physical.Sprints.Value);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Noise_does_not_make_the_sprint_count_wrong(int seed)
    {
        var track = MakeTrack(1);
        Assert.Equal(1, Total(track, Burst(track, 50, seed, Sigma)).Physical.Sprints.Value); // 2 s
        Assert.Equal(0, Total(track, Burst(track, 15, seed, Sigma)).Physical.Sprints.Value); // 0.6 s
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_noisy_run_at_22_km_per_h_is_not_a_sprint(int seed)
    {
        const double v = 22 / 3.6;
        var track = MakeTrack(1);
        var pts = Pieces(track, Frames, Frames, 0, Noisy(seed, Sigma, i => (52 + 30 * Math.Cos(v * i / Fps / 30), 34 + 30 * Math.Sin(v * i / Fps / 30))));
        var p = Total(track, pts).Physical;
        output.WriteLine($"run 22 km/h, seed {seed}: sprints {p.Sprints.Value}, max {F(p.MaxSpeedKmh.Value)} km/h");
        Assert.Equal(0, p.Sprints.Value);
    }

    private static List<TrackPoint> SteadyCircle(Track track, double speed, int frames, int seed, double sigma) =>
        Pieces(track, frames, frames, 0, Noisy(seed, sigma, i => (52 + 30 * Math.Cos(speed * i / Fps / 30), 34 + 30 * Math.Sin(speed * i / Fps / 30))));

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.3)]
    public void A_steady_run_just_under_the_sprint_threshold_gives_no_sprint_over_many_seeds(double sigma)
    {
        // 6.95 m/s = 25.0 km/h, the threshold is 25.2 km/h: the blur compensation must not turn noise crossings into sprints
        var track = MakeTrack(1);
        var counts = Enumerable.Range(1, 10).Select(seed => Total(track, SteadyCircle(track, 6.95, 1500, seed, sigma)).Physical.Sprints.Value).ToList();
        output.WriteLine($"steady 6.95 m/s, sigma {sigma}: sprints per seed {string.Join(",", counts)}");
        Assert.All(counts, c => Assert.Equal(0, c));
    }

    [Fact]
    public void The_margin_and_the_minimum_run_are_what_stops_those_false_sprints()
    {
        // the old behaviour (no margin, no minimum run) gives false sprints for the same data: this is the red check of the test above
        var old = new TrackStatsOptions { SprintCompensationMarginKmh = 0, SprintCompensationMinRunSeconds = 0 };
        var track = MakeTrack(1);
        var total = Enumerable.Range(1, 10).Sum(seed => Total(track, SteadyCircle(track, 6.95, 1500, seed, 0.3), old).Physical.Sprints.Value);
        output.WriteLine($"without the margin: {total} false sprints over 10 seeds");
        Assert.True(total >= 3);
    }

    [Fact]
    public void The_zone_result_tells_where_the_walk_zone_really_starts()
    {
        var track = MakeTrack(1);
        var pts = Stand(track, 0, 100, 20, 34);
        Assert.Equal(2.0, Total(track, pts).Physical.ZoneDeadbandKmh);
        Assert.Equal(0, Total(track, pts, new TrackStatsOptions { StationaryBelowKmh = 0 }).Physical.ZoneDeadbandKmh);
    }

    [Fact]
    public void Two_bursts_with_a_pause_are_two_sprints_and_a_standing_player_has_none()
    {
        var track = MakeTrack(1);
        var pts = Points(track, 0, 400, i =>
        {
            var run1 = Math.Clamp(i - 50, 0, 50);
            var run2 = Math.Clamp(i - 200, 0, 50);
            return (20 + 8.0 * (run1 + run2) / Fps, 34);
        });
        Assert.Equal(2, Total(track, pts).Physical.Sprints.Value);
        Assert.Equal(0, Total(track, Stand(track, 0, 400, 20, 34)).Physical.Sprints.Value);
    }

    [Fact]
    public void Without_the_blur_compensation_a_short_burst_is_missed_and_the_option_is_a_parameter()
    {
        var track = MakeTrack(1);
        var pts = Burst(track, 25);
        Assert.Equal(0, Total(track, pts, new TrackStatsOptions { SprintBlurCompensation = false }).Physical.Sprints.Value);
        Assert.Equal(1, Total(track, pts).Physical.Sprints.Value);
    }

    [Fact]
    public void Without_smoothing_a_run_is_counted_by_its_frames_so_25_frames_at_25_fps_last_one_second()
    {
        var none = new TrackStatsOptions { Smoothing = SmoothingMode.None };
        var track = MakeTrack(1);
        // 26 positions 0.32 m apart (8 m/s) make 25 fast steps = 25 frames at the end of each step
        Assert.Equal(1, Total(track, Points(track, 0, 26, i => (20 + 0.32 * i, 34)), none).Physical.Sprints.Value);
        Assert.Equal(0, Total(track, Points(track, 0, 25, i => (20 + 0.32 * i, 34)), none).Physical.Sprints.Value);
    }

    // ---- S4: points that CV filled in ----

    private static List<TrackPoint> WithInterpolatedBlock(Track track, int before, int block, int after)
    {
        var list = new List<TrackPoint>();
        var n = before + block + after;
        for (var i = 0; i < n; i++)
        {
            var p = Pt(track, i, P(20 + 1.4 * i / Fps, 34));
            if (i >= before && i < before + block) p = p with { Source = Source.Interpolated };
            list.Add(p);
        }

        return list;
    }

    [Fact]
    public void Interpolated_points_are_not_observed_time_heatmap_or_distance_and_are_counted()
    {
        var track = MakeTrack(1);
        var pts = WithInterpolatedBlock(track, 100, 50, 100); // 50 frames = 2 s filled in by CV, longer than the maximum gap
        var total = Total(track, pts);
        Assert.Equal(50, total.Coverage.Dropped.Interpolated);
        Assert.Equal(250, total.Coverage.PointsGiven);
        Assert.Equal(200, total.Coverage.ObservedFrames);
        Assert.Equal(8.0, total.Coverage.ObservedSeconds, 9);
        Assert.Equal(8.0, total.Heatmap.Value.TotalObservedSeconds, 9);
        Assert.Equal(1, total.Coverage.GapSplits);
        Assert.InRange(total.Physical.TotalMetres.Value, 1.4 * 190 / Fps * 0.97, 1.4 * 190 / Fps * 1.03 + 0.2); // not the 2 s of the block
        Assert.Equal(50, total.Coverage.Dropped.PointsDropped);
    }

    [Fact]
    public void A_short_interpolated_stretch_is_bridged_for_distance_only_and_is_not_observed()
    {
        var track = MakeTrack(1);
        var pts = WithInterpolatedBlock(track, 100, 6, 100);
        var total = Total(track, pts);
        Assert.Equal(6, total.Coverage.Dropped.Interpolated);
        Assert.Equal(200, total.Coverage.ObservedFrames);
        Assert.Equal(6, total.Coverage.BridgedFrames);
        Assert.Equal(0, total.Coverage.GapSplits);
    }

    [Fact]
    public void Interpolated_points_count_as_observed_when_the_option_says_so()
    {
        var track = MakeTrack(1);
        var pts = WithInterpolatedBlock(track, 100, 50, 100);
        var total = Total(track, pts, new TrackStatsOptions { UseInterpolatedPoints = true });
        Assert.Equal(0, total.Coverage.Dropped.Interpolated);
        Assert.Equal(250, total.Coverage.ObservedFrames);
    }

    [Fact]
    public void Interpolated_points_are_left_out_of_the_team_shape_too()
    {
        var tracks = new List<TrackWithPoints>();
        for (var i = 0; i < 8; i++)
        {
            var t = MakeTrack(1 + i);
            var pts = Stand(t, 0, 100, 30 + 5 * i, 20 + 3 * i);
            if (i == 0) pts = [.. pts.Select(p => p with { Source = Source.Interpolated })];
            tracks.Add(With(t, pts));
        }

        var shape = Compute(Input(tracks)).TeamShapes.Single(s => s.TeamId == Home);
        Assert.All(shape.Samples, s => Assert.False(s.Width.IsKnown)); // only 7 players are real
    }

    // ---- M2: the coverage span is per video ----

    private static TrackStatsInput TwoVideoInput(IReadOnlyList<TrackPoint> v1Points, IReadOnlyList<TrackPoint> v2Points, Track t1, Track t2) =>
        Input([With(t1, v1Points), With(t2, v2Points)]);

    [Theory]
    [InlineData(4100, 4200, 4100, 4150)]
    [InlineData(4500, 4600, 4100, 4150)]
    [InlineData(4100, 4200, 4500, 4600)]
    public void The_span_of_a_player_seen_on_two_videos_outside_every_half_is_counted_per_video(int a0, int a1, int b0, int b1)
    {
        var t1 = MakeTrack(1, player: K(H1), video: V1);
        var t2 = MakeTrack(2, player: K(H1), video: V2);
        var p1 = Points(t1, a0, a1 - a0 + 1, i => (30 + i * 0.05, 34));
        var p2 = Points(t2, b0, b1 - b0 + 1, i => (30 + i * 0.05, 34));
        var result = Compute(TwoVideoInput(p1, p2, t1, t2));
        var c = TotalOf(result).Coverage;
        var expected = (a1 - a0 + 1) + (b1 - b0 + 1);
        Assert.Equal(expected, c.ObservedFrames);
        Assert.Equal(expected, c.SpannedFrames);
        Assert.Equal(1.0, c.FractionOfSpan.Value, 9);
    }

    [Fact]
    public void The_span_outside_the_halves_stops_at_a_known_half_between_two_stretches()
    {
        var t = MakeTrack(1, player: K(H1));
        var pts = new List<TrackPoint>();
        pts.AddRange(Points(t, 0, 50, i => (30 + i * 0.05, 34)));
        pts.AddRange(Points(t, 4100, 50, i => (30 + i * 0.05, 34)));
        // the half is 0..3999 so the first stretch lies inside it: use a half that starts later
        var input = Input([With(t, pts)]) with { Periods = [MakePeriod(1, V1, K(1000L), K(3999L)), MakePeriod(2, V2, K(0L), K(3999L))] };
        var c = TotalOf(Compute(input)).Coverage;
        Assert.Equal(100, c.ObservedFrames);
        Assert.Equal(100, c.SpannedFrames);
    }

    [Fact]
    public void A_span_inside_one_half_is_still_first_to_last_frame_with_gaps()
    {
        var t = MakeTrack(1, player: K(H1));
        var pts = new List<TrackPoint>();
        pts.AddRange(Points(t, 100, 50, i => (30 + i * 0.05, 34)));
        pts.AddRange(Points(t, 300, 50, i => (40 + i * 0.05, 34)));
        var c = TotalOf(Compute(Input([With(t, pts)]))).Coverage;
        Assert.Equal(100, c.ObservedFrames);
        Assert.Equal(250, c.SpannedFrames);
    }

    // ---- NITs: team shape coverage and the goalkeeper option ----

    [Fact]
    public void The_team_shape_says_how_many_instants_a_complete_record_would_have()
    {
        var tracks = new List<TrackWithPoints>();
        for (var i = 0; i < 8; i++)
        {
            var t = MakeTrack(1 + i);
            tracks.Add(With(t, Stand(t, 1000, 1000, 30 + 5 * i, 20 + 3 * i)));
        }

        var summary = Compute(Input(tracks)).TeamShapes.Single(s => s.TeamId == Home).Summary;
        Assert.Equal(40, summary.Instants);
        Assert.Equal(40, summary.InstantsKnown);
        Assert.Equal(160, summary.InstantsExpected.Value); // half 1 is 4000 frames = 160 instants of 25 frames
        Assert.Equal(40, summary.InstantsKnownInHalves);
        Assert.Equal(0.25, summary.InstantsKnownFraction.Value, 9);
    }

    [Fact]
    public void A_goalkeeper_counts_toward_the_minimum_number_of_players_only_when_the_option_says_so()
    {
        var tracks = new List<TrackWithPoints>();
        for (var i = 0; i < 7; i++)
        {
            var t = MakeTrack(1 + i);
            tracks.Add(With(t, Stand(t, 0, 100, 30 + 5 * i, 20 + 3 * i)));
        }

        var k = MakeTrack(30, role: K(TrackRole.Goalkeeper));
        tracks.Add(With(k, Stand(k, 0, 100, 3, 34)));
        var without = Compute(Input(tracks)).TeamShapes.Single(s => s.TeamId == Home);
        var with = Compute(Input(tracks), new TrackStatsOptions { ShapeIncludesGoalkeeper = true }).TeamShapes.Single(s => s.TeamId == Home);
        Assert.False(without.Samples[0].Width.IsKnown);
        Assert.True(with.Samples[0].Width.IsKnown);
        Assert.Equal(8, with.Samples[0].PlayersUsed);
    }
}
