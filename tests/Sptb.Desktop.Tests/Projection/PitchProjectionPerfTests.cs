using System.Diagnostics;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Projection;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests;

/// <summary>The synthetic FULL match for T16m timing: 22 tracks x 81,000 frames (1.78 million points) on a 3840 x 2160 video, with the match's pitch size confirmed and one calibration over the whole video.</summary>
public sealed class ProjectionFullMatchFixture : IDisposable
{
    internal SyntheticMatchProject Project { get; } = new(SyntheticMatchProject.TrackCount, SyntheticMatchProject.FrameCount, ProjectionKit.ImageWidth, ProjectionKit.ImageHeight, ProjectionKit.FootYOffset);

    public ProjectionFullMatchFixture()
    {
        ProjectionKit.SaveMatch(Project, 105, 68);
        Project.Store.SaveCalibration(ProjectionKit.Calibrate(Project.VideoId, 0, SyntheticMatchProject.FrameCount - 1), ProjectionKit.Actor);
    }

    public void Dispose() => Project.Dispose();
}

/// <summary>
/// T16m acceptance 6: the whole calculation on a full match (22 x 81,000), how fast a stop takes effect, and how long one tick of the "UI thread" takes while it runs. Its own xunit collection ("Perf"):
/// every collection runs after the other (<c>DisableTestParallelization</c>), so nothing else of this test run is working while it measures. The "UI thread" here is the test thread, which does what the page
/// does on every change (runs the posted notifications, reads the status, the progress and the cache for the shown frame); there is no WPF dispatcher in this test.
/// </summary>
[Collection("Perf")]
[Trait("Category", "Perf")]
public sealed class PitchProjectionPerfTests(ProjectionFullMatchFixture fixture, ITestOutputHelper output) : IClassFixture<ProjectionFullMatchFixture>
{
    private SyntheticMatchProject Project => fixture.Project;

    /// <summary>Puts every row back to "no calibration" and removes the completed claim, with a raw connection (test code only), so the order of the two tests does not matter.</summary>
    private void ResetRows()
    {
        using var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Project.ProjectPath};Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = "update track_points set pitch_x = null, pitch_y = null, pitch_unk = 'NoCalibration', in_pitch = null, in_pitch_unk = 'NoCalibration'; delete from pitch_projection;";
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task The_full_match_is_calculated_within_120_seconds_a_stop_takes_effect_within_a_second_and_the_ui_thread_is_never_blocked_for_50_ms()
    {
        ResetRows();
        var load = MachineLoad.Sample();
        var ui = new QueueDispatcher();
        var service = new PitchProjectionService(() => Project.Store, ui);
        using var disposeService = service;
        var worstTick = TimeSpan.Zero;
        var ticks = 0;

        void Tick()
        {
            var timer = Stopwatch.StartNew();
            ui.Drain();
            _ = service.StatusText;
            _ = service.ProgressPercent;
            _ = service.IsBusy;
            var cache = new Sptb.Desktop.Review.TrackOverlayCache();
            _ = cache.TryGetCachedFrame(Project.VideoId, 1000, out _);
            timer.Stop();
            ticks++;
            worstTick = timer.Elapsed > worstTick ? timer.Elapsed : worstTick;
        }

        // 1. Start, let some windows be written, stop: how long until the calculation has really ended?
        var writes = 0;
        service.FramesWritten += (_, _) => Interlocked.Increment(ref writes);
        service.RequestRecompute();
        while (Volatile.Read(ref writes) < 5)
        {
            Tick();
            await Task.Delay(5);
        }

        var stopAsked = Stopwatch.StartNew();
        var requestToCancel = Stopwatch.StartNew();
        service.Cancel();
        requestToCancel.Stop();
        while (service.HasPendingWork)
        {
            Tick();
            await Task.Delay(1);
        }

        stopAsked.Stop();
        ui.Drain();
        Assert.Equal(PitchProjectionPhase.Cancelled, service.Phase);
        Assert.Null(Project.Store.GetPitchProjection(Project.VideoId));
        output.WriteLine($"stop: Cancel() call {requestToCancel.Elapsed.TotalMilliseconds:F1} ms; until the calculation had ended {stopAsked.Elapsed.TotalMilliseconds:F0} ms");
        Assert.True(stopAsked.Elapsed < TimeSpan.FromSeconds(1), $"stop took {stopAsked.Elapsed.TotalMilliseconds:F0} ms");

        // 2. Run again, whole: the time the 120 s limit is about (the rows already written by the stopped run are compared and skipped, so this is the cost of the remaining work plus the check of the rest).
        var total = Stopwatch.StartNew();
        service.RequestRecompute();
        while (service.HasPendingWork)
        {
            Tick();
            await Task.Delay(5);
        }

        total.Stop();
        ui.Drain();
        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        var state = Project.Store.GetPitchProjection(Project.VideoId)!;
        Assert.Equal(SyntheticMatchProject.TrackCount * SyntheticMatchProject.FrameCount, state.Rows);

        // 3. The result is right: the windows at the start, the middle and the end hold exactly what the projector says.
        foreach (var start in new long[] { 0, 40_000, SyntheticMatchProject.FrameCount - 200 })
        {
            Assert.Equal(0, ProjectionKit.Mismatches(Project.Store, Project.VideoId, start, start + 199));
        }

        output.WriteLine($"run after the stop (the rows the stopped run wrote are compared and skipped): {total.Elapsed.TotalSeconds:F1} s; ui ticks {ticks}, worst tick {worstTick.TotalMilliseconds:F2} ms; generation {Project.GenerationTime.TotalSeconds:F1} s; processors {Environment.ProcessorCount}; machine load before {load:F0} %");
        Assert.True(total.Elapsed < TimeSpan.FromSeconds(120), $"the calculation took {total.Elapsed.TotalSeconds:F1} s (limit 120 s)");
        Assert.True(worstTick < TimeSpan.FromMilliseconds(50), $"worst ui tick {worstTick.TotalMilliseconds:F2} ms (limit 50 ms)");
    }

