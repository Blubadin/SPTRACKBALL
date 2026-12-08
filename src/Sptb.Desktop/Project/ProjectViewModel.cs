using System.Collections.ObjectModel;
using System.Globalization;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Sptb.Storage.Sqlite;
using DomainVideo = Sptb.Domain.Video;

namespace Sptb.Desktop.Project;

/// <summary>One project in the recent list.</summary>
public sealed class RecentProjectViewModel
{
    internal RecentProjectViewModel(ProjectViewModel owner, int index, string path)
    {
        Path = path;
        Index = index;
        Name = System.IO.Path.GetFileNameWithoutExtension(path);
        OpenCommand = new AsyncRelayCommand(() => owner.OpenAsync(path), owner.ShowFailure, () => !owner.IsBusy);
        AutomationId = AutomationIds.ProjectRecent(index);
    }

    /// <summary>Gets the position in the list (0 is the most recent).</summary>
    public int Index { get; }

    /// <summary>Gets the full path of the project file.</summary>
    public string Path { get; }

    /// <summary>Gets the project name (the file name without its extension).</summary>
    public string Name { get; }

    /// <summary>Gets the command that opens this project.</summary>
    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>Gets the UI Automation id of the button.</summary>
    public string AutomationId { get; }
}

/// <summary>One video bound to the open project, as the Import page lists it.</summary>
public sealed class BoundVideoViewModel : ObservableObject
{
    internal BoundVideoViewModel(ProjectViewModel owner, int index, DomainVideo video, string path, bool fileFound)
    {
        Index = index;
        Video = video;
        PathText = path;
        FileFound = fileFound;
        OpenCommand = new AsyncRelayCommand(() => owner.OpenVideoAsync(this), owner.ShowFailure, () => FileFound && !owner.IsBusy && !owner.IsVideoPageBusy);
        LocateCommand = new AsyncRelayCommand(() => owner.LocateAsync(this), owner.ShowFailure, () => owner.CanAddVideo);
    }

    /// <summary>Gets the position in the list.</summary>
    public int Index { get; }

    /// <summary>Gets the facts Storage holds about this video.</summary>
    public DomainVideo Video { get; }

    /// <summary>Gets the video id.</summary>
    public VideoId VideoId => Video.Id;

    /// <summary>Gets the video id as text (SHA-256 of the whole file).</summary>
    public string VideoIdText => Video.Id.Hex;

    /// <summary>Gets the path of the file on this computer (where it was last known to be).</summary>
    public string PathText { get; }

    /// <summary>Gets a value indicating whether a file exists at <see cref="PathText"/>.</summary>
    public bool FileFound { get; }

    /// <summary>Gets a value indicating whether the file is missing (the Locate button shows).</summary>
    public bool FileMissing => !FileFound;

    /// <summary>Gets the text "file found" or "file not found at the saved location".</summary>
    public string StatusText => Loc.Instance[FileFound ? Strings.ProjectRowFound : Strings.ProjectRowMissing];

    /// <summary>Gets picture size, frame rate, frame count and CFR/VFR on one line.</summary>
    public string SummaryText => Loc.Instance.Format(
        Strings.ProjectRowSummary,
        Video.Width.ToString(CultureInfo.InvariantCulture),
        Video.Height.ToString(CultureInfo.InvariantCulture),
        ((double)Video.FrameRateNum / Video.FrameRateDen).ToString("0.###", CultureInfo.InvariantCulture),
        Video.FrameCount.ToString(CultureInfo.InvariantCulture),
        Loc.Instance[Video.IsConstantFrameRate ? Strings.ImportValueCfr : Strings.ImportValueVfr]);

    /// <summary>Gets a value indicating whether the video has a variable frame rate (it can be tagged, but CV will not take it).</summary>
    public bool HasVfrWarning => !Video.IsConstantFrameRate;

    /// <summary>Gets the warning for a variable-frame-rate video.</summary>
#pragma warning disable CA1822 // instance on purpose: WPF binds to instance properties
    public string VfrWarningText => Loc.Instance[Strings.ProjectVfrWarning];
#pragma warning restore CA1822

