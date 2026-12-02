// Adapted from SportScout v2 src/SportScout.Storage/Sqlite/ProjectLock.cs (read-only reference, F-01): namespace changed, messages say SPTRACKBALL,
// the OS exception is not kept as inner exception (its message carries the full lock path, which can contain an athlete's name).
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Sptb.Storage.Sqlite;

/// <summary>
/// Cross-process project lock (T06 item 1; acceptance 5). The lock is the OS-level open handle on a sidecar file <c>&lt;project&gt;.lock</c>, opened
/// read/write with <see cref="FileShare.Read"/> and <see cref="FileOptions.DeleteOnClose"/> for the whole life of the store:
/// <list type="bullet">
/// <item>A second process (or a second store in this process) gets a sharing violation at once (<see cref="StorageErrorCodes.Locked"/>); it never waits.</item>
/// <item>The OS releases the handle when the owner dies (crash, kill, power loss), so there is no stale-lock heuristic.</item>
/// <item>Content is informational only: lock format version, process id, process start time (UTC), Storage assembly version. No user, machine or folder.</item>
/// </list>
/// </summary>
internal sealed class ProjectLock : IDisposable
{
    public const string FileSuffix = ".lock";
    private const int FormatVersion = 1;
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int AcquireAttempts = 5;
    private static readonly TimeSpan AcquireRetryDelay = TimeSpan.FromMilliseconds(30);
    private static readonly JsonSerializerOptions HolderJson = new(JsonSerializerDefaults.Web);

    private FileStream? _stream;

    private ProjectLock(FileStream stream) => _stream = stream;

    /// <summary>Takes the lock for the project file at <paramref name="projectPath"/> (absolute) or throws <see cref="StorageException"/> (Locked / LockFailed).</summary>
    public static ProjectLock Acquire(string projectPath)
    {
        var lockPath = projectPath + FileSuffix;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1, FileOptions.DeleteOnClose);
                try
                {
                    WriteHolderInfo(stream);
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }

                return new ProjectLock(stream);
            }
            catch (IOException exception) when (IsHeldByAnother(exception))
            {
                throw new StorageException(StorageErrorCodes.Locked, DescribeHolder(ReadHolder(lockPath)));
            }
            catch (UnauthorizedAccessException) when (attempt < AcquireAttempts && File.Exists(lockPath))
            {
                // A lock file whose last handle was just closed is "delete pending" for a moment and refuses new opens with access denied.
                Thread.Sleep(AcquireRetryDelay);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                throw new StorageException(StorageErrorCodes.LockFailed,
                    $"The lock file of the project could not be created or opened ({exception.GetType().Name}, HRESULT 0x{exception.HResult.ToString("X8", CultureInfo.InvariantCulture)}).");
            }
        }
    }

    public void Dispose()
    {
        var stream = Interlocked.Exchange(ref _stream, null);
        stream?.Dispose(); // DeleteOnClose removes the file when the last handle goes
    }

    private static bool IsHeldByAnother(IOException exception) => (exception.HResult & 0xFFFF) is SharingViolation or LockViolation;

    private static void WriteHolderInfo(FileStream stream)
    {
        DateTimeOffset? started = null;
        try
        {
            using var self = Process.GetCurrentProcess();
            started = new DateTimeOffset(self.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Informational only: written as null (UNKNOWN); the lock itself is unaffected.
        }

        var info = new Holder(FormatVersion, Environment.ProcessId, started, typeof(ProjectLock).Assembly.GetName().Version?.ToString());
        var bytes = JsonSerializer.SerializeToUtf8Bytes(info, HolderJson);
        stream.SetLength(0);
        stream.Write(bytes);
        stream.Flush();
    }

    private static Holder? ReadHolder(string lockPath)
    {
        try
        {
            using var reader = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var buffer = new MemoryStream();
            reader.CopyTo(buffer);
            return buffer.Length == 0 ? null : JsonSerializer.Deserialize<Holder>(Encoding.UTF8.GetString(buffer.ToArray()), HolderJson);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null; // still "another process"; details UNKNOWN
        }
    }

    private static string DescribeHolder(Holder? holder)
    {
        if (holder is not { Pid: > 0 })
            return "The project is already open in another SPTRACKBALL process. Close it there first.";
        var started = holder.ProcessStartUtc is { } utc ? string.Create(CultureInfo.InvariantCulture, $", started {utc:u}") : string.Empty;
        var pid = holder.Pid.ToString(CultureInfo.InvariantCulture);
        return holder.Pid == Environment.ProcessId
            ? $"The project is already open in this process (pid {pid}{started}). Close that store first."
            : $"The project is already open in another SPTRACKBALL process (pid {pid}{started}). Close it there first.";
    }

    private sealed record Holder(int LockVersion, int Pid, DateTimeOffset? ProcessStartUtc, string? AppVersion);
}
