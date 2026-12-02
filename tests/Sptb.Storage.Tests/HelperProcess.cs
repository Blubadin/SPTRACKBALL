using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>
/// Parent side of the fault helper (pattern from SportScout v2 tests/.../Storage/Faults/FaultHelperProcess.cs, read-only reference): starts
/// <c>Sptb.Storage.FaultHelper</c> as a REAL second process through the same dotnet that runs the tests, reads its lines, and kills it from outside
/// (TerminateProcess: no Dispose or finally runs in the child).
/// </summary>
internal sealed class HelperProcess : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly Process _process;
    private readonly StringBuilder _stderr = new();
    private Task<string?>? _pending;

    private HelperProcess(Process process)
    {
        _process = process;
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (_stderr) _stderr.AppendLine(e.Data);
        };
        process.BeginErrorReadLine();
    }

    public List<Guid> Acks { get; } = [];

    public string Stderr
    {
        get
        {
            lock (_stderr) return _stderr.ToString();
        }
    }

    /// <summary>Starts the helper and waits for READY (or returns the first other line, e.g. FAILED, in <paramref name="firstLine"/>).</summary>
    public static HelperProcess Start(out string firstLine, params string[] arguments)
    {
        var helper = Path.Combine(AppContext.BaseDirectory, "Sptb.Storage.FaultHelper.dll");
        Assert.True(File.Exists(helper), "The fault helper was not copied to the test output folder.");
        var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        var info = new ProcessStartInfo(File.Exists(dotnet) ? dotnet : "dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add(helper);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        var child = new HelperProcess(Process.Start(info) ?? throw new InvalidOperationException("The fault helper did not start."));
        firstLine = child.ReadLine() ?? $"(ended) stderr: {child.Stderr}";
        return child;
    }

    public string? ReadLine(TimeSpan? timeout = null)
    {
        _pending ??= _process.StandardOutput.ReadLineAsync();
        if (!_pending.Wait(timeout ?? Timeout))
        {
            Kill();
            throw new TimeoutException($"The fault helper printed nothing in time (stderr '{Stderr}').");
        }

        var line = _pending.Result;
        _pending = null;
        return line;
    }

    /// <summary>Reads until a GATE line (collecting ACKs); returns the gated event id.</summary>
    public Guid WaitForGate()
    {
        while (true)
        {
            var line = ReadLine() ?? throw new InvalidOperationException($"The helper ended before its gate (stderr '{Stderr}').");
            if (line.StartsWith("GATE ", StringComparison.Ordinal)) return Guid.Parse(line[5..]);
            Collect(line);
        }
    }

    /// <summary>Lets the child run for <paramref name="delay"/> collecting ACKs, kills it, then drains what was already in the pipe.</summary>
    public void RunThenKill(TimeSpan delay)
    {
        // The clock starts at the first ACK: the child is then warm and writing, so every kill lands in the middle of the writes.
        while (Acks.Count == 0)
        {
            var first = ReadLine() ?? throw new InvalidOperationException($"The helper ended before its first ACK (stderr '{Stderr}').");
            Collect(first);
        }

        var clock = Stopwatch.StartNew();
        while (true)
        {
            _pending ??= _process.StandardOutput.ReadLineAsync();
            var left = delay - clock.Elapsed;
            if (left <= TimeSpan.Zero || !_pending.Wait(left)) break;
            var line = _pending.Result;
            _pending = null;
            if (line is null) break;
            Collect(line);
        }

        Kill();
        while (ReadLine() is { } rest) Collect(rest);
    }

    public void Send(string line)
    {
        _process.StandardInput.WriteLine(line);
        _process.StandardInput.Flush();
    }

    public bool WaitForExit() => _process.WaitForExit(30_000);

    /// <summary>Kills like a crash and waits until the OS has released the child's handles.</summary>
    public void Kill()
    {
        if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        Assert.True(_process.WaitForExit(30_000), "The fault helper did not die.");
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            _process.WaitForExit(30_000);
        }
        catch (InvalidOperationException)
        {
        }

        _process.Dispose();
    }

    private void Collect(string line)
    {
        // A line cut by the kill does not parse and is not counted as an acknowledgement.
        if (line.StartsWith("ACK ", StringComparison.Ordinal) && Guid.TryParseExact(line[4..], "D", out var id)) Acks.Add(id);
    }
}
