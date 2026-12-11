using System.Globalization;
using System.Reflection;
using Sptb.Desktop.Analyze;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Present;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Media;
using Sptb.Storage;
using Sptb.Storage.Export;

namespace Sptb.Desktop.Export;

/// <summary>
/// The raw data export panel of the Analyze page (T23): the active match as CSV and Parquet tables, a data dictionary (Thai and English), a manifest and a Sportscode XML (docs/contracts/export-v1.md).
/// <list type="bullet">
/// <item>The work runs on a worker thread; progress reaches the page through <see cref="IProgress{T}"/>, and Cancel stops it within a few thousand rows. A cancelled or failed export leaves nothing in the destination.</item>
/// <item>The user picks a parent folder; each export goes into its own new sub-folder <c>sptb-export_&lt;match&gt;_&lt;yyyyMMdd-HHmmss&gt;</c>, so nothing already there is touched.</item>
/// <item>Closing the application while an export runs asks first (F-32); <see cref="StopForShutdownAsync"/> then cancels it and waits for the temporary folder to be removed.</item>
/// </list>
/// </summary>
public sealed class DataExportViewModel : LocalizedObject
{
    /// <summary>Runs an export on the worker thread (tests replace it).</summary>
    /// <param name="store">The project.</param>
    /// <param name="request">The request.</param>
    /// <param name="progress">Progress callback.</param>
    /// <param name="token">Cancellation.</param>
    public delegate ExportResult Runner(ProjectStore store, ExportRequest request, IProgress<ExportProgress> progress, CancellationToken token);

    private const int MaxNameLength = 40;

    private readonly ProjectViewModel? _project;
    private readonly IFolderPicker _picker;
    private Runner _runner;
    private readonly Func<DateTime> _clock;
    private readonly string _appVersion;
    private readonly string? _gitCommit;
    private string _folder;
    private bool _csv = true;
    private bool _parquet = true;
    private bool _sportscode = true;
    private bool _includeDeletedTracks;
    private bool _includeTrackStats;
    private bool _isPanelOpen;
    private bool _isRunning;
    private double _progressValue;
    private Func<string>? _progressText;
    private Func<string>? _status;
    private Func<string>? _error;
    private CancellationTokenSource? _cts;
    private Task _task = Task.CompletedTask;

