using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Sptb.CvHost;

/// <summary>A running CV process (T15 items 2 to 5).</summary>
public sealed class CvRun : IAsyncDisposable
{
    private const int MaxReportedProtocolErrors = 20;
    private const long MaxStderrLogBytes = 64L * 1024 * 1024;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ReaderDrain = TimeSpan.FromSeconds(2);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly CvRunRequest _request;
    private readonly CvHostOptions _options;
    private readonly IProgress<CvEvent>? _progress;
    private readonly Process _process;
    private readonly CvJob _job;
    private readonly FileStream _stderrLog;
    private readonly object _gate = new();
    private readonly List<CvWarning> _warnings = [];
    private readonly List<CvProtocolError> _protocolErrors = [];
    private readonly Task<CvRunResult> _completion;
    private readonly int _processId;
    private long _lastMessageTimestamp = Stopwatch.GetTimestamp();
    private int _cancelRequested;
    private int _disposed;
    private int _killRequested;
    private int _protocolErrorCount;
    private CvStarted? _started;
    private CvCompleted? _completed;
    private CvCancelled? _cancelled;
    private CvFailed? _failed;

    private CvRun(CvRunRequest request, CvHostOptions options, IProgress<CvEvent>? progress, Process process, CvJob job, FileStream stderrLog)
    {
        _request = request;
        _options = options;
        _progress = progress;
        _process = process;
        _job = job;
        _stderrLog = stderrLog;
        _processId = process.Id;
        _completion = Task.Run(SuperviseAsync);
    }

    /// <summary>The files of the run.</summary>
    public CvRunLayout Layout => _request.Layout;

    /// <summary>Process id of what was started (python.exe, or the venv launcher of it), for diagnostics.</summary>
    public int ProcessId => _processId;

    /// <summary>Completes with the final state. It does not fault because of what the process printed or how it ended.</summary>
    public Task<CvRunResult> Completion => _completion;

    internal static CvRun Launch(CvRunRequest request, CvHostOptions options, IProgress<CvEvent>? progress)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        Validate(request);
        var python = ResolvePython(options);
        var layout = request.Layout;

