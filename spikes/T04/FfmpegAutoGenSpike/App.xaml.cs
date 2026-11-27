using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using SpTrackBall.Spikes.T04.Common;

namespace SpTrackBall.Spikes.T04.Ffmpeg;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--probe-45min", StringComparer.OrdinalIgnoreCase))
        {
            FfmpegLoader.EnsureInitialized();
            await Run45MinProbeAsync();
            Shutdown(0);
            return;
        }

        bool autoBench = e.Args.Contains("--benchmark", StringComparer.OrdinalIgnoreCase);
        bool useHwDecode = e.Args.Contains("--hw", StringComparer.OrdinalIgnoreCase);
        bool only4K = e.Args.Contains("--4k-only", StringComparer.OrdinalIgnoreCase);
        bool diagMode = e.Args.Contains("--diag", StringComparer.OrdinalIgnoreCase);
        string? reportPath = null;
        string? screenshotPath = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i].Equals("--report", StringComparison.OrdinalIgnoreCase))
            {
                reportPath = e.Args[i + 1];
            }
            else if (e.Args[i].Equals("--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                screenshotPath = e.Args[i + 1];
            }
        }

        if (autoBench && screenshotPath == null && !only4K)
        {
            screenshotPath = Path.Combine(BenchmarkHarness.GetReportsDir(), "overlay-screenshot.png");
        }

        FfmpegLoader.EnsureInitialized();
        var backend = new FfmpegPlayerBackend(useHwDecode);
        var win = new SpikePlayerWindow(
            backend,
            autoBench,
            reportPath,
            screenshotPath,
            only4K ? null : ct => Task.Run(() => FfmpegClipExporter.RunAllEncoderClipTests(ct), ct),
            only4K,
            diagMode);
        MainWindow = win;
        win.Show();
    }

    private static async Task Run45MinProbeAsync()
    {
        string path45 = Path.Combine(
            BenchmarkHarness.GetDataDir(),
            "soccertrack-v2", "videos", "117093", "117093_panorama_1st_half.mp4");
        string outJson = Path.Combine(BenchmarkHarness.GetReportsDir(), "FFmpegAutoGen_45min-results.json");

        await using var backend = new FfmpegPlayerBackend(false);
        var info = await backend.OpenAsync(path45);
        var rng = new Random(42);
        var seekLatencies = new List<double>();
        for (int i = 0; i < 20; i++)
        {
            int target = rng.Next(0, info.FrameCount);
            var r = await backend.GoToFrameAsync(target);
            seekLatencies.Add(r.ElapsedMs);
        }
        (double p50, double p95, double max) = BenchmarkHarness.ComputePercentiles(seekLatencies);

        // Measure 10 consecutive backward steps on 45-min 4K video
        var backLatencies = new List<double>();
        await backend.GoToFrameAsync(1500);
        for (int i = 0; i < 10; i++)
        {
            var r = await backend.StepBackwardAsync();
            backLatencies.Add(r.ElapsedMs);
        }
        (double bp50, double bp95, double bmax) = BenchmarkHarness.ComputePercentiles(backLatencies);

        var payload = new
        {
            File = path45,
            info.Width,
            info.Height,
            info.FrameCount,
            info.NominalFps,
            info.IsVfr,
            OpenElapsedMs = info.OpenElapsedMs,
            RandomSeek20 = new { P50Ms = p50, P95Ms = p95, MaxMs = max },
            BackwardStep10 = new { P50Ms = bp50, P95Ms = bp95, MaxMs = bmax }
        };
        File.WriteAllText(outJson, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }
}
