using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace SpTrackBall.Spikes.T04.Common;

public partial class SpikePlayerWindow : Window
{
    private readonly IVideoPlayerBackend _backend;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ClipExportResult>>>? _clipExporter;
    private readonly MovingOverlayControl _overlay;
    private readonly string? _autoReportPath;
    private readonly string? _screenshotTargetPath;
    private readonly bool _autoBenchmark;
    private readonly bool _only4K;
    private readonly bool _diagMode;
    private bool _isPlaying;
    private bool _isDraggingSlider;

    public SpikePlayerWindow(
        IVideoPlayerBackend backend,
        bool autoBenchmark = false,
        string? autoReportPath = null,
        string? screenshotTargetPath = null,
        Func<CancellationToken, Task<IReadOnlyList<ClipExportResult>>>? clipExporter = null,
        bool only4K = false,
        bool diagMode = false)
    {
        InitializeComponent();
        _backend = backend;
        _autoBenchmark = autoBenchmark;
        _autoReportPath = autoReportPath;
        _screenshotTargetPath = screenshotTargetPath;
        _clipExporter = clipExporter;
        _only4K = only4K;
        _diagMode = diagMode;

        HeaderTitle.Text = $"SPTRACKBALL T04 Spike — {backend.Name}";
        VideoHost.Content = backend.VideoElement;
        _overlay = new MovingOverlayControl();
        ViewportGrid.Children.Add(_overlay);

        _backend.FrameDisplayed += OnFrameDisplayed;
        Loaded += SpikePlayerWindow_Loaded;
        Closed += async (_, _) => await _backend.DisposeAsync();
    }

