using System.Globalization;
using Sptb.Analytics.Tracking;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T21a acceptance 4: noise (sigma 0.3 m at 25 fps) on a steady walk, spikes and jumps.</summary>
public sealed class TrackNoiseTests(ITestOutputHelper output)
{
    private const double WalkSpeed = 1.4;
    private const int Frames = 3000; // 120 s

    private static string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

    /// <summary>A steady walk round a circle of radius 15 m (inside the pitch) with Gaussian noise.</summary>
    private static List<Domain.TrackPoint> NoisyCircle(Domain.Track track, int seed, double sigma, Func<int, (double Dx, double Dy)>? extra = null)
    {
        var g = new Gauss(seed);
        const double r = 15;
        var omega = WalkSpeed / r; // rad/s
        return Points(track, 0, Frames, i =>
        {
            var a = omega * i / Fps;
            var (ex, ey) = extra?.Invoke(i) ?? (0, 0);
            return (50 + r * Math.Cos(a) + g.Next(sigma) + ex, 34 + r * Math.Sin(a) + g.Next(sigma) + ey);
        });
    }

    private static double TrueDistance => WalkSpeed * (Frames - 1) / Fps;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Noise_of_30_cm_on_a_steady_walk_keeps_the_filtered_distance_within_5_percent_while_the_raw_distance_is_far_off(int seed)
    {
        var track = MakeTrack(1);
        var pts = NoisyCircle(track, seed, 0.3);
        var filtered = TotalOf(Compute(One(track, pts))).Physical.TotalMetres.Value;
        var noSmoothing = TotalOf(Compute(One(track, pts), new TrackStatsOptions { Smoothing = SmoothingMode.None })).Physical.TotalMetres.Value;
        var rawChords = 0.0;
        for (var i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1].Pitch.Value;
            var b = pts[i].Pitch.Value;
            rawChords += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }

        var filteredError = (filtered - TrueDistance) / TrueDistance * 100;
        var rawError = (rawChords - TrueDistance) / TrueDistance * 100;
        var noSmoothingError = (noSmoothing - TrueDistance) / TrueDistance * 100;
        output.WriteLine($"seed {seed}: true {F(TrueDistance)} m, filtered {F(filtered)} m ({F(filteredError)} %), unfiltered raw path {F(rawChords)} m ({F(rawError)} %); pipeline without smoothing {F(noSmoothing)} m ({F(noSmoothingError)} %, steps over the maximum speed are left out)");
        Assert.InRange(Math.Abs(filteredError), 0, 5);
        Assert.True(rawError > 300, $"the unfiltered distance should be far too long but was only {F(rawError)} % off");
    }

    [Fact]
    public void Without_noise_the_filtered_distance_is_almost_exact()
    {
        var track = MakeTrack(1);
        var pts = NoisyCircle(track, 1, 0.0);
        var d = TotalOf(Compute(One(track, pts))).Physical.TotalMetres.Value;
        Assert.InRange(d, TrueDistance * 0.995, TrueDistance * 1.005);
    }

    [Fact]
    public void Single_frame_spikes_are_removed_and_counted_and_the_distance_stays_right()
    {
        var track = MakeTrack(1);
        var spikes = Enumerable.Range(0, 15).Select(k => 100 + 200 * k).ToHashSet();
        var pts = NoisyCircle(track, 7, 0.3, i => spikes.Contains(i) ? (20, 0) : (0, 0));
        var total = TotalOf(Compute(One(track, pts)));
        output.WriteLine($"spikes: outliers counted {total.Coverage.Dropped.Outlier} of {spikes.Count} injected, distance {F(total.Physical.TotalMetres.Value)} m (true {F(TrueDistance)} m)");
        Assert.Equal(15, total.Coverage.Dropped.Outlier);
        Assert.Equal(Frames - 15, total.Coverage.ObservedFrames);
        Assert.InRange(Math.Abs(total.Physical.TotalMetres.Value - TrueDistance) / TrueDistance, 0, 0.05);
    }

    [Fact]
    public void Without_the_spike_test_the_same_spikes_would_wreck_the_distance()
    {
        // proves the spike test is what saves the distance: a huge threshold turns it off
        var track = MakeTrack(1);
        var spikes = Enumerable.Range(0, 15).Select(k => 100 + 200 * k).ToHashSet();
        var pts = NoisyCircle(track, 7, 0.3, i => spikes.Contains(i) ? (20, 0) : (0, 0));
        var off = new TrackStatsOptions { OutlierThresholdMetres = 1000, JumpAllowanceMetres = 1000 };
        var d = TotalOf(Compute(One(track, pts), off)).Physical.TotalMetres.Value;
        Assert.True(d > TrueDistance * 1.08, $"expected a distance that is clearly too long, got {F(d)} m (true {F(TrueDistance)} m)");
    }

    [Fact]
    public void A_jump_in_position_cuts_the_track_and_the_jump_is_not_walked()
    {
        var track = MakeTrack(1);
        var pts = Points(track, 0, Frames, i => (10 + WalkSpeed * i / Fps + (i >= 1500 ? 0 : 0), i >= 1500 ? 50 : 20));
        var total = TotalOf(Compute(One(track, pts)));
        Assert.Equal(1, total.Coverage.JumpSplits);
        Assert.Equal(0, total.Coverage.GapSplits);
        Assert.InRange(total.Physical.TotalMetres.Value, TrueDistance * 0.97, TrueDistance * 1.0);
        output.WriteLine($"jump: distance {F(total.Physical.TotalMetres.Value)} m (walk {F(TrueDistance)} m), outliers around the jump {total.Coverage.Dropped.Outlier}, short pieces {total.Coverage.Dropped.ShortSegment}");
    }

    [Fact]
    public void Smoothing_does_not_pull_positions_across_a_jump()
    {
        var track = MakeTrack(1);
        var pts = Points(track, 0, 400, i => (30, i >= 200 ? 50 : 20));
        var total = TotalOf(Compute(One(track, pts)));
        var map = total.Heatmap.Value;
        // every second of data is in the row of y = 20 or the row of y = 50; none in between
        for (var row = 22; row < 48; row++)
        {
            for (var col = 0; col < map.Columns; col++) Assert.Equal(0.0, map.SecondsAt(col, row), 12);
        }
    }

    [Fact]
    public void A_larger_noise_allowance_is_a_parameter_not_a_constant()
    {
        var track = MakeTrack(1);
        var pts = NoisyCircle(track, 3, 1.0); // far noisier than the default expects
        var tight = TotalOf(Compute(One(track, pts), new TrackStatsOptions { JumpAllowanceMetres = 0.1, OutlierThresholdMetres = 100 })).Coverage;
        var loose = TotalOf(Compute(One(track, pts), new TrackStatsOptions { JumpAllowanceMetres = 50, OutlierThresholdMetres = 100 })).Coverage;
        Assert.True(tight.JumpSplits > loose.JumpSplits);
        Assert.Equal(0, loose.JumpSplits);
    }
}
