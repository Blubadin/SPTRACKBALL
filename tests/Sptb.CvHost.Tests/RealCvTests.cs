using System.Globalization;
using System.Text.Json;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;

namespace Sptb.CvHost.Tests;

internal static class RealCvSettings
{
    public const string OptIn = "SPTB_CVHOST_REAL_TESTS";

    public static string Python => Environment.GetEnvironmentVariable("SPTB_CVHOST_REAL_PYTHON") ?? @"C:\SPTRACKBALL_WT\t03\cv\.venv\Scripts\python.exe";

    public static string PythonPath => Environment.GetEnvironmentVariable("SPTB_CVHOST_REAL_PYTHONPATH") ?? @"C:\SPTRACKBALL\cv\src";

    public static string Clip => Path.Combine(
        Environment.GetEnvironmentVariable("SPTB_DATA_DIR") ?? @"C:\SPTRACKBALL\data", "fixtures-cv", "t13-crop-132877-60f.mp4");

    /// <summary>Null when the real-CV test may run, else why not.</summary>
    public static string? SkipReason()
    {
        if (Environment.GetEnvironmentVariable(OptIn) != "1") return $"opt-in: set {OptIn}=1 (runs the real CV on CPU on a 60-frame clip)";
        if (!File.Exists(Python)) return $"python not found: {Python}";
        if (!File.Exists(Clip)) return $"clip not found: {Clip}";
        return null;
    }
}

/// <summary>A fact for the real CV; reported as Skipped with the reason (never as passed) unless <c>SPTB_CVHOST_REAL_TESTS=1</c>.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class RealCvFactAttribute : FactAttribute
{
    public RealCvFactAttribute()
    {
        if (RealCvSettings.SkipReason() is { } reason) Skip = reason;
    }
}