    [Fact]
    public async Task A_cold_calculation_of_the_whole_match_from_UNKNOWN_is_within_120_seconds()
    {
        ResetRows(); // every row back to "no calibration", then the service runs once, whole.

        var load = MachineLoad.Sample();
        var service = new PitchProjectionService(() => Project.Store);
        using var disposeService = service;
        var total = Stopwatch.StartNew();
        service.RequestRecompute();
        await service.WaitIdleAsync();
        total.Stop();

        output.WriteLine($"cold calculation of {SyntheticMatchProject.TrackCount} tracks x {SyntheticMatchProject.FrameCount} frames: {total.Elapsed.TotalSeconds:F1} s (processors {Environment.ProcessorCount}, machine load before {load:F0} %)");
        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(SyntheticMatchProject.TrackCount * SyntheticMatchProject.FrameCount, Project.Store.GetPitchProjection(Project.VideoId)!.Rows);
        Assert.Equal(0, ProjectionKit.Mismatches(Project.Store, Project.VideoId, 0, 199));
        Assert.True(total.Elapsed < TimeSpan.FromSeconds(120), $"the calculation took {total.Elapsed.TotalSeconds:F1} s (limit 120 s)");
    }

    private sealed class QueueDispatcher : IUiDispatcher
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();

        public void Post(Action action) => _queue.Enqueue(action);

        public void Drain()
        {
            while (_queue.TryDequeue(out var action))
            {
                action();
            }
        }
    }

    /// <summary>The share of the machine's CPU that other processes use over one second (all processes' CPU time, this one included), so a slow figure can be read against how busy the machine was.</summary>
    private static class MachineLoad
    {
        public static double Sample()
        {
            double Total() => Process.GetProcesses().Sum(p =>
            {
                try
                {
                    return p.TotalProcessorTime.TotalSeconds;
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    return 0;
                }
            });

            var before = Total();
            Thread.Sleep(1000);
            var used = Total() - before;
            return Math.Clamp(used / Environment.ProcessorCount * 100, 0, 100);
        }
    }
}
