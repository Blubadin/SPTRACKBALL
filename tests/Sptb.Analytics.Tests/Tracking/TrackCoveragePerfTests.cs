using System.Diagnostics;
using System.Globalization;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T39 acceptance 4: the bars of 22 tracks x 81,000 points are built from memory in at most 300 ms (reading from the store is measured separately).</summary>
public sealed class TrackCoveragePerfTests(ITestOutputHelper output)
{
    [Fact]
    public void The_bars_of_22_tracks_and_81000_points_each_are_built_in_at_most_300_ms()
    {
        const int Frames = 81000;
        var ids = Enumerable.Range(0, 22).Select(i => Guid.Parse($"00000000-0000-0000-0000-{i + 1:x12}")).ToArray();
        var points = new List<TrackPoint>(22 * Frames);
        var random = new Random(39);
        for (var frame = 0; frame < Frames; frame++)
        {
            foreach (var id in ids)
            {
                var roll = random.Next(100);
                if (roll == 0) continue; // a missing frame
                points.Add(TrackCoverageTests.Pt(frame, roll < 8 ? Source.Interpolated : Source.Cv, id));
            }
        }

        var lives = ids.ToDictionary(id => id, _ => new FrameSpan(0, Frames - 1));
        _ = TrackCoverageBuilder.BuildAll(points, 0, Frames - 1, lives); // warm-up (JIT)
        var times = new List<double>();
        IReadOnlyDictionary<Guid, TrackCoverage>? last = null;
        for (var i = 0; i < 3; i++)
        {
            var sw = Stopwatch.StartNew();
            last = TrackCoverageBuilder.BuildAll(points, 0, Frames - 1, lives);
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        var shown = string.Join(", ", times.Select(t => t.ToString("F0", CultureInfo.InvariantCulture)));
        output.WriteLine($"22 tracks x {Frames} frames ({points.Count} points), 3 runs after a warm-up: {shown} ms; segments of the first track: {last![ids[0]].Segments.Count}");
        Assert.Equal(22, last.Count);
        Assert.All(last.Values, c => Assert.Equal(Frames, c.Summary.LifeFrames));
        Assert.True(times.Min() <= 300, $"best of 3 runs: {shown} ms");
    }
}
