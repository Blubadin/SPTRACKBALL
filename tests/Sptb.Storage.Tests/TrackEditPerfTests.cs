using System.Diagnostics;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Storage.Tests;

/// <summary>Timing tests run alone: nothing else in the assembly runs while a test of this collection does.</summary>
[CollectionDefinition("Perf", DisableParallelization = true)]
public sealed class PerfDefinition;

/// <summary>
/// T18b acceptance 7: a track of 81000 points (a whole match at 25 fps is about 90000 frames) merged with another and split again. The cost is the points that move (a track's points are keyed by its id), so the cases are timed
/// apart: a short track merged INTO the long one (9000 points move) and the long track split in the middle (40500 move) must each take at most one second (the MEDIAN of three runs, so that one slow run on a shared machine
/// does not decide); the full move of 81000 points (the long track merged into a short one) is only reported as a number. Undo is timed the same way.
/// </summary>
[Collection("Perf")]
[Trait("Category", "Perf")]
public sealed class TrackEditPerfTests(ITestOutputHelper output)
{
    private const string Actor = "test";
    private const int Runs = 3;
    private const double BoundMs = 1000;
    private static readonly CvTeamMapping Mapping = new(Known.Of(Kit.Home), Known.Of(Kit.Away));

    private static double Median(IReadOnlyList<double> values) => values.Order().ElementAt(values.Count / 2);

    [Fact]
    public async Task Merging_or_splitting_a_track_of_81000_points_takes_at_most_one_second_median_of_three()
    {
        using var temp = new TempFolder();
        var big = VideoId.Parse(new string('e', 64));
        const long frames = 90_000;
        using var store = ProjectStore.Create(temp.File("big.sptb"));
        Kit.Seed(store);
        var verified = Kit.Verified(id: big, frameCount: frames, decoded: frames);
        store.BindVideo(verified, @"C:\video\big.mp4", Actor);
        var run = new CvRunBuilder
        {
            VideoId = big.Hex,
            IndexFrameCount = frames,
            DecodedFrameCount = frames,
            FramesEnd = frames - 1,
            Tracks = [.. CvRunBuilder.Walk(1, 0, 80_999, 100, 200), .. CvRunBuilder.Walk(2, 81_000, 89_999, 100, 200)],
            Teams = [new TeamRow(1, "player", "a"), new TeamRow(2, "player", "a")],
            RowsPerPart = 30_000,
        };
        await store.ImportCvRunAsync(verified, await run.WriteAsync(temp.File("run")), Mapping, Actor);
        var ids = store.ListTracks(big).ToDictionary(t => t.CvTrackId!.Value, t => t.Id);

        (double Ms, TrackEditResult Result) Timed(Func<TrackEditResult> action)
        {
            var clock = Stopwatch.StartNew();
            var result = action();
            return (clock.Elapsed.TotalMilliseconds, result);
        }

        double[] Series(string name, long expectedMoved, Func<TrackEditResult> command, out double[] undo)
        {
            var times = new double[Runs];
            undo = new double[Runs];
            for (var i = 0; i < Runs; i++)
            {
                var done = Timed(command);
                Assert.Equal(expectedMoved, done.Result.PointsMoved);
                times[i] = done.Ms;
                undo[i] = Timed(() => store.UndoTrackEdit(Guid.NewGuid(), Actor)).Ms;
            }

            output.WriteLine($"{name}: {string.Join(", ", times.Select(t => t.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))} ms (median {Median(times):0}); undo: {string.Join(", ", undo.Select(t => t.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))} ms (median {Median(undo):0}); {expectedMoved} points moved");
            return times;
        }

        var cpu = Process.GetCurrentProcess().TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        var merge = Series("merge 9000 points into the 81000-point track", 9_000, () => store.MergeTracks(new MergeTracksCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, ids[1], ids[2])), out var mergeUndo);
        var split = Series("split the 81000-point track in the middle", 40_500, () => store.SplitTrack(new SplitTrackCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, ids[1], 40_500, Guid.NewGuid())), out var splitUndo);
        var worst = Series("FULL MOVE (reported only, no bound): the 81000-point track merged into the 9000-point one", 81_000, () => store.MergeTracks(new MergeTracksCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, ids[2], ids[1])), out var worstUndo);
        output.WriteLine($"{Environment.ProcessorCount} logical cores; this process used {(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds:0.0} s of CPU in {wall.Elapsed.TotalSeconds:0.0} s of wall time");
        output.WriteLine($"full move medians: {Median(worst):0} ms, undo {Median(worstUndo):0} ms");

        // After every undo both tracks are as they were.
        Assert.Equal(81_000, store.ListTrackSpans(big)[ids[1]].Count);
        Assert.Equal(9_000, store.ListTrackSpans(big)[ids[2]].Count);

        Assert.True(Median(merge) <= BoundMs, $"merge: median {Median(merge):0} ms of {Runs} runs exceeds {BoundMs:0} ms");
        Assert.True(Median(split) <= BoundMs, $"split: median {Median(split):0} ms of {Runs} runs exceeds {BoundMs:0} ms");
        Assert.True(Median(mergeUndo) <= BoundMs, $"undo of the merge: median {Median(mergeUndo):0} ms exceeds {BoundMs:0} ms");
        Assert.True(Median(splitUndo) <= BoundMs, $"undo of the split: median {Median(splitUndo):0} ms exceeds {BoundMs:0} ms");
    }
}
