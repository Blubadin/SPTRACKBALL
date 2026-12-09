using Sptb.Desktop.Present;
using Sptb.Domain;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T11: the export queue (one clip at a time, progress, cancel leaves no half-written .mp4, per-clip failures) with a stand-in exporter that needs no video.</summary>
public sealed class ClipExportBatchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t11-queue-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static readonly VideoId Video = VideoId.Parse(new string('a', 64));

    private ClipExportJob Job(int sequence, string code = "SHOT", long start = 10, long end = 20) =>
        new(sequence, Guid.NewGuid(), code, Video, start, end, start + 5, $"{sequence:D3}_{code}_00-0{sequence}.mp4", Path.Combine(_dir, "out", $"{sequence:D3}_{code}_00-0{sequence}.mp4"));

    private sealed class Collect : IProgress<ClipExportProgress>
    {
        public List<ClipExportProgress> Values { get; } = [];

        public void Report(ClipExportProgress value) => Values.Add(value);
    }

    [Fact]
    public async Task Jobs_run_one_after_another_in_order_and_report_the_encoder_and_progress()
    {
        var order = new List<int>();
        var running = 0;
        var maxRunning = 0;
        var queue = new ClipExportBatch(async (job, preferred, progress, ct) =>
        {
            maxRunning = Math.Max(maxRunning, Interlocked.Increment(ref running));
            order.Add(job.Sequence);
            progress?.Report(0.5);
            await File.WriteAllTextAsync(job.OutputPath, "mp4", ct);
            progress?.Report(1.0);
            Interlocked.Decrement(ref running);
            return preferred == ClipEncoder.MediaFoundation ? ClipEncoder.Nvenc : preferred;
        });
        var jobs = new[] { Job(1), Job(2), Job(3) };
        var progress = new Collect();

        var summary = await queue.RunAsync(jobs, ClipEncoder.MediaFoundation, progress, CancellationToken.None);

        Assert.Equal([1, 2, 3], order);
        Assert.Equal(1, maxRunning);
        Assert.Equal(3, summary.DoneCount);
        Assert.False(summary.WasCancelled);
        Assert.False(summary.StoppedAfterFailure);
        Assert.All(summary.Results, r => Assert.Equal(ClipJobStatus.Done, r.Status));
        Assert.All(summary.Results, r => Assert.Equal(ClipEncoder.Nvenc, r.EncoderUsed));
        Assert.All(jobs, j => Assert.True(File.Exists(j.OutputPath)));
        Assert.Contains(progress.Values, p => p.JobIndex == 1 && p.JobFraction == 0.5);
        Assert.Equal(1.0, progress.Values[^1].OverallFraction);
        Assert.True(progress.Values.Zip(progress.Values.Skip(1)).All(pair => pair.Second.OverallFraction >= pair.First.OverallFraction), "overall progress never goes back");
    }

    [Fact]
    public async Task Cancelling_during_a_clip_removes_its_partial_file_keeps_finished_clips_and_does_not_start_the_rest()
    {
        using var cts = new CancellationTokenSource();
        var queue = new ClipExportBatch(async (job, preferred, progress, ct) =>
        {
            if (job.Sequence == 2)
            {
                // The way the real player works: it writes "<name>.mp4.partial" and renames it when the clip is complete.
                await File.WriteAllTextAsync(job.OutputPath + ".partial", "half", CancellationToken.None);
                await cts.CancelAsync();
                ct.ThrowIfCancellationRequested();
            }

            await File.WriteAllTextAsync(job.OutputPath, "mp4", ct);
            return preferred;
        });
        var jobs = new[] { Job(1), Job(2), Job(3) };

        var summary = await queue.RunAsync(jobs, ClipEncoder.MediaFoundation, null, cts.Token);

        Assert.True(summary.WasCancelled);
        Assert.Equal([ClipJobStatus.Done, ClipJobStatus.Cancelled, ClipJobStatus.NotStarted], summary.Results.Select(r => r.Status));
        Assert.Equal(1, summary.DoneCount);
        Assert.True(File.Exists(jobs[0].OutputPath));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "out"), "*.partial"));
        Assert.Equal([jobs[0].OutputPath], Directory.GetFiles(Path.Combine(_dir, "out"), "*.mp4"));
    }

    [Fact]
    public async Task A_token_that_is_already_cancelled_starts_nothing()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var called = false;
        var queue = new ClipExportBatch((job, preferred, progress, ct) =>
        {
            called = true;
            return Task.FromResult(preferred);
        });

        var summary = await queue.RunAsync([Job(1), Job(2)], ClipEncoder.MediaFoundation, null, cts.Token);

        Assert.False(called);
        Assert.True(summary.WasCancelled);
        Assert.All(summary.Results, r => Assert.Equal(ClipJobStatus.NotStarted, r.Status));
    }

    [Fact]
    public async Task A_leftover_partial_file_of_a_failed_clip_is_removed_and_the_next_clip_still_runs()
    {
        var queue = new ClipExportBatch(async (job, preferred, progress, ct) =>
        {
            if (job.Sequence == 1)
            {
                await File.WriteAllTextAsync(job.OutputPath + ".partial", "half", ct);
                throw new IOException("disk full");
            }

            await File.WriteAllTextAsync(job.OutputPath, "mp4", ct);
            return preferred;
        });
        var jobs = new[] { Job(1), Job(2) };

        var summary = await queue.RunAsync(jobs, ClipEncoder.MediaFoundation, null, CancellationToken.None);

        Assert.Equal([ClipJobStatus.Failed, ClipJobStatus.Done], summary.Results.Select(r => r.Status));
        Assert.IsType<IOException>(summary.Results[0].Error);
        Assert.False(summary.StoppedAfterFailure);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "out"), "*.partial"));
        Assert.False(File.Exists(jobs[0].OutputPath));
        Assert.True(File.Exists(jobs[1].OutputPath));
    }

    [Fact]
    public async Task When_no_encoder_works_the_queue_stops_and_keeps_the_attempts()
    {
        var calls = 0;
        var queue = new ClipExportBatch((job, preferred, progress, ct) =>
        {
            calls++;
            throw new ClipExportException("No encoder could export the clip.", [(ClipEncoder.MediaFoundation, "mf error"), (ClipEncoder.Nvenc, "nvenc error")]);
        });

        var summary = await queue.RunAsync([Job(1), Job(2), Job(3)], ClipEncoder.MediaFoundation, null, CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.True(summary.StoppedAfterFailure);
        Assert.Equal([ClipJobStatus.Failed, ClipJobStatus.NotStarted, ClipJobStatus.NotStarted], summary.Results.Select(r => r.Status));
        var error = Assert.IsType<ClipExportException>(summary.Results[0].Error);
        Assert.Equal([ClipEncoder.MediaFoundation, ClipEncoder.Nvenc], error.Attempts.Select(a => a.Encoder));
    }

    [Fact]
    public async Task Three_clips_in_a_row_that_fail_with_the_same_error_stop_the_queue()
    {
        var calls = 0;
        var queue = new ClipExportBatch((job, preferred, progress, ct) =>
        {
            calls++;
            throw new IOException($"The folder is not writable: {job.OutputPath}"); // the file name differs per clip, the error does not
        });

        var summary = await queue.RunAsync([Job(1), Job(2), Job(3), Job(4), Job(5)], ClipEncoder.MediaFoundation, null, CancellationToken.None);

        Assert.Equal(3, calls);
        Assert.True(summary.StoppedAfterRepeatedFailure);
        Assert.False(summary.StoppedAfterFailure);
        Assert.False(summary.WasCancelled);
        Assert.Equal([ClipJobStatus.Failed, ClipJobStatus.Failed, ClipJobStatus.Failed, ClipJobStatus.NotStarted, ClipJobStatus.NotStarted], summary.Results.Select(r => r.Status));
    }

    [Fact]
    public async Task Failures_that_differ_or_are_not_in_a_row_do_not_stop_the_queue()
    {
        var calls = 0;
        var queue = new ClipExportBatch(async (job, preferred, progress, ct) =>
        {
            calls++;
            if (job.Sequence is 1 or 2 or 4 or 5)
            {
                throw new IOException(job.Sequence == 1 ? "disk full" : job.Sequence == 2 ? "disk full" : "access denied");
            }

            await File.WriteAllTextAsync(job.OutputPath, "mp4", ct);
            return preferred;
        });

        var summary = await queue.RunAsync([Job(1), Job(2), Job(3), Job(4), Job(5)], ClipEncoder.MediaFoundation, null, CancellationToken.None);

        Assert.Equal(5, calls); // disk full x2, then a clip that works, then access denied x2: never three the same in a row
        Assert.False(summary.StoppedAfterRepeatedFailure);
        Assert.Equal([ClipJobStatus.Failed, ClipJobStatus.Failed, ClipJobStatus.Done, ClipJobStatus.Failed, ClipJobStatus.Failed], summary.Results.Select(r => r.Status));
    }

    [Fact]
    public async Task The_output_folder_is_created_when_it_does_not_exist()
    {
        var queue = new ClipExportBatch(async (job, preferred, progress, ct) =>
        {
            await File.WriteAllTextAsync(job.OutputPath, "mp4", ct);
            return preferred;
        });
        Assert.False(Directory.Exists(Path.Combine(_dir, "out")));

        var summary = await queue.RunAsync([Job(1)], ClipEncoder.Amf, null, CancellationToken.None);

        Assert.Equal(1, summary.DoneCount);
        Assert.True(Directory.Exists(Path.Combine(_dir, "out")));
    }
}
