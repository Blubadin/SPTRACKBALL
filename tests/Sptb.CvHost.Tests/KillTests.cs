using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace Sptb.CvHost.Tests;

/// <summary>T15 acceptance 3: kill the process that hosts the CV (TerminateProcess: no Dispose or finally runs) and no python process may be left.</summary>
public sealed class KillTests
{
    [PythonFact]
    public void Killing_the_host_process_leaves_no_python_process_behind()
    {
        using var temp = new TempDir();
        var helper = Path.Combine(AppContext.BaseDirectory, "Sptb.CvHost.HostHelper.dll");
        Assert.True(File.Exists(helper), "The host helper was not copied to the test output folder.");
        var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        var info = new ProcessStartInfo(File.Exists(dotnet) ? dotnet : "dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add(helper);
        info.ArgumentList.Add(TestPython.Exe!);
        info.ArgumentList.Add(TestPython.FakeCvDir);
        info.ArgumentList.Add(temp.Path);

        using var host = Process.Start(info)!;
        var stderr = host.StandardError.ReadToEndAsync();
        try
        {
            var readLine = host.StandardOutput.ReadLineAsync();
            Assert.True(readLine.Wait(TimeSpan.FromSeconds(90)), "The host helper printed nothing in time.");
            var line = readLine.Result ?? string.Empty;
            Assert.True(line.StartsWith("READY ", StringComparison.Ordinal), $"The host helper said '{line}' (stderr: {(stderr.IsCompleted ? stderr.Result : "?")})");
            var parts = line.Split(' ', 3);
            var cvPid = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            var outDir = parts[2];

            var pids = File.ReadAllLines(Path.Combine(outDir, "pids.txt")).Select(l => int.Parse(l.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture)).Append(cvPid).Distinct().ToArray();
            Assert.True(pids.Length >= 2);
            Assert.All(pids, pid => Assert.True(IsAlive(pid), $"process {pid} should be running before the kill"));

            host.Kill(entireProcessTree: false);
            Assert.True(host.WaitForExit(30_000));

            RunnerFakeTests.AssertGone(pids, seconds: 15);
        }
        finally
        {
            if (!host.HasExited) host.Kill(entireProcessTree: true);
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
}