    private async void SpikePlayerWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_diagMode)
        {
            await RunDiagnosticsAndExitAsync();
        }
        else if (_autoBenchmark)
        {
            await RunAutomatedSuiteAndExitAsync();
        }
        else
        {
            string defaultClip = Path.Combine(BenchmarkHarness.GetFixturesDir(), "cfr-bframes.mp4");
            if (File.Exists(defaultClip))
            {
                await OpenFileAsync(defaultClip);
            }
        }
    }

    private void OnFrameDisplayed(int frame)
    {
        Dispatcher.BeginInvoke(() =>
        {
            int total = _backend.CurrentVideo?.FrameCount ?? 0;
            FrameCounterText.Text = $"Frame: {frame} / {total}";
            if (!_isDraggingSlider)
            {
                FrameSlider.Value = frame;
            }
            _overlay.UpdateForFrame(frame, total, _backend.Name);
        });
    }

    private async Task OpenFileAsync(string path)
    {
        StatusText.Text = $"Opening {Path.GetFileName(path)}...";
        VideoOpenInfo info = await _backend.OpenAsync(path);
        FrameSlider.Maximum = Math.Max(1, info.FrameCount - 1);
        FrameSlider.Value = 0;
        _overlay.UpdateForFrame(0, info.FrameCount, _backend.Name);
        StatusText.Text = string.Format(
            CultureInfo.InvariantCulture,
            "{0} ({1}x{2}, {3} frames, {4:0.##} fps, open {5:0.0} ms)",
            Path.GetFileName(path), info.Width, info.Height, info.FrameCount, info.NominalFps, info.OpenElapsedMs);
    }

    private async void BtnOpen_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Video Files|*.mp4;*.mkv;*.mov|All Files|*.*" };
        if (dlg.ShowDialog() == true)
        {
            await OpenFileAsync(dlg.FileName);
        }
    }

    private async void BtnPlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_isPlaying)
        {
            await _backend.PauseAsync();
            _isPlaying = false;
        }
        else
        {
            await _backend.PlayAsync();
            _isPlaying = true;
        }
    }

    private async void BtnStepBack_Click(object sender, RoutedEventArgs e)
    {
        _isPlaying = false;
        SeekResult r = await _backend.StepBackwardAsync();
        StatusText.Text = $"StepBack -> {r.ReportedFrame} ({r.ElapsedMs:0.0} ms)";
    }

    private async void BtnStepFwd_Click(object sender, RoutedEventArgs e)
    {
        _isPlaying = false;
        SeekResult r = await _backend.StepForwardAsync();
        StatusText.Text = $"StepFwd -> {r.ReportedFrame} ({r.ElapsedMs:0.0} ms)";
    }

    private async void SpeedCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (SpeedCombo.SelectedItem is ComboBoxItem item &&
            double.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double speed))
        {
            await _backend.SetSpeedAsync(speed);
        }
    }

    private async void BtnGoTo_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(GoToBox.Text, out int frame))
        {
            _isPlaying = false;
            SeekResult r = await _backend.GoToFrameAsync(frame);
            StatusText.Text = $"GoTo({frame}) -> {r.ReportedFrame} ({r.ElapsedMs:0.0} ms)";
        }
    }

    private async void FrameSlider_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = false;
        int frame = (int)Math.Round(FrameSlider.Value);
        await _backend.GoToFrameAsync(frame);
    }

    private void BtnScreenshot_Click(object sender, RoutedEventArgs e)
    {
        string outPath = Path.Combine(BenchmarkHarness.GetReportsDir(), $"{_backend.Name}-manual.png");
        BenchmarkHarness.SaveElementScreenshot(RootGrid, outPath);
        StatusText.Text = $"Saved screenshot: {outPath}";
    }

    private async void BtnRunBench_Click(object sender, RoutedEventArgs e)
    {
        await RunAutomatedSuiteAsync(CancellationToken.None);
    }

    private async Task RunDiagnosticsAndExitAsync()
    {
        string diagLog = Path.Combine(BenchmarkHarness.GetReportsDir(), $"{_backend.Name}-diag.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(diagLog)!);
        var lines = new List<string>();
        try
        {
            string f = Path.Combine(BenchmarkHarness.GetFixturesDir(), "cfr-long-gop.mp4");
            var info = await _backend.OpenAsync(f);
            lines.Add($"Opened {f}: {info.Width}x{info.Height}, frames={info.FrameCount}, openMs={info.OpenElapsedMs}");
            lines.Add($"Viewport: {ViewportGrid.ActualWidth}x{ViewportGrid.ActualHeight}");

            foreach (int target in new[] { 0, 10866, 5768, 6305, 13934, 1828, 12155, 13320 })
            {
                var r = await _backend.GoToFrameAsync(target);
                _overlay.UpdateForFrame(r.ReportedFrame, info.FrameCount, _backend.Name);
                await BenchmarkHarness.FlushRenderAsync(Dispatcher);

                string bufMsg = "no-buf";
                if (_backend.TryCopyCurrentFrameBgra(out byte[] bgra, out int w, out int h))
                {
                    var d = BarcodeDecoder.DebugDecodeBgra(bgra, w * 4, w, h);
                    bufMsg = $"buf(ok={d.ok},val={d.decoded},L={d.leftAnchor:0.0},R={d.rightAnchor:0.0},T={d.blackTop:0.0})";
                }

                ViewportGrid.UpdateLayout();
                var rtb = BenchmarkHarness.RenderElement(ViewportGrid);
                byte[] rtbPixels = new byte[rtb.PixelWidth * 4 * rtb.PixelHeight];
                rtb.CopyPixels(rtbPixels, rtb.PixelWidth * 4, 0);
                var dv = BarcodeDecoder.DebugDecodeBgra(rtbPixels, rtb.PixelWidth * 4, rtb.PixelWidth, rtb.PixelHeight);
                string visMsg = $"vis({rtb.PixelWidth}x{rtb.PixelHeight},ok={dv.ok},val={dv.decoded},L={dv.leftAnchor:0.0},R={dv.rightAnchor:0.0},T={dv.blackTop:0.0})";
                lines.Add($"Target {target}: seek={r.ElapsedMs}ms ({r.Note}) | {bufMsg} | {visMsg}");
            }
        }
        catch (Exception ex)
        {
            lines.Add(ex.ToString());
        }
        File.WriteAllLines(diagLog, lines);
        Application.Current.Shutdown(0);
    }

    private async Task RunAutomatedSuiteAndExitAsync()
    {
        try
        {
            await RunAutomatedSuiteAsync(CancellationToken.None);
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(
                Path.Combine(BenchmarkHarness.GetReportsDir(), $"{_backend.Name}-error.txt"),
                ex.ToString());
            Application.Current.Shutdown(1);
        }
    }

    private async Task<CandidateBenchmarkReport> RunAutomatedSuiteAsync(CancellationToken ct)
    {
        string reportsDir = BenchmarkHarness.GetReportsDir();
        Directory.CreateDirectory(reportsDir);
        string progressPath = Path.Combine(reportsDir, $"{_backend.Name}-progress.log");
        void LogProgress(string msg)
        {
            StatusText.Text = msg;
            File.AppendAllText(progressPath, $"[{DateTime.UtcNow:HH:mm:ss}] {msg}{Environment.NewLine}");
        }
        File.WriteAllText(progressPath, $"=== Benchmark {_backend.Name} started ==={Environment.NewLine}");

        string fixtures = BenchmarkHarness.GetFixturesDir();
        string[] fixtureFiles =
        {
            Path.Combine(fixtures, "cfr-long-gop.mp4"),
            Path.Combine(fixtures, "cfr-bframes.mp4"),
            Path.Combine(fixtures, "vfr.mp4")
        };

        var jumpResults = new List<JumpTestSummary>();
        var backResults = new List<BackwardStepSummary>();
        double? open10MinCfr = null;

        foreach (string f in fixtureFiles)
        {
            if (_only4K || !File.Exists(f)) continue;
            LogProgress($"Benchmarking 200 random jumps on {Path.GetFileName(f)}...");
            var j = await BenchmarkHarness.RunRandomJumpsAsync(_backend, ViewportGrid, _overlay, f, 200, 42, ct);
            jumpResults.Add(j);
            LogProgress($"  Jumps {Path.GetFileName(f)}: {j.ExactMatches}/{j.TotalJumps}, p50={j.P50LatencyMs}ms, p95={j.P95LatencyMs}ms");
            open10MinCfr ??= _backend.CurrentVideo?.OpenElapsedMs;

            LogProgress($"Benchmarking 100 backward steps on {Path.GetFileName(f)}...");
            var b = await BenchmarkHarness.RunBackwardStepsAsync(_backend, ViewportGrid, _overlay, f, 100, 1500, ct);
            backResults.Add(b);
            LogProgress($"  Backward {Path.GetFileName(f)}: {b.ExactMatches}/{b.TotalSteps}, p50={b.P50LatencyMs}ms, p95={b.P95LatencyMs}ms");
        }

        // Capture screenshot of actual WPF window showing 4K soccer clip + moving overlay (or fixture)
        string motClipsDir = Path.Combine(BenchmarkHarness.GetDataDir(), "soccertrack-v2", "mot", "clips");
        string[] clips4K =
        {
            Path.Combine(motClipsDir, "117093.mp4"),
            Path.Combine(motClipsDir, "132877.mp4")
        };

        var playback4K = new List<PlaybackMetricsSummary>();
        string? savedShot = null;

        foreach (string clip in clips4K)
        {
            if (!File.Exists(clip)) continue;
            foreach (double speed in new[] { 1.0, 2.0 })
            {
                LogProgress($"4K Playback {Path.GetFileName(clip)} @ {speed}x...");
                var pb = await BenchmarkHarness.RunPlayback4KAsync(_backend, ViewportGrid, _overlay, clip, speed, 8.0, ct);
                playback4K.Add(pb);
                LogProgress($"  4K {Path.GetFileName(clip)}@{speed}x: {pb.EffectiveFps:0.0}fps, CPU={pb.AvgCpuPercent}%, RAM={pb.AvgWorkingSetMb}MB, GPU3D={pb.AvgGpu3DPercent}%, GPUDec={pb.AvgGpuVideoDecodePercent}%");

                if (savedShot == null && _screenshotTargetPath != null)
                {
                    await _backend.GoToFrameAsync(150, ct);
                    _overlay.UpdateForFrame(150, _backend.CurrentVideo?.FrameCount ?? 5976, _backend.Name);
                    await BenchmarkHarness.FlushRenderAsync(Dispatcher);
                    BenchmarkHarness.SaveElementScreenshot(RootGrid, _screenshotTargetPath);
                    savedShot = _screenshotTargetPath;
                    LogProgress($"Saved screenshot: {savedShot}");
                }
            }
        }

        // Check 45-min video existence
        string longVideo = Path.Combine(BenchmarkHarness.GetDataDir(), "soccertrack-v2", "videos", "117093", "117093_panorama_1st_half.mp4");
        string open45MinStatus = File.Exists(longVideo)
            ? $"MEASURED: {(await _backend.OpenAsync(longVideo, ct)).OpenElapsedMs:0.0} ms"
            : "NOT RUN (missing 45-min file 117093_panorama_1st_half.mp4)";

        IReadOnlyList<ClipExportResult> exports = _clipExporter != null
            ? await _clipExporter(ct)
            : Array.Empty<ClipExportResult>();

        var report = new CandidateBenchmarkReport(
            _backend.Name,
            DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            open45MinStatus,
            open10MinCfr,
            _backend.HasAirspaceIssue,
            _backend.AirspaceNotes,
            jumpResults,
            backResults,
            playback4K,
            exports,
            savedShot);

        string reportPath = _autoReportPath
            ?? Path.Combine(BenchmarkHarness.GetReportsDir(), $"{_backend.Name}-results.json");
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        var jsonOpts = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, jsonOpts));
        LogProgress($"Benchmark finished. Report saved to {reportPath}");
        return report;
    }
}
