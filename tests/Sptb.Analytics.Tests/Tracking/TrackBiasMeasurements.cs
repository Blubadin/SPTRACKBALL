using System.Globalization;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>
/// Measurements of the known biases of the speed estimate (R1 review of T21a). They write numbers to the test output so that the handoff can quote them; the assertions
/// are loose guards, the strict acceptance tests are in the other files.
/// </summary>
public sealed class TrackBiasMeasurements(ITestOutputHelper output)
{
    private const double Sigma = 0.3;

    private static string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

    private static string Join(IEnumerable<double> values) => string.Join(" / ", values.Select(F));

    /// <summary>Points of <paramref name="pos"/> for frames in pieces of <paramref name="piece"/> frames separated by <paramref name="gap"/> missing frames (gap 0 = no cut).</summary>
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

    private static PhysicalStats Phys(Track track, List<TrackPoint> pts, TrackStatsOptions? options = null) => TotalOf(Compute(One(track, pts), options)).Physical;

    private static double Metres(Known<double> v) => v.IsKnown ? v.Value : double.NaN;

    [Fact]
    public void Measure_a_standing_player_with_noise()
    {
        var track = MakeTrack(1);
        foreach (var (name, piece, gap) in new[] { ("one piece of 120 s", 3000, 0), ("2 s pieces (50 frames, 15 missing)", 50, 15) })
        {
            var dist = new List<double>();
            var max = new List<double>();
            var jog = new List<double>();
            var seconds = new List<double>();
            for (var seed = 1; seed <= 5; seed++)
            {
                var pts = Pieces(track, 3000, piece, gap, Noisy(seed, Sigma, _ => (50, 34)));
                var p = Phys(track, pts);
                dist.Add(Metres(p.TotalMetres));
                max.Add(Metres(p.MaxSpeedKmh));
                jog.Add(Metres(p.Zones[1].Metres));
                seconds.Add(p.StepSeconds);
            }

            output.WriteLine($"STANDING sigma {Sigma} m, {name}: distance m [{Join(dist)}], max km/h [{Join(max)}], jog zone m [{Join(jog)}], step seconds [{Join(seconds)}]");
        }
    }

    [Fact]
    public void Measure_a_steady_walk_of_5_km_per_h()
    {
        var track = MakeTrack(1);
        const double v = 5 / 3.6;
        foreach (var (name, piece, gap) in new[] { ("one piece of 120 s", 3000, 0), ("2 s pieces (50 frames, 15 missing)", 50, 15) })
        {
            var errors = new List<double>();
            var max = new List<double>();
            var jog = new List<double>();
            for (var seed = 1; seed <= 5; seed++)
            {
                var pts = Pieces(track, 3000, piece, gap, Noisy(seed, Sigma, i => (10 + v * i / Fps, 34)));
                var p = Phys(track, pts);
                // true distance of the frames that are present: from the first to the last frame of every piece
                var truth = 0.0;
                var pieceStart = 0;
                for (var k = 1; k <= pts.Count; k++)
                {
                    if (k == pts.Count || pts[k].Frame != pts[k - 1].Frame + 1)
                    {
                        truth += v * (pts[k - 1].Frame - pts[pieceStart].Frame) / Fps;
                        pieceStart = k;
                    }
                }

                errors.Add((Metres(p.TotalMetres) - truth) / truth * 100);
                max.Add(Metres(p.MaxSpeedKmh));
                jog.Add(Metres(p.Zones[1].Metres));
            }

            output.WriteLine($"WALK 5 km/h sigma {Sigma} m, {name}: distance error % [{Join(errors)}], max km/h [{Join(max)}], jog zone m [{Join(jog)}]");
        }
    }

    [Fact]
    public void Measure_the_distance_bias_of_short_pieces()
    {
        var track = MakeTrack(1);
        const double v = 5 / 3.6;
        var line = new List<string>();
        foreach (var piece in new[] { 12, 25, 50, 125, 250 })
        {
            var errors = new List<double>();
            for (var seed = 1; seed <= 3; seed++)
            {
                var pts = Pieces(track, 3000, piece, 15, Noisy(seed, Sigma, i => (10 + v * i / Fps, 34)));
                var p = Phys(track, pts);
                var pieces = pts.Count / (double)piece;
                var truth = v * (pts.Count - pieces) / Fps; // sum of the lengths of the pieces (frame to frame)
                errors.Add(Metres(p.TotalMetres) is var d && double.IsNaN(d) ? double.NaN : (d - truth) / truth * 100);
            }

            line.Add($"{piece} frames {Join(errors)}");
        }

        output.WriteLine($"SHORT PIECES (walk 5 km/h, sigma {Sigma} m): distance error % per piece length, 3 seeds: " + string.Join(" | ", line));
    }

    [Fact]
    public void Measure_the_distance_bias_of_turns()
    {
        var track = MakeTrack(1);
        const double speed = 4.0; // jog, no noise
        var results = new List<string>();
        foreach (var leg in new[] { 5.0, 10.0, 20.0 })
        {
            // back and forth along X between 20 and 20 + leg, 8 legs, constant speed, turning instantly
            const int legsCount = 8;
            var framesPerLeg = (int)Math.Round(leg / speed * Fps);
            var total = framesPerLeg * legsCount;
            var pts = Points(track, 0, total + 1, i =>
            {
                var s = speed * i / Fps; // distance travelled
                var phase = s % (2 * leg);
                var x = phase <= leg ? phase : 2 * leg - phase;
                return (20 + x, 34);
            });
            var p = Phys(track, pts);
            var truth = leg * legsCount;
            results.Add($"{leg} m legs: {F((Metres(p.TotalMetres) - truth) / truth * 100)} %");
        }

        output.WriteLine("TURNS (noise-free shuttle at 4 m/s, 8 legs): distance error " + string.Join(", ", results));
    }

