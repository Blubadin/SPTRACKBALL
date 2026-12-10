using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T21a acceptance 2: distance, speed, zones and sprints on synthetic runs whose answers are known.</summary>
public sealed class TrackPhysicalTests
{
    [Theory]
    [InlineData(1.0, "walk")]
    [InlineData(3.0, "jog")]
    [InlineData(5.0, "run")]
    [InlineData(6.0, "high_speed")]
    [InlineData(7.5, "sprint")]
    public void A_straight_run_at_constant_speed_gives_the_distance_and_speed_within_1_percent_and_lands_in_its_zone(double speed, string zone)
    {
        var track = MakeTrack(1);
        var result = Compute(One(track, Run(track, 0, 250, 5, 34, speed)));
        var phys = TotalOf(result).Physical;
        var expected = speed * 249 / Fps; // 250 samples = 249 steps
        Assert.True(phys.TotalMetres.IsKnown);
        Assert.InRange(phys.TotalMetres.Value, expected * 0.99, expected * 1.01);
        Assert.True(phys.MaxSpeedKmh.IsKnown);
        Assert.InRange(phys.MaxSpeedKmh.Value, speed * 3.6 * 0.99, speed * 3.6 * 1.01);
        Assert.InRange(phys.MeanSpeedKmh.Value, speed * 3.6 * 0.99, speed * 3.6 * 1.01);
        var inZone = phys.Zones.Single(z => z.Name == zone).Metres.Value;
        Assert.InRange(inZone, expected * 0.99, expected * 1.01);
        Assert.Equal(phys.TotalMetres.Value, phys.Zones.Sum(z => z.Metres.IsKnown ? z.Metres.Value : 0), 6);
    }

    [Fact]
    public void The_default_zones_are_the_ones_in_the_capsule_and_the_options_say_so()
    {
        var zones = TrackStatsOptions.Default.SpeedZones;
        Assert.Equal(["walk", "jog", "run", "high_speed", "sprint"], zones.Select(z => z.Name));
        Assert.Equal([0.0, 7.0, 14.4, 19.8, 25.2], zones.Select(z => z.LowerKmh));
        var result = Compute(One(MakeTrack(1), Stand(MakeTrack(1), 0, 100, 50, 34)));
        var z = TotalOf(result).Physical.Zones;
        Assert.Equal(5, z.Count);
        Assert.Equal(7.0, z[0].UpperKmh);
        Assert.Null(z[^1].UpperKmh);
    }

    [Fact]
    public void Zones_can_be_changed_in_the_options()
    {
        var track = MakeTrack(1);
        var opt = new TrackStatsOptions { SpeedZones = [new SpeedZone("slow", 0), new SpeedZone("fast", 10)] };
        var result = Compute(One(track, Run(track, 0, 250, 5, 34, 3.5)), opt); // 12.6 km/h
        var z = TotalOf(result).Physical.Zones;
        Assert.Equal(2, z.Count);
        Assert.Equal(0.0, z[0].Metres.Value, 6);
        Assert.True(z[1].Metres.Value > 30);
    }

    [Fact]
    public void A_player_who_stands_still_has_a_known_distance_of_zero_not_an_unknown_one()
    {
        var track = MakeTrack(1);
        var result = Compute(One(track, Stand(track, 0, 200, 30, 20)));
        var phys = TotalOf(result).Physical;
        Assert.True(phys.TotalMetres.IsKnown);
        Assert.Equal(0.0, phys.TotalMetres.Value, 9);
        Assert.Equal(0.0, phys.MaxSpeedKmh.Value, 9);
        Assert.Equal(0, phys.Sprints.Value);
    }

    [Fact]
    public void Distance_in_each_zone_follows_a_change_of_speed()
    {
        var track = MakeTrack(1);
        // 30 s at 1.5 m/s (walk), then 30 s at 5 m/s (run): 45 m and 150 m, minus/plus the smoothing across the change
        var pts = Points(track, 0, 1500, i => i < 750 ? (5 + 1.5 * i / Fps, 34) : (5 + 45 + 5.0 * (i - 750) / Fps, 34));
        var phys = TotalOf(Compute(One(track, pts))).Physical;
        Assert.InRange(phys.TotalMetres.Value, 195 * 0.99, 195 * 1.01);
        Assert.InRange(phys.Zones.Single(z => z.Name == "walk").Metres.Value, 40, 49);
        Assert.InRange(phys.Zones.Single(z => z.Name == "run").Metres.Value, 143, 152);
    }

