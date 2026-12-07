using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Sptb.Domain;
using Xunit;

namespace Sptb.CvHost.Tests;

/// <summary>Collects events in the order they were reported (Progress&lt;T&gt; would post them to the thread pool and lose the order).</summary>
internal sealed class EventLog : IProgress<CvEvent>
{
    private readonly ConcurrentQueue<CvEvent> _events = new();

    public IReadOnlyList<CvEvent> Events => [.. _events];

    public void Report(CvEvent value) => _events.Enqueue(value);

    public async Task<T> WaitForAsync<T>(Func<T, bool>? predicate = null, double seconds = 60)
        where T : CvEvent
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed.TotalSeconds < seconds)
        {
            var hit = _events.OfType<T>().FirstOrDefault(e => predicate is null || predicate(e));
            if (hit is not null) return hit;
            await Task.Delay(20);
        }

        throw new TimeoutException($"No {typeof(T).Name} event within {seconds} s. Seen: {string.Join(", ", _events.Select(e => e.GetType().Name))}");
    }
}

internal static class TestPython
{
    private static readonly Lazy<string?> Found = new(Find);

    /// <summary>Folder that contains the fake <c>sptb_cv</c> package.</summary>
    public static string FakeCvDir => Path.Combine(AppContext.BaseDirectory, "FakeCv");

    public static string? Exe => Found.Value;

    /// <summary>Null when a Python for the fake CV was found, else the reason it was not (the fake needs only the standard library).</summary>
    public static string? MissingReason => Found.Value is null ? "no python.exe found (set SPTB_CV_PYTHON)" : null;

    private static string? Find()
    {
        string?[] candidates =
        [
            Environment.GetEnvironmentVariable(CvPythonLocator.EnvironmentVariable),
            CvPythonLocator.DevVenvPython,
            @"C:\SPTRACKBALL_WT\t03\cv\.venv\Scripts\python.exe",
        ];
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate)) return candidate;
        }

        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim(), "python.exe"))
            .FirstOrDefault(File.Exists);
    }
}

/// <summary>A fact that needs a Python for the fake CV; reported as Skipped (never passed) when there is none.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class PythonFactAttribute : FactAttribute
{
    public PythonFactAttribute()
    {
        if (TestPython.MissingReason is { } reason) Skip = reason;
    }
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sptb-cvhost-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // best effort: a process of a failed test may still hold a file
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal static class TestVerified
{
    /// <summary>
    /// A <see cref="VerifiedVideo"/> from given facts. Its constructor is internal on purpose (only the Media verifier may build one, T06) and Domain's
    /// InternalsVisibleTo does not include this assembly (Domain is outside T15's allowed files), so the tests go through reflection. Production code
    /// never does this; T31 adds the real builder in Sptb.Media.
    /// </summary>
    public static VerifiedVideo Create(VideoId id, int width, int height, long frames, string ptsSha256, long? decodedFrames, bool isConstantFrameRate = true)
    {
        var constructor = typeof(VerifiedVideo).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single(c => c.GetParameters().Length == 12);
        return (VerifiedVideo)constructor.Invoke(
        [
            id, width, height, frames, ptsSha256, 1, 12800, 25, 1, isConstantFrameRate, TimeSpan.FromSeconds(frames / 25.0).Ticks,
            decodedFrames is { } d ? Known.Of(d) : Known.Unknown<long>(UnknownReason.NotObserved),
        ]);
    }
}