    /// <summary>Gets the command that opens this video in the player (the Tag page uses it).</summary>
    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>Gets the command that asks for the file again when it was moved.</summary>
    public AsyncRelayCommand LocateCommand { get; }

    /// <summary>Gets the UI Automation id of the open button.</summary>
    public string OpenId => AutomationIds.ProjectVideo(Index, AutomationIds.ProjectVideoPartOpen);

    /// <summary>Gets the UI Automation id of the locate button.</summary>
    public string LocateId => AutomationIds.ProjectVideo(Index, AutomationIds.ProjectVideoPartLocate);

    /// <summary>Gets the UI Automation id of the file status text.</summary>
    public string StatusId => AutomationIds.ProjectVideo(Index, AutomationIds.ProjectVideoPartStatus);

    /// <summary>Gets the UI Automation id of the video id box.</summary>
    public string VideoIdId => AutomationIds.ProjectVideo(Index, AutomationIds.ProjectVideoPartVideoId);

    /// <summary>Gets the UI Automation id of the path text.</summary>
    public string PathId => AutomationIds.ProjectVideo(Index, AutomationIds.ProjectVideoPartPath);

    /// <summary>Gets the UI Automation id of the summary text.</summary>
    public string SummaryId => AutomationIds.ProjectVideo(Index, AutomationIds.ProjectVideoPartSummary);

    /// <summary>Gets the UI Automation id of the VFR warning text.</summary>
    public string VfrId => AutomationIds.ProjectVideo(Index, AutomationIds.ProjectVideoPartVfr);

    internal void Refresh()
    {
        OnPropertyChanged(string.Empty);
        OpenCommand.RaiseCanExecuteChanged();
        LocateCommand.RaiseCanExecuteChanged();
    }
}

/// <summary>
/// The project of the Import page (T31): create, open, close, the recent list, and the videos bound to the open project. One project is open at a time.
/// <list type="bullet">
/// <item>Every <see cref="ProjectStore"/> call runs on a worker thread (T06: it blocks); this class only touches the UI state before and after.</item>
/// <item>A video is bound only with a <see cref="VerifiedVideo"/> from <see cref="IVideoVerifier"/> (whole-file SHA-256 and frame count). A moved file is accepted only when
/// its verified id equals the bound id; anything else is refused and nothing is changed.</item>
/// <item>The project file is the truth about its videos: they are listed with <see cref="ProjectStore.ListVideos"/> and a moved file is recorded with
/// <see cref="ProjectStore.RelocateVideo"/>.</item>
/// </list>
/// </summary>
public sealed class ProjectViewModel : LocalizedObject, IDisposable
{
    /// <summary>The name written into the audit trail for changes made here.</summary>
    public const string Actor = "user";

    private readonly IProjectStoreOpener _opener;
    private readonly IRecentProjects _recents;
    private readonly IProjectFilePicker _projectPicker;
    private readonly IFilePicker _videoPicker;
    private readonly ProjectFolderAdvisor _advisor;
    private readonly IVideoVerifier? _verifier;
    private readonly Dictionary<VideoId, VerifiedVideo> _verifiedVideos = [];
    private ProjectStore? _store;
    private string? _path;
    private CancellationTokenSource? _work;
    private double? _progress;
    private Func<string>? _status;
    private Func<string>? _error;
    private string? _errorDetail;
    private string? _rejectedFileName;
    private string? _suggestedFolder;
    private bool _vfrNotice;
    private bool _disposed;