    [Fact]
    public void Sprints_are_runs_above_the_threshold_that_last_at_least_a_second()
    {
        var track = MakeTrack(1);
        // 8 m/s (28.8 km/h) for 3 s, 4 s at 2 m/s, 8 m/s for 2 s, 6 s at 2 m/s, then 8 m/s for 0.4 s (too short) and 2 m/s again.
        var segments = new (double Seconds, double Speed)[] { (3, 8), (4, 2), (2, 8), (6, 2), (0.4, 8), (3, 2) };
        var pts = new List<TrackPoint>();
        double x = 2, frame = 0;
        foreach (var (seconds, speed) in segments)
        {
            var n = (int)Math.Round(seconds * Fps);
            for (var i = 0; i < n; i++)
            {
                pts.Add(Pt(track, (long)frame, P(x, 34)));
                x += speed / Fps;
                frame++;
            }
        }

        var opt = new TrackStatsOptions { Smoothing = SmoothingMode.None };
        var phys = TotalOf(Compute(One(track, pts), opt)).Physical;
        Assert.Equal(2, phys.Sprints.Value);
    }

    [Fact]
    public void The_sprint_minimum_time_can_be_changed()
    {
        var track = MakeTrack(1);
        var pts = Points(track, 0, 200, i => i < 100 ? (2 + 8.0 * i / Fps, 34) : (2 + 8.0 * 100 / Fps + 1.0 * (i - 100) / Fps, 34));
        var opt = new TrackStatsOptions { Smoothing = SmoothingMode.None, MinSprintSeconds = 5 };
        Assert.Equal(0, TotalOf(Compute(One(track, pts), opt)).Physical.Sprints.Value);
        var opt2 = new TrackStatsOptions { Smoothing = SmoothingMode.None, MinSprintSeconds = 3 };
        Assert.Equal(1, TotalOf(Compute(One(track, pts), opt2)).Physical.Sprints.Value);
    }

    [Fact]
    public void The_maximum_speed_comes_from_the_smoothed_steps()
    {
        var track = MakeTrack(1);
        var pts = Points(track, 0, 300, i => i < 150 ? (5 + 3.0 * i / Fps, 34) : (5 + 18 + 6.0 * (i - 150) / Fps, 34));
        var phys = TotalOf(Compute(One(track, pts))).Physical;
        Assert.InRange(phys.MaxSpeedKmh.Value, 6.0 * 3.6 * 0.97, 6.0 * 3.6 * 1.05);
    }

    [Fact]
    public void A_step_faster_than_the_maximum_a_person_can_run_is_unknown_and_counted()
    {
        var track = MakeTrack(1);
        // 14 m/s the whole time: over the 12 m/s limit, but each raw step is within the jump allowance
        var result = Compute(One(track, Run(track, 0, 150, 5, 34, 14.0)));
        var total = TotalOf(result);
        Assert.True(total.Coverage.Dropped.ImpossibleSpeedSteps > 100);
        Assert.False(total.Physical.TotalMetres.IsKnown);
        Assert.False(total.Physical.MaxSpeedKmh.IsKnown);
    }

    [Fact]
    public void The_mean_position_of_a_player_who_stands_is_that_position()
    {
        var track = MakeTrack(1);
        var total = TotalOf(Compute(One(track, Stand(track, 0, 100, 30, 20))));
        Assert.Equal(30.0, total.MeanPositionRaw.Value.X, 9);
        Assert.Equal(20.0, total.MeanPositionRaw.Value.Y, 9);
        Assert.Equal(UnknownReason.NotApplicable, total.MeanPositionInPossession.Reason);
    }

    [Fact]
    public void The_result_says_it_is_an_estimate_and_carries_its_options()
    {
        var opt = new TrackStatsOptions { HeatmapCellMetres = 2.5 };
        var result = Compute(One(MakeTrack(1), Stand(MakeTrack(1), 0, 100, 30, 20)), opt);
        Assert.True(result.IsEstimate);
        Assert.Same(opt, result.Options);
        Assert.Equal(105.0, result.PitchLength.Value);
        Assert.Equal(68.0, result.PitchWidth.Value);
    }
}
