// Copied from SportScout v2 src/SportScout.Storage/Sqlite/StorageLocationPolicy.cs (read-only reference, F-01); namespace changed. Invariant 28 there = T06 rule here.
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sptb.Storage.Sqlite;

/// <summary>Where a project file lives, as far as the policy can tell (invariant 28).</summary>
public enum StorageLocationKind
{
    /// <summary>A local fixed/removable/RAM drive with no sign of cloud sync. Safe for a live project.</summary>
    Local,

    /// <summary>Inside a cloud-sync folder or a cloud-files placeholder tree. A live project must not be there.</summary>
    CloudSync,

    /// <summary>A UNC path or a mapped network drive. A live project must not be there.</summary>
    Network,

    /// <summary>The policy could not tell (invariant 8: not guessed, not treated as safe). <see cref="StorageLocation.Reason"/> says why.</summary>
    Unknown
}

/// <summary>Result of <see cref="StorageLocationPolicy.Classify"/>. <see cref="Provider"/> names the sync client when known; <see cref="Reason"/> is set for <see cref="StorageLocationKind.Unknown"/>.</summary>
public sealed record StorageLocation(StorageLocationKind Kind, string? Provider = null, string? Reason = null)
{
    public static StorageLocation Local { get; } = new(StorageLocationKind.Local);
}

/// <summary>
/// Everything the location policy needs to know about the machine, so the policy itself stays pure and testable with a fake. The real implementation is
/// <see cref="SystemStorageLocationEnvironment"/>.
/// </summary>
public interface IStorageLocationEnvironment
{
    /// <summary>Value of an environment variable; null when it is not set.</summary>
    string? GetEnvironmentVariable(string name);

    /// <summary>Drive type of a root such as <c>C:\</c>; null when it cannot be determined.</summary>
    DriveType? GetDriveType(string driveRoot);

    /// <summary>Volume label of a root such as <c>G:\</c>; null when it cannot be read.</summary>
    string? GetVolumeLabel(string driveRoot);

    /// <summary>Attributes of a file or folder; false when it does not exist or cannot be read. No exception for an ordinary missing path.</summary>
    bool TryGetAttributes(string path, out FileAttributes attributes);

    /// <summary>Reparse tag of a reparse-point file or folder (without following the link); false when not a reparse point or unreadable.</summary>
    bool TryGetReparseTag(string path, out uint reparseTag);
}

