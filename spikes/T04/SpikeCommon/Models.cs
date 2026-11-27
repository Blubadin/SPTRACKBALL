using System.Windows;

namespace SpTrackBall.Spikes.T04.Common;

public sealed record VideoOpenInfo(
    string FilePath,
    int Width,
    int Height,
    int FrameCount,
    double NominalFps,
    bool IsVfr,
    double OpenElapsedMs,
    string DecoderInfo);

public sealed record SeekResult(
    int RequestedFrame,
    int ReportedFrame,
    double ElapsedMs,
    string Note = "");

public sealed record JumpTestSummary(
    string FileName,
    string FilePath,
    int TotalJumps,
    int ExactMatches,
    int DecodedFailures,
    double P50LatencyMs,
    double P95LatencyMs,
    double MaxLatencyMs,
    IReadOnlyList<JumpSample> Failures);

public sealed record JumpSample(
    int StepIndex,
    int RequestedFrame,
    int ReportedFrame,
    int? DecodedBarcode,
    double LatencyMs,
    bool Matched);

public sealed record BackwardStepSummary(
    string FileName,
    int StartFrame,
    int TotalSteps,
    int ExactMatches,
    double P50LatencyMs,
    double P95LatencyMs,
    IReadOnlyList<JumpSample> Failures);

public sealed record PlaybackMetricsSummary(
    string FileName,
    double Speed,
    double DurationSeconds,
    int FramesRendered,
    double EffectiveFps,
    double AvgCpuPercent,
    double PeakCpuPercent,
    double AvgWorkingSetMb,
    double PeakWorkingSetMb,
    double AvgPrivateMb,
    double AvgGpu3DPercent,
    double AvgGpuVideoDecodePercent,
    double PeakGpuPercent,
    string GpuMethod,
    int OverlayCheckSamples,
    int OverlayVisibleSamples,
    int UiRenderStallsOver50Ms,
    bool OverlayFlickerDetected);

public sealed record ClipExportResult(
    string EncoderName,
    bool Supported,
    bool Succeeded,
    int RequestedStartFrame,
    int RequestedEndFrame,
    int? OutputFrameCount,
    int? FirstFrameBarcode,
    int? LastFrameBarcode,
    double ElapsedMs,
    string OutputPath,
    string Error);

public sealed record CandidateBenchmarkReport(
    string CandidateName,
    string TimestampUtc,
    string Open45MinStatus,
    double? OpenMs10MinCfr,
    bool HasAirspaceIssue,
    string AirspaceNotes,
    IReadOnlyList<JumpTestSummary> JumpTests,
    IReadOnlyList<BackwardStepSummary> BackwardSteps,
    IReadOnlyList<PlaybackMetricsSummary> Playback4K,
    IReadOnlyList<ClipExportResult> ClipExports,
    string? ScreenshotPath);

public interface IVideoPlayerBackend : IAsyncDisposable
{
    string Name { get; }
    bool HasAirspaceIssue { get; }
    string AirspaceNotes { get; }
    UIElement VideoElement { get; }
    int CurrentDisplayedFrame { get; }
    VideoOpenInfo? CurrentVideo { get; }

    event Action<int>? FrameDisplayed;

    Task<VideoOpenInfo> OpenAsync(string path, CancellationToken ct = default);
    Task PlayAsync();
    Task PauseAsync();
    Task SetSpeedAsync(double speed);
    Task<SeekResult> GoToFrameAsync(int frameIndex, CancellationToken ct = default);
    Task<SeekResult> StepForwardAsync(CancellationToken ct = default);
    Task<SeekResult> StepBackwardAsync(CancellationToken ct = default);

    /// <summary>
    /// Captures the currently displayed raw video frame as BGRA32 if available,
    /// otherwise returns null and caller falls back to RenderTargetBitmap.
    /// </summary>
    bool TryCopyCurrentFrameBgra(out byte[] bgra, out int width, out int height);
}