        FileStream? log = null;
        CvJob? job = null;
        Process? process = null;
        try
        {
            Directory.CreateDirectory(layout.OutDir);
            File.WriteAllText(layout.ConfigPath, request.ConfigJson, Utf8);
            // Unbuffered (bufferSize 1): a crash of the host must not lose the last lines of the CV's stderr.
            log = new FileStream(layout.StderrLogPath, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 1);
            var header = Utf8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"--- {DateTimeOffset.UtcNow:O} sptb_cv run (resume={request.Resume}, device={DeviceName(request.Device)}) ---\n"));
            log.Write(header);

            job = CvJob.Create();
            process = Process.Start(BuildStartInfo(python, request)) ?? throw new InvalidOperationException("Process.Start returned null.");
            if (!job.TryAssign(process))
            {
                // Without the job the CV could outlive the app; never run it that way.
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException("The CV process could not be placed in its Job Object.");
            }

            return new CvRun(request, options, progress, process, job, log);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            process?.Dispose();
            job?.Dispose();
            log?.Dispose();
            throw new CvHostException(CvHostErrorCodes.StartFailed, "The CV process could not be started: " + error.Message, error);
        }
    }

    /// <summary>Asks the CV to stop (a <c>cancel</c> line on stdin, cv-io-v1 §5). After the grace time the whole process tree is killed.</summary>
    public void Cancel() => Interlocked.Exchange(ref _cancelRequested, 1);

    /// <summary>Kills the whole process tree if it is still running (the same as the host dying) and waits until the run is over.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (!_completion.IsCompleted)
        {
            Volatile.Write(ref _killRequested, 1); // the supervisor also falls back to Process.Kill if the job could not do it
            _job.Terminate();
        }

        try
        {
            await _completion.ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Disposal must not throw; the supervisor already released everything it owns.
            Debug.WriteLine("CvRun supervisor ended with " + error.GetType().Name);
        }
    }

    private static void Validate(CvRunRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.VideoPath) || !Path.IsPathFullyQualified(request.VideoPath))
            throw new CvHostException(CvHostErrorCodes.BadRequest, "The video path must be absolute.");
        if (!File.Exists(request.VideoPath))
            throw new CvHostException(CvHostErrorCodes.BadRequest, "The video file does not exist.");
        ArgumentNullException.ThrowIfNull(request.Layout);
        try
        {
            using var document = JsonDocument.Parse(request.ConfigJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new CvHostException(CvHostErrorCodes.BadRequest, "The config must be a JSON object.");
        }
        catch (JsonException error)
        {
            throw new CvHostException(CvHostErrorCodes.BadRequest, "The config is not valid JSON: " + error.Message, error);
        }
        catch (ArgumentNullException error)
        {
            throw new CvHostException(CvHostErrorCodes.BadRequest, "The config text is missing.", error);
        }
    }

    private static string ResolvePython(CvHostOptions options)
    {
        if (options.PythonPath is null) return CvPythonLocator.Resolve();
        if (!Path.IsPathFullyQualified(options.PythonPath) || !File.Exists(options.PythonPath))
            throw new CvHostException(CvHostErrorCodes.PythonNotFound, "The configured Python path is not an existing absolute path to python.exe.");
        return options.PythonPath;
    }

    private static string DeviceName(CvDevice device) => device switch
    {
        CvDevice.Auto => "auto",
        CvDevice.Dml => "dml",
        CvDevice.Cuda => "cuda",
        CvDevice.Cpu => "cpu",
        _ => throw new ArgumentOutOfRangeException(nameof(device)),
    };

    internal static ProcessStartInfo BuildStartInfo(string python, CvRunRequest request)
    {
        var info = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            // `-m` puts the working folder first on sys.path: the private run folder holds nothing that could shadow a module.
            WorkingDirectory = request.Layout.RunDir,
        };
        info.ArgumentList.Add("-m");
        info.ArgumentList.Add("sptb_cv");
        info.ArgumentList.Add("run");
        info.ArgumentList.Add("--video");
        info.ArgumentList.Add(request.VideoPath);
        info.ArgumentList.Add("--out");
        info.ArgumentList.Add(request.Layout.OutDir);
        info.ArgumentList.Add("--config");
        info.ArgumentList.Add(request.Layout.ConfigPath);
        info.ArgumentList.Add("--device");
        info.ArgumentList.Add(DeviceName(request.Device));
        if (request.Resume) info.ArgumentList.Add("--resume");

        // An interpreter chosen by us must not be redirected by the user's shell: a stale PYTHONHOME or PYTHONPATH can break it or load other code.
        // A developer checkout sets them explicitly through ExtraEnvironment, applied below.
        info.Environment.Remove("PYTHONHOME");
        info.Environment.Remove("PYTHONPATH");
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        info.Environment["PYTHONUTF8"] = "1";
        foreach (var (key, value) in request.ExtraEnvironment ?? new Dictionary<string, string>())
        {
            info.Environment[key] = value;
        }

        return info;
    }

    private async Task<CvRunResult> SuperviseAsync()
    {
        try
        {
            var stdout = Task.Run(ReadStdoutAsync);
            var stderr = Task.Run(CopyStderrAsync);
            var exited = _process.WaitForExitAsync();
            var kill = KillReason.None;
            long? cancelSentAt = null;
            double silentSeconds = 0;

            while (!exited.IsCompleted)
            {
                await Task.WhenAny(exited, Task.Delay(PollInterval)).ConfigureAwait(false);
                if (exited.IsCompleted) break;

                if (Volatile.Read(ref _killRequested) == 1)
                {
                    kill = KillReason.Disposed;
                    break;
                }

                if (Volatile.Read(ref _cancelRequested) == 1 && cancelSentAt is null)
                {
                    SendCancel();
                    cancelSentAt = Stopwatch.GetTimestamp();
                }

                if (cancelSentAt is { } sent)
                {
                    if (Stopwatch.GetElapsedTime(sent) > _options.CancelGrace)
                    {
                        kill = KillReason.CancelTimeout;
                        break;
                    }

                    continue; // while a cancel is pending the grace time decides, not the stall watchdog
                }

                var silent = Stopwatch.GetElapsedTime(Volatile.Read(ref _lastMessageTimestamp));
                if (silent > _options.StallTimeout)
                {
                    kill = KillReason.Stalled;
                    silentSeconds = silent.TotalSeconds;
                    Report(new CvStalled(silentSeconds));
                    break;
                }
            }

            if (kill != KillReason.None)
            {
                _job.Terminate();
                if (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false) != exited)
                {
                    try
                    {
                        _process.Kill(entireProcessTree: true);
                    }
                    catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // Already gone (race with exit) or access denied; the wait below decides, Completion must not fault here.
                        Debug.WriteLine("Process.Kill failed: " + error.Message);
                    }

                    await _process.WaitForExitAsync().ConfigureAwait(false);
                }
            }

            await exited.ConfigureAwait(false);
            await DrainAsync(stdout, stderr).ConfigureAwait(false);
            return BuildResult(kill, _process.ExitCode);
        }
        finally
        {
            _job.Dispose(); // kills whatever the CV left behind (KILL_ON_JOB_CLOSE)
            _process.Dispose();
            await _stderrLog.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task DrainAsync(Task stdout, Task stderr)
    {
        var readers = Task.WhenAll(stdout, stderr);
        if (await Task.WhenAny(readers, Task.Delay(ReaderDrain)).ConfigureAwait(false) == readers) return;
        // Something the CV started still holds the pipes: it has no business running after the CV itself ended.
        _job.Terminate();
        await Task.WhenAny(readers, Task.Delay(ReaderDrain)).ConfigureAwait(false);
    }

    private void SendCancel()
    {
        if (_process.HasExited) return; // nothing to stop; a cancel file in the result folder would only confuse a later --resume

        try
        {
            _process.StandardInput.WriteLine("cancel");
            _process.StandardInput.Flush();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // stdin is gone: use the fallback of cv-io-v1 §5, a file in the result folder
            try
            {
                File.WriteAllBytes(Path.Combine(_request.Layout.OutDir, "cancel"), []);
            }
            catch (Exception fileError) when (fileError is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine("Cancel could not be delivered: " + fileError.Message);
            }
        }
    }

    private async Task ReadStdoutAsync()
    {
        var reader = _process.StandardOutput;
        while (true)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync().ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                return;
            }

            if (line is null) return;
            HandleLine(line);
        }
    }

    private void HandleLine(string line)
    {
        switch (CvMessageParser.Parse(line, out var message, out var reason))
        {
            case CvLineKind.Empty:
                return;
            case CvLineKind.UnknownType:
                Volatile.Write(ref _lastMessageTimestamp, Stopwatch.GetTimestamp());
                return;
            case CvLineKind.Invalid:
                var error = new CvProtocolError(CvMessageParser.Shorten(line), reason ?? "invalid message");
                lock (_gate)
                {
                    _protocolErrorCount++;
                    if (_protocolErrors.Count < MaxReportedProtocolErrors) _protocolErrors.Add(error);
                }

                Report(error);
                return;
        }

        Volatile.Write(ref _lastMessageTimestamp, Stopwatch.GetTimestamp());
        lock (_gate)
        {
            switch (message)
            {
                case CvStarted started: _started = started; break;
                case CvWarning warning: _warnings.Add(warning); break;
                case CvCompleted completed: _completed = completed; break;
                case CvCancelled cancelled: _cancelled = cancelled; break;
                case CvFailed failed: _failed = failed; break;
            }
        }

        Report(message!);
    }

    private async Task CopyStderrAsync()
    {
        var buffer = new byte[8192];
        long written = 0;
        var source = _process.StandardError.BaseStream;
        while (true)
        {
            int read;
            try
            {
                read = await source.ReadAsync(buffer).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                return;
            }

            if (read == 0) return;
            if (written >= MaxStderrLogBytes) continue; // keep draining so the CV never blocks on a full pipe
            var take = (int)Math.Min(read, MaxStderrLogBytes - written);
            await _stderrLog.WriteAsync(buffer.AsMemory(0, take)).ConfigureAwait(false);
            written += take;
        }
    }

    private void Report(CvEvent value)
    {
        try
        {
            _progress?.Report(value);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A bug in the UI handler must not stop the supervisor: the process would then run without a watchdog.
            Debug.WriteLine("A CvEvent handler threw " + error.GetType().Name);
        }
    }

    private CvRunResult BuildResult(KillReason kill, int exitCode)
    {
        CvStarted? started;
        CvCompleted? completed;
        CvCancelled? cancelled;
        CvFailed? failed;
        CvWarning[] warnings;
        CvProtocolError[] errors;
        int errorCount;
        lock (_gate)
        {
            (started, completed, cancelled, failed) = (_started, _completed, _cancelled, _failed);
            warnings = [.. _warnings];
            errors = [.. _protocolErrors];
            errorCount = _protocolErrorCount;
        }

        var layout = _request.Layout;
        var result = new CvRunResult
        {
            Kind = CvRunOutcomeKind.Crashed,
            ExitCode = exitCode,
            OutDir = layout.OutDir,
            StderrLogPath = layout.StderrLogPath,
            Started = started,
            Warnings = warnings,
            ProtocolErrorCount = errorCount,
            ProtocolErrors = errors,
        };

        if (kill == KillReason.Stalled)
        {
            return result with
            {
                Kind = CvRunOutcomeKind.Stalled,
                FailureCode = "stalled",
                Message = string.Create(CultureInfo.InvariantCulture, $"The CV sent no message for more than {_options.StallTimeout.TotalSeconds:0.#} s; its process tree was killed."),
            };
        }

        if (kill == KillReason.CancelTimeout)
        {
            return result with
            {
                Kind = CvRunOutcomeKind.CancelTimedOut,
                FailureCode = "cancel_timeout",
                Message = string.Create(CultureInfo.InvariantCulture, $"The CV did not stop within {_options.CancelGrace.TotalSeconds:0.#} s of the cancel request; its process tree was killed."),
            };
        }

        if (kill == KillReason.Disposed)
        {
            return result with { FailureCode = "disposed", Message = "The run was stopped because the host disposed it." };
        }

        switch (exitCode)
        {
            case 0 when completed is not null:
                return result with { Kind = CvRunOutcomeKind.Completed, FramesDone = completed.FramesDone };
            case 0:
                return result with { FailureCode = "no_terminal_message", Message = "The CV exited with code 0 but never sent a completed message." };
            case 1:
                return result with
                {
                    Kind = CvRunOutcomeKind.Failed,
                    FailureCode = failed?.Code ?? "internal",
                    Message = failed?.Message ?? "The CV exited with code 1 without a failed message.",
                    Resumable = failed?.Resumable,
                };
            case 2:
                return result with { Kind = CvRunOutcomeKind.Cancelled, FramesDone = cancelled?.FramesDone, Resumable = cancelled?.Resumable };
            case 64:
                return result with
                {
                    Kind = CvRunOutcomeKind.UsageError,
                    FailureCode = failed?.Code ?? "usage",
                    Message = failed?.Message ?? "The CV rejected its command line or settings (exit code 64).",
                };
            default:
                return result with { FailureCode = "exit_code", Message = string.Create(CultureInfo.InvariantCulture, $"The CV process ended with exit code {exitCode}, which the contract does not define.") };
        }
    }

    private enum KillReason
    {
        None,
        Stalled,
        CancelTimeout,
        Disposed,
    }
}
