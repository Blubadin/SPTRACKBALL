using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T21a acceptance 2 (heatmap sum) and 3: unknown is never zero and never bridged across a gap; coverage is right.</summary>
public sealed class TrackUnknownTests
{
    [Fact]
    public void The_heatmap_total_equals_the_time_with_data_and_a_standing_player_fills_one_cell()
    {
        var track = MakeTrack(1);
        var total = TotalOf(Compute(One(track, Stand(track, 0, 250, 10.5, 20.5))));
        var map = total.Heatmap.Value;
        Assert.Equal(10.0, total.Coverage.ObservedSeconds, 9);
        Assert.Equal(250, total.Coverage.ObservedFrames);
        Assert.Equal(10.0, map.SecondsAt(10, 20), 9);
        Assert.Equal(10.0, map.SecondsInGrid, 9);
        Assert.Equal(map.Seconds.Sum(), map.SecondsInGrid, 9);
        Assert.Equal(total.Coverage.ObservedSeconds, map.TotalObservedSeconds, 9);
        Assert.Equal(105, map.Columns);
        Assert.Equal(68, map.Rows);
    }

    [Fact]
    public void Time_outside_the_pitch_is_kept_apart_and_the_total_still_adds_up()
    {
        var track = MakeTrack(1);
        var pts = Stand(track, 0, 100, 10.5, 20.5);
        pts.AddRange(Stand(track, 100, 50, -3, 20)); // two seconds off the pitch
        var map = TotalOf(Compute(One(track, pts))).Heatmap.Value;
        Assert.Equal(4.0, map.SecondsInGrid, 9);
        Assert.Equal(2.0, map.SecondsOutsideGrid, 9);
        Assert.Equal(6.0, map.TotalObservedSeconds, 9);
    }

    [Fact]
    public void A_position_on_the_far_edge_of_the_pitch_is_in_the_last_cell()
    {
        var track = MakeTrack(1);
        var map = TotalOf(Compute(One(track, Stand(track, 0, 50, 105.0, 68.0)))).Heatmap.Value;
        Assert.Equal(2.0, map.SecondsAt(104, 67), 9);
        Assert.Equal(0.0, map.SecondsOutsideGrid, 9);
    }

    [Fact]
    public void The_cell_size_is_a_parameter_and_a_partial_last_cell_exists()
    {
        var track = MakeTrack(1);
        var map = TotalOf(Compute(One(track, Stand(track, 0, 50, 104.0, 67.0)), new TrackStatsOptions { HeatmapCellMetres = 10 })).Heatmap.Value;
        Assert.Equal(11, map.Columns); // 0-10 ... 100-105
        Assert.Equal(7, map.Rows);
        Assert.Equal(2.0, map.SecondsAt(10, 6), 9);
    }

    [Fact]
    public void Frames_without_a_pitch_position_are_not_zeros_and_a_long_gap_is_not_bridged()
    {
        var track = MakeTrack(1);
        // 100 frames at 4 m/s, 50 frames with no calibration (2 s), 100 frames at 4 m/s again, 50 m further on: the 50 m jump over the gap must not be counted
        var pts = Run(track, 0, 100, 5, 34, 4);
        for (var f = 100; f < 150; f++) pts.Add(Pt(track, f, U<PitchPoint>(UnknownReason.NoCalibration)));
        pts.AddRange(Run(track, 150, 100, 55, 34, 4));
        var total = TotalOf(Compute(One(track, pts)));
        var expected = 4.0 * 99 / Fps * 2;
        Assert.InRange(total.Physical.TotalMetres.Value, expected * 0.99, expected * 1.01);
        Assert.Equal(200, total.Coverage.ObservedFrames);
        Assert.Equal(50, total.Coverage.Dropped.NoPitch);
        Assert.Equal(50, total.Coverage.Dropped.NoPitchNoCalibration);
        Assert.Equal(1, total.Coverage.GapSplits);
        Assert.Equal(0, total.Coverage.BridgedFrames);
        Assert.Equal(8.0, total.Coverage.ObservedSeconds, 9);
        Assert.Equal(8.0, total.Heatmap.Value.TotalObservedSeconds, 9);
        // the span from first to last observed frame is 250 frames, 200 of them observed
        Assert.Equal(250, total.Coverage.SpannedFrames);
        Assert.Equal(0.8, total.Coverage.FractionOfSpan.Value, 9);
    }