    [Fact]
    public void Measure_sprint_counts_for_bursts_at_8_m_per_s()
    {
        var track = MakeTrack(1);
        var results = new List<string>();
        foreach (var seconds in new[] { 0.6, 1.0, 1.25, 1.5, 2.0, 3.0 })
        {
            var burst = (int)Math.Round(seconds * Fps);
            foreach (var sigma in new[] { 0.0, Sigma })
            {
                var counts = new List<double>();
                for (var seed = 1; seed <= (sigma == 0 ? 1 : 5); seed++)
                {
                    var noise = new Gauss(seed);
                    // 3 s standing, the burst at 8 m/s, 3 s standing at the end position
                    var pts = Points(track, 0, 75 + burst + 75, i =>
                    {
                        var run = Math.Clamp(i - 75, 0, burst);
                        return (20 + 8.0 * run / Fps + (sigma > 0 ? noise.Next(sigma) : 0), 34 + (sigma > 0 ? noise.Next(sigma) : 0));
                    });
                    var p = Phys(track, pts);
                    counts.Add(p.Sprints.IsKnown ? p.Sprints.Value : double.NaN);
                }

                results.Add($"{seconds} s sigma {sigma}: sprints [{string.Join(",", counts.Select(c => c.ToString("F0", CultureInfo.InvariantCulture)))}]");
            }
        }

        output.WriteLine("SPRINTS (8 m/s = 28.8 km/h burst between two standing periods): " + string.Join(" ; ", results));
    }

    private static List<TrackPoint> BurstPoints(Track track, int burstFrames, int seed, double sigma)
    {
        var noise = new Gauss(seed);
        return Points(track, 0, 75 + burstFrames + 75, i =>
        {
            var run = Math.Clamp(i - 75, 0, burstFrames);
            return (20 + 8.0 * run / Fps + (sigma > 0 ? noise.Next(sigma) : 0), 34 + (sigma > 0 ? noise.Next(sigma) : 0));
        });
    }

    /// <summary>Triangle speed profile 0 - peak - 0 whose time above 7 m/s is <paramref name="above"/> seconds.</summary>
    private static List<TrackPoint> RampPoints(Track track, double above, double peak, int seed, double sigma)
    {
        var noise = new Gauss(seed);
        var baseSeconds = above / (1 - 7.0 / peak);
        var frames = (int)(baseSeconds * Fps) + 100;
        var x = 10.0;
        return Points(track, 0, frames, i =>
        {
            var t = (i - 50) / (double)Fps;
            var v = t <= 0 || t >= baseSeconds ? 0 : peak * (1 - Math.Abs(2 * t / baseSeconds - 1));
            x += v / Fps;
            return (x + (sigma > 0 ? noise.Next(sigma) : 0), 34 + (sigma > 0 ? noise.Next(sigma) : 0));
        });
    }

    [Fact]
    public void Measure_false_and_true_sprints_for_the_blur_compensation_settings()
    {
        var configs = new (string Name, TrackStatsOptions Options)[]
        {
            ("compensation off", new TrackStatsOptions { SprintBlurCompensation = false }),
            ("before (margin 0, min run 0)", new TrackStatsOptions { SprintCompensationMarginKmh = 0, SprintCompensationMinRunSeconds = 0 }),
            ("default (margin 2.5 km/h, min run 0.4 s)", new TrackStatsOptions()),
        };
        const int seeds = 10;
        foreach (var (name, options) in configs)
        {
            var track = MakeTrack(1);
            var line = new List<string>();
            foreach (var sigma in new[] { 0.1, 0.3 })
            {
                var circle = new List<int>();
                for (var seed = 1; seed <= seeds; seed++)
                {
                    const double v = 6.95;
                    var pts = Points(track, 0, 1500, Noisy(seed, sigma, i => (52 + 30 * Math.Cos(v * i / Fps / 30), 34 + 30 * Math.Sin(v * i / Fps / 30))) );
                    circle.Add(Phys(track, pts, options).Sprints.Value);
                }

                line.Add($"circle 6.95 m/s sigma {sigma}: false sprints per seed [{string.Join(",", circle)}] total {circle.Sum()}");
            }

            foreach (var seconds in new[] { 1.0, 1.25, 1.5 })
            {
                var clean = Phys(track, BurstPoints(track, (int)Math.Round(seconds * Fps), 0, 0), options).Sprints.Value;
                var hits = 0;
                for (var seed = 1; seed <= seeds; seed++) hits += Phys(track, BurstPoints(track, (int)Math.Round(seconds * Fps), seed, 0.3), options).Sprints.Value >= 1 ? 1 : 0;
                line.Add($"burst {seconds} s clean {clean}, noisy hits {hits}/{seeds}");
            }

            var ramp = Phys(track, RampPoints(track, 0.88, 9.0, 0, 0), options).Sprints.Value;
            line.Add($"ramp 0.88 s above threshold clean {ramp}");
            output.WriteLine("SPRINT SWEEP " + name + " | " + string.Join(" | ", line));
        }
    }
}