    /// <summary>Creates the project view model.</summary>
    /// <param name="opener">Creates and opens project files.</param>
    /// <param name="recents">The recent-project list.</param>
    /// <param name="projectPicker">The project file dialogs.</param>
    /// <param name="videoPicker">The video file dialog (to find a moved video).</param>
    /// <param name="advisor">Offers a folder outside OneDrive.</param>
    /// <param name="verifier">The whole-file check of a video; null when this app has none (the test player): no video can be added then.</param>
    public ProjectViewModel(
        IProjectStoreOpener opener,
        IRecentProjects recents,
        IProjectFilePicker projectPicker,
        IFilePicker videoPicker,
        ProjectFolderAdvisor advisor,
        IVideoVerifier? verifier)
    {
        _opener = opener ?? throw new ArgumentNullException(nameof(opener));
        _recents = recents ?? throw new ArgumentNullException(nameof(recents));
        _projectPicker = projectPicker ?? throw new ArgumentNullException(nameof(projectPicker));
        _videoPicker = videoPicker ?? throw new ArgumentNullException(nameof(videoPicker));
        _advisor = advisor ?? throw new ArgumentNullException(nameof(advisor));
        _verifier = verifier;
        NewCommand = new AsyncRelayCommand(NewProjectAsync, ShowFailure, () => !IsBusy);
        OpenCommand = new AsyncRelayCommand(OpenProjectAsync, ShowFailure, () => !IsBusy);
        CloseCommand = new AsyncRelayCommand(CloseAsync, ShowFailure, () => IsOpen && !IsBusy);
        UseSuggestedFolderCommand = new AsyncRelayCommand(UseSuggestedFolderAsync, ShowFailure, () => HasSuggestion && !IsBusy);
        CancelCommand = new RelayCommand(_ => _work?.Cancel(), _ => IsBusy);
        ReloadRecent();
    }

    /// <summary>Gets the new-project command (asks for a file name).</summary>
    public AsyncRelayCommand NewCommand { get; }

    /// <summary>Gets the open-project command (asks for a file).</summary>
    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>Gets the close-project command.</summary>
    public AsyncRelayCommand CloseCommand { get; }

    /// <summary>Gets the command that creates the refused project in the offered folder.</summary>
    public AsyncRelayCommand UseSuggestedFolderCommand { get; }

    /// <summary>Gets the cancel command (while a video is being checked).</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Gets the recent projects, most recent first.</summary>
    public ObservableCollection<RecentProjectViewModel> Recent { get; } = [];

    /// <summary>Gets the videos bound to the open project.</summary>
    public ObservableCollection<BoundVideoViewModel> Videos { get; } = [];

    /// <summary>Gets or sets what opens a bound video in the player (the Import page sets it). Null: the open buttons do nothing.</summary>
    public Func<BoundVideoViewModel, Task>? OpenVideoHandler { get; set; }

    /// <summary>Gets or sets how the view model asks whether the Import page is busy reading a file (the page sets it); the row open buttons are off meanwhile.</summary>
    public Func<bool>? VideoPageBusy { get; set; }

    /// <summary>Gets or sets a callback told the name of every Storage call just before it runs on its worker thread ("Create", "Open", "Bind", "Relocate", "ListVideos", "Dispose"). For tests and diagnostics.</summary>
    public Action<string>? StorageCallObserver { get; set; }

    /// <summary>Gets a value indicating whether the Import page is busy reading a file.</summary>
    internal bool IsVideoPageBusy => VideoPageBusy?.Invoke() ?? false;

    /// <summary>Tells the row buttons to ask again whether they can run (the Import page calls it when its busy state changes).</summary>
    internal void NotifyVideoPageChanged() => Refresh();

    /// <summary>Gets the open project's store (for the pages that read and write the project); null when none is open. Call it off the UI thread.</summary>
    public ProjectStore? Store => _store;

    /// <summary>Gets a value indicating whether a project is open.</summary>
    public bool IsOpen => _store is not null;

    /// <summary>Gets the name of the open project (its file name without the extension), or null.</summary>
    public string? ProjectName => _path is null ? null : Path.GetFileNameWithoutExtension(_path);

    /// <summary>Gets the full path of the open project file, or null.</summary>
    public string? ProjectPath => _path;

    /// <summary>Gets the name of the open project for the page, or the "no project" text.</summary>
    public string NameText => ProjectName ?? Text[Strings.StatusNoProject];

    /// <summary>Gets the path of the open project for the page, or an empty text.</summary>
    public string PathText => _path ?? string.Empty;

    /// <summary>Gets a value indicating whether a project, a video check or a close is in progress.</summary>
    public bool IsBusy => _work is not null;