    /// <summary>Creates the panel.</summary>
    /// <param name="project">The project to export; null: nothing can be exported.</param>
    /// <param name="folderPicker">Asks for the folder; null: the Windows folder dialog.</param>
    /// <param name="runner">Runs the export; null: <see cref="ProjectStore.ExportData"/>.</param>
    /// <param name="defaultRoot">The folder offered first; null: <c>%SPTB_DATA_DIR%\exports</c>.</param>
    /// <param name="clock">Local time (names the sub-folder); null: now.</param>
    public DataExportViewModel(ProjectViewModel? project, IFolderPicker? folderPicker = null, Runner? runner = null, string? defaultRoot = null, Func<DateTime>? clock = null)
    {
        _project = project;
        _picker = folderPicker ?? new WpfFolderPicker();
        _runner = runner ?? ((store, request, progress, token) => store.ExportData(request, progress, token));
        _clock = clock ?? (() => DateTime.Now);
        _folder = defaultRoot ?? Path.Combine(MediaPaths.DataDir, "exports");
        var info = typeof(DataExportViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var parts = (info ?? "unknown").Split('+', 2);
        _appVersion = parts[0].Length == 0 ? "unknown" : parts[0];
        _gitCommit = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        ToggleCommand = new RelayCommand(_ => IsPanelOpen = !IsPanelOpen);
        BrowseCommand = new RelayCommand(_ => Browse(), _ => !IsRunning);
        StartCommand = new AsyncRelayCommand(StartAsync, ShowFailure, () => CanStart);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsRunning);

        if (project is not null)
        {
            project.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(ProjectViewModel.IsOpen) or "")
                {
                    OnPropertyChanged(nameof(CanStart));
                    StartCommand.RaiseCanExecuteChanged();
                }
            };
        }
    }

    /// <summary>Gets or sets what runs the export on the worker thread (default: <see cref="ProjectStore.ExportData"/>; tests replace it, for example with one that waits for the cancel).</summary>
    public Runner ExportRunner
    {
        get => _runner;
        set => _runner = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Gets or sets what says that the pitch positions of the track points are being worked out again (the shell gives it <c>HasPendingProjectionWork</c>). While it says yes, the export is refused: the positions
    /// would be out of date.
    /// </summary>
    public Func<bool>? ProjectionPending { get; set; }

    /// <summary>Gets the command that shows or hides the panel.</summary>
    public RelayCommand ToggleCommand { get; }

    /// <summary>Gets the command that asks for the folder.</summary>
    public RelayCommand BrowseCommand { get; }

    /// <summary>Gets the command that starts the export.</summary>
    public AsyncRelayCommand StartCommand { get; }

    /// <summary>Gets the command that cancels a running export.</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Gets or sets a value indicating whether the panel is shown.</summary>
    public bool IsPanelOpen
    {
        get => _isPanelOpen;
        set => SetProperty(ref _isPanelOpen, value);
    }

    /// <summary>Gets or sets the parent folder the export folder is made in.</summary>
    public string ExportFolder
    {
        get => _folder;
        set
        {
            if (SetProperty(ref _folder, value ?? string.Empty))
            {
                Changed();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether CSV tables are written.</summary>
    public bool Csv
    {
        get => _csv;
        set
        {
            if (SetProperty(ref _csv, value))
            {
                Changed();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether Parquet tables are written.</summary>
    public bool Parquet
    {
        get => _parquet;
        set
        {
            if (SetProperty(ref _parquet, value))
            {
                Changed();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether the Sportscode XML is written.</summary>
    public bool Sportscode
    {
        get => _sportscode;
        set => SetProperty(ref _sportscode, value);
    }

    /// <summary>Gets or sets a value indicating whether tracks that were deleted in Review Tracks are written too (marked as deleted).</summary>
    public bool IncludeDeletedTracks
    {
        get => _includeDeletedTracks;
        set => SetProperty(ref _includeDeletedTracks, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the three track statistics tables of export-v1.1 (<c>track_stats_subjects</c>, <c>track_stats_teams</c>, <c>team_shape</c>) are written. Off by default, so an export is the
    /// v1.0 files unless a person asks for the statistics. They are calculated for the whole match with the speed zones of the project.
    /// </summary>
    public bool IncludeTrackStats
    {
        get => _includeTrackStats;
        set => SetProperty(ref _includeTrackStats, value);
    }

    /// <summary>Gets a value indicating whether an export is running now (closing the window must ask first).</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(CanStart));
                OnPropertyChanged(nameof(IsIdle));
                StartCommand.RaiseCanExecuteChanged();
                BrowseCommand.RaiseCanExecuteChanged();
                CancelCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether no export is running (the options can be changed).</summary>
    public bool IsIdle => !_isRunning;

    /// <summary>Gets a value indicating whether the export can start now.</summary>
    public bool CanStart => !_isRunning && _project?.IsOpen == true && (_csv || _parquet) && !string.IsNullOrWhiteSpace(_folder);

    /// <summary>Gets the progress, 0 to 100.</summary>
    public double ProgressValue
    {
        get => _progressValue;
        private set => SetProperty(ref _progressValue, value);
    }

    /// <summary>Gets the progress line.</summary>
    public string ProgressText => _progressText?.Invoke() ?? string.Empty;

    /// <summary>Gets the result line.</summary>
    public string StatusText => _status?.Invoke() ?? string.Empty;

    /// <summary>Gets the translated error.</summary>
    public string ErrorText => _error?.Invoke() ?? string.Empty;

    /// <summary>Gets a value indicating whether <see cref="ErrorText"/> is shown.</summary>
    public bool HasError => _error is not null;

    /// <summary>Cancels a running export and waits (at most <paramref name="timeout"/>) until its temporary folder is removed. Never throws.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns>A task that ends when the export has stopped or the wait ran out.</returns>
    public async Task StopForShutdownAsync(TimeSpan timeout)
    {
        try
        {
            _cts?.Cancel();
            await _task.WaitAsync(timeout).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Closing goes on whatever happened (time out, a cts that was disposed a moment ago): the worker removes its temporary folder itself when it sees the cancel.
        }
    }

    /// <summary>The name of the sub-folder an export of <paramref name="matchTitle"/> made at <paramref name="at"/> goes into.</summary>
    /// <param name="matchTitle">Title of the match; the placeholder or an empty title gives "match".</param>
    /// <param name="at">Local time.</param>
    /// <returns>A name that is safe in a path.</returns>
    public static string FolderNameFor(string? matchTitle, DateTime at)
    {
        var title = string.IsNullOrWhiteSpace(matchTitle) || string.Equals(matchTitle, ActiveMatchResolver.PlaceholderTitle, StringComparison.Ordinal) ? "match" : matchTitle.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. title.Select(c => invalid.Contains(c) || char.IsControl(c) || char.IsWhiteSpace(c) ? '_' : c)]);
        if (safe.Length > MaxNameLength)
        {
            safe = safe[..MaxNameLength];
        }

        safe = safe.TrimEnd('.', '_');
        if (safe.Length == 0)
        {
            safe = "match";
        }

        return string.Create(CultureInfo.InvariantCulture, $"sptb-export_{safe}_{at:yyyyMMdd-HHmmss}");
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(CanStart));
        StartCommand.RaiseCanExecuteChanged();
    }

    private void Browse()
    {
        var picked = _picker.PickFolder(Text[Strings.ExportBrowseTitle], Directory.Exists(_folder) ? _folder : string.Empty);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            ExportFolder = picked;
        }
    }

    private void ClearState()
    {
        _progressText = null;
        _status = null;
        _error = null;
        ProgressValue = 0;
        RaiseState();
    }

    private void RaiseState()
    {
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
    }

    private void SetError(string key, params object?[] args)
    {
        _error = () => args.Length == 0 ? Text[key] : Text.Format(key, args);
        RaiseState();
    }

    private void ShowFailure(Exception error)
    {
        var message = error.Message;
        SetError(Strings.ExportFailed, message);
    }

    private async Task StartAsync()
    {
        ClearState();
        if (_project?.Store is not { } store)
        {
            SetError(Strings.ExportNoProject);
            return;
        }

        if (ProjectionPending?.Invoke() == true)
        {
            SetError(Strings.ExportProjectionPending);
            return;
        }

        var parent = _folder.Trim();
        if (!Path.IsPathFullyQualified(parent))
        {
            SetError(Strings.ExportFolderInvalid);
            return;
        }

        if (!_csv && !_parquet)
        {
            SetError(Strings.ExportNoFormat);
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        IsRunning = true;
        var options = (Csv: _csv, Parquet: _parquet, Sportscode: _sportscode, Deleted: _includeDeletedTracks, TrackStats: _includeTrackStats);
        var at = _clock();
        var progress = new Progress<ExportProgress>(p =>
        {
            if (!ReferenceEquals(_cts, cts))
            {
                return;
            }

            ProgressValue = Math.Round(p.Fraction * 100, 1);
            var percent = ((int)(p.Fraction * 100)).ToString(CultureInfo.InvariantCulture);
            var stage = p.Stage;
            _progressText = () => Text.Format(Strings.ExportProgress, StageText(stage), percent);
            OnPropertyChanged(nameof(ProgressText));
        });
        var work = Task.Run(() => RunWorker(store, parent, at, options, progress, cts.Token), CancellationToken.None);
        _task = work;
        try
        {
            var result = await work.ConfigureAwait(true);
            if (result is null)
            {
                SetError(Strings.ExportNoMatch);
                return;
            }

            var folder = result.Folder;
            var count = (result.Files.Count + 1).ToString(CultureInfo.InvariantCulture);
            var skipped = result.SportscodeInstancesSkipped;
            _status = () => skipped > 0
                ? Text.Format(Strings.ExportDone, count, folder) + " " + Text.Format(Strings.ExportSportscodeSkipped, skipped.ToString(CultureInfo.InvariantCulture))
                : Text.Format(Strings.ExportDone, count, folder);
            ProgressValue = 100;
            RaiseState();
        }
        catch (OperationCanceledException)
        {
            _status = () => Text[Strings.ExportCancelled];
            ProgressValue = 0;
            RaiseState();
        }
        catch (StorageException error) when (error.Code == ExportErrorCodes.DestinationNotEmpty)
        {
            SetError(Strings.ExportDestinationNotEmpty, error.Message);
        }
        catch (StorageException error)
        {
            SetError(Strings.ExportFailed, error.Message);
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            _progressText = null;
            IsRunning = false;
            OnPropertyChanged(nameof(ProgressText));
        }
    }

    private ExportResult? RunWorker(ProjectStore store, string parent, DateTime at, (bool Csv, bool Parquet, bool Sportscode, bool Deleted, bool TrackStats) options, IProgress<ExportProgress> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ActiveMatchResolver.Resolve(store) is not { } match)
        {
            return null;
        }

        var request = new ExportRequest
        {
            MatchId = match.Id,
            DestinationFolder = FreeFolder(Path.Combine(parent, FolderNameFor(match.Title, at))),
            Derivations = ExportDerivationsFactory.Create(),
            Csv = options.Csv,
            Parquet = options.Parquet,
            Sportscode = options.Sportscode,
            IncludeDeletedTracks = options.Deleted,
            AppVersion = _appVersion,
            GitCommit = _gitCommit,
            CurrentProjectionFingerprints = ProjectionCurrency.Fingerprints(store),
            TrackStats = options.TrackStats ? TrackStatsExportMapper.Request(TrackAnalyzeSettings.Load(store)) : null,
        };
        return _runner(store, request, progress, token);
    }

    /// <summary>The folder itself when nothing is there; otherwise it with _2, _3, ... so that two exports started in the same second never replace each other.</summary>
    private static string FreeFolder(string folder)
    {
        if (!Directory.Exists(folder) && !File.Exists(folder))
        {
            return folder;
        }

        for (var n = 2; n < 1000; n++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{folder}_{n}");
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
            {
                return candidate;
            }
        }

        return folder;
    }

    private string StageText(string stage) => stage switch
    {
        "tables" => Text[Strings.ExportStageTables],
        "dictionary" => Text[Strings.ExportStageDictionary],
        "sportscode" => Text[Strings.ExportStageSportscode],
        "manifest" => Text[Strings.ExportStageManifest],
        _ => Text[Strings.ExportStageFinishing],
    };
}