    [Fact]
    public void A_short_gap_is_bridged_by_a_chord_for_distance_but_no_position_is_made_up()
    {
        var track = MakeTrack(1);
        var pts = Run(track, 0, 100, 5, 34, 4);
        pts.AddRange(Run(track, 105, 100, 5 + 4.0 * 105 / Fps, 34, 4)); // 5 frames (0.2 s) missing
        var total = TotalOf(Compute(One(track, pts)));
        var expected = 4.0 * 204 / Fps;
        Assert.InRange(total.Physical.TotalMetres.Value, expected * 0.99, expected * 1.01);
        Assert.Equal(5, total.Coverage.BridgedFrames);
        Assert.Equal(200, total.Coverage.ObservedFrames);
        Assert.Equal(0, total.Coverage.GapSplits);
        Assert.Equal(8.0, total.Heatmap.Value.TotalObservedSeconds, 9);
    }

    [Fact]
    public void A_track_with_no_pitch_position_at_all_has_unknown_numbers_not_zeros()
    {
        var track = MakeTrack(1);
        var pts = Enumerable.Range(0, 100).Select(f => Pt(track, f, U<PitchPoint>(UnknownReason.NoCalibration))).ToList();
        var total = TotalOf(Compute(One(track, pts)));
        Assert.Equal(0, total.Coverage.ObservedFrames);
        Assert.Equal(100, total.Coverage.PointsGiven);
        Assert.False(total.Physical.TotalMetres.IsKnown);
        Assert.Equal(UnknownReason.NoCalibration, total.Physical.TotalMetres.Reason);
        Assert.False(total.Physical.MaxSpeedKmh.IsKnown);
        Assert.False(total.Physical.MeanSpeedKmh.IsKnown);
        Assert.False(total.Physical.Sprints.IsKnown);
        Assert.All(total.Physical.Zones, z => Assert.False(z.Metres.IsKnown));
        Assert.False(total.Heatmap.IsKnown);
        Assert.False(total.MeanPositionRaw.IsKnown);
        Assert.False(total.MeanPositionAttackLeftToRight.IsKnown);
        Assert.False(total.Coverage.FractionOfSpan.IsKnown);
    }

    [Fact]
    public void An_unknown_pitch_size_makes_everything_unknown_even_if_the_points_have_positions()
    {
        var track = MakeTrack(1);
        var input = Input([With(track, Run(track, 0, 100, 5, 34, 4))], length: U<double>(), width: K(68.0));
        var result = Compute(input);
        var total = TotalOf(result);
        Assert.False(result.PitchLength.IsKnown);
        Assert.Equal(0, total.Coverage.ObservedFrames);
        Assert.False(total.Physical.TotalMetres.IsKnown);
        Assert.False(total.Heatmap.IsKnown);
        Assert.False(total.MeanPositionRaw.IsKnown);
        Assert.Equal(100, total.Coverage.Dropped.NoPitchNoCalibration);
    }

    [Fact]
    public void Coverage_is_the_share_of_the_period_that_has_pitch_data()
    {
        var track = MakeTrack(1);
        // half 1 is frames 0..3999 (4000 frames); the track is seen for frames 1000..1999 and 3000..3499: 1500 frames
        var pts = Stand(track, 1000, 1000, 30, 20);
        pts.AddRange(Stand(track, 3000, 500, 30, 20));
        var half = PeriodOf(Compute(One(track, pts)).Subjects[0], 1);
        Assert.Equal(4000, half.Coverage.WindowFrames.Value);
        Assert.Equal(1500, half.Coverage.ObservedFrames);
        Assert.Equal(1500.0 / 4000, half.Coverage.FractionOfWindow.Value, 9);
        Assert.Equal(1500.0 / 2500, half.Coverage.FractionOfSpan.Value, 9);
        Assert.Equal(60.0, half.Coverage.ObservedSeconds, 9);
    }

    [Fact]
    public void A_half_with_no_data_for_the_subject_is_unknown_not_zero_but_its_coverage_is_zero()
    {
        var track = MakeTrack(1);
        var s = Compute(One(track, Stand(track, 0, 100, 30, 20))).Subjects[0];
        var half2 = PeriodOf(s, 2);
        Assert.Equal(0, half2.Coverage.ObservedFrames);
        Assert.Equal(0.0, half2.Coverage.FractionOfWindow.Value, 9);
        Assert.False(half2.Physical.TotalMetres.IsKnown);
        Assert.Equal(UnknownReason.NotObserved, half2.Physical.TotalMetres.Reason);
        Assert.False(half2.Heatmap.IsKnown);
    }

    [Fact]
    public void Total_coverage_is_taken_over_the_known_halves()
    {
        var track = MakeTrack(1);
        var total = TotalOf(Compute(One(track, Stand(track, 0, 400, 30, 20))));
        Assert.Equal(8000, total.Coverage.WindowFrames.Value); // two halves of 4000
        Assert.Equal(400.0 / 8000, total.Coverage.FractionOfWindow.Value, 9);
    }

