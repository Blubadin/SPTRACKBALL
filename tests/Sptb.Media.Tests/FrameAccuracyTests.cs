using System.Diagnostics;
using System.Globalization;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Media.Tests;

/// <summary>
/// Capsule T05m acceptance 2: 200 random seeks (seed 42) and 100 single-frame steps backwards from 10 random starts
/// that cross a GOP boundary, checked against the frame-number barcode read from the delivered BGRA pixels.
/// </summary>
[Collection("Video")]
public sealed class FrameAccuracyTests(ITestOutputHelper output)
{
    private const string LongGop = "fixtures-video/cfr-long-gop.mp4";
    private const string BFrames = "fixtures-video/cfr-bframes.mp4";
    private const string EditList = "fixtures-video/edit-list.mp4";
    private const string Vfr = "fixtures-video/vfr.mp4";
    private const string FourK = "fixtures-video/cfr-4k-60s.mp4";
    private const string OpenGop = "fixtures-video/open-gop.mp4";

    /// <summary>Barcode on frame 0 of edit-list.mp4 (scripts/make-frame-fixtures.ps1, $EditListBarcodeOffset).</summary>
    internal const int EditListOffset = 112;

    [MediaFact(LongGop)]
    public Task Random_seeks_long_gop() => RandomSeeks(LongGop, 0);

    [MediaFact(BFrames)]
    public Task Random_seeks_bframes() => RandomSeeks(BFrames, 0);

    [MediaFact(EditList)]
    public Task Random_seeks_edit_list() => RandomSeeks(EditList, EditListOffset);

    [MediaFact(Vfr)]
    public Task Random_seeks_vfr() => RandomSeeks(Vfr, 0);

    [MediaFact(FourK)]
    public Task Random_seeks_4k() => RandomSeeks(FourK, 0);

    [MediaFact(OpenGop)]
    public Task Random_seeks_open_gop() => RandomSeeks(OpenGop, 0);

    [MediaFact(OpenGop)]
    public Task Backward_steps_open_gop() => BackwardSteps(OpenGop, 0);

    [MediaFact(LongGop)]
    public Task Backward_steps_long_gop() => BackwardSteps(LongGop, 0);

    [MediaFact(BFrames)]
    public Task Backward_steps_bframes() => BackwardSteps(BFrames, 0);

    [MediaFact(EditList)]
    public Task Backward_steps_edit_list() => BackwardSteps(EditList, EditListOffset);

    private async Task RandomSeeks(string fixture, int offset)
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Path.Combine(TestPaths.DataDir, fixture), null, CancellationToken.None);
        var rng = new Random(42);
        var latencies = new List<double>();
        var misses = new List<string>();
        for (var i = 0; i < 200; i++)
        {
            var target = rng.NextInt64(0, info.FrameCount);
            var sw = Stopwatch.StartNew();
            var shown = await h.SeekAsync(target);
            latencies.Add(sw.Elapsed.TotalMilliseconds);
            if (shown.FrameIndex != target || shown.Barcode != target + offset || h.Player.CurrentFrame != target)
            {
                misses.Add(string.Create(CultureInfo.InvariantCulture, $"target {target}: index {shown.FrameIndex}, barcode {shown.Barcode}"));
            }
        }

        latencies.Sort();
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{fixture}: random seeks exact {200 - misses.Count}/200, p50 {latencies[99]:0.0} ms, p95 {latencies[189]:0.0} ms, max {latencies[^1]:0.0} ms"));
        Assert.True(misses.Count == 0, string.Join("; ", misses.Take(10)));
    }

    private async Task BackwardSteps(string fixture, int offset)
    {
        using var h = new PlayerHarness();
        var info = await h.Player.OpenAsync(Path.Combine(TestPaths.DataDir, fixture), null, CancellationToken.None);
        var keyframes = h.Player.KeyframeFrames().Where(k => k >= 100 && k + 99 < info.FrameCount).ToArray();
        Assert.NotEmpty(keyframes);
        var rng = new Random(7);
        var exact = 0;
        var misses = new List<string>();
        var latencies = new List<double>();
        for (var run = 0; run < 10; run++)
        {
            // Start just after a keyframe so the 100 steps back always cross that GOP boundary.
            var keyframe = keyframes[rng.Next(keyframes.Length)];
            var start = keyframe + rng.Next(0, 99);
            Assert.True(start - 100 >= 0);
            await h.SeekAsync(start);
            for (var step = 1; step <= 100; step++)
            {
                var sw = Stopwatch.StartNew();
                var shown = await h.StepAsync(-1);
                latencies.Add(sw.Elapsed.TotalMilliseconds);
                var expected = start - step;
                if (shown.FrameIndex == expected && shown.Barcode == expected + offset && h.Player.CurrentFrame == expected)
                {
                    exact++;
                }
                else
                {
                    misses.Add(string.Create(CultureInfo.InvariantCulture, $"start {start} step {step}: index {shown.FrameIndex}, barcode {shown.Barcode}"));
                }
            }

            Assert.True(start - 100 < keyframe, "the run must cross a keyframe");
        }

        latencies.Sort();
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{fixture}: backward steps exact {exact}/1000 (10 starts x 100), p50 {latencies[499]:0.0} ms, p95 {latencies[949]:0.0} ms, max {latencies[^1]:0.0} ms"));
        Assert.True(misses.Count == 0, string.Join("; ", misses.Take(10)));
    }
}
