using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Sptb.CvHost.Tests;

/// <summary>T15 acceptance 2 and 3 (part): the host against a FAKE sptb_cv (FakeCv\sptb_cv\__main__.py) that speaks the cv-io-v1 command line and JSON Lines.</summary>
public sealed class RunnerFakeTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private CvRunRequest Request(string scenario, bool resume = false, CvDevice device = CvDevice.Cpu, string? config = null, Dictionary<string, string>? extra = null)
    {
        var video = Path.Combine(_temp.Path, "video.mp4");
        if (!File.Exists(video)) File.WriteAllBytes(video, [1, 2, 3]);
        var environment = new Dictionary<string, string>
        {
            ["PYTHONPATH"] = TestPython.FakeCvDir,
            ["SPTB_FAKE_SCENARIO"] = scenario,
        };
        foreach (var (key, value) in extra ?? []) environment[key] = value;
        return new CvRunRequest
        {
            VideoPath = video,
            ConfigJson = config ?? "{\"contract\":\"cv-io-v1\"}",
            Layout = CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid(), _temp.Path),
            Device = device,
            Resume = resume,
            ExtraEnvironment = environment,
        };
    }

    private static CvHostOptions Options(double stall = 30, double grace = 10) => new()
    {
        PythonPath = TestPython.Exe,
        StallTimeout = TimeSpan.FromSeconds(stall),
        CancelGrace = TimeSpan.FromSeconds(grace),
    };

    private static async Task<CvRunResult> WithinAsync(Task<CvRunResult> task, double seconds)
    {
        if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(seconds))) != task) throw new TimeoutException($"The run did not end within {seconds} s.");
        return await task;
    }

    private static int[] ReadPids(CvRunResult result) => ReadPids(result.OutDir);

    private static int[] ReadPids(string outDir)
    {
        var text = File.ReadAllLines(Path.Combine(outDir, "pids.txt"));
        return [.. text.Select(line => int.Parse(line.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture))];
    }

    /// <summary>Waits (up to <paramref name="seconds"/>) for the fake to have written a complete pids.txt (self and child), then returns the pids.</summary>
    private static async Task<int[]> WaitForPidsAsync(string outDir, double seconds = 30)
    {
        var path = Path.Combine(outDir, "pids.txt");
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            try
            {
                if (File.Exists(path) && File.ReadAllLines(path).Length >= 2) return ReadPids(outDir);
            }
            catch (IOException)
            {
                // the fake is still writing it
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"pids.txt did not appear in {outDir} within {seconds} s.");
    }

    internal static void AssertGone(IEnumerable<int> pids, double seconds = 10)
    {
        var clock = Stopwatch.StartNew();
        foreach (var pid in pids)
        {
            while (IsAlive(pid))
            {
                Assert.True(clock.Elapsed.TotalSeconds < seconds, $"process {pid} is still running {clock.Elapsed.TotalSeconds:F0} s after the run ended");
                Thread.Sleep(50);
            }
        }
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [PythonFact]
    public async Task A_run_reports_its_messages_in_contract_order_and_completes()
    {
        var log = new EventLog();
        var result = await WithinAsync(CvRunner.RunAsync(Request("ok"), Options(), log), 60);

        Assert.Equal(CvRunOutcomeKind.Completed, result.Kind);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(60, result.FramesDone);
        Assert.True(result.IsImportable);
        Assert.Equal(0, result.ProtocolErrorCount);

        var shape = log.Events.Select(e => e switch
        {
            CvProgress p => "progress:" + p.Stage,
            CvStarted => "started",
            CvWarning w => "warning:" + w.Code,
            CvCompleted => "completed",
            _ => e.GetType().Name,
        });
        Assert.Equal(
            ["progress:hash", "progress:hash", "progress:index", "started", "progress:detect", "progress:detect", "progress:detect", "warning:provider_fallback", "progress:write", "completed"],
            shape);

        var started = Assert.Single(log.Events.OfType<CvStarted>());
        Assert.Equal((60L, "cpu", 0L), (started.TotalFrames, started.Device, started.ResumeFrom));
        Assert.Equal(started, result.Started);
        var detect = log.Events.OfType<CvProgress>().Where(p => p.Stage == "detect").ToArray();
        Assert.Equal([10L, 20L, 30L], detect.Select(p => p.Frame!.Value));
        Assert.Null(detect[0].EtaSeconds);
        Assert.Equal(2.0, detect[1].EtaSeconds);
        Assert.Equal("provider_fallback", Assert.Single(result.Warnings).Code);
        var completed = log.Events.OfType<CvCompleted>().Single();
        Assert.Equal((60L, 5.5), (completed.FramesDone, completed.ElapsedSeconds));
    }

    [PythonFact]
    public async Task The_process_gets_the_contract_command_line_the_config_file_and_the_extra_environment()
    {
        var request = Request("echo_args", device: CvDevice.Dml, config: "{\"contract\":\"cv-io-v1\",\"note\":\"ไทย\"}", extra: new() { ["SPTB_FAKE_MARK"] = "marker-1" });
        var result = await WithinAsync(CvRunner.RunAsync(request, Options()), 60);
        Assert.Equal(CvRunOutcomeKind.Completed, result.Kind);

        var args = JsonDocument.Parse(File.ReadAllText(Path.Combine(request.Layout.OutDir, "args.json"))).RootElement;
        var argv = args.GetProperty("argv").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["run", "--video", request.VideoPath, "--out", request.Layout.OutDir, "--config", request.Layout.ConfigPath, "--device", "dml"], argv);
        Assert.Equal("marker-1", args.GetProperty("mark").GetString());

        var configBytes = File.ReadAllBytes(request.Layout.ConfigPath);
        Assert.NotEqual(0xEF, configBytes[0]);
        Assert.Equal(request.ConfigJson, Encoding.UTF8.GetString(configBytes));
        Assert.Equal(request.Layout.OutDir, result.OutDir);
    }

    [PythonFact]
    public async Task Resume_adds_the_resume_flag_and_keeps_the_same_folders()
    {
        var request = Request("echo_args", resume: true, device: CvDevice.Auto);
        await WithinAsync(CvRunner.RunAsync(request, Options()), 60);
        var args = JsonDocument.Parse(File.ReadAllText(Path.Combine(request.Layout.OutDir, "args.json"))).RootElement;
        var argv = args.GetProperty("argv").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal("--resume", argv[^1]);
        Assert.Equal("auto", argv[argv.ToList().IndexOf("--device") + 1]);

        // a second process in the same run folder appends to the same stderr log and reuses the out folder
        await WithinAsync(CvRunner.RunAsync(request, Options()), 60);
        Assert.True(Directory.Exists(request.Layout.OutDir));
    }

    [PythonFact]
    public async Task A_silent_process_is_declared_stalled_and_the_whole_tree_is_killed()
    {
        // The timeout is generous on purpose: its clock runs from launch, and under parallel test load Python may take seconds to start.
        const double stall = 5;
        var log = new EventLog();
        var clock = Stopwatch.StartNew();
        var task = CvRunner.RunAsync(Request("stall"), Options(stall: stall), log);

        // The fake writes pids.txt last (after its first messages); wait for it instead of assuming it exists when the run ends.
        await log.WaitForAsync<CvStarted>();
        var result = await WithinAsync(task, 40);

        Assert.Equal(CvRunOutcomeKind.Stalled, result.Kind);
        Assert.Equal("stalled", result.FailureCode);
        Assert.False(result.IsImportable);
        Assert.True(clock.Elapsed.TotalSeconds < 35, "stall detection took too long");
        var stalled = Assert.Single(log.Events.OfType<CvStalled>());
        Assert.True(stalled.SilentSeconds >= stall);
        AssertGone(await WaitForPidsAsync(result.OutDir));
    }

    [PythonFact]
    public async Task Hash_and_index_progress_alone_keep_the_stall_watchdog_quiet()
    {
        // 12 hash messages 0.5 s apart (6 s in all) against a 3 s stall timeout: only the messages themselves keep the run alive.
        var log = new EventLog();
        var result = await WithinAsync(CvRunner.RunAsync(Request("hash_heartbeat"), Options(stall: 3), log), 60);

        Assert.Equal(CvRunOutcomeKind.Completed, result.Kind);
        Assert.Empty(log.Events.OfType<CvStalled>());
        Assert.Equal(12, log.Events.OfType<CvProgress>().Count(p => p.Stage == "hash"));
    }

    [PythonFact]
    public async Task Cancel_makes_the_process_stop_with_exit_code_2_within_ten_seconds()
    {
        var log = new EventLog();
        await using var run = CvRunner.Start(Request("cancel"), Options(), log);
        await log.WaitForAsync<CvProgress>(p => p.Stage == "detect");

        var clock = Stopwatch.StartNew();
        run.Cancel();
        var result = await WithinAsync(run.Completion, 10);
        Assert.True(clock.Elapsed.TotalSeconds < 10, $"cancel took {clock.Elapsed.TotalSeconds:F1} s");

        Assert.Equal(CvRunOutcomeKind.Cancelled, result.Kind);
        Assert.Equal(2, result.ExitCode);
        Assert.Equal(7, result.FramesDone);
        Assert.True(result.Resumable);
        Assert.True(result.IsImportable);
        Assert.Contains(log.Events, e => e is CvCancelled { FramesDone: 7, Resumable: true });
        AssertGone(ReadPids(result));
    }

    [PythonFact]
    public async Task Cancelling_the_token_of_RunAsync_asks_the_cv_to_stop_and_returns_a_cancelled_result()
    {
        using var cts = new CancellationTokenSource();
        var log = new EventLog();
        var task = CvRunner.RunAsync(Request("cancel"), Options(), log, cts.Token);
        await log.WaitForAsync<CvProgress>(p => p.Stage == "detect");
        await cts.CancelAsync();
        var result = await WithinAsync(task, 10);
        Assert.Equal(CvRunOutcomeKind.Cancelled, result.Kind);
        Assert.Equal(2, result.ExitCode);
    }

    [PythonFact]
    public async Task A_process_that_ignores_cancel_is_killed_after_the_grace_time()
    {
        var log = new EventLog();
        await using var run = CvRunner.Start(Request("cancel_ignored"), Options(grace: 1.5), log);
        await log.WaitForAsync<CvProgress>(p => p.Stage == "detect");
        run.Cancel();
        var result = await WithinAsync(run.Completion, 20);

        Assert.Equal(CvRunOutcomeKind.CancelTimedOut, result.Kind);
        Assert.Equal("cancel_timeout", result.FailureCode);
        Assert.False(result.IsImportable);
        AssertGone(ReadPids(result));
    }

    [PythonFact]
    public async Task Exit_code_64_is_a_usage_error_with_the_code_the_cv_sent()
    {
        var log = new EventLog();
        var result = await WithinAsync(CvRunner.RunAsync(Request("usage"), Options(), log), 60);
        Assert.Equal(CvRunOutcomeKind.UsageError, result.Kind);
        Assert.Equal(64, result.ExitCode);
        Assert.Equal("usage", result.FailureCode);
        Assert.Contains("config.detector.model", result.Message, StringComparison.Ordinal);
        Assert.False(result.IsImportable);
        Assert.Equal(new CvFailed("usage", "config.detector.model is unknown", false), Assert.Single(log.Events.OfType<CvFailed>()));
    }

    [PythonFact]
    public async Task Exit_code_1_is_a_failed_run_with_code_and_resumable_flag()
    {
        var result = await WithinAsync(CvRunner.RunAsync(Request("failed"), Options()), 60);
        Assert.Equal(CvRunOutcomeKind.Failed, result.Kind);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal("decode_error", result.FailureCode);
        Assert.True(result.Resumable);
        Assert.False(result.IsImportable);
    }

    [PythonFact]
    public async Task Bad_lines_are_reported_as_errors_and_skipped_without_stopping_the_run()
    {
        var log = new EventLog();
        var result = await WithinAsync(CvRunner.RunAsync(Request("bad_lines"), Options(), log), 60);

        Assert.Equal(CvRunOutcomeKind.Completed, result.Kind);
        var errors = log.Events.OfType<CvProtocolError>().ToArray();
        // not JSON, truncated, array, no type, wrong field type, started without fields, binary junk
        Assert.Equal(7, errors.Length);
        Assert.Equal(7, result.ProtocolErrorCount);
        Assert.Equal(errors, result.ProtocolErrors);
        Assert.All(errors, e => Assert.False(string.IsNullOrEmpty(e.Reason)));
        Assert.Contains(errors, e => e.Line == "this is not json");
        // the good messages around them still arrived
        Assert.Contains(log.Events, e => e is CvStarted);
        Assert.Contains(log.Events, e => e is CvCompleted);
        Assert.Equal(60, result.FramesDone);
    }

    [PythonFact]
    public async Task A_crash_is_reported_and_stderr_goes_to_a_log_outside_the_result_folder()
    {
        var request = Request("crash");
        var result = await WithinAsync(CvRunner.RunAsync(request, Options()), 60);
        Assert.Equal(CvRunOutcomeKind.Crashed, result.Kind);
        Assert.Equal(3, result.ExitCode);
        Assert.Equal("exit_code", result.FailureCode);
        Assert.False(result.IsImportable);

        Assert.Equal(request.Layout.StderrLogPath, result.StderrLogPath);
        Assert.Contains("RuntimeError: boom", File.ReadAllText(result.StderrLogPath), StringComparison.Ordinal);
        Assert.DoesNotContain(Directory.EnumerateFiles(request.Layout.OutDir, "*", SearchOption.AllDirectories), f => f.EndsWith(".log", StringComparison.OrdinalIgnoreCase));
    }

    [PythonFact]
    public async Task Exit_code_0_without_a_completed_message_is_not_a_success()
    {
        var result = await WithinAsync(CvRunner.RunAsync(Request("no_terminal"), Options()), 60);
        Assert.Equal(CvRunOutcomeKind.Crashed, result.Kind);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("no_terminal_message", result.FailureCode);
        Assert.False(result.IsImportable);
    }

    [PythonFact]
    public async Task A_process_the_test_disposes_while_running_leaves_no_python_behind()
    {
        var log = new EventLog();
        var run = CvRunner.Start(Request("hang_child"), Options(), log);
        await log.WaitForAsync<CvStarted>();
        var pids = ReadPids(run.Layout.OutDir);
        await run.DisposeAsync();
        AssertGone(pids.Append(run.ProcessId));
    }

    [Fact]
    public void Inherited_PYTHONHOME_and_PYTHONPATH_are_not_passed_to_the_cv_unless_the_request_sets_them()
    {
        var oldHome = Environment.GetEnvironmentVariable("PYTHONHOME");
        var oldPath = Environment.GetEnvironmentVariable("PYTHONPATH");
        try
        {
            Environment.SetEnvironmentVariable("PYTHONHOME", @"C:\inherited\home");
            Environment.SetEnvironmentVariable("PYTHONPATH", @"C:\inherited\path");

            var plain = CvRun.BuildStartInfo(@"C:\python\python.exe", Request("ok") with { ExtraEnvironment = null });
            Assert.False(plain.Environment.ContainsKey("PYTHONHOME"));
            Assert.False(plain.Environment.ContainsKey("PYTHONPATH"));
            Assert.Equal("utf-8", plain.Environment["PYTHONIOENCODING"]);

            var explicitly = CvRun.BuildStartInfo(
                @"C:\python\python.exe",
                Request("ok") with { ExtraEnvironment = new Dictionary<string, string> { ["PYTHONPATH"] = @"C:\dev\cv", ["PYTHONHOME"] = @"C:\dev\py" } });
            Assert.Equal(@"C:\dev\cv", explicitly.Environment["PYTHONPATH"]);
            Assert.Equal(@"C:\dev\py", explicitly.Environment["PYTHONHOME"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PYTHONHOME", oldHome);
            Environment.SetEnvironmentVariable("PYTHONPATH", oldPath);
        }
    }

    [Fact]
    public void Terminating_a_job_that_is_already_disposed_does_not_throw()
    {
        var job = CvJob.Create();
        job.Dispose();
        job.Terminate();
    }

    [Fact]
    public void Requests_that_cannot_work_are_refused_before_any_process_starts()
    {
        var good = Request("ok");
        var relative = Assert.Throws<CvHostException>(() => CvRunner.Start(good with { VideoPath = @"video.mp4" }, Options()));
        Assert.Equal(CvHostErrorCodes.BadRequest, relative.Code);
        var missing = Assert.Throws<CvHostException>(() => CvRunner.Start(good with { VideoPath = Path.Combine(_temp.Path, "nope.mp4") }, Options()));
        Assert.Equal(CvHostErrorCodes.BadRequest, missing.Code);
        var notJson = Assert.Throws<CvHostException>(() => CvRunner.Start(good with { ConfigJson = "not json" }, Options()));
        Assert.Equal(CvHostErrorCodes.BadRequest, notJson.Code);
        var notObject = Assert.Throws<CvHostException>(() => CvRunner.Start(good with { ConfigJson = "[1]" }, Options()));
        Assert.Equal(CvHostErrorCodes.BadRequest, notObject.Code);
        var noPython = Assert.Throws<CvHostException>(() => CvRunner.Start(good, new CvHostOptions { PythonPath = Path.Combine(_temp.Path, "no-python.exe") }));
        Assert.Equal(CvHostErrorCodes.PythonNotFound, noPython.Code);
        Assert.False(Directory.Exists(good.Layout.RunDir), "nothing may be created for a refused request");
    }
}
