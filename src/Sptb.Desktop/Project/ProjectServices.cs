using Microsoft.Win32;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Sptb.Storage.Sqlite;

namespace Sptb.Desktop.Project;

/// <summary>Creates and opens <see cref="ProjectStore"/> files. A seam for tests; the app uses <see cref="ProjectStoreOpener"/>. Both calls block: the caller runs them off the UI thread.</summary>
public interface IProjectStoreOpener
{
    /// <summary>Creates a new project file (<see cref="ProjectStore.Create"/>).</summary>
    ProjectStore Create(string path);

    /// <summary>Opens an existing project (<see cref="ProjectStore.Open"/>).</summary>
    ProjectStore Open(string path);
}

/// <summary><see cref="IProjectStoreOpener"/> over the real store (its location, lock and integrity checks always run).</summary>
public sealed class ProjectStoreOpener : IProjectStoreOpener
{
    /// <inheritdoc/>
    public ProjectStore Create(string path) => ProjectStore.Create(path);

    /// <inheritdoc/>
    public ProjectStore Open(string path) => ProjectStore.Open(path);
}

/// <summary>Asks the user for project files.</summary>
public interface IProjectFilePicker
{
    /// <summary>Shows the "save as" dialog for a new project; returns the absolute path, or null when cancelled.</summary>
    string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName);

    /// <summary>Shows the "open" dialog for an existing project; returns the absolute path, or null when cancelled.</summary>
    string? PickOpenProjectPath(string title, string filter, string initialFolder);
}

/// <summary><see cref="IProjectFilePicker"/> with the WPF dialogs.</summary>
public sealed class WpfProjectFilePicker : IProjectFilePicker
{
    /// <inheritdoc/>
    public string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            FileName = suggestedFileName,
            DefaultExt = ProjectStore.FileExtension,
            AddExtension = true,
            OverwritePrompt = true,
            CheckPathExists = true,
        };
        if (Directory.Exists(initialFolder))
        {
            dialog.InitialDirectory = initialFolder;
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    /// <inheritdoc/>
    public string? PickOpenProjectPath(string title, string filter, string initialFolder)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        if (Directory.Exists(initialFolder))
        {
            dialog.InitialDirectory = initialFolder;
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

/// <summary>The whole-file check of a video before it is bound to a project (T06 item 5).</summary>
public interface IVideoVerifier
{
    /// <summary>
    /// Hashes the whole file and counts its frames. <paramref name="progress"/> is one bar, 0 to 0.5 while hashing and 0.5 to 1 while counting frames
    /// (<see cref="FfmpegVideoPlayer.CreateVerifiedVideoAsync"/>). Throws <see cref="VideoIdMismatchException"/> when the id the player first reported was wrong.
    /// </summary>
    Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IVideoVerifier"/> with a player of its own, so checking a file never disturbs the video that is on screen. The index of a file that was shown already comes
/// from the cache; the player keeps almost no decoded frames (the check never steps back).
/// </summary>
public sealed class FfmpegVideoVerifier : IVideoVerifier
{
    private const long FrameCacheBytes = 32L * 1024 * 1024;

    /// <inheritdoc/>
    public async Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var player = new FfmpegVideoPlayer(new FfmpegPlayerOptions { FrameCacheBytes = FrameCacheBytes });
        await player.OpenAsync(path, null, cancellationToken).ConfigureAwait(false);
        return await player.CreateVerifiedVideoAsync(progress, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Chooses where to offer a new project when the place the user picked is refused (OneDrive and the like). The first candidate the location policy says is local wins;
/// a folder that does not exist yet is judged by the nearest folder that does. On many Windows PCs <c>Documents</c> itself is inside OneDrive, so
/// <c>Documents\SPTRACKBALL Projects</c> comes first (the capsule's choice) but is skipped there.
/// </summary>
public sealed class ProjectFolderAdvisor
{
    private const string ProbeName = "project" + ProjectStore.FileExtension;
    private readonly IStorageLocationEnvironment _environment;
    private readonly IReadOnlyList<string> _candidates;

    /// <summary>Creates the advisor.</summary>
    /// <param name="environment">What the policy asks about the machine.</param>
    /// <param name="candidates">Absolute folders, best first.</param>
    public ProjectFolderAdvisor(IStorageLocationEnvironment environment, IReadOnlyList<string> candidates)
    {
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _candidates = candidates ?? throw new ArgumentNullException(nameof(candidates));
    }

    /// <summary>Gets the advisor of this machine: Documents, then the user profile, then <c>C:\SPTRACKBALL\projects</c>.</summary>
    public static ProjectFolderAdvisor Default => new(SystemStorageLocationEnvironment.Instance, DefaultCandidates());

    /// <summary>Gets the first candidate that is not in a sync folder or on a network drive, or null when none is.</summary>
    public string? SuggestFolder()
    {
        foreach (var folder in _candidates)
        {
            if (IsSafe(folder))
            {
                return folder;
            }
        }

        return null;
    }

    private static List<string> DefaultCandidates()
    {
        var list = new List<string>();
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(documents))
        {
            list.Add(Path.Combine(documents, "SPTRACKBALL Projects"));
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            list.Add(Path.Combine(profile, "SPTRACKBALL Projects"));
        }

        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
        if (!string.IsNullOrWhiteSpace(systemRoot))
        {
            list.Add(Path.Combine(systemRoot, "SPTRACKBALL", "projects"));
        }

        return list;
    }

    private bool IsSafe(string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
        {
            return false;
        }

        var kind = Classify(folder);
        if (kind != StorageLocationKind.Unknown)
        {
            return kind == StorageLocationKind.Local;
        }

        // The folder is not there yet, so its attributes cannot be read: ask about the nearest folder that exists.
        for (var parent = Path.GetDirectoryName(folder); parent is not null; parent = Path.GetDirectoryName(parent))
        {
            if (Directory.Exists(parent))
            {
                return Classify(parent) == StorageLocationKind.Local;
            }
        }

        return false;
    }

    private StorageLocationKind Classify(string folder) => StorageLocationPolicy.Classify(Path.Combine(folder, ProbeName), _environment).Kind;
}