    /// <summary>Gets a value indicating whether the progress is not known yet (the bar then runs without a percentage).</summary>
    public bool IsProgressUnknown => IsBusy && _progress is null;

    /// <summary>Gets the bar value (0-100).</summary>
    public double ProgressValue => _progress is { } p && IsBusy ? Math.Clamp(Math.Floor(p * 100), 0, 100) : 0;

    /// <summary>Gets the progress line of a video check: names the step (reading the whole file, or counting frames) and its percentage; empty when no percentage is known.</summary>
    public string ProgressText
    {
        get
        {
            if (!IsBusy || _progress is not { } p)
            {
                return string.Empty;
            }

            return p < 0.5
                ? Text.Format(Strings.ProjectCheckHashing, Percent(p * 2))
                : Text.Format(Strings.ProjectCheckCounting, Percent((p - 0.5) * 2));
        }
    }

    /// <summary>Gets the status line (what just happened or is happening), or an empty text.</summary>
    public string StatusText => _status?.Invoke() ?? string.Empty;

    /// <summary>Gets a value indicating whether the last action failed.</summary>
    public bool HasError => _error is not null;

    /// <summary>Gets the message of the last failure in the current language.</summary>
    public string ErrorText => _error?.Invoke() ?? string.Empty;

    /// <summary>Gets a value indicating whether the last failure has a technical detail.</summary>
    public bool HasErrorDetail => _errorDetail is not null;

    /// <summary>Gets the technical detail of the last failure (English diagnostics from Storage), or null.</summary>
    public string? ErrorDetail => _errorDetail;

    /// <summary>Gets a value indicating whether a folder outside OneDrive is offered for the refused project.</summary>
    public bool HasSuggestion => _suggestedFolder is not null && _rejectedFileName is not null;

    /// <summary>Gets the offered folder, or null.</summary>
    public string? SuggestedFolder => _suggestedFolder;

    /// <summary>Gets the sentence that names the offered folder.</summary>
    public string SuggestionText => _suggestedFolder is { } folder ? Text.Format(Strings.ProjectSuggestion, folder) : string.Empty;

    /// <summary>Gets a value indicating whether the project is in a place the location policy could not judge (allowed, but the user is told).</summary>
    public bool HasLocationWarning => _store?.Location is { Kind: StorageLocationKind.Unknown };

    /// <summary>Gets the location warning.</summary>
    public string LocationWarningText => _store?.Location is { Kind: StorageLocationKind.Unknown } location
        ? Text.Format(Strings.ProjectLocationUnknown, location.Reason ?? string.Empty)
        : string.Empty;

    /// <summary>Gets a value indicating whether the video that was just added has a variable frame rate.</summary>
    public bool HasVfrWarning => _vfrNotice;

    /// <summary>Gets the warning for a variable-frame-rate video.</summary>
    public string VfrWarningText => Text[Strings.ProjectVfrWarning];

    /// <summary>Gets a value indicating whether the bound-video list is empty while a project is open.</summary>
    public bool HasNoVideos => IsOpen && Videos.Count == 0;

    /// <summary>Gets a value indicating whether there are recent projects.</summary>
    public bool HasRecent => Recent.Count > 0;

    /// <summary>Gets a value indicating whether there are no recent projects.</summary>
    public bool HasNoRecent => Recent.Count == 0;

    /// <summary>Gets a value indicating whether a video can be added: a project is open, the app has a whole-file check and nothing else is running.</summary>
    public bool CanAddVideo => IsOpen && _verifier is not null && !IsBusy;

    /// <summary>Gets a value indicating whether the app has a whole-file video check at all (the test player has none).</summary>
    public bool HasVerifier => _verifier is not null;

    /// <summary>The resource key of the refusal text Storage's error <paramref name="code"/> has in the resource files, or null when the code has none (the general text is used).</summary>
    public static string? ErrorKeyFor(string code) => code switch
    {
        StorageErrorCodes.SyncFolder => Strings.ProjectErrorSyncFolder,
        StorageErrorCodes.NetworkPath => Strings.ProjectErrorNetworkPath,
        StorageErrorCodes.Locked => Strings.ProjectErrorLocked,
        StorageErrorCodes.Missing => Strings.ProjectErrorMissing,
        StorageErrorCodes.AlreadyExists => Strings.ProjectErrorExists,
        _ => null,
    };

