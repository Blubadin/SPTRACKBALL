using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SpTrackBall.Spikes.T04.Common;

public static class BenchmarkHarness
{
    public static string GetDataDir()
    {
        string? env = Environment.GetEnvironmentVariable("SPTB_DATA_DIR");
        return string.IsNullOrWhiteSpace(env) ? @"C:\SPTRACKBALL\data" : env;
    }

    public static string GetFixturesDir() => Path.Combine(GetDataDir(), "fixtures-video");
    public static string GetReportsDir() => Path.Combine(GetDataDir(), "reports", "T04");

    public static async Task<JumpTestSummary> RunRandomJumpsAsync(
        IVideoPlayerBackend backend,
        FrameworkElement viewportGrid,
        MovingOverlayControl overlay,
        string filePath,
        int jumpCount = 200,
        int seed = 42,
        CancellationToken ct = default)
    {
        VideoOpenInfo info = await backend.OpenAsync(filePath, ct);
        await backend.PauseAsync();

        int maxFrame = Math.Max(1, info.FrameCount - 1);
        var rng = new Random(seed);
        var latencies = new List<double>(jumpCount);
        var failures = new List<JumpSample>();
        int exactMatches = 0;
        int decodeFailures = 0;

        for (int i = 0; i < jumpCount; i++)
        {
            int target = rng.Next(0, maxFrame + 1);
            var sw = Stopwatch.StartNew();
            SeekResult seek = await backend.GoToFrameAsync(target, ct);
            overlay.UpdateForFrame(seek.ReportedFrame, info.FrameCount, backend.Name);
            await FlushRenderAsync(viewportGrid.Dispatcher);
            sw.Stop();

            int? decoded = await TryReadDisplayedBarcodeAsync(backend, viewportGrid);
            bool matched = decoded.HasValue && decoded.Value == target;
            if (matched)
            {
                exactMatches++;
            }
            else
            {
                if (!decoded.HasValue) decodeFailures++;
                failures.Add(new JumpSample(i, target, seek.ReportedFrame, decoded, sw.Elapsed.TotalMilliseconds, false));
            }

            latencies.Add(sw.Elapsed.TotalMilliseconds);
        }

        (double p50, double p95, double max) = ComputePercentiles(latencies);
        return new JumpTestSummary(
            Path.GetFileName(filePath),
            filePath,
            jumpCount,
            exactMatches,
            decodeFailures,
            p50,
            p95,
            max,
            failures.Take(20).ToList());
    }

    public static async Task<BackwardStepSummary> RunBackwardStepsAsync(
        IVideoPlayerBackend backend,
        FrameworkElement viewportGrid,
        MovingOverlayControl overlay,
        string filePath,
        int steps = 100,
        int startFrame = 1500,
        CancellationToken ct = default)
    {
        VideoOpenInfo info = await backend.OpenAsync(filePath, ct);
        await backend.PauseAsync();

        int clampedStart = Math.Min(startFrame, Math.Max(steps + 10, info.FrameCount - 1));
        await backend.GoToFrameAsync(clampedStart, ct);
        overlay.UpdateForFrame(clampedStart, info.FrameCount, backend.Name);
        await FlushRenderAsync(viewportGrid.Dispatcher);

        var latencies = new List<double>(steps);
        var failures = new List<JumpSample>();
        int exactMatches = 0;

        for (int i = 0; i < steps; i++)
        {
            int expected = clampedStart - 1 - i;
            var sw = Stopwatch.StartNew();
            SeekResult seek = await backend.StepBackwardAsync(ct);
            overlay.UpdateForFrame(seek.ReportedFrame, info.FrameCount, backend.Name);
            await FlushRenderAsync(viewportGrid.Dispatcher);
            sw.Stop();

            int? decoded = await TryReadDisplayedBarcodeAsync(backend, viewportGrid);
            bool matched = decoded.HasValue && decoded.Value == expected;
            if (matched)
            {
                exactMatches++;
            }
            else
            {
                failures.Add(new JumpSample(i, expected, seek.ReportedFrame, decoded, sw.Elapsed.TotalMilliseconds, false));
            }

            latencies.Add(sw.Elapsed.TotalMilliseconds);
        }

        (double p50, double p95, double _) = ComputePercentiles(latencies);
        return new BackwardStepSummary(
            Path.GetFileName(filePath),
            clampedStart,
            steps,
            exactMatches,
            p50,
            p95,
            failures.Take(20).ToList());
    }

