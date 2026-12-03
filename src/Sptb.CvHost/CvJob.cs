// Windows Job Object with KILL_ON_JOB_CLOSE. Pattern adapted from SportScout v2 src/SportScout.Workers.Cv/Video/ChildProcessJob.cs (read-only reference, F-01).
// Changes for SPTRACKBALL: one job PER RUN instead of one per process (so a stalled or cancelled run can be killed as a whole tree with TerminateJobObject
// while other work goes on), a SafeHandle instead of a raw handle that lives for the whole process, no unsafe code in our own source (blittable `in` parameter; the LibraryImport generator needs AllowUnsafeBlocks), and a failed
// assignment is reported to the caller instead of being ignored (a CV process outside its job could outlive the app).
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sptb.CvHost;

/// <summary>
/// A job that kills every process in it when the last handle to it closes, which includes the moment the host process dies for any reason
/// (even TerminateProcess), so no CV process outlives the app (T15 acceptance 3).
/// </summary>
internal sealed partial class CvJob : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;
    private readonly SafeJobHandle _handle;

    private CvJob(SafeJobHandle handle)
    {
        _handle = handle;
    }

    /// <summary>Creates a job that kills its processes when closed.</summary>
    /// <exception cref="InvalidOperationException">The OS refused to create or configure the job.</exception>
    public static CvJob Create()
    {
        var handle = CreateJobObjectW(0, null);
        if (handle.IsInvalid)
        {
            throw new InvalidOperationException("CreateJobObject failed (Win32 error " + Marshal.GetLastPInvokeError() + ").");
        }

        var info = default(ExtendedLimitInformation);
        info.BasicLimitInformation.LimitFlags = KillOnJobClose;
        if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, in info, (uint)Marshal.SizeOf<ExtendedLimitInformation>()))
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new InvalidOperationException("SetInformationJobObject failed (Win32 error " + error + ").");
        }

        return new CvJob(handle);
    }

    /// <summary>Puts <paramref name="process"/> in the job. False when the OS refused (for example the process is already in a job that cannot nest).</summary>
    public bool TryAssign(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return AssignProcessToJobObject(_handle, process.SafeHandle);
    }

    /// <summary>Kills every process in the job (and everything they start from now on).</summary>
    public void Terminate()
    {
        try
        {
            if (!_handle.IsClosed)
            {
                _ = TerminateJobObject(_handle, 1);
            }
        }
        catch (ObjectDisposedException)
        {
            // Disposed between the check and the call (the supervisor closes the job when the run ends): the OS already killed what was left in it.
        }
    }

    /// <summary>Closes the handle; the OS kills whatever is still in the job.</summary>
    public void Dispose() => _handle.Dispose();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeJobHandle CreateJobObjectW(nint attributes, string? name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeJobHandle job, int infoClass, in ExtendedLimitInformation info, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeJobHandle job, SafeHandle process);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeJobHandle job, uint exitCode);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);

    internal sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeJobHandle()
            : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle() => CloseHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}
