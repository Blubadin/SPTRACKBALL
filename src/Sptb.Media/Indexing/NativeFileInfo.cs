using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sptb.Media.Indexing;

/// <summary>NTFS facts of an open file through GetFileInformationByHandleEx (kernel32, Windows only).</summary>
internal static unsafe partial class NativeFileInfo
{
    private const int FileBasicInfoClass = 0;
    private const int FileIdInfoClass = 18;

    /// <summary>False when the file system does not report these facts.</summary>
    public static bool TryGet(SafeFileHandle handle, out long lastWriteTime, out long changeTime, out ulong volumeSerial, out string fileId)
    {
        ArgumentNullException.ThrowIfNull(handle);
        lastWriteTime = 0;
        changeTime = 0;
        volumeSerial = 0;
        fileId = string.Empty;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        FileBasicInfo basic;
        if (!GetFileInformationByHandleEx(handle, FileBasicInfoClass, &basic, (uint)sizeof(FileBasicInfo)))
        {
            return false;
        }

        FileIdInfo id;
        if (!GetFileInformationByHandleEx(handle, FileIdInfoClass, &id, (uint)sizeof(FileIdInfo)))
        {
            return false;
        }

        lastWriteTime = basic.LastWriteTime;
        changeTime = basic.ChangeTime;
        volumeSerial = id.VolumeSerialNumber;
        var text = new System.Text.StringBuilder(32);
        for (var i = 0; i < 16; i++)
        {
            text.Append(id.FileId[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        fileId = text.ToString();
        return true;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle hFile, int fileInformationClass, void* lpFileInformation, uint dwBufferSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public fixed byte FileId[16];
    }
}