/// <summary>T15 acceptance 4: the real CV on the 60-frame clip (CPU), then the import into a real project.</summary>
public sealed class RealCvTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    // Same settings as cv/tests/test_cli_run.py BASE_CONFIG (yolox-s, 1x2 tiles, ByteTrack) for the 1280x384 clip.
    private const string Config = """
        {
          "contract": "cv-io-v1",
          "detector": {"model": "yolox-s", "strategy": "tiled", "tiles": {"rows": 1, "cols": 2}, "min_score": 0.1, "batch": "auto", "detect_stride": 1},
          "tracker": {"name": "bytetrack", "op_threshold": 0.6, "low_conf_threshold": 0.3, "lost_buffer": 30, "min_consec": 2},
          "pitch_polygon": [[0, 120], [1280, 120], [1280, 384], [0, 384]],
          "team": {"enabled": false, "references": null},
          "frames": {"start": 0, "end": null},
          "checkpoint_every": 10
        }
        """;

    /// <summary>What the APP knows about the clip (its own hash, frame index and decode check), independent of what the CV will report.</summary>
    private static async Task<VerifiedVideo> VerifyLikeTheAppAsync(string path, string cacheDir)
    {
        using var player = new FfmpegVideoPlayer(new FfmpegPlayerOptions { IndexCacheDirectory = cacheDir, FrameCacheBytes = 32L * 1024 * 1024, ReuseVideoIdForUnchangedFile = false });
        var info = await player.OpenAsync(path, null, CancellationToken.None);
        var hashed = await player.VerifyVideoIdAsync(CancellationToken.None);
        Assert.Equal(info.VideoId, hashed);
        var decoded = await player.VerifyDecodedFrameCountAsync(null, CancellationToken.None);
        Assert.Equal(info.FrameCount, decoded);
        return TestVerified.Create(VideoId.Parse(info.VideoId), info.Width, info.Height, info.FrameCount, info.PtsSha256, decoded);
    }

    [RealCvFact]
    public async Task The_real_cv_runs_on_the_clip_and_its_result_is_imported_with_real_tracks_and_points()
    {
        var video = await VerifyLikeTheAppAsync(RealCvSettings.Clip, Path.Combine(_temp.Path, "index-cache"));
        Assert.Equal(60, video.IndexFrameCount);

        using var store = ProjectStore.Create(Path.Combine(_temp.Path, "project.sptb"));
        store.BindVideo(video, RealCvSettings.Clip, "test");
        var projectId = store.GetProjectInfo().Id;

        var request = new CvRunRequest
        {
            VideoPath = RealCvSettings.Clip,
            ConfigJson = Config,
            Layout = CvRunLayout.For(projectId, Guid.NewGuid(), _temp.Path),
            Device = CvDevice.Cpu,
            ExtraEnvironment = new Dictionary<string, string> { ["PYTHONPATH"] = RealCvSettings.PythonPath },
        };
        var log = new EventLog();
        var mapping = new CvTeamMapping(Known.Unknown<Guid>(UnknownReason.NotTagged), Known.Unknown<Guid>(UnknownReason.NotTagged));
        var pipeline = await CvPipeline.RunAndImportAsync(
            request, store, video, mapping, "test", new CvHostOptions { PythonPath = RealCvSettings.Python }, log);

        var run = pipeline.Run;
        Assert.True(run.Kind == CvRunOutcomeKind.Completed, $"{run.Kind} {run.FailureCode} {run.Message}\n{(File.Exists(run.StderrLogPath) ? File.ReadAllText(run.StderrLogPath) : "(no stderr log)")}");
        Assert.Equal(60, run.FramesDone);
        Assert.Equal("cpu", run.Started!.Device);
        Assert.Equal(60, run.Started.TotalFrames);
        Assert.Equal(0, run.ProtocolErrorCount);
        Assert.Contains(log.Events, e => e is CvProgress { Stage: "hash" });
        Assert.Contains(log.Events, e => e is CvProgress { Stage: "detect" });
        Assert.IsType<CvCompleted>(log.Events[^1]);

        // the CV's own idea of the video equals what the app computed (that is what makes the import legal)
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(run.OutDir, "manifest.json")));
        Assert.Equal(video.PtsSha256, manifest.RootElement.GetProperty("video").GetProperty("pts_sha256").GetString());
        Assert.Equal(video.Id.Hex, manifest.RootElement.GetProperty("video").GetProperty("video_id").GetString());

        var import = pipeline.Import;
        Assert.True(import.Status == CvImportStatus.Imported, $"{import.Status} {import.ErrorCode} {import.Message}");
        var tracks = store.ListTracks(video.Id);
        Assert.NotEmpty(tracks);
        Assert.Equal(import.Result!.TracksAdded, tracks.Count);
        var points = tracks.Sum(t => (long)store.ListTrackPoints(t.Id).Count);
        Assert.True(points > 0, "the imported tracks have no points");
        Assert.Equal(import.Result.PointsAdded, points);
        Assert.Single(store.ListCvRuns(video.Id));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"REAL CV: {tracks.Count} tracks, {points} track points, {log.Events.Count} events, stderr {new FileInfo(run.StderrLogPath).Length} bytes"));
    }

    [RealCvFact]
    public async Task The_real_cv_can_be_cancelled_imported_resumed_and_imported_again()
    {
        var video = await VerifyLikeTheAppAsync(RealCvSettings.Clip, Path.Combine(_temp.Path, "index-cache"));
        using var store = ProjectStore.Create(Path.Combine(_temp.Path, "project.sptb"));
        store.BindVideo(video, RealCvSettings.Clip, "test");
        var mapping = new CvTeamMapping(Known.Unknown<Guid>(UnknownReason.NotTagged), Known.Unknown<Guid>(UnknownReason.NotTagged));
        var layout = CvRunLayout.For(store.GetProjectInfo().Id, Guid.NewGuid(), _temp.Path);
        var options = new CvHostOptions { PythonPath = RealCvSettings.Python };
        CvRunRequest Request(bool resume) => new()
        {
            VideoPath = RealCvSettings.Clip,
            ConfigJson = Config,
            Layout = layout,
            Device = CvDevice.Cpu,
            Resume = resume,
            ExtraEnvironment = new Dictionary<string, string> { ["PYTHONPATH"] = RealCvSettings.PythonPath },
        };

        // 1. cancel part-way through (a `cancel` line on the real CV's stdin)
        var firstLog = new EventLog();
        await using var first = CvRunner.Start(Request(resume: false), options, firstLog);
        await firstLog.WaitForAsync<CvProgress>(p => p.Stage == "detect" && p.Frame >= 15, seconds: 300);
        first.Cancel();
        var cancelled = await first.Completion;
        Assert.True(cancelled.Kind == CvRunOutcomeKind.Cancelled, $"{cancelled.Kind} {cancelled.FailureCode} {cancelled.Message}");
        Assert.Equal(2, cancelled.ExitCode);
        Assert.InRange(cancelled.FramesDone!.Value, 1, 59);
        Assert.True(cancelled.Resumable);

        // 2. the cancelled run is importable for the frames done only
        var partial = await CvImporter.ImportAsync(store, video, cancelled, mapping, "test");
        Assert.True(partial.Status == CvImportStatus.Imported, $"{partial.Status} {partial.ErrorCode} {partial.Message}");
        Assert.Equal(CvRunStatus.Cancelled, partial.Result!.Status);

        // 3. resume in the same run folder, then import the completed run over it
        var resumed = await CvPipeline.RunAndImportAsync(Request(resume: true), store, video, mapping, "test", options);
        Assert.True(resumed.Run.Kind == CvRunOutcomeKind.Completed, $"{resumed.Run.Kind} {resumed.Run.FailureCode} {resumed.Run.Message}");
        Assert.Equal(60, resumed.Run.FramesDone);
        Assert.True(resumed.Run.Started!.ResumeFrom > 0, "the resumed process must continue after the cancelled frames");
        Assert.True(resumed.Import.Status == CvImportStatus.Imported, $"{resumed.Import.Status} {resumed.Import.ErrorCode} {resumed.Import.Message}");
        Assert.Equal(CvRunStatus.Completed, resumed.Import.Result!.Status);
        Assert.NotEmpty(store.ListTracks(video.Id));
        Assert.Equal(2, store.ListCvRuns(video.Id).Count);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"REAL CV resume: cancelled at {cancelled.FramesDone} frames, resumed from {resumed.Run.Started.ResumeFrom}, {store.ListTracks(video.Id).Count} tracks"));
    }
}