    /// <summary>Gets a cached <see cref="VerifiedVideo"/> verified in this session, or null.</summary>
    public VerifiedVideo? TryGetVerifiedVideo(VideoId videoId) =>
        _verifiedVideos.TryGetValue(videoId, out var verified) ? verified : null;

    /// <summary>
    /// Verifies <paramref name="row"/> on disk via <see cref="IVideoVerifier"/> (off the UI thread) and caches the resulting <see cref="VerifiedVideo"/>.
    /// Returns null when verification is unavailable (e.g. simulated player).
    /// </summary>
    public async Task<VerifiedVideo?> VerifyBoundVideoAsync(BoundVideoViewModel row, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_verifiedVideos.TryGetValue(row.VideoId, out var cached))
        {
            return cached;
        }

        if (_verifier is not { } verifier)
        {
            return null;
        }

        var verified = await verifier.VerifyAsync(row.PathText, progress, cancellationToken).ConfigureAwait(true);
        if (verified.Id != row.VideoId)
        {
            throw new VideoIdMismatchException(row.VideoId.Hex, verified.Id.Hex);
        }

        _verifiedVideos[verified.Id] = verified;
        return verified;
    }

    internal void CacheVerifiedVideo(VerifiedVideo verified) => _verifiedVideos[verified.Id] = verified;

    /// <summary>Whether <paramref name="videoIdHex"/> is already bound to the open project.</summary>
    public bool IsVideoBound(string videoIdHex) => Videos.Any(v => string.Equals(v.VideoIdText, videoIdHex, StringComparison.Ordinal));

    /// <summary>Asks for a file name (the dialog starts in a folder outside OneDrive) and creates the project.</summary>
    public async Task NewProjectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        // The folder policy asks the file system (attributes, drive type): off the UI thread. The folder is made so the dialog starts there and not in
        // Documents, which may be inside OneDrive.
        var folder = await Task.Run(() =>
        {
            var suggested = _advisor.SuggestFolder();
            if (suggested is not null)
            {
                EnsureFolder(suggested);
            }

            return suggested;
        }).ConfigureAwait(true);

        var path = _projectPicker.PickNewProjectPath(Text[Strings.ProjectDialogNewTitle], Text[Strings.ProjectDialogFilter], folder ?? string.Empty, Text[Strings.ProjectDefaultFileName] + ProjectStore.FileExtension);
        if (path is not null)
        {
            await CreateAsync(path).ConfigureAwait(true);
        }
    }

    /// <summary>Asks for a project file and opens it.</summary>
    public async Task OpenProjectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var start = _path is not null ? Path.GetDirectoryName(_path) : await Task.Run(() => _advisor.SuggestFolder()).ConfigureAwait(true);
        var path = _projectPicker.PickOpenProjectPath(Text[Strings.ProjectDialogOpenTitle], Text[Strings.ProjectDialogFilter], start ?? string.Empty);
        if (path is not null)
        {
            await OpenAsync(path).ConfigureAwait(true);
        }
    }

    /// <summary>Creates a new project at <paramref name="path"/> (".sptb" is added when the name has no extension) and opens it. A refused place shows the Thai and English reason and offers another folder.</summary>
    public Task CreateAsync(string path) => OpenCoreAsync(path, create: true, ensureFolder: false);

    /// <summary>Opens the project at <paramref name="path"/> (the open project, if any, is closed after the new one opened).</summary>
    public Task OpenAsync(string path) => OpenCoreAsync(path, create: false, ensureFolder: false);

    /// <summary>Creates the refused project in the offered folder (the folder is created first).</summary>
    public async Task UseSuggestedFolderAsync()
    {
        if (_suggestedFolder is not { } folder || _rejectedFileName is not { } name)
        {
            return;
        }

        await OpenCoreAsync(Path.Combine(folder, name), create: true, ensureFolder: true).ConfigureAwait(true);
    }

    /// <summary>Closes the open project and releases its lock.</summary>
    public async Task CloseAsync()
    {
        if (_store is not { } store || Begin() is not { } cts)
        {
            return;
        }

        ClearMessages();
        try
        {
            // The view model forgets the store first, so nothing can reach a disposed store while it is being closed (or if closing fails).
            _store = null;
            _path = null;
            _verifiedVideos.Clear();
            Videos.Clear();
            await Task.Run(() =>
            {
                StorageCallObserver?.Invoke("Dispose");
                store.Dispose();
            }).ConfigureAwait(true);
            _status = () => Text[Strings.ProjectClosed];
        }
        finally
        {
            End(cts);
        }
    }

    /// <summary>
    /// Checks the whole file of <paramref name="path"/> (SHA-256 of every byte, every frame counted) and binds it to the open project. Nothing is bound when the check
    /// fails, is cancelled, or finds another id than <paramref name="shownVideoId"/> (the id the page showed for this file; null: no comparison).
    /// </summary>
    public async Task AddVideoAsync(string path, string? shownVideoId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_store is not { } store || _verifier is not { } verifier || Begin() is not { } cts)
        {
            return;
        }

        ClearMessages();
        _status = () => Text[Strings.ProjectChecking];
        Refresh();
        try
        {
            var verified = await verifier.VerifyAsync(path, NewProgress(cts), cts.Token).ConfigureAwait(true);
            if (shownVideoId is not null && !string.Equals(verified.Id.Hex, shownVideoId, StringComparison.Ordinal))
            {
                SetError(() => Text[Strings.ProjectErrorFileChanged], null);
                _status = null;
                return;
            }

            var rows = await Task.Run(() => Bind(store, verified, path), cts.Token).ConfigureAwait(true);
            _verifiedVideos[verified.Id] = verified;
            ShowVideos(rows);
            _vfrNotice = !verified.IsConstantFrameRate;
            _status = () => Text[Strings.ProjectVideoAdded];
        }
        catch (OperationCanceledException)
        {
            _status = () => Text[Strings.ProjectCancelled];
        }
        catch (VideoIdMismatchException)
        {
            SetError(() => Text[Strings.ProjectErrorFileChanged], null);
            _status = null;
        }
        catch (Exception error)
        {
            // UI boundary: whatever the check or Storage throws (decoder, I/O, format, store) is shown, never lost.
            SetError(() => Text[Strings.ProjectErrorCheckFailed], error.Message);
            _status = null;
        }
        finally
        {
            End(cts);
        }
    }

    /// <summary>
    /// Accepts <paramref name="newPath"/> as the place of the bound video <paramref name="row"/> only when the whole-file check gives the same video id. Different id: the file
    /// is refused, nothing is bound or remembered. Returns whether the file was accepted.
    /// </summary>
    public async Task<bool> RelocateAsync(BoundVideoViewModel row, string newPath)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentException.ThrowIfNullOrWhiteSpace(newPath);
        if (_store is not { } store || _verifier is not { } verifier || Begin() is not { } cts)
        {
            return false;
        }

        ClearMessages();
        _status = () => Text[Strings.ProjectChecking];
        Refresh();
        try
        {
            var verified = await verifier.VerifyAsync(newPath, NewProgress(cts), cts.Token).ConfigureAwait(true);
            if (verified.Id != row.VideoId)
            {
                SetError(() => Text[Strings.ProjectErrorWrongFile], null);
                _status = null;
                return false;
            }

            // Same id: Storage checks the frame-index facts as well (a different index under the same id is refused), then the new place is remembered.
            var rows = await Task.Run(() => Relocate(store, verified, newPath), cts.Token).ConfigureAwait(true);
            _verifiedVideos[verified.Id] = verified;
            ShowVideos(rows);
            _status = () => Text[Strings.ProjectRelocated];
            return true;
        }
        catch (OperationCanceledException)
        {
            _status = () => Text[Strings.ProjectCancelled];
            return false;
        }
        catch (VideoIdMismatchException)
        {
            SetError(() => Text[Strings.ProjectErrorFileChanged], null);
            _status = null;
            return false;
        }
        catch (Exception error)
        {
            // UI boundary: see AddVideoAsync.
            SetError(() => Text[Strings.ProjectErrorCheckFailed], error.Message);
            _status = null;
            return false;
        }
        finally
        {
            End(cts);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _work?.Cancel();
        _store?.Dispose();
        _store = null;
    }

    internal async Task LocateAsync(BoundVideoViewModel row)
    {
        if (!CanAddVideo)
        {
            return;
        }

        var path = _videoPicker.PickVideoFile(Text[Strings.ProjectDialogLocateTitle], Text[Strings.ImportDialogFilter]);
        if (path is not null)
        {
            await RelocateAsync(row, path).ConfigureAwait(true);
        }
    }

    internal Task OpenVideoAsync(BoundVideoViewModel row) => OpenVideoHandler?.Invoke(row) ?? Task.CompletedTask;

    internal void ShowFailure(Exception error)
    {
        SetError(() => Text[Strings.ProjectErrorGeneric], error.Message);
        Refresh();
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        if (_disposed)
        {
            return;
        }

        base.OnLanguageChanged();
        foreach (var video in Videos)
        {
            video.Refresh();
        }
    }

    private static int Percent(double share) => (int)Math.Clamp(Math.Floor(share * 100), 0, 100);

    private static void EnsureFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Not created: the dialog simply starts elsewhere.
        }
    }

    private static string NormalizePath(string path, bool create)
    {
        var full = Path.GetFullPath(path);
        return create && !Path.HasExtension(full) ? full + ProjectStore.FileExtension : full;
    }

    private sealed record BoundRow(DomainVideo Video, string Path, bool Found);

    private async Task OpenCoreAsync(string path, bool create, bool ensureFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Begin() is not { } cts)
        {
            return;
        }

        var full = NormalizePath(path, create);
        ClearMessages();
        _status = () => Text[create ? Strings.ProjectCreating : Strings.ProjectOpening];
        Refresh();
        try
        {
            if (_store is not null && string.Equals(_path, full, StringComparison.OrdinalIgnoreCase))
            {
                _status = () => Text[Strings.ProjectOpened]; // already the open project (opening it again would only meet its own lock)
                return;
            }

            var (store, rows) = await Task.Run(() => OpenStore(full, create, ensureFolder), cts.Token).ConfigureAwait(true);
            if (_disposed)
            {
                // The app closed while the project was opening: nobody will use this store, so it must not stay open (and locked).
                await Task.Run(store.Dispose).ConfigureAwait(true);
                return;
            }

            var previous = _store;
            _store = store;
            _path = full;
            _verifiedVideos.Clear();
            ShowVideos(rows);
            if (previous is not null)
            {
                await Task.Run(previous.Dispose).ConfigureAwait(true); // releases the old project's lock
            }

            AddRecent(full);
            _status = () => Text[create ? Strings.ProjectCreated : Strings.ProjectOpened];
        }
        catch (OperationCanceledException)
        {
            _status = () => Text[Strings.ProjectCancelled];
        }
        catch (Exception error)
        {
            // UI boundary: whatever Storage throws (refused place, lock, damaged file, I/O) is shown, never lost.
            await ShowProjectErrorAsync(error, full).ConfigureAwait(true);
        }
        finally
        {
            End(cts);
        }
    }

    /// <summary>Runs on a worker thread: the only place that creates or opens a store.</summary>
    private (ProjectStore Store, List<BoundRow> Rows) OpenStore(string path, bool create, bool ensureFolder)
    {
        if (ensureFolder)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }

        StorageCallObserver?.Invoke(create ? "Create" : "Open");
        var store = create ? _opener.Create(path) : _opener.Open(path);
        try
        {
            return (store, LoadVideos(store));
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    /// <summary>Runs on a worker thread: binds the verified video (Storage checks its facts), then lists the project's videos again.</summary>
    private List<BoundRow> Bind(ProjectStore store, VerifiedVideo verified, string path)
    {
        StorageCallObserver?.Invoke("Bind");
        store.BindVideo(verified, path, Actor);
        return LoadVideos(store);
    }

    /// <summary>Runs on a worker thread: records the new place of a bound video (Storage checks that it is bound and that the frame index matches), then lists again.</summary>
    private List<BoundRow> Relocate(ProjectStore store, VerifiedVideo verified, string newPath)
    {
        StorageCallObserver?.Invoke("Relocate");
        store.RelocateVideo(verified, newPath, Actor);
        return LoadVideos(store);
    }

    /// <summary>Runs on a worker thread: the videos bound to the project (the project file is the truth), with whether each file is at its saved path.</summary>
    private List<BoundRow> LoadVideos(ProjectStore store)
    {
        StorageCallObserver?.Invoke("ListVideos");
        return [.. store.ListVideos().Select(video => new BoundRow(video, video.OriginalPath, File.Exists(video.OriginalPath))).OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase)];
    }

    private void ShowVideos(List<BoundRow> rows)
    {
        Videos.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            Videos.Add(new BoundVideoViewModel(this, i, rows[i].Video, rows[i].Path, rows[i].Found));
        }
    }

    private void ReloadRecent()
    {
        Recent.Clear();
        var paths = _recents.Load();
        for (var i = 0; i < paths.Count; i++)
        {
            Recent.Add(new RecentProjectViewModel(this, i, paths[i]));
        }
    }

    private void AddRecent(string path)
    {
        try
        {
            _recents.Add(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The recent list is a convenience; the project is open either way.
        }

        ReloadRecent();
    }

    private async Task ShowProjectErrorAsync(Exception error, string path)
    {
        var code = (error as StorageException)?.Code;
        var key = code is null ? null : ErrorKeyFor(code);
        if (key is not null)
        {
            SetError(() => Text[key], null);
        }
        else
        {
            SetError(() => Text[Strings.ProjectErrorGeneric], error.Message);
        }

        _status = null;
        if (code is StorageErrorCodes.SyncFolder or StorageErrorCodes.NetworkPath)
        {
            _rejectedFileName = Path.GetFileName(path);
            _suggestedFolder = await Task.Run(() => _advisor.SuggestFolder()).ConfigureAwait(true); // the folder policy asks the file system: off the UI thread
        }
        else if (code is StorageErrorCodes.Missing)
        {
            try
            {
                _recents.Remove(path);
            }
            catch (Exception ioError) when (ioError is IOException or UnauthorizedAccessException)
            {
                // Keep the entry; opening it fails the same way again.
            }

            ReloadRecent();
        }
    }

    private void SetError(Func<string> text, string? detail)
    {
        _error = text;
        _errorDetail = detail;
    }

    private void ClearMessages()
    {
        _status = null;
        _error = null;
        _errorDetail = null;
        _suggestedFolder = null;
        _rejectedFileName = null;
        _vfrNotice = false;
    }

    private Progress<double> NewProgress(CancellationTokenSource owner) => new Progress<double>(value =>
    {
        // Progress<T> posts to the UI thread; a report that arrives after this run has ended is dropped.
        if (ReferenceEquals(_work, owner))
        {
            _progress = value;
            OnPropertyChanged(nameof(IsProgressUnknown));
            OnPropertyChanged(nameof(ProgressValue));
            OnPropertyChanged(nameof(ProgressText));
        }
    });

    private CancellationTokenSource? Begin()
    {
        if (_work is not null || _disposed)
        {
            return null;
        }

        _work = new CancellationTokenSource();
        _progress = null;
        Refresh();
        return _work;
    }

    private void End(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_work, cts))
        {
            _work = null;
        }

        _progress = null;
        cts.Dispose();
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        NewCommand.RaiseCanExecuteChanged();
        OpenCommand.RaiseCanExecuteChanged();
        CloseCommand.RaiseCanExecuteChanged();
        UseSuggestedFolderCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        foreach (var recent in Recent)
        {
            recent.OpenCommand.RaiseCanExecuteChanged();
        }

        foreach (var video in Videos)
        {
            video.Refresh();
        }
    }
}
