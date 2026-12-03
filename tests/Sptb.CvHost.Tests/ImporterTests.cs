using System.Text.Json;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;

namespace Sptb.CvHost.Tests;

/// <summary>T15 item 7: the import after a run, and the ST-* codes that go back to the UI.</summary>
public sealed class ImporterTests : IDisposable
{
    private const string Sha = "ababababababababababababababababababababababababababababababab";
    private static readonly string VideoHex = new('c', 64);
    private static readonly string PtsHex = new('1', 64);
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private static VerifiedVideo Video(long? decoded = 60) => TestVerified.Create(VideoId.Parse(VideoHex), 1280, 384, 60, PtsHex, decoded);

    private static readonly CvTeamMapping NoTeams = new(Known.Unknown<Guid>(UnknownReason.NotTagged), Known.Unknown<Guid>(UnknownReason.NotTagged));

    private ProjectStore NewProject()
    {
        var store = ProjectStore.Create(Path.Combine(_temp.Path, "project.sptb"));
        store.BindVideo(Video(), @"C:\video\match.mp4", "test");
        return store;
    }

    private string WriteManifest(string status, long framesEnd = 59, string? videoId = null)
    {
        var outDir = Path.Combine(_temp.Path, "out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "manifest.json"), JsonSerializer.Serialize(new
        {
            contract = "cv-io-v1",
            status,
            video = new { video_id = videoId ?? VideoHex, width = 1280, height = 384, index_frame_count = 60, decoded_frame_count = 60, pts_sha256 = PtsHex },
            frames_done = new { start = 0, end = framesEnd },
            parts = new { detections = Array.Empty<string>(), tracks = Array.Empty<string>(), teams = Array.Empty<string>(), ball = Array.Empty<string>() },
        }));
        return outDir;
    }

    private CvRunResult Result(CvRunOutcomeKind kind, string outDir) => new() { Kind = kind, OutDir = outDir, StderrLogPath = Path.Combine(_temp.Path, "stderr.log") };

    [Theory]
    [InlineData(CvRunOutcomeKind.Failed)]
    [InlineData(CvRunOutcomeKind.UsageError)]
    [InlineData(CvRunOutcomeKind.Stalled)]
    [InlineData(CvRunOutcomeKind.CancelTimedOut)]
    [InlineData(CvRunOutcomeKind.Crashed)]
    public async Task A_run_that_did_not_complete_or_cancel_is_not_imported_and_storage_is_not_called(CvRunOutcomeKind kind)
    {
        var called = false;
        var outcome = await CvImporter.ImportAsync(
            (_, _, _, _, _) =>
            {
                called = true;
                throw new InvalidOperationException("must not be called");
            },
            Video(),
            Result(kind, WriteManifest("completed")),
            NoTeams,
            "test",
            CancellationToken.None);
        Assert.Equal(CvImportStatus.NotImportable, outcome.Status);
        Assert.False(called);
    }

    [Fact]
    public async Task Storage_is_called_off_the_calling_thread_and_without_its_synchronization_context()
    {
        var caller = Environment.CurrentManagedThreadId;
        var seen = (Thread: -1, Context: (SynchronizationContext?)new SynchronizationContext());
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
        try
        {
            await CvImporter.ImportAsync(
                (_, _, _, _, _) =>
                {
                    seen = (Environment.CurrentManagedThreadId, SynchronizationContext.Current);
                    throw new StorageException(StorageErrorCodes.CvStatus, "stop here");
                },
                Video(),
                Result(CvRunOutcomeKind.Completed, WriteManifest("completed")),
                NoTeams,
                "test",
                CancellationToken.None);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.NotEqual(caller, seen.Thread);
        Assert.Null(seen.Context);
    }

    [Fact]
    public async Task A_completed_run_is_imported_through_ImportCvRunAsync()
    {
        using var store = NewProject();
        var outcome = await CvImporter.ImportAsync(store, Video(), Result(CvRunOutcomeKind.Completed, WriteManifest("completed")), NoTeams, "test");
        Assert.Equal(CvImportStatus.Imported, outcome.Status);
        Assert.Null(outcome.ErrorCode);
        Assert.NotNull(outcome.Result);
        Assert.Equal(CvRunStatus.Completed, outcome.Result.Status);
        Assert.Single(store.ListCvRuns(VideoId.Parse(VideoHex)));
    }

    [Fact]
    public async Task A_cancelled_run_is_imported_for_the_frames_done_only()
    {
        using var store = NewProject();
        var outcome = await CvImporter.ImportAsync(store, Video(), Result(CvRunOutcomeKind.Cancelled, WriteManifest("cancelled", framesEnd: 29)), NoTeams, "test");
        Assert.Equal(CvImportStatus.Imported, outcome.Status);
        Assert.Equal(CvRunStatus.Cancelled, outcome.Result!.Status);
        Assert.Equal(new FrameSpan(0, 29), outcome.Result.FramesReplaced);
    }

    [Fact]
    public async Task A_refusal_from_storage_comes_back_as_its_ST_code_and_the_project_is_unchanged()
    {
        using var store = NewProject();
        // the manifest says the run failed: Storage refuses it whole
        var failed = await CvImporter.ImportAsync(store, Video(), Result(CvRunOutcomeKind.Completed, WriteManifest("failed")), NoTeams, "test");
        Assert.Equal(CvImportStatus.Rejected, failed.Status);
        Assert.Equal(StorageErrorCodes.CvStatus, failed.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(failed.Message));

        // a run of another video
        var other = await CvImporter.ImportAsync(store, Video(), Result(CvRunOutcomeKind.Completed, WriteManifest("completed", videoId: new string('d', 64))), NoTeams, "test");
        Assert.Equal(StorageErrorCodes.CvVideoMismatch, other.ErrorCode);

        // a completed run that does not cover the video
        var short_ = await CvImporter.ImportAsync(store, Video(), Result(CvRunOutcomeKind.Completed, WriteManifest("completed", framesEnd: 29)), NoTeams, "test");
        Assert.Equal(StorageErrorCodes.CvIncompleteRun, short_.ErrorCode);

        // no manifest at all
        var empty = Path.Combine(_temp.Path, "empty-out");
        Directory.CreateDirectory(empty);
        var none = await CvImporter.ImportAsync(store, Video(), Result(CvRunOutcomeKind.Completed, empty), NoTeams, "test");
        Assert.Equal(StorageErrorCodes.CvManifestUnreadable, none.ErrorCode);

        Assert.Empty(store.ListCvRuns(VideoId.Parse(VideoHex)));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task A_file_system_error_during_import_comes_back_as_a_host_io_rejection_not_an_exception(Type exceptionType)
    {
        var failure = (Exception)Activator.CreateInstance(exceptionType, "disk said no")!;
        var outcome = await CvImporter.ImportAsync(
            (_, _, _, _, _) => throw failure,
            Video(),
            Result(CvRunOutcomeKind.Completed, WriteManifest("completed")),
            NoTeams,
            "test",
            CancellationToken.None);

        Assert.Equal(CvImportStatus.Rejected, outcome.Status);
        Assert.Equal(CvHostErrorCodes.Io, outcome.ErrorCode);
        Assert.Contains("disk said no", outcome.Message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(CvHostErrorText.Thai(CvHostErrorCodes.Io)));
        Assert.False(string.IsNullOrWhiteSpace(CvHostErrorText.English(CvHostErrorCodes.Io)));
    }

    [Fact]
    public async Task A_cancelled_run_cannot_be_imported_until_the_app_decoded_the_whole_file()
    {
        using var store = NewProject();
        var outDir = WriteManifest("cancelled", framesEnd: 29);
        // a cancelled manifest has decoded_frame_count = null (cv-io-v1 §7); the video proof has none either
        var manifestPath = Path.Combine(outDir, "manifest.json");
        File.WriteAllText(manifestPath, File.ReadAllText(manifestPath).Replace("\"decoded_frame_count\":60", "\"decoded_frame_count\":null", StringComparison.Ordinal));
        var outcome = await CvImporter.ImportAsync(store, Video(decoded: null), Result(CvRunOutcomeKind.Cancelled, outDir), NoTeams, "test");
        Assert.Equal(CvImportStatus.Rejected, outcome.Status);
        Assert.Equal(StorageErrorCodes.CvFrameCountUnverified, outcome.ErrorCode);
    }

    [PythonFact]
    public async Task RunAndImport_runs_the_fake_cv_then_imports_its_result()
    {
        using var store = NewProject();
        var video = Path.Combine(_temp.Path, "video.mp4");
        File.WriteAllBytes(video, [1, 2, 3]);
        var request = new CvRunRequest
        {
            VideoPath = video,
            ConfigJson = "{\"contract\":\"cv-io-v1\"}",
            Layout = CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid(), _temp.Path),
            Device = CvDevice.Cpu,
            ExtraEnvironment = new Dictionary<string, string>
            {
                ["PYTHONPATH"] = TestPython.FakeCvDir,
                ["SPTB_FAKE_SCENARIO"] = "ok_manifest",
                ["SPTB_FAKE_VIDEO_ID"] = VideoHex,
                ["SPTB_FAKE_PTS"] = PtsHex,
            },
        };
        var result = await CvPipeline.RunAndImportAsync(request, store, Video(), NoTeams, "test", new CvHostOptions { PythonPath = TestPython.Exe });
        Assert.Equal(CvRunOutcomeKind.Completed, result.Run.Kind);
        Assert.Equal(CvImportStatus.Imported, result.Import!.Status);
        Assert.Single(store.ListCvRuns(VideoId.Parse(VideoHex)));
    }

    [PythonFact]
    public async Task RunAndImport_does_not_import_a_failed_run()
    {
        using var store = NewProject();
        var video = Path.Combine(_temp.Path, "video.mp4");
        File.WriteAllBytes(video, [1, 2, 3]);
        var request = new CvRunRequest
        {
            VideoPath = video,
            ConfigJson = "{\"contract\":\"cv-io-v1\"}",
            Layout = CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid(), _temp.Path),
            Device = CvDevice.Cpu,
            ExtraEnvironment = new Dictionary<string, string> { ["PYTHONPATH"] = TestPython.FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "failed" },
        };
        var result = await CvPipeline.RunAndImportAsync(request, store, Video(), NoTeams, "test", new CvHostOptions { PythonPath = TestPython.Exe });
        Assert.Equal(CvRunOutcomeKind.Failed, result.Run.Kind);
        Assert.Equal(CvImportStatus.NotImportable, result.Import!.Status);
        Assert.Empty(store.ListCvRuns(VideoId.Parse(VideoHex)));
    }
}