    public static async Task<PlaybackMetricsSummary> RunPlayback4KAsync(
        IVideoPlayerBackend backend,
        FrameworkElement viewportGrid,
        MovingOverlayControl overlay,
        string filePath,
        double speed,
        double durationSeconds = 8.0,
        CancellationToken ct = default)
    {
        VideoOpenInfo info = await backend.OpenAsync(filePath, ct);
        await backend.GoToFrameAsync(0, ct);
        await backend.SetSpeedAsync(speed);

        int framesRendered = 0;
        void OnFrame(int f)
        {
            Interlocked.Increment(ref framesRendered);
        }

        backend.FrameDisplayed += OnFrame;

        int uiStalls = 0;
        long lastRenderTicks = Stopwatch.GetTimestamp();
        void OnCompositionRender(object? s, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            double dtMs = (now - lastRenderTicks) * 1000.0 / Stopwatch.Frequency;
            if (dtMs > 50.0)
            {
                uiStalls++;
            }
            lastRenderTicks = now;
        }

        CompositionTarget.Rendering += OnCompositionRender;
        using var sampler = new ProcessMetricsSampler();
        int overlaySamples = 0;
        int overlayVisible = 0;
        string gpuMethod = "NOT RUN";

        using var gpuCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var gpuTask = Task.Run(async () =>
        {
            while (!gpuCts.IsCancellationRequested)
            {
                var (_, _, m) = await sampler.SampleGpuOnceAsync(gpuCts.Token);
                gpuMethod = m;
                try { await Task.Delay(750, gpuCts.Token); } catch { break; }
            }
        }, gpuCts.Token);

        try
        {
            await backend.PlayAsync();
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < durationSeconds && !ct.IsCancellationRequested)
            {
                sampler.SampleCpuAndMemory();
                overlay.UpdateForFrame(backend.CurrentDisplayedFrame, info.FrameCount, backend.Name);
                await FlushRenderAsync(viewportGrid.Dispatcher);

                if (overlaySamples < 10 && sw.Elapsed.TotalSeconds >= (overlaySamples + 0.5) * (durationSeconds / 10.0))
                {
                    overlaySamples++;
                    viewportGrid.UpdateLayout();
                    var rtb = RenderElement(viewportGrid);
                    if (MovingOverlayControl.IsOverlayVisibleInRender(rtb))
                    {
                        overlayVisible++;
                    }
                }

                await Task.Delay(120, ct);
            }

            await backend.PauseAsync();
            sw.Stop();
            double elapsed = sw.Elapsed.TotalSeconds;

            var summary = sampler.Summarize();
            return new PlaybackMetricsSummary(
                Path.GetFileName(filePath),
                speed,
                elapsed,
                framesRendered,
                elapsed > 0 ? framesRendered / elapsed : 0,
                Math.Round(summary.avgCpu, 2),
                Math.Round(summary.peakCpu, 2),
                Math.Round(summary.avgWsMb, 1),
                Math.Round(summary.peakWsMb, 1),
                Math.Round(summary.avgPrivMb, 1),
                Math.Round(summary.avgGpu3D, 2),
                Math.Round(summary.avgGpuDec, 2),
                Math.Round(summary.peakGpu, 2),
                gpuMethod,
                overlaySamples,
                overlayVisible,
                uiStalls,
                backend.HasAirspaceIssue || overlayVisible < overlaySamples);
        }
        finally
        {
            gpuCts.Cancel();
            backend.FrameDisplayed -= OnFrame;
            CompositionTarget.Rendering -= OnCompositionRender;
            try { await gpuTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
    }

    public static async Task FlushRenderAsync(Dispatcher dispatcher)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRender(object? s, EventArgs e)
        {
            CompositionTarget.Rendering -= OnRender;
            tcs.TrySetResult(true);
        }

        await dispatcher.InvokeAsync(() =>
        {
            CompositionTarget.Rendering += OnRender;
        }, DispatcherPriority.Render);

        await Task.WhenAny(tcs.Task, Task.Delay(50));
        await dispatcher.InvokeAsync(() =>
        {
            CompositionTarget.Rendering -= OnRender;
        }, DispatcherPriority.ContextIdle);
    }

    public static async Task<int?> TryReadDisplayedBarcodeAsync(IVideoPlayerBackend backend, FrameworkElement viewportGrid)
    {
        viewportGrid.UpdateLayout();
        var rtb = RenderElement(viewportGrid);
        bool visualOk = BarcodeDecoder.TryDecodeFromBitmapSource(rtb, out int decodedVisual);

        if (backend.TryCopyCurrentFrameBgra(out byte[] bgra, out int w, out int h))
        {
            bool bufOk = BarcodeDecoder.TryDecodeFromBgra(bgra, w * 4, w, h, out int decodedFromBuffer);
            if (visualOk && bufOk && decodedVisual == decodedFromBuffer)
            {
                return decodedVisual;
            }
            // Retry one more CompositionTarget.Rendering cycle asynchronously if WPF MIL hadn't flushed WriteableBitmap dirty rect yet
            if (bufOk && (!visualOk || decodedVisual != decodedFromBuffer))
            {
                await FlushRenderAsync(viewportGrid.Dispatcher);
                viewportGrid.UpdateLayout();
                rtb = RenderElement(viewportGrid);
                visualOk = BarcodeDecoder.TryDecodeFromBitmapSource(rtb, out decodedVisual);
                if (visualOk && decodedVisual == decodedFromBuffer)
                {
                    return decodedVisual;
                }
                string diagPath = Path.Combine(GetReportsDir(), $"{backend.Name}-mismatch.log");
                File.AppendAllText(diagPath,
                    $"bufOk={bufOk},bufVal={decodedFromBuffer},visOk={visualOk},visVal={decodedVisual}{Environment.NewLine}");
                return null;
            }
            if (visualOk && !bufOk) return decodedVisual;
            return null;
        }

        return visualOk ? decodedVisual : null;
    }

    public static RenderTargetBitmap RenderElement(FrameworkElement element)
    {
        int w = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        int h = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return rtb;
    }

    public static void SaveElementScreenshot(FrameworkElement element, string outputPath)
    {
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var rtb = RenderElement(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(outputPath);
        encoder.Save(fs);
    }

    public static (double p50, double p95, double max) ComputePercentiles(List<double> samples)
    {
        if (samples.Count == 0) return (0, 0, 0);
        var sorted = samples.OrderBy(x => x).ToList();
        double p50 = sorted[(int)Math.Floor((sorted.Count - 1) * 0.50)];
        double p95 = sorted[(int)Math.Floor((sorted.Count - 1) * 0.95)];
        return (Math.Round(p50, 2), Math.Round(p95, 2), Math.Round(sorted[^1], 2));
    }
}