/// <summary>
/// Pure policy for invariant 28 ("never open the live project database on a cloud-sync folder or a network drive"). Decides from the path text, known sync
/// roots (environment variables and well-known folder names), the drive type and the Windows cloud-files attributes / reparse tags of the file and its parents.
/// <list type="bullet">
/// <item>Order of decisions: network (UNC, <c>\\?\UNC\</c>, <c>\\.\UNC\</c>, NT MUP/LanmanRedirector device paths, <see cref="DriveType.Network"/>) first,
/// then cloud sync, then <see cref="StorageLocationKind.Unknown"/>, otherwise local.</item>
/// <item>Cloud sync is recognised by: the OneDrive environment variables as path prefixes; Google Drive mirror mode (<c>%USERPROFILE%\My Drive</c> or
/// <c>&lt;drive&gt;:\Users\&lt;user&gt;\My Drive</c>); folder names OneDrive, "OneDrive - ...", Dropbox, "Dropbox (...)", Google Drive, GoogleDrive,
/// "My Drive"/"Shared drives" at the top of a drive, iCloudDrive, "iCloud Drive"; the volume label "Google Drive"; any file or parent folder carrying
/// cloud-files attributes (RECALL_ON_DATA_ACCESS, RECALL_ON_OPEN, PINNED, UNPINNED, OFFLINE); and any parent or file carrying a Windows Cloud Filter
/// reparse tag (<c>IO_REPARSE_TAG_CLOUD*</c>, <c>0x9000xx1A</c>) or <c>IO_REPARSE_TAG_ONEDRIVE</c> (<c>0x80000021</c>).</item>
/// <item>Unknown (never "safe" by guess): non-network device paths (<c>\\.\</c>, volume GUID paths), a drive type that cannot be read or is
/// <see cref="DriveType.Unknown"/> or <see cref="DriveType.NoRootDirectory"/>, no readable attributes on the project folder, or a non-cloud reparse point
/// (junction/symlink) on the way - its real location is not resolved here.</item>
/// </list>
/// Known limits (documented in docs/contracts/sqlite-store.md): sync clients that use none of the names above and register neither cloud-files attributes nor
/// a Cloud Filter reparse tag are not recognised; <c>subst</c> drives to a network share look local; junctions to a network share look unknown.
/// </summary>
public static class StorageLocationPolicy
{
    private static readonly string[] OneDriveVariables = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];
    private static readonly string[] NtNetworkPrefixes = [@"\Device\Mup\", @"\Device\LanmanRedirector\", @"\??\UNC\"];
    private static readonly string[] Win32DeviceNetworkPrefixes =
    [
        @"\\?\UNC\",
        @"\\.\UNC\",
        @"\\?\GLOBALROOT\Device\Mup\",
        @"\\.\GLOBALROOT\Device\Mup\",
        @"\\?\GLOBALROOT\Device\LanmanRedirector\",
        @"\\.\GLOBALROOT\Device\LanmanRedirector\"
    ];

    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes Pinned = (FileAttributes)0x00080000;
    private const FileAttributes Unpinned = (FileAttributes)0x00100000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes CloudFileMask = RecallOnOpen | Pinned | Unpinned | RecallOnDataAccess | FileAttributes.Offline;

    // winnt.h: IO_REPARSE_TAG_CLOUD (0x9000001A) .. IO_REPARSE_TAG_CLOUD_F (0x9000F01A) with IO_REPARSE_TAG_CLOUD_MASK (0x0000F000),
    // plus legacy IO_REPARSE_TAG_ONEDRIVE (0x80000021).
    private const uint CloudReparseTagBase = 0x9000001Au;
    private const uint CloudReparseTagVariantMask = 0x0000F000u;
    private const uint OneDriveLegacyReparseTag = 0x80000021u;

    /// <summary>Classifies the location of the file at <paramref name="path"/> (absolute; the file and even its folder need not exist).</summary>
    public static StorageLocation Classify(string path, IStorageLocationEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("An absolute path is required.", nameof(path));

        // NT kernel / object-manager network paths (\Device\Mup\..., \??\UNC\...) begin with a single backslash, which Path.IsPathFullyQualified treats as
        // drive-relative; check them before the Win32 qualification guard so they are classified as Network rather than rejected or resolved against C:\.
        var slashNormalized = path.Replace('/', '\\');
        if (StartsWithAny(slashNormalized, NtNetworkPrefixes))
            return new StorageLocation(StorageLocationKind.Network);

        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("An absolute path is required.", nameof(path));
        var full = Path.GetFullPath(path);

        // Extended and device prefixes first: they decide before any drive logic.
        if (StartsWithAny(full, Win32DeviceNetworkPrefixes)) return new StorageLocation(StorageLocationKind.Network);
        if (full.StartsWith(@"\\.\", StringComparison.Ordinal)) return Unknown("device path (\\\\.\\); the volume cannot be classified");
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            full = full[4..];
            if (!(full.Length >= 3 && char.IsAsciiLetter(full[0]) && full[1] == ':' && full[2] == '\\'))
                return Unknown("extended path that is not drive-letter based (volume GUID or other); the volume cannot be classified");
        }
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) return new StorageLocation(StorageLocationKind.Network);

        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root)) return Unknown("path has no drive root");

        var drive = environment.GetDriveType(root);
        if (drive == DriveType.Network) return new StorageLocation(StorageLocationKind.Network);

        if (CloudProviderByPath(full, root, environment) is { } provider) return new StorageLocation(StorageLocationKind.CloudSync, provider);
        if (string.Equals(environment.GetVolumeLabel(root), "Google Drive", StringComparison.OrdinalIgnoreCase))
            return new StorageLocation(StorageLocationKind.CloudSync, "Google Drive");

        // Attributes and reparse tags of the file (when it exists) and every parent up to the root: real Windows 11 Cloud Files sync roots (such as OneDrive)
        // carry ReadOnly|Directory|ReparsePoint with tag 0x9000xx1A rather than PINNED/RECALL attribute flags on the root folder itself.
        var folder = Path.GetDirectoryName(full);
        var folderRead = false;
        var reparse = false;
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            if (!environment.TryGetAttributes(current, out var attributes)) continue;
            if (string.Equals(current, folder, StringComparison.Ordinal)) folderRead = true;
            if ((attributes & CloudFileMask) != 0) return new StorageLocation(StorageLocationKind.CloudSync, "unknown cloud-files provider");
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if (environment.TryGetReparseTag(current, out var reparseTag))
                {
                    if (reparseTag == OneDriveLegacyReparseTag) return new StorageLocation(StorageLocationKind.CloudSync, "OneDrive");
                    if ((reparseTag & ~CloudReparseTagVariantMask) == CloudReparseTagBase)
                        return new StorageLocation(StorageLocationKind.CloudSync, "unknown cloud-files provider");
                }
                reparse = true;
            }
        }

        if (drive is null) return Unknown("drive type could not be read");
        if (drive is DriveType.Unknown or DriveType.NoRootDirectory) return Unknown($"drive type is {drive}");
        if (!folderRead) return Unknown("attributes of the project folder could not be read");
        if (reparse) return Unknown("a folder on the path is a reparse point (junction or symlink); its real location is not resolved");
        return StorageLocation.Local;
    }

    private static bool StartsWithAny(string value, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static StorageLocation Unknown(string reason) => new(StorageLocationKind.Unknown, null, reason);

    private static string? CloudProviderByPath(string full, string root, IStorageLocationEnvironment environment)
    {
        foreach (var variable in OneDriveVariables)
        {
            var value = environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value)) continue;
            if (IsUnder(full, Path.GetFullPath(value))) return "OneDrive";
        }

        // Google Drive for Desktop in "Mirror files" mode places its synced folder at %USERPROFILE%\My Drive.
        var userProfile = environment.GetEnvironmentVariable("USERPROFILE");
        if (!string.IsNullOrWhiteSpace(userProfile) && Path.IsPathFullyQualified(userProfile)
            && IsUnder(full, Path.Combine(Path.GetFullPath(userProfile), "My Drive")))
        {
            return "Google Drive";
        }

        var segments = full[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segments.Length - 1; i++) // the last segment is the project file itself
        {
            var segment = segments[i];
            if (Is(segment, "OneDrive") || segment.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase) || segment.StartsWith("OneDrive-", StringComparison.OrdinalIgnoreCase))
                return "OneDrive";
            if (Is(segment, "Dropbox") || segment.StartsWith("Dropbox (", StringComparison.OrdinalIgnoreCase)) return "Dropbox";
            if (Is(segment, "Google Drive") || Is(segment, "GoogleDrive")) return "Google Drive";
            if (i == 0 && (Is(segment, "My Drive") || Is(segment, "Shared drives"))) return "Google Drive";
            if (i == 2 && Is(segments[0], "Users") && Is(segment, "My Drive")) return "Google Drive";
            if (Is(segment, "iCloudDrive") || Is(segment, "iCloud Drive")) return "iCloud Drive";
        }
        return null;
    }

    private static bool Is(string segment, string name) => string.Equals(segment, name, StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string path, string folder)
    {
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The real machine: environment variables, <see cref="DriveInfo"/>, file attributes and Win32 reparse tags. Missing or unreadable answers are reported as "unknown" to the policy, never guessed.</summary>
public sealed class SystemStorageLocationEnvironment : IStorageLocationEnvironment
{
    public static SystemStorageLocationEnvironment Instance { get; } = new();

    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    public DriveType? GetDriveType(string driveRoot)
    {
        try
        {
            return new DriveInfo(driveRoot).DriveType;
        }
        catch (ArgumentException)
        {
            return null; // not a drive-letter root: reported as Unknown by the policy
        }
    }

    public string? GetVolumeLabel(string driveRoot)
    {
        try
        {
            return new DriveInfo(driveRoot).VolumeLabel;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null; // label unreadable (offline drive, no permission): the other checks still apply
        }
    }

    public bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            using var _ = NativeMethods.ExposePlaceholdersOnCurrentThread();
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A missing file (new project) is normal; an unreadable folder shows up as "no readable attributes" -> Unknown in the policy.
            attributes = default;
            return false;
        }
    }

    public bool TryGetReparseTag(string path, out uint reparseTag)
    {
        reparseTag = 0;
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            using var _ = NativeMethods.ExposePlaceholdersOnCurrentThread();
            var devicePath = ToExtendedPathIfNeeded(Path.GetFullPath(path));
            using var handle = NativeMethods.CreateFileW(
                devicePath,
                NativeMethods.FileReadAttributes,
                NativeMethods.ShareAll,
                IntPtr.Zero,
                NativeMethods.OpenExisting,
                NativeMethods.FlagBackupSemantics | NativeMethods.FlagOpenReparsePoint,
                IntPtr.Zero);
            if (handle.IsInvalid) return false;

            if (!NativeMethods.GetFileInformationByHandleEx(
                handle,
                NativeMethods.FileAttributeTagInfoClass,
                out var info,
                (uint)Marshal.SizeOf<NativeMethods.FileAttributeTagInfo>()))
            {
                return false;
            }

            if ((info.FileAttributes & (uint)FileAttributes.ReparsePoint) == 0) return false;
            reparseTag = info.ReparseTag;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static string ToExtendedPathIfNeeded(string fullPath)
    {
        if (fullPath.Length < 248 || fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            return fullPath;
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
            return @"\\?\UNC\" + fullPath[2..];
        return @"\\?\" + fullPath;
    }

    private static class NativeMethods
    {
        public const uint FileReadAttributes = 0x0080u;
        public const uint ShareAll = 0x00000001u | 0x00000002u | 0x00000004u;
        public const uint OpenExisting = 3u;
        public const uint FlagBackupSemantics = 0x02000000u;
        public const uint FlagOpenReparsePoint = 0x00200000u;
        public const int FileAttributeTagInfoClass = 9;

        // cfapi.h: processes without <placeholderCompatibilityMode>ExposePlaceholders</placeholderCompatibilityMode> in their Win32 manifest (including
        // dotnet.exe and default desktop hosts) run under PHCM_DISGUISE_PLACEHOLDER (1), where cldflt.sys strips FILE_ATTRIBUTE_REPARSE_POINT and hides
        // IO_REPARSE_TAG_CLOUD* on sync roots. Exposing placeholders on the current thread only (TEB) reveals the real tag and restores the prior mode on exit.
        private const sbyte PhcmExposePlaceholders = 2;

        public static PlaceholderExposureScope ExposePlaceholdersOnCurrentThread()
        {
            if (!OperatingSystem.IsWindows()) return new PlaceholderExposureScope(-1);
            try
            {
                return new PlaceholderExposureScope(RtlSetThreadPlaceholderCompatibilityMode(PhcmExposePlaceholders));
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                return new PlaceholderExposureScope(-1);
            }
        }

        public readonly struct PlaceholderExposureScope(sbyte previousMode) : IDisposable
        {
            public void Dispose()
            {
                if (previousMode >= 0)
                {
                    _ = RtlSetThreadPlaceholderCompatibilityMode(previousMode);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FileAttributeTagInfo
        {
            public uint FileAttributes;
            public uint ReparseTag;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ntdll.dll", ExactSpelling = true)]
        [SuppressMessage("Interoperability", "SYSLIB1054:Use 'LibraryImportAttribute' instead of 'DllImportAttribute' to generate P/Invoke marshalling code at compile time",
            Justification = "LibraryImport requires AllowUnsafeBlocks on Sptb.Storage; keeping the assembly free of unsafe code is preferred for metadata calls.")]
        private static extern sbyte RtlSetThreadPlaceholderCompatibilityMode(sbyte mode);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [SuppressMessage("Interoperability", "SYSLIB1054:Use 'LibraryImportAttribute' instead of 'DllImportAttribute' to generate P/Invoke marshalling code at compile time",
            Justification = "LibraryImport requires AllowUnsafeBlocks on Sptb.Storage; keeping the assembly free of unsafe code is preferred for metadata calls.")]
        public static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [SuppressMessage("Interoperability", "SYSLIB1054:Use 'LibraryImportAttribute' instead of 'DllImportAttribute' to generate P/Invoke marshalling code at compile time",
            Justification = "LibraryImport requires AllowUnsafeBlocks on Sptb.Storage; keeping the assembly free of unsafe code is preferred for metadata calls.")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetFileInformationByHandleEx(
            SafeFileHandle hFile,
            int fileInformationClass,
            out FileAttributeTagInfo lpFileInformation,
            uint dwBufferSize);
    }
}