    [Fact]
    public void A_video_that_is_not_constant_frame_rate_cannot_give_seconds_so_its_tracks_are_left_out_and_reported()
    {
        var track = MakeTrack(1);
        var vfr = MakeVideo(V1) with { IsConstantFrameRate = false };
        var input = Input([With(track, Stand(track, 0, 100, 30, 20))], videos: [vfr, MakeVideo(V2)]);
        var result = Compute(input);
        Assert.Empty(result.Subjects);
        Assert.Equal(1, result.Diagnostics.TracksOnUnusableVideo);
        Assert.Equal(V1, result.Diagnostics.UnusableVideos.Single().VideoId);
    }

    [Fact]
    public void A_track_on_a_video_that_is_not_in_the_list_is_left_out_and_reported()
    {
        var track = MakeTrack(1, video: V3);
        var result = Compute(One(track, Stand(track, 0, 100, 30, 20)));
        Assert.Empty(result.Subjects);
        Assert.Equal(V3, result.Diagnostics.UnusableVideos.Single().VideoId);
    }

    [Fact]
    public void Duplicate_frames_in_one_track_are_dropped_and_counted_not_averaged()
    {
        var track = MakeTrack(1);
        var pts = Stand(track, 0, 100, 30, 20);
        pts.Add(Pt(track, 50, P(35, 20)));
        var total = TotalOf(Compute(One(track, pts)));
        Assert.Equal(2, total.Coverage.Dropped.ConflictingFrame);
        Assert.Equal(99, total.Coverage.ObservedFrames);
        Assert.Equal(1, total.Coverage.BridgedFrames);
    }

    [Fact]
    public void A_point_that_names_another_track_is_ignored_and_counted()
    {
        var track = MakeTrack(1);
        var other = MakeTrack(2);
        var pts = Stand(track, 0, 100, 30, 20);
        pts.Add(Pt(other, 100, P(1, 1)));
        var result = Compute(One(track, pts));
        Assert.Equal(1, result.Diagnostics.PointsOfOtherTrack);
        Assert.Equal(100, TotalOf(result).Coverage.PointsGiven);
    }

    [Fact]
    public void Points_that_are_not_numbers_are_dropped_and_counted()
    {
        var track = MakeTrack(1);
        var pts = Stand(track, 0, 100, 30, 20);
        pts[10] = Pt(track, 10, P(double.NaN, 20));
        pts[11] = Pt(track, 11, P(30, double.PositiveInfinity));
        var total = TotalOf(Compute(One(track, pts)));
        Assert.Equal(2, total.Coverage.Dropped.NonFinite);
    }

    [Fact]
    public void Options_that_make_no_sense_are_refused()
    {
        var input = One(MakeTrack(1), Stand(MakeTrack(1), 0, 10, 1, 1));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { PolynomialOrder = 0 }));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { HeatmapCellMetres = 0 }));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { SpeedZones = [new SpeedZone("a", 1)] }));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { SpeedZones = [new SpeedZone("a", 0), new SpeedZone("b", 5), new SpeedZone("c", 5)] }));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { MinSegmentSamples = 2 }));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { MaxDegreeOfParallelism = 0 }));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { StationaryBelowKmh = -1 }));
        Assert.Throws<ArgumentException>(() => Compute(input, new TrackStatsOptions { SprintWindowSeconds = 0 }));
    }

    [Fact]
    public void The_options_export_every_parameter_in_a_fixed_order()
    {
        var kv = TrackStatsOptions.Default.ToKeyValues();
        Assert.Equal("smoothing", kv[0].Key);
        Assert.Contains(kv, p => p.Key == "speed_zones_kmh" && p.Value == "walk=0;jog=7;run=14.4;high_speed=19.8;sprint=25.2");
        Assert.Contains(kv, p => p.Key == "heatmap_cell_metres" && p.Value == "1");
        Assert.Contains(kv, p => p.Key == "stationary_below_kmh" && p.Value == "2");
        Assert.Contains(kv, p => p.Key == "hold_edge_speed" && p.Value == "true");
        Assert.Contains(kv, p => p.Key == "sprint_window_seconds" && p.Value == "0.5");
        Assert.Contains(kv, p => p.Key == "sprint_blur_compensation" && p.Value == "true");
        Assert.Contains(kv, p => p.Key == "use_interpolated_points" && p.Value == "false");
        Assert.Equal(kv.Select(p => p.Key).Distinct().Count(), kv.Count);
        Assert.Equal(Dump(kv), Dump(TrackStatsOptions.Default.ToKeyValues()));
    }
}
