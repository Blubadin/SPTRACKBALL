using System.Diagnostics;
using System.Globalization;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T21a acceptance 4 of the plan (same input, same bytes, any order) and 6 (a full match: 22 tracks x 81,000 points in at most 2 seconds).</summary>
public sealed class TrackDeterminismAndPerfTests(ITestOutputHelper output)
{
    private static string DumpAll(TrackStatsResult r) => Dump(new object[] { r.Options.ToKeyValues(), r.PitchLength, r.PitchWidth, r.Subjects, r.Teams, r.TeamShapes, r.Diagnostics });

    private static List<T> Shuffled<T>(IEnumerable<T> items, int seed)
    {
        var list = items.ToList();
        var rng = new Random(seed);
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    /// <summary>A random walk inside the pitch with speed changes, noise and short and long dropouts, so the fast and the general smoothing paths both run.</summary>
    internal static List<TrackPoint> RandomWalk(Track track, int seed, int frames, bool dropouts = true, long startFrame = 0)
    {
        var rng = new Random(seed);
        var g = new Gauss(seed + 1000);
        double x = 10 + rng.NextDouble() * 85, y = 5 + rng.NextDouble() * 58;
        double heading = rng.NextDouble() * 2 * Math.PI, speed = 2;
        var list = new List<TrackPoint>(frames);
        var gapLeft = 0;
        for (var i = 0; i < frames; i++)
        {
            if (i % 25 == 0)
            {
                heading += (rng.NextDouble() - 0.5) * 1.2;
                speed = Math.Clamp(speed + (rng.NextDouble() - 0.5) * 2.0, 0.2, 7.5);
            }

            x += speed * Math.Cos(heading) / Fps;
            y += speed * Math.Sin(heading) / Fps;
            if (x < 1 || x > 104) { heading = Math.PI - heading; x = Math.Clamp(x, 1, 104); }
            if (y < 1 || y > 67) { heading = -heading; y = Math.Clamp(y, 1, 67); }
            if (dropouts && gapLeft == 0 && rng.Next(400) == 0) gapLeft = rng.Next(3) == 0 ? rng.Next(20, 60) : rng.Next(1, 8);
            if (gapLeft > 0)
            {
                gapLeft--;
                list.Add(Pt(track, startFrame + i, U<PitchPoint>(UnknownReason.NoCalibration)));
                continue;
            }

            list.Add(Pt(track, startFrame + i, P(x + g.Next(0.3), y + g.Next(0.3))));
        }

        return list;
    }

    private static TrackStatsInput Small(int seed)
    {
        var tracks = new List<TrackWithPoints>();
        for (var n = 0; n < 6; n++)
        {
            var t = MakeTrack(n + 1, team: K(n < 3 ? Home : Away), player: n % 2 == 0 ? K(n == 0 ? H1 : n == 2 ? H2 : A1) : U<Guid>(), role: n == 5 ? K(TrackRole.Goalkeeper) : null);
            tracks.Add(With(t, RandomWalk(t, seed * 10 + n, 1500)));
        }

        return Input(tracks);
    }

    [Fact]
    public void Running_twice_gives_the_same_result_value_for_value()
    {
        var input = Small(1);
        Assert.Equal(DumpAll(Compute(input)), DumpAll(Compute(input)));
    }

    [Fact]
    public void The_dump_is_sensitive_to_a_changed_position()
    {
        var input = Small(1);
        var a = DumpAll(Compute(input));
        var first = input.Tracks[0];
        var moved = first.Points.ToList();
        var k = moved.FindIndex(p => p.Pitch.IsKnown);
        moved[k] = moved[k] with { Pitch = P(moved[k].Pitch.Value.X + 0.5, moved[k].Pitch.Value.Y) };
        var tracks = input.Tracks.ToList();
        tracks[0] = With(first.Track, moved);
        Assert.NotEqual(a, DumpAll(Compute(input with { Tracks = tracks })));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Shuffling_the_tracks_and_the_points_changes_nothing(int seed)
    {
        var input = Small(seed);
        var baseline = DumpAll(Compute(input));
        var shuffled = input with
        {
            Tracks = Shuffled(input.Tracks.Select(t => With(t.Track, Shuffled(t.Points, seed))), seed * 7),
            Teams = Shuffled(input.Teams, seed),
            Players = Shuffled(input.Players, seed),
            Periods = Shuffled(input.Periods, seed),
            Videos = Shuffled(input.Videos, seed),
            AttackingDirections = Shuffled(input.AttackingDirections, seed),
        };
        Assert.Equal(baseline, DumpAll(Compute(shuffled)));
    }

    [Fact]
    public void Using_several_threads_gives_the_same_result_as_one()
    {
        var input = Small(3);
        var one = DumpAll(Compute(input, new TrackStatsOptions { MaxDegreeOfParallelism = 1 }));
        var many = DumpAll(Compute(input, new TrackStatsOptions { MaxDegreeOfParallelism = 4 }));
        // the options differ in the dump (parallelism is not exported), so compare the rest
        Assert.Equal(one, many);
    }

    private static TrackStatsInput FullMatch()
    {
        var tracks = new List<TrackWithPoints>();
        for (var n = 0; n < 22; n++)
        {
            var t = MakeTrack(n + 1, team: K(n < 11 ? Home : Away), role: n % 11 == 0 ? K(TrackRole.Goalkeeper) : null);
            tracks.Add(With(t, RandomWalk(t, 100 + n, 81000)));
        }

        var input = Input(tracks);
        return input with { Periods = [MakePeriod(1, V1, K(0L), K(40499L)), MakePeriod(2, V1, K(40500L), K(80999L))] };
    }

    [Fact]
    public void A_full_match_of_22_tracks_and_81000_points_each_is_computed_in_at_most_2_seconds()
    {
        var input = FullMatch();
        Assert.Equal(22 * 81000, input.Tracks.Sum(t => t.Points.Count));
        var options = TrackStatsOptions.Default;
        _ = Compute(input, options); // warm-up (JIT)
        var times = new List<double>();
        TrackStatsResult? last = null;
        var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
        var wall0 = Stopwatch.StartNew();
        for (var i = 0; i < 3; i++)
        {
            var sw = Stopwatch.StartNew();
            last = Compute(input, options);
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        wall0.Stop();
        var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds;
        string F(double v) => v.ToString("F0", CultureInfo.InvariantCulture);
        output.WriteLine($"22 tracks x 81000 points, default options ({options.MaxDegreeOfParallelism} threads), 3 runs after a warm-up: {string.Join(", ", times.Select(F))} ms; process CPU {cpu:F1} s over {wall0.Elapsed.TotalSeconds:F1} s wall; logical cores {Environment.ProcessorCount}");
        var oneThread = new List<double>();
        for (var i = 0; i < 2; i++)
        {
            var sw1 = Stopwatch.StartNew();
            _ = Compute(input, new TrackStatsOptions { MaxDegreeOfParallelism = 1 });
            sw1.Stop();
            oneThread.Add(sw1.Elapsed.TotalMilliseconds);
        }

        output.WriteLine($"for information, the same with 1 thread: {string.Join(", ", oneThread.Select(F))} ms");
        Assert.NotNull(last);
        Assert.Equal(22, last!.Subjects.Count);
        Assert.True(last.Subjects.All(s => s.Total.Coverage.ObservedFrames > 70000), "the walks have few dropouts");
        Assert.True(times.Min() <= 2000, $"best of 3 runs took {F(times.Min())} ms (all: {string.Join(", ", times.Select(F))})");
    }
}
